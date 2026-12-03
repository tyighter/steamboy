"""Create a human-readable, editable spine library from the imported Steam theme."""
from pathlib import Path
import json, re, shutil, unicodedata
from urllib.parse import unquote
root=Path(__file__).resolve().parents[1]
library=json.loads((root/'library-data/library-catalog.json').read_text(encoding='utf-8'))
theme=root/'assets/SteamTheme';out=root/'assets/Spines';out.mkdir(exist_ok=True)
legacy=json.loads((theme/'game-metadata.json').read_text(encoding='utf-8'))

def key(value):
 value=''.join(c for c in value.lower() if c.isalnum())
 return {'nintendogameboyadvance':'gba','gameboyadvance':'gba','nintendogamecube':'gamecube','supernintendoentertainmentsystem':'snes','supernintendo':'snes','nintendo64':'n64','nintendods':'ds','nintendoswitch':'switch','nintendoswitch2':'switch2','microsoftxbox':'xbox','microsoftxbox360':'xbox360','gameboycolor':'gbc'}.get(value,value)
labels={'gba':'GBA','gbc':'GBC','gb':'Game Boy','ds':'DS','3ds':'3DS','snes':'SNES','nes':'NES','n64':'N64','gamecube':'GameCube','switch':'Switch','switch2':'Switch 2','wii':'Wii','wiiu':'Wii U','xbox':'Xbox','xbox360':'Xbox 360','windows':'PC','pc':'PC'}
def safe(value):
 value=unicodedata.normalize('NFC',value).replace('™','').replace('®','')
 return re.sub(r'\s+',' ',re.sub(r'[<>:"/\\|?*\x00-\x1f]',' - ',value)).strip(' .') or 'Untitled'
pokemon_members={g for c in library['Collections'] if key(c['Name']) in {'pokemon','pokémon'} for g in c['Games']}
platforms={}
for c in library['Collections']:
 k=key(c['Name'])
 if k in labels:
  for g in c['Games']: platforms.setdefault(g,set()).add(k)
games={str(g['ArtworkId']):g for g in library['Games']}
metadata={m['Key']:m['Metadata'] for m in library['Metadata']}
for line in (theme/'spine-report.txt').read_text(encoding='utf-8').splitlines():
 fields=line.split('\t')
 if len(fields)>=2 and fields[0].isdigit() and fields[0] not in games:
  aid=int(fields[0]);games[fields[0]]={'Key':'artwork:'+str(aid),'Name':fields[1],'ArtworkId':aid}
imports={}
css=(theme/'spines.css').read_text(encoding='utf-8')
for m in re.finditer(r'data-id="(\d+)"[^{}]+\{([^}]+)\}',css):
 decl=m[2];image=re.search(r'spines/([^"/]+)',decl)
 if not image: continue
 depth=re.search(r'--game-box-depth:\s*([0-9.]+)cqh',decl)
 turn=re.search(r'--game-box-print-turn:\s*(90|180|270|-90)deg',decl)
 imports[m[1]]={'source':unquote(image[1]),'depth':min(.48,max(.12,float(depth[1])*.025)) if depth else .22,'rotation':int(turn[1]) if turn else 0,'logo':bool(re.search(r'--game-box-print-size:\s*contain\b',decl))}
entries=[];used={};copied=missing=generated=0
for aid,g in sorted(games.items(),key=lambda v:(v[1]['Name'].casefold(),v[0])):
 p=platforms.get(g['Key'],set())
 fallback=metadata.get(g['Key'],{}).get('Platform') or legacy.get(aid,{}).get('platform') or ('Other' if int(aid)>=2147483648 else 'Windows')
 k='switch2' if 'switch2' in p else 'xbox360' if 'xbox360' in p else next(iter(p)) if len(p)==1 else key(fallback)
 platform=labels.get(k,'PC' if k=='windows' else 'Other')
 folder=platform+'/'+safe(g['Name'])
 if folder.casefold() in used: folder+=f' [{aid}]'
 used[folder.casefold()]=aid
 path=out/folder;path.mkdir(parents=True,exist_ok=True)
 title=''.join(c for c in unicodedata.normalize('NFKD',g['Name']).casefold() if not unicodedata.combining(c))
 special=g['Key'] in pokemon_members
 entry={'key':g['Key'],'artworkId':int(aid),'name':g['Name'],'platform':platform,'folder':folder,'generatedPokemon':special}
 data=imports.get(aid)
 if data and (theme/'spines'/data['source']).is_file():
  source=theme/'spines'/data['source'];name=('reference' if special else 'imported')+source.suffix.lower()
  if not (path/name).exists():shutil.copy2(source,path/name)
  entry.update({'imported':name,'depth':data['depth'],'rotation':data['rotation'],'logo':data['logo']});copied+=1
 elif special: generated+=1
 else: missing+=1
 info={**entry,'instructions':'Add left.png to override the left spine. Optional right.png and top.png. Press F5 or restart after saving.'}
 (path/'spine-info.json').write_text(json.dumps(info,ensure_ascii=False,indent=2),encoding='utf-8')
 entries.append(entry)
(out/'index.json').write_text(json.dumps(entries,ensure_ascii=False,indent=2),encoding='utf-8')
config=root/'library-data/runtime/launcher.json';settings=json.loads(config.read_text(encoding='utf-8'));settings['SpineLibrary']='../../assets/Spines';config.write_text(json.dumps(settings,indent=2),encoding='utf-8')
print(f'{len(entries)} named game folders, {copied} imported spines, {generated} generated Pokémon entries, {missing} awaiting artwork.')
