// Run from the project root with Node and Microsoft Edge. No live account or network needed.
const fs=require('fs'), path=require('path'),{pathToFileURL}=require('url'),{execFileSync}=require('child_process');
const folder='src/FakeSteam/Presentation/';
const source=fs.readFileSync(folder+'HorizonAvatarEditor.html','utf8');
const groups=JSON.parse(fs.readFileSync(folder+'AvatarCollectionGroups.json'));
const titles=JSON.parse(fs.readFileSync(folder+'AvatarCollectionTitles.json'));
const assert = require('node:assert/strict');
assert.deepEqual(Object.values(groups.categories).flat().sort(),Object.keys(titles).sort());
const members = Object.values(groups.groups).flat();
assert.equal(members.length,new Set(members).size);
assert.ok(members.every(name=>titles[name]));
const fixture=`
window.Image=function(){return {}}; window.onerror=(msg,file,line)=>{if(!/^(FAIL|PASS)/.test(document.body.textContent))document.body.textContent='FAIL '+msg+' '+line}; const messages=[];
window.chrome.webview={postMessage(msg){messages.push(msg)},addEventListener(type,fn){this.receive=fn}};
class SonaRuntime{
  frame=document.createElement('canvas');
  list=[{id:'00000008-foo',slot:'shirt'},{id:'00000010-foo',slot:'trousers'}];
  async starter(){}
  async drag(){}
  async shot(name){this.camera=name}
  async manifest(){return JSON.stringify(this.list)}
  async avatar(data){this.list=JSON.parse(data)}
  async worn(){return {worn:this.list}}
  async wear(id){this.list=[{id,slot:'shirt'}]}
  async thumb(){return new Blob([])}
  async play(){}
}
const requests=[];
let failItems=false;
window.fetch=async url=>{
 const {pathname,searchParams:p}=new URL(url);
 if(pathname.endsWith('/games')) return {ok:true,json:()=>({games:Object.keys(collectionTitles).map(game=>({game,count:5}))})};
 requests.push(url);
 if(failItems) return {ok:false};
 if(p.get('q')==='delayed') await new Promise(r=>setTimeout(r,120));
 const slot=p.get('slot')||'shirt',game=p.get('game')||'Other',offset=Number(p.get('offset'));
 const total=p.has('game')?5:117;
 const items=Array.from({length:Math.min(50,total-offset)},(_,i)=>({slots:[slot],name:'Sample '+slot+' '+(offset+i),id:game+slot+(offset+i),game,category:slot,source:'marketplace'}));
 return {ok:true,json:()=>({items,total})};
};
`;
const test=`
window.addEventListener('load',async()=>{
 const expect=(ok,label)=>{if(!ok)throw Error(label+' '+get('status').textContent+' '+get('pages').textContent)};
 const tick=async(ms=30)=>new Promise(r=>setTimeout(r,ms));
 const pad=async(...keys)=>{for(const key of keys){steamboyPad(key);await tick()}};
 try{
 localStorage.clear();
 await host.receive({data:{kind:'start',keyboard:false,collectionTitles:${JSON.stringify(titles)},collectionGroups:${JSON.stringify(groups)}}});
 await tick();
 expect(ready,'ready');
 selectTab('wardrobe');await tick();
 expect(get('categories').children.length===12 && get('equipped').children.length===2,'home');
 expect(get('discover') && get('featured'),'discover');
 await pad('down','select');
 expect(get('items').children.length===20,'grid');
 expect(!wideEditor.matches||get('item-browser').scrollHeight<=get('item-browser').clientHeight+2,'grid overflows');
 await pad('page-right','right','right','select');
 expect(page===1 && document.activeElement===get('items').children[2],'focus after wear');
 expect(runtime.list.length===1,'equip');
 await pad('undo');
 expect(runtime.list.length===2,'undo');
 await pad('favourite','keyboard');
 expect(menuTile,'item menu');
 await pad('back','back');
 expect(atHome() && get('recents') && get('favourite-items'),'shelves');
 await pad('select');
 expect(page===1 && document.activeElement===get('items').children[2],'restore');
 await pad('random');
 expect(runtime.list[0].id.includes('shirt'),'filtered random');
 await pad('back');
 get('home-collections').click(); await tick();
 get('letters').querySelector('[data-prefix="H"]').click();
 expect(get('collection-items').firstElementChild.dataset.game.startsWith('H') || get('collection-items').firstElementChild.dataset.game.startsWith('@H'),'jump by letter');
 get('collection-query').value='halo';get('collection-query').oninput();
 expect(get('collection-items').children.length===1,'group');
 focus(get('collection-items').firstElementChild);
 await pad('favourite','select');
 expect(pickerGroup==='@Halo' && get('collection-items').children.length===7,'halo members');
 expect(!wideEditor.matches||get('collection-picker').scrollHeight<=get('collection-picker').clientHeight+2,'picker overflow');
 await pad('select');
 expect(collection==='@Halo' && get('items').children.length===20,'group page');
 await pad('page-right');
 expect(get('items').children.length===15 && get('more').disabled,'group rest');
 await pad('back');
 expect(get('starred') && get('visited'),'history');
 openGrid({search:true});
 get('query').value='Halo';get('search').requestSubmit();await tick();
 expect(get('search-matches').childElementCount>1 && get('items').querySelector('.rail .item'),'unified search');
 get('query').value='delayed';get('search').requestSubmit();
 get('query').value='Halo props';get('search').requestSubmit();await tick();
 await tick(150);
 expect(get('search-matches').childElementCount>1 && document.activeElement.catalogItem.slots[0]==='carryable','compound search');
 expect(!wideEditor.matches||get('item-browser').scrollHeight<=get('item-browser').clientHeight+2,'search overflows');
 openGrid({slot:'shoes'});await tick(180);
 expect(get('stage').classList.contains('shoes'),'shoe frame');
 openGrid({slot:'glasses'});await tick(180);
 expect(runtime.camera==='face'&&!get('stage').classList.contains('shoes'),'face');
 selectTab('body-parts');await tick();
 expect(get('slot').value==='hair'&&get('items').firstElementChild.catalogItem.slots[0]==='hair','body');
 selectTab('wardrobe');await tick();
 expect(atHome() && get('slot').value==='glasses','scope');
 expect(loadCollections('starred-collections').includes('@Halo') && loadItems('favourites').length===1,'saved favourites');
 failItems=true;
 openGrid({slot:'ring'}); await tick();
 expect(!get('items').childElementCount && get('pages').textContent.includes('could not load'),'failed request');
 await pad('back');
 get('home-favourites').click();await tick();
 expect(get('items').childElementCount===1 && document.activeElement.catalogItem,'local favourites');
 await pad('back');
 get('home-search').click();await tick();
 expect(messages.at(-1).action==='search-keyboard' && keyboardField===get('query'),'on-screen search keyboard');
 tab='done'; document.body.textContent='PASS '+innerWidth+'x'+innerHeight+' requests '+requests.length;
 }catch(e){tab='done'; document.body.textContent='FAIL '+e.stack;}
});
`;
const file=path.resolve('.build/wardrobe-smoke/test.html');
fs.mkdirSync(path.dirname(file),{recursive:true});
fs.writeFileSync(file,source.replace(/<script defer .*?<\/script>/,()=>'<script>'+fixture+'</script>').replace('</body>',()=>'<script>'+test+'</script></body>'));
for(const size of process.argv.slice(2).length?process.argv.slice(2):['1304,859','1048,907','1944,1219']){
 const html=execFileSync('C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',['--headless','--disable-gpu','--disable-background-networking','--no-first-run','--disable-extensions','--host-resolver-rules=MAP * ~NOTFOUND','--user-data-dir='+path.resolve('.build/wardrobe-smoke/edge-'+size),'--window-size='+size,'--virtual-time-budget=16000','--dump-dom',pathToFileURL(file).href],{timeout:40000,encoding:'utf8',windowsHide:true,stdio:['ignore','pipe','pipe']});
 console.log(html.split('<body>').at(-1).split('</body>')[0].slice(-440));
 if(!html.includes('>PASS '))process.exitCode=1;
}
