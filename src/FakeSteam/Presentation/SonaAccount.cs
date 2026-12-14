using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Web;

namespace FakeSteam.Presentation;

internal static class SonaAccount
{
    internal const string ClientId = "steamboy";
    private const string CallbackPath = "/callback";
    private const string Scope = "avatar:read";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        BaseAddress = new Uri("https://360sona.com/sona/v1/"),
        Timeout = TimeSpan.FromSeconds(20)
    };

    internal sealed record AvatarSlot(int Idx, string Name, long At, string Manifest);
    private sealed record Token([property: JsonPropertyName("access_token")] string AccessToken);

    internal static bool ValidManifest(string? value) => value is { Length: 1336 } &&
        Convert.TryFromBase64String(value, stackalloc byte[1000], out var written) && written == 1000;

    internal static async Task<AvatarSlot[]> Import(Action<Uri> openBrowser, CancellationToken cancellationToken)
    {
        var verifier = RandomValue();
        var state = RandomValue();
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        string redirect;
        string code;
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}{CallbackPath}";
            var query = HttpUtility.ParseQueryString("");
            query["client"] = ClientId;
            query["redirect"] = redirect;
            query["method"] = "S256";
            query["challenge"] = challenge;
            query["state"] = state;
            query["scope"] = Scope;
            openBrowser(new Uri("https://360sona.com/link.html?" + query));
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromMinutes(5));
            try { code = await WaitForCallback(listener, redirect, state, deadline.Token); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            { throw new IOException("360sona sign-in timed out. Try again."); }
        }

        using var exchange = await Http.PostAsJsonAsync("token", new
        {
            grant_type = "authorization_code", client = ClientId, redirect, code, verifier
        }, cancellationToken);
        await CheckResponse(exchange, cancellationToken);
        var token = await exchange.Content.ReadFromJsonAsync<Token>(cancellationToken);
        if (string.IsNullOrWhiteSpace(token?.AccessToken)) throw new IOException("360sona did not return an access token.");

        using var slotsRequest = new HttpRequestMessage(HttpMethod.Get, "slots");
        slotsRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        using var response = await Http.SendAsync(slotsRequest, cancellationToken);
        await CheckResponse(response, cancellationToken);
        var slots = await response.Content.ReadFromJsonAsync<AvatarSlot[]>(cancellationToken) ?? [];
        return slots.Where(slot => slot is not null && slot.Idx is >= 0 and <= 19 && ValidManifest(slot.Manifest))
            .OrderByDescending(slot => slot.At).DistinctBy(slot => slot.Idx).ToArray();
    }

    private static async Task CheckResponse(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        try
        {
            var data = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("error", out var error) &&
                error.ValueKind == JsonValueKind.String && error.GetString() is { Length: > 0 and <= 400 } detail)
                throw new IOException(detail);
        }
        catch (JsonException) { }
        throw new IOException("360sona could not complete the request. Check the app setup or try again.");
    }

    private static async Task<string> WaitForCallback(TcpListener listener, string redirect, string state, CancellationToken token)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(token);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            var stream = client.GetStream();
            string? code = null;
            var denied = false;
            try
            {
                var target = await ReadTarget(stream, timeout.Token);
                if (target is not null && Uri.TryCreate(redirect + target[CallbackPath.Length..], UriKind.Absolute, out var result))
                {
                    var query = HttpUtility.ParseQueryString(result.Query);
                    if (query["state"] == state)
                    {
                        denied = !string.IsNullOrEmpty(query["error"]);
                        if (!denied && query["code"] is { Length: > 0 and <= 512 } value) code = value;
                    }
                }
                var message = code is not null ? "You can close this tab and return to SteamBoy to pick your avatar." :
                    denied ? "Sign-in was canceled. You can return to SteamBoy." : "This address is only used to return from 360sona sign-in.";
                await Reply(stream, message, code is not null || denied, timeout.Token);
            }
            catch (IOException) { }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }

            if (denied) throw new IOException("360sona sign-in was canceled.");
            if (code is not null) return code;
        }
    }

    private static async Task<string?> ReadTarget(Stream stream, CancellationToken token)
    {
        var header = new byte[4096];
        var length = 0;
        while (length < header.Length)
        {
            var read = await stream.ReadAsync(header.AsMemory(length), token);
            if (read == 0) return null;
            length += read;
            if (header.AsSpan(0, length).IndexOf("\r\n\r\n"u8) < 0) continue;
            var firstLine = header.AsSpan(0, length).IndexOf("\r\n"u8);
            var parts = Encoding.ASCII.GetString(header, 0, firstLine).Split(' ');
            return parts.Length == 3 && parts[0] == "GET" &&
                parts[1].StartsWith(CallbackPath + "?", StringComparison.Ordinal) ? parts[1] : null;
        }
        return null;
    }

    private static async Task Reply(Stream stream, string message, bool valid, CancellationToken token)
    {
        var body = "<!doctype html><meta charset=utf-8><title>SteamBoy</title><h1>SteamBoy</h1><p>" + message + "</p>";
        var status = valid ? "200 OK" : "400 Bad Request";
        var response = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\n" +
            $"Content-Length: {body.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n{body}";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response), token);
    }

    private static string RandomValue() => Base64Url(RandomNumberGenerator.GetBytes(32));
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
