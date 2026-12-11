using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json;

namespace FakeSteam.Windows;

internal static class DiscordPresence
{
    private const int Handshake = 0, Frame = 1, Close = 2, Ping = 3, Pong = 4;

    private sealed class ActivityRejectedException(string? message) : IOException(message);

    internal static async Task Run(string applicationId, string title, Uri? artwork, LauncherLog log, CancellationToken stopping)
    {
        var length = Math.Min(title.Length, 128);
        if (length > 0 && char.IsHighSurrogate(title[length - 1])) length--;
        title = title[..length];
        var start = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var activity = new Dictionary<string, object>
        {
            ["type"] = 0,
            ["name"] = title,
            ["details"] = title,
            ["status_display_type"] = 2,
            ["timestamps"] = new { start }
        };
        if (artwork is { IsAbsoluteUri: true, Scheme: "https" })
            activity["assets"] = new { large_image = artwork.AbsoluteUri };

        while (!stopping.IsCancellationRequested)
        {
            try
            {
                using var pipe = await Connect(stopping).ConfigureAwait(false);
                if (pipe is not null)
                {
                    using var handshake = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                    handshake.CancelAfter(TimeSpan.FromSeconds(3));
                    await Send(pipe, Handshake, JsonSerializer.SerializeToUtf8Bytes(new { v = 1, client_id = applicationId }),
                        handshake.Token).ConfigureAwait(false);
                    await Receive(pipe, "READY", null, handshake.Token).ConfigureAwait(false);
                    try
                    {
                        try { await SetActivity(pipe, activity, handshake.Token).ConfigureAwait(false); }
                        catch (ActivityRejectedException ex) when (activity.ContainsKey("assets"))
                        {
                            activity.Remove("assets");
                            log.Write($"Discord rejected activity with artwork: {ex.Message}");
                            await SetActivity(pipe, activity, handshake.Token).ConfigureAwait(false);
                        }
                        await Receive(pipe, null, null, stopping).ConfigureAwait(false);
                    }
                    finally
                    {
                        if (stopping.IsCancellationRequested && pipe.IsConnected)
                        {
                            using var cleanup = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                            try { await SetActivity(pipe, null, cleanup.Token).ConfigureAwait(false); }
                            catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException) { }
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested) { return; }
            catch (TimeoutException) { }
            catch (OperationCanceledException) { log.Write("Discord presence timed out waiting for Discord."); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException)
            {
                log.Write($"Discord presence: {ex.Message}");
            }
            try { await Task.Delay(TimeSpan.FromSeconds(5), stopping).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested) { return; }
        }
    }

    private static async Task<NamedPipeClientStream?> Connect(CancellationToken token)
    {
        for (var index = 0; index < 10; index++)
        {
            var pipe = new NamedPipeClientStream(".", $"discord-ipc-{index}", PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(80, token).ConfigureAwait(false);
                return pipe;
            }
            catch (TimeoutException) { pipe.Dispose(); }
            catch { pipe.Dispose(); throw; }
        }
        return null;
    }

    private static async Task SetActivity(Stream pipe, object? activity, CancellationToken token)
    {
        var nonce = Guid.NewGuid().ToString();
        var request = new { cmd = "SET_ACTIVITY", args = new { pid = Environment.ProcessId, activity }, nonce };
        await Send(pipe, Frame, JsonSerializer.SerializeToUtf8Bytes(request), token).ConfigureAwait(false);
        await Receive(pipe, null, nonce, token).ConfigureAwait(false);
    }

    private static Task Send(Stream pipe, int opcode, byte[] payload, CancellationToken token)
    {
        var packet = new byte[8 + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(packet, opcode);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), payload.Length);
        payload.CopyTo(packet, 8);
        return pipe.WriteAsync(packet.AsMemory(), token).AsTask();
    }

    private static async Task Receive(Stream pipe, string? expectedEvent, string? nonce, CancellationToken token)
    {
        var header = new byte[8];
        while (true)
        {
            await pipe.ReadExactlyAsync(header, token).ConfigureAwait(false);
            var opcode = BinaryPrimitives.ReadInt32LittleEndian(header);
            var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
            if (length < 0 || length > 1024 * 1024) throw new IOException("Invalid Discord IPC packet size.");
            var payload = new byte[length];
            await pipe.ReadExactlyAsync(payload, token).ConfigureAwait(false);
            if (opcode == Ping) { await Send(pipe, Pong, payload, token).ConfigureAwait(false); continue; }
            if (opcode is not (Close or Frame)) continue;
            using var json = JsonDocument.Parse(payload);
            var reply = json.RootElement;
            if (reply.ValueKind != JsonValueKind.Object) throw new IOException("Invalid Discord IPC response.");
            if (opcode == Close || Match(reply, "evt", "ERROR"))
            {
                var error = reply.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object ? data : reply;
                var description = error.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String
                    ? message.GetString() : "Discord closed or rejected the activity.";
                if (opcode == Frame && nonce is not null && Match(reply, "nonce", nonce))
                    throw new ActivityRejectedException(description);
                throw new IOException(description);
            }
            if (expectedEvent is not null && Match(reply, "evt", expectedEvent) ||
                nonce is not null && Match(reply, "nonce", nonce)) return;
        }
    }

    private static bool Match(JsonElement reply, string field, string value) =>
        reply.TryGetProperty(field, out var entry) && entry.ValueKind == JsonValueKind.String && entry.GetString() == value;
}
