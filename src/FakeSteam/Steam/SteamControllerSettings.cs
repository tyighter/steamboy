using System.Text.Json;

namespace FakeSteam.Steam;

internal static class SteamControllerSettings
{
    internal static string Open(uint appId) =>
        $$"""
        (async()=>{
            const history=window.tempNavStore?.m_history;
            if(await SteamClient.UI.GetUIMode()!==4) return {ok:false};
            if(typeof history?.push!=="function"||!appStore.GetAppOverviewByAppID({{appId}})) return {ok:false};
            const route="/app/{{appId}}/controllerconfigurator/main";
            if(history.location?.pathname!==route) history.push(route);
            return {ok:true};
        })()
        """;

    internal static string IsOpen(uint appId) =>
        $$"""
        (()=>{
            const route=window.tempNavStore?.m_history?.location?.pathname;
            const root="/app/{{appId}}/controllerconfigurator";
            return {readable:typeof route==="string", open:route===root||route?.startsWith(root+"/")};
        })()
        """;

    internal static async Task<bool?> IsOpen(uint appId, CancellationToken token)
    {
        var result = await SteamUiBridge.Evaluate(IsOpen(appId), token, 1200);
        if (result is not { } data || !data.TryGetProperty("readable", out var readable) || readable.ValueKind != JsonValueKind.True)
            return null;
        return data.TryGetProperty("open", out var open) && open.ValueKind == JsonValueKind.True;
    }
}
