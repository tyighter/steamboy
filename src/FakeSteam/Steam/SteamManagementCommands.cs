using System.Text.Json;

namespace FakeSteam.Steam;

internal static class SteamManagementCommands
{
    public static string RestoreCollections(string snapshot)=>"(async()=>{const snapshot="+snapshot+";let updated=0,skipped=0;for(const saved of snapshot){const collection=collectionStore.GetCollection(saved.Id);const editable=collection?.AsDragDropCollection();if(!editable){skipped++;continue;}const wanted=new Set(saved.AppIds);const available=saved.AppIds.map(id=>appStore.GetAppOverviewByAppID(id)).filter(Boolean);if(wanted.size&&!available.length){skipped++;continue;}const remove=Array.from(collection.apps.keys()).filter(id=>!wanted.has(id)).map(id=>appStore.GetAppOverviewByAppID(id)).filter(Boolean);const add=saved.AppIds.filter(id=>!collection.apps.has(id)).map(id=>appStore.GetAppOverviewByAppID(id)).filter(Boolean);if(remove.length)editable.RemoveApps(remove);if(add.length)editable.AddApps(add);await editable.Save();updated++;}return {updated,skipped};})()";
    public static string Collection(uint appId,string collectionId,bool add)=>
        $"(async()=>{{const collection=collectionStore.GetCollection({JsonSerializer.Serialize(collectionId)});const app=appStore.GetAppOverviewByAppID({appId});if(!collection||!app)return {{ok:false}};const editable=collection.AsDragDropCollection();if(!editable)return {{ok:false}};editable.{(add?"AddApps":"RemoveApps")}([app]);await editable.Save();return {{ok:collection.apps.has({appId})==={(add?"true":"false")}}};}})()";
    public static string CreateCollection(uint account, uint appId, string name) =>
        $$"""
        (async()=>{
            if(Number(window.g_PopupManager?.m_unCurrentAccountID)!=={{account}})return {ok:false};
            const app=appStore.GetAppOverviewByAppID({{appId}});
            if(!app)return {ok:false};
            const name={{JsonSerializer.Serialize(name)}};
            if(collectionStore.userCollections.some(item=>item.displayName.trim().toLowerCase()===name.toLowerCase()))
                return {ok:false,duplicate:true};
            const collection=collectionStore.NewUnsavedCollection(name,undefined,[app]);
            await collection.Save();
            return {ok:collection.apps.has({{appId}}),id:collection.id};
        })()
        """;

    public static string DeleteCollection(uint account, string id) =>
        $$"""
        (async()=>{
            if(Number(window.g_PopupManager?.m_unCurrentAccountID)!=={{account}})return {ok:false};
            const id={{JsonSerializer.Serialize(id)}};
            const collection=collectionStore.GetCollection(id);
            if(!collection||collectionStore.BIsSystemCollectionId(id))return {ok:false};
            await collection.Delete();
            return {ok:!collectionStore.GetCollection(id)};
        })()
        """;

    public static string Artwork(uint appId,string data,string format,int assetType, uint? account = null)=>
        $"(async()=>{{{(account is null ? "" : $"if(Number(window.g_PopupManager?.m_unCurrentAccountID)!=={account})return {{ok:false}};")}await SteamClient.Apps.SetCustomArtworkForApp({appId},{JsonSerializer.Serialize(data)},{JsonSerializer.Serialize(format)},{assetType});return {{ok:true}};}})()";

    internal static string CanWriteArtwork(uint account) =>
        $"({{ok:Number(window.g_PopupManager?.m_unCurrentAccountID)==={account}&&typeof SteamClient.Apps?.SetCustomArtworkForApp==='function'}})";

    internal static string ReplaceArtwork(uint account, uint appId, string data, string format, int assetType,
        string previous, string previousFormat) =>
        $$"""
        (async()=>{
            const sameAccount=()=>Number(window.g_PopupManager?.m_unCurrentAccountID)==={{account}};
            if(!sameAccount())return {ok:false};
            const apps=SteamClient.Apps;
            if(typeof apps.ClearCustomArtworkForApp!=='function')return {ok:false};
            try{
                await apps.ClearCustomArtworkForApp({{appId}},{{assetType}});
                await new Promise(resolve=>setTimeout(resolve,500));
                if(!sameAccount())return {ok:false};
                await apps.SetCustomArtworkForApp({{appId}},{{JsonSerializer.Serialize(data)}},{{JsonSerializer.Serialize(format)}},{{assetType}});
                return {ok:true};
            }catch{
                let restored=false;
                if(sameAccount()){
                    try{
                        await apps.SetCustomArtworkForApp({{appId}},{{JsonSerializer.Serialize(previous)}},{{JsonSerializer.Serialize(previousFormat)}},{{assetType}});
                        restored=true;
                    }catch{}
                }
                return {ok:false,restored};
            }
        })()
        """;
}
