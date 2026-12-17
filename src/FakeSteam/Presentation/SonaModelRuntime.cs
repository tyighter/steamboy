using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace FakeSteam.Presentation;

internal static class SonaModelRuntime
{
    private const string RuntimePage = "https://360sona.com/runtime.html";
    private const string ExportPage = "https://360sona.com/steamboy-avatar-runtime.html";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    // The public runtime fixes the model export to the baked look. Change only that export option to
    // the same plain-colour mode the 360sona editor offers as "Lit by the viewer".
    private static readonly Regex ExportLook = new(
        "(?<options>\\bname:\"360sona-avatar\",[^{}]{0,500}?\\blook:)[a-zA-Z_$][\\w$]*\\?\"baked\":\"lit\"(?=,cube:)",
        RegexOptions.CultureInvariant);
    private static readonly Regex ExportAvatar = new(
        @"(?<build>[\w$]+)\((?<state>[\w$]+)\.avatar,(?<options>\{library:[\w$]+,faceSize:512\})\)",
        RegexOptions.CultureInvariant);

    internal static async Task<(string? Page, string? Hash)> PreparePlainModelExport(CoreWebView2 web, CoreWebView2Environment environment,
        LauncherLog log, CancellationToken token)
    {
        try
        {
            var html = await Http.GetStringAsync(RuntimePage, token);
            if (ExportLook.Matches(html).Count != 1)
            {
                log.Write("360sona model export: the runtime's export option could not be identified.");
                return default;
            }
            html = ExportLook.Replace(html, "${options}\"lit\"", 1);
            if (ExportAvatar.Matches(html).Count == 1)
                html = ExportAvatar.Replace(html, "${build}(${state}.face?{...${state}.avatar,posing:{expression:${state}.face}}:${state}.avatar,${options})", 1);
            var page = Encoding.UTF8.GetBytes(html);
            token.ThrowIfCancellationRequested();
            // Use a separate path outside 360sona's /runtime service-worker scope. Existing editor
            // profiles can otherwise serve the previously cached, baked exporter before WebView2 sees it.
            web.AddWebResourceRequestedFilter(ExportPage, CoreWebView2WebResourceContext.Document,
                CoreWebView2WebResourceRequestSourceKinds.Document);
            web.WebResourceRequested += (_, args) =>
            {
                if (args.Request.Uri != ExportPage || token.IsCancellationRequested) return;
                args.Response = environment.CreateWebResourceResponse(new MemoryStream(page, writable: false), 200, "OK",
                    "Content-Type: text/html; charset=utf-8\r\nX-Content-Type-Options: nosniff\r\n" +
                    "Referrer-Policy: strict-origin-when-cross-origin\r\nCache-Control: no-store");
            };
            return (ExportPage, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(page)));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or
            InvalidOperationException or System.Runtime.InteropServices.COMException)
        { log.Write($"360sona model export: {ex.Message}"); }
        return default;
    }
}
