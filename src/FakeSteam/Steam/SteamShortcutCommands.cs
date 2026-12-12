using System.Globalization;
using System.Text.Json;

namespace FakeSteam.Steam;

internal static class SteamShortcutCommands
{
    private static string Json<T>(T value) => JsonSerializer.Serialize(value);

    internal static string Ready(uint account) =>
        "(async()=>({ok:" + Account(account) + "&&typeof collectionStore!=='undefined'&&!!collectionStore.m_cloudStorageMap&&" +
        "typeof appStore!=='undefined'&&typeof SteamClient.Apps?.AddShortcut==='function'}))()";

    private static string Account(uint account) =>
        "(Number(window.g_PopupManager?.m_unCurrentAccountID)===" + account.ToString(CultureInfo.InvariantCulture) + ")";

    internal static string Add(uint account, ShortcutSource source, string options)
    {
        var target = "\"" + source.Target + "\"";
        var executable = Json(target);
        var commandLine = Json(target + (string.IsNullOrWhiteSpace(options) ? "" : " " + options));
        var directory = Json("\"" + source.WorkingDirectory.TrimEnd('\\') + "\"");
        if (Path.GetPathRoot(source.WorkingDirectory) == source.WorkingDirectory)
            directory = Json(source.WorkingDirectory);

        return $$"""
            (async()=>{
                if(!{{Account(account)}}) return {ok:false};
                const apps=SteamClient.Apps;
                if(typeof apps?.AddShortcut!=='function'||typeof apps.SetShortcutExe!=='function'||
                    typeof apps.SetShortcutStartDir!=='function'||typeof apps.SetShortcutName!=='function'||typeof apps.SetShortcutLaunchOptions!=='function') return {ok:false};
                const operations=window.steamBoyShortcutAdds??=new Map();
                const key={{Json(account + ":" + source.File.ToUpperInvariant())}};
                let operation=operations.get(key);
                if(!operation){
                    operation=(async()=>{
                        const id=Number(await apps.AddShortcut({{Json(source.Name)}},{{executable}},{{Json(options)}},{{commandLine}}))>>>0;
                        if(id<2147483648) return {ok:false};
                        try{
                            await apps.SetShortcutExe(id,{{executable}});
                            await apps.SetShortcutStartDir(id,{{directory}});
                            await apps.SetShortcutLaunchOptions(id,{{Json(options)}});
                            await apps.SetShortcutName(id,{{Json(source.Name)}});
                            return {ok:true,id};
                        }catch(error){
                            return {ok:false,id,error:String(error)};
                        }
                    })();
                    operations.set(key,operation);
                    setTimeout(()=>{if(operations.get(key)===operation) operations.delete(key);},120000);
                }
                return await operation;
            })()
            """;
    }

    internal static string Configure(uint account, uint id, ShortcutSource source, string options) =>
        $$"""
        (async()=>{
            if(!{{Account(account)}}||!appStore.GetAppOverviewByAppID({{id}})?.BIsShortcut()) return {ok:false};
            await SteamClient.Apps.SetShortcutExe({{id}},{{Json("\"" + source.Target + "\"")}});
            await SteamClient.Apps.SetShortcutStartDir({{id}},{{Json(source.WorkingDirectory)}});
            await SteamClient.Apps.SetShortcutLaunchOptions({{id}},{{Json(options)}});
            await SteamClient.Apps.SetShortcutName({{id}},{{Json(source.Name)}});
            return {ok:true};
        })()
        """;

    internal static string Collection(uint account, uint id, ShortcutConsole console, IReadOnlyList<string> knownNames, string? collectionId) =>
        $$"""
        (async()=>{
            if(!{{Account(account)}}) return {ok:false};
            const normal=name=>name.toLowerCase().replace(/[^a-z0-9]/g,"");
            const names=new Set({{Json(knownNames)}}.map(normal));
            let app;
            for(let wait=0;wait<15&&!(app=appStore.GetAppOverviewByAppID({{id}}));wait++)
                await new Promise(resolve=>setTimeout(resolve,100));
            if(!app?.BIsShortcut()||!{{Account(account)}}) return {ok:false};
            const collections=collectionStore;
            let collection=collections.GetCollection({{Json(collectionId ?? "")}})?.AsDragDropCollection()
                ?? collections.userCollections.find(item=>names.has(normal(item.displayName))&&item.AsDragDropCollection());
            if(!collection){
                if(collections.userCollections.some(item=>names.has(normal(item.displayName)))) return {ok:false};
                collection=collections.NewUnsavedCollection({{Json(console.Name)}},undefined,[app]);
                await collection.Save();
                return {ok:collection.apps.has({{id}}),id:collection.id,name:collection.displayName,changed:true};
            }
            const member=collection.apps.has({{id}});
            if(!member){
                collection.AsDragDropCollection().AddApps([app]);
                await collection.Save();
            }
            return {ok:collection.apps.has({{id}}),id:collection.id,name:collection.displayName,changed:!member};
        })()
        """;

