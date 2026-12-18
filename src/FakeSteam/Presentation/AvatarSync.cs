using System.Security.Cryptography;
using System.Text.Json;
using SkiaSharp;
using Slot = FakeSteam.Presentation.HorizonAvatarProfiles.Slot;

namespace FakeSteam.Presentation;

internal static class AvatarSync
{
    private const string Extension = ".steamboy-avatar.json";
    private const int Limit = 1024 * 1024;
    private sealed record Share(int Version, Guid Id, string Name, string? Manifest, byte[] Preview, byte[]? Portrait);
    internal sealed record Offer(Guid Id, string Name, string Hash, byte[]? Update);
    internal sealed record Result(List<Offer> Offers, List<Guid> Retry, List<string> Errors, List<Guid> Removed);

    private static string Location(string folder, Guid id) => Path.Combine(folder, id.ToString("N") + Extension);

    // Downsample only the fallback images. The live renderer uses the exact original manifest.
    private static byte[] Thumbnail(byte[] png, int size)
    {
        using var original = SKBitmap.Decode(png) ?? throw new IOException("Invalid avatar image.");
        var scale = Math.Min(1d, size / (double)Math.Max(original.Width, original.Height));
        using var small = original.Resize(new SKSizeI(Math.Max(1, (int)(original.Width * scale)),
            Math.Max(1, (int)(original.Height * scale))), new SKSamplingOptions(SKCubicResampler.Mitchell))
            ?? throw new IOException("Could not resize avatar.");
        using var webp = small.Encode(SKEncodedImageFormat.Webp, 88) ?? throw new IOException("Could not encode avatar.");
        return webp.ToArray();
    }

    private static byte[] Expand(byte[] webp, int size)
    {
        using var stream = new MemoryStream(webp, writable: false);
        using var codec = SKCodec.Create(stream);
        if (codec is null || codec.EncodedFormat != SKEncodedImageFormat.Webp || codec.FrameCount > 1 ||
            codec.Info.Width <= 0 || codec.Info.Width > size || codec.Info.Height <= 0 || codec.Info.Height > size)
            throw new IOException("Invalid shared avatar preview.");
        using var bitmap = new SKBitmap(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success ||
            !bitmap.GetPixelSpan().ContainsAnyExcept((byte)0))
            throw new IOException("Unreadable shared avatar preview.");
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100) ?? throw new IOException("Could not convert avatar.");
        return png.ToArray();
    }

    private static byte[] ReadFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var length = stream.Length;
        if (length is <= 0 or > Limit) throw new IOException("Invalid avatar share size.");
        var bytes = new byte[length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static void Publish(string folder, HorizonAvatarProfiles profiles, Slot slot)
    {
        if (slot.ReadOnly || profiles.Read(slot) is not { Png: { } png } avatar) return;
        var share = new Share(1, slot.Id, string.IsNullOrWhiteSpace(avatar.Name) ? slot.DefaultName : avatar.Name,
            avatar.Manifest, Thumbnail(png, 512), avatar.Portrait is null ? null : Thumbnail(avatar.Portrait, 128));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(share);
        if (bytes.Length > Limit) throw new IOException("Shared avatar is too large.");
        var path = Location(folder, slot.Id);
        if (File.Exists(path) && new FileInfo(path).Length == bytes.Length && ReadFile(path).AsSpan().SequenceEqual(bytes)) return;
        HorizonAvatarProfiles.WriteAtomic(path, bytes);
    }

    internal static Offer Read(string folder, Guid id, bool import, string? previousHash = null)
    {
        var bytes = ReadFile(Location(folder, id));
        var share = JsonSerializer.Deserialize<Share>(bytes);
        if (share is not { Version: 1, Preview.Length: > 0, Name.Length: > 0 and <= 48 } ||
            share.Id != id || id == Guid.Empty || string.IsNullOrWhiteSpace(share.Name) || share.Name.Any(char.IsControl) ||
            share.Manifest is not null && !SonaAccount.ValidManifest(share.Manifest))
            throw new IOException("Invalid avatar share.");
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        byte[]? update = null;
        if (import && hash != previousHash)
        {
            var avatar = new HorizonAvatarProfiles.Avatar(Expand(share.Preview, 512), share.Manifest, share.Name,
                share.Portrait is null ? null : Expand(share.Portrait, 128));
            update = JsonSerializer.SerializeToUtf8Bytes(avatar);
        }
        return new(id, share.Name, hash, update);
    }

    // Run all folder access on a worker. Normal polling touches only subscribed files.
    internal static Result Exchange(string folder, HorizonAvatarProfiles profiles, Slot[] slots,
        HashSet<Guid> publish, Dictionary<Guid, string> hashes, bool discover, CancellationToken token, Guid[] removals)
    {
        var result = new Result([], [], [], []);
        foreach (var id in removals)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (!Directory.Exists(folder)) throw new IOException("Shared folder unavailable.");
                File.Delete(Location(folder, id));
                result.Removed.Add(id);
            }
            catch (Exception ex) when (FileError(ex)) { result.Errors.Add($"Removing {id:N}: {ex.Message}"); }
        }
        foreach (var slot in slots.Where(s => !s.ReadOnly && publish.Contains(s.Id)))
        {
            token.ThrowIfCancellationRequested();
            try { Publish(folder, profiles, slot); }
            catch (Exception ex) when (FileError(ex))
            {
                result.Retry.Add(slot.Id);
                result.Errors.Add($"Sharing slot {slot.Position + 1}: {ex.Message}");
            }
        }

        var ids = slots.Where(s => s.ReadOnly).Select(s => s.SharedId!.Value).ToHashSet();
        if (discover)
        {
            try
            {
                foreach (var path in Directory.EnumerateFiles(folder, "*" + Extension))
                {
                    token.ThrowIfCancellationRequested();
                    var name = Path.GetFileName(path);
                    if (name.Length == 32 + Extension.Length && Guid.TryParseExact(name[..32], "N", out var id) &&
                        !slots.Any(s => s.Id == id) && !removals.Contains(id)) ids.Add(id);
                }
            }
            catch (Exception ex) when (FileError(ex)) { result.Errors.Add(ex.Message); }
        }
        foreach (var id in ids)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var link = slots.FirstOrDefault(s => s.SharedId == id);
                var cached = link is not null && File.Exists(Path.Combine(profiles.DirectoryFor(link), HorizonAvatarProfiles.AvatarFile));
                var offer = Read(folder, id, link is not null, cached ? hashes.GetValueOrDefault(id) : null);
                if (cached && offer.Update is { } update &&
                    File.ReadAllBytes(Path.Combine(profiles.DirectoryFor(link!), HorizonAvatarProfiles.AvatarFile)).AsSpan().SequenceEqual(update))
                    offer = offer with { Update = null };
                result.Offers.Add(offer);
            }
            catch (Exception ex) when (FileError(ex)) { result.Errors.Add($"Reading {id:N}: {ex.Message}"); }
        }
        return result;
    }

    internal static bool FileError(Exception ex) => ex is IOException or UnauthorizedAccessException or JsonException
        or FormatException or ArgumentException or NotSupportedException or InvalidOperationException;
}
