using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using global::Windows.Graphics;
using global::Windows.Graphics.Capture;
using global::Windows.Graphics.DirectX;
using global::Windows.Graphics.DirectX.Direct3D11;
using global::Windows.Graphics.Imaging;
using WinRT;

namespace FakeSteam.Presentation;

// Captures only the renderer's window. Frames go straight into the WPF visual tree.
internal sealed class WallpaperWindowCapture : IDisposable
{
    private const DirectXPixelFormat PixelFormat = DirectXPixelFormat.B8G8R8A8UIntNormalized;
    private readonly IDirect3DDevice device;
    private readonly Direct3D11CaptureFramePool pool;
    private readonly GraphicsCaptureSession session;
    private SizeInt32 size;
    private WriteableBitmap? image;

    public WallpaperWindowCapture(IntPtr window)
    {
        if (!GraphicsCaptureSession.IsSupported())
            throw new IOException("Live wallpapers require Windows Graphics Capture.");

        var item = CreateItem(window);
        size = item.Size;
        device = CreateDevice();
        try
        {
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, PixelFormat, 2, size);
            try
            {
                session = pool.CreateCaptureSession(item);
                try
                {
                    session.IsCursorCaptureEnabled = false;
                    session.StartCapture();
                }
                catch { session.Dispose(); throw; }
            }
            catch { pool.Dispose(); throw; }
        }
        catch { device.Dispose(); throw; }
    }

    public async Task<BitmapSource?> ReadFrame(CancellationToken token)
    {
        var frame = pool.TryGetNextFrame();
        if (frame is null) return null;
        var next = frame.ContentSize;
        if (next.Width <= 0 || next.Height <= 0)
        {
            frame.Dispose();
            return null;
        }
        if (next.Width != size.Width || next.Height != size.Height)
        {
            frame.Dispose();
            pool.Recreate(device, PixelFormat, 2, next);
            size = next;
            return null;
        }

        using (frame)
        using (var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Ignore)
            .AsTask(token))
        {
            token.ThrowIfCancellationRequested();
            if (image?.PixelWidth != size.Width || image.PixelHeight != size.Height)
                image = new WriteableBitmap(size.Width, size.Height, 96, 96, PixelFormats.Bgr32, null);
            CopyPixels(bitmap, image);
            return image;
        }
    }

    private static void CopyPixels(SoftwareBitmap bitmap, WriteableBitmap destination)
    {
        using var buffer = bitmap.LockBuffer(BitmapBufferAccessMode.Read);
        var plane = buffer.GetPlaneDescription(0);
        using var reference = buffer.CreateReference();
        var referenceAbi = MarshalInterface<global::Windows.Foundation.IMemoryBufferReference>.FromManaged(reference);
        try
        {
            // The capture surface can have row padding or be larger than the window content.
            var accessId = new Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(referenceAbi, in accessId, out var access));
            try
            {
                var getBuffer = ComMethod<GetBuffer>(access, 3);
                Marshal.ThrowExceptionForHR(getBuffer(access, out var pixels, out var capacity));
                destination.WritePixels(new Int32Rect(0, 0, destination.PixelWidth, destination.PixelHeight),
                    IntPtr.Add(pixels, plane.StartIndex), checked((int)capacity - plane.StartIndex), plane.Stride);
            }
            finally { Marshal.Release(access); }
        }
        finally { Marshal.Release(referenceAbi); }
    }

    public void Dispose()
    {
        session.Dispose();
        pool.Dispose();
        device.Dispose();
    }

    private static GraphicsCaptureItem CreateItem(IntPtr window)
    {
        var factoryId = new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
        var itemId = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        const string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(className, className.Length, out var name));
        IntPtr factory;
        try { Marshal.ThrowExceptionForHR(RoGetActivationFactory(name, in factoryId, out factory)); }
        finally { WindowsDeleteString(name); }
        try
        {
            var create = ComMethod<CreateForWindow>(factory, 3);
            Marshal.ThrowExceptionForHR(create(factory, window, in itemId, out var item));
            try { return GraphicsCaptureItem.FromAbi(item); }
            finally { Marshal.Release(item); }
        }
        finally { Marshal.Release(factory); }
    }

    private static IDirect3DDevice CreateDevice()
    {
        const uint bgraSupport = 0x20;
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, bgraSupport,
            IntPtr.Zero, 0, 7, out var device, IntPtr.Zero, IntPtr.Zero));
        var dxgiId = new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
        try
        {
            var multithreadId = new Guid("9B7E4E00-342C-4106-A19F-4F2704F689F0");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device, in multithreadId, out var multithread));
            try { ComMethod<SetMultithreadProtected>(multithread, 5)(multithread, 1); }
            finally { Marshal.Release(multithread); }
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device, in dxgiId, out var dxgi));
            try
            {
                Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var inspectable));
                try { return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable); }
                finally { Marshal.Release(inspectable); }
            }
            finally { Marshal.Release(dxgi); }
        }
        finally { Marshal.Release(device); }
    }

    private static T ComMethod<T>(IntPtr instance, int index) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), index * IntPtr.Size));

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateForWindow(IntPtr factory, IntPtr window, in Guid iid, out IntPtr item);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetMultithreadProtected(IntPtr device, int enabled);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetBuffer(IntPtr access, out IntPtr buffer, out uint capacity);

    [DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr name);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr name);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr className, in Guid iid, out IntPtr factory);

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags,
        IntPtr featureLevels, uint featureLevelCount, uint sdkVersion, out IntPtr device,
        IntPtr featureLevel, IntPtr immediateContext);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr device);
}