    internal static string Remove(uint account, uint id) =>
        $$"""
        (async()=>{
            if(!{{Account(account)}}||!appStore.GetAppOverviewByAppID({{id}})?.BIsShortcut()) return {ok:false};
            await SteamClient.Apps.RemoveShortcut({{id}});
            return {ok:true};
        })()
        """;

    internal static string Rename(uint account, uint id, string name) =>
        $$"""
        (async()=>{
            if(!{{Account(account)}}||!appStore.GetAppOverviewByAppID({{id}})?.BIsShortcut()) return {ok:false};
            await SteamClient.Apps.SetShortcutName({{id}},{{Json(name)}});
            return {ok:true};
        })()
        """;

    internal static string RepairTarget(uint account, uint id, string executable, string directory,
        string oldExecutable, string oldDirectory) =>
        $$"""
        (async()=>{
            const apps=SteamClient.Apps;
            if(!{{Account(account)}}||!appStore.GetAppOverviewByAppID({{id}})?.BIsShortcut()||
                typeof apps?.SetShortcutExe!=='function'||typeof apps.SetShortcutStartDir!=='function') return {ok:false};
            try {
                await apps.SetShortcutExe({{id}},{{Json(executable)}});
                await apps.SetShortcutStartDir({{id}},{{Json(directory)}});
                return {ok:true};
            } catch(error) {
                await apps.SetShortcutExe({{id}},{{Json(oldExecutable)}});
                await apps.SetShortcutStartDir({{id}},{{Json(oldDirectory)}});
                return {ok:false,error:String(error)};
            }
        })()
        """;

    internal static string Icon(uint account, uint id, string path) =>
        $$"""
        (async()=>{
            if(!{{Account(account)}}||!appStore.GetAppOverviewByAppID({{id}})?.BIsShortcut()) return {ok:false};
            await SteamClient.Apps.SetShortcutIcon({{id}},{{Json(path)}});
            return {ok:true};
        })()
        """;

    internal static string LaunchOptions(uint account, uint id, string value) =>
        $$"""
        (async()=>{
            if(!{{Account(account)}}||!appStore.GetAppOverviewByAppID({{id}})?.BIsShortcut()) return {ok:false};
            await SteamClient.Apps.SetShortcutLaunchOptions({{id}},{{Json(value)}});
            return {ok:true};
        })()
        """;

    internal static string EditLaunchProperties(uint account, Game original, Game updated)
    {
        var changes = new (string Setter, string? Previous, string? Next)[]
        {
            ("SetShortcutExe", original.Executable, updated.Executable),
            ("SetShortcutStartDir", original.StartDirectory, updated.StartDirectory),
            ("SetShortcutLaunchOptions", original.LaunchOptions, updated.LaunchOptions)
        }.Where(change => change.Previous != change.Next)
            .Select(change => new[] { change.Setter, change.Previous ?? "", change.Next ?? "" });
        return $$"""
            (async()=>{
                const sameAccount=()=>{{Account(account)}};
                if(!sameAccount()||!appStore.GetAppOverviewByAppID({{original.ArtworkId}})?.BIsShortcut()) return {ok:false};
                const apps=SteamClient.Apps, changes={{Json(changes)}}, applied=[];
                if(!changes.every(([method])=>typeof apps?.[method]==='function')) return {ok:false};
                try {
                    for(const change of changes){
                        if(!sameAccount()) throw Error('Steam account changed');
                        applied.push(change);
                        await apps[change[0]]({{original.ArtworkId}},change[2]);
                    }
                    return {ok:true};
                }catch(error){
                    for(const [method,oldValue] of applied.reverse()){
                        if(!sameAccount()) break;
                        try{await apps[method]({{original.ArtworkId}},oldValue);}catch{}
                    }
                    return {ok:false,error:String(error)};
                }
            })()
            """;
    }

    internal static bool Succeeded(JsonElement? result) =>
        result is { } value && value.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True;
}
