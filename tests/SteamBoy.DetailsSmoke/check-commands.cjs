const fs=require('node:fs'),vm=require('node:vm');
(async()=>{
 const [add,remove,image]=JSON.parse(fs.readFileSync('.build/management-commands.json','utf8'));
 const apps=new Set();let saves=0,art;
 const c={apps,AsDragDropCollection(){return this},AddApps(items){items.forEach(a=>apps.add(a.appid))},RemoveApps(items){items.forEach(a=>apps.delete(a.appid))},async Save(){saves++}};
 const context={collectionStore:{GetCollection(id){if(id!=='test"collection')throw Error('ID escaping');return c}},appStore:{GetAppOverviewByAppID(id){return{appid:id}}},SteamClient:{Apps:{async SetCustomArtworkForApp(...args){art=args}}}};
 if(!(await vm.runInNewContext(add,context)).ok||!apps.has(123))throw Error('Add failed');
 if(!(await vm.runInNewContext(remove,context)).ok||apps.has(123)||saves!==2)throw Error('Remove failed');
 if(!(await vm.runInNewContext(image,context)).ok||JSON.stringify(art)!==JSON.stringify([123,'BASE64','png',0]))throw Error('Artwork failed');
 console.log('PASS native Steam command syntax, collection changes, image payload and slot mapping');
})().catch(e=>{console.error(e);process.exitCode=1});
