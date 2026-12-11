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

// The capture worker owns the pixel storage until the dispatcher consumes the frame.
internal sealed record WallpaperCaptureFrame(int Width, int Height, byte[] Pixels);

internal sealed class WallpaperWindowCapture : IDisposable
{
    private const DirectXPixelFormat PixelFormat = DirectXPixelFormat.B8G8R8A8UIntNormalized;
    private readonly IDirect3DDevice device;
    private readonly Direct3D11CaptureFramePool pool;
    private readonly GraphicsCaptureSession session;
    private SizeInt32 size;
    private byte[] pixels = [];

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

    public async Task<WallpaperCaptureFrame?> ReadFrame(CancellationToken token)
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
            .AsTask(token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            return CopyPixels(bitmap);
        }
    }

    private WallpaperCaptureFrame? CopyPixels(SoftwareBitmap bitmap)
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
                Marshal.ThrowExceptionForHR(getBuffer(access, out var source, out var capacity));
                var stride = checked(size.Width * 4);
                var required = plane.StartIndex + (long)(size.Height - 1) * plane.Stride + stride;
                // A resized capture can deliver an older surface with smaller dimensions.
                if (source == IntPtr.Zero || plane.Width < size.Width || plane.Height < size.Height ||
                    plane.StartIndex < 0 || plane.Stride < stride || required > capacity) return null;

                var bytes = checked(stride * size.Height);
                if (pixels.Length != bytes) pixels = new byte[bytes];
                source = IntPtr.Add(source, plane.StartIndex);
                if (plane.Stride == stride) Marshal.Copy(source, pixels, 0, bytes);
                else
                {
                    for (var row = 0; row < size.Height; row++)
                        Marshal.Copy(IntPtr.Add(source, row * plane.Stride), pixels, row * stride, stride);
                }
                return new WallpaperCaptureFrame(size.Width, size.Height, pixels);
            }
            finally { Marshal.Release(access); }
        }
        finally { Marshal.Release(referenceAbi); }
    }

    internal static bool TryPresent(WallpaperCaptureFrame frame, ref WriteableBitmap? image)
    {
        var target = image?.PixelWidth == frame.Width && image.PixelHeight == frame.Height ? image :
            new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null);
        // A wallpaper frame can be dropped when the compositor still owns the back buffer.
        if (!target.TryLock(new Duration(TimeSpan.Zero))) return false;
        try
        {
            var stride = frame.Width * 4;
            var destination = target.BackBuffer;
            if (target.BackBufferStride == stride) Marshal.Copy(frame.Pixels, 0, destination, frame.Pixels.Length);
            else
            {
                for (var row = 0; row < frame.Height; row++)
                    Marshal.Copy(frame.Pixels, row * stride, IntPtr.Add(destination, row * target.BackBufferStride), stride);
            }
            target.AddDirtyRect(new Int32Rect(0, 0, frame.Width, frame.Height));
        }
        finally { target.Unlock(); }
        image = target;
        return true;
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
