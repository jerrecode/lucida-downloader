import {credits} from './credits.mjs'
// Lucida's public module interface. No hosted-site endpoints.
import {provider,publicModule} from './public.mjs'
import {archive} from './archive.mjs'
import Lucida from './lucida.mjs'
import {readFile} from 'node:fs/promises'
import {pipeline} from 'node:stream/promises'
import {pathToFileURL} from 'node:url'
import {join} from 'node:path'
import {Readable} from 'node:stream'
console.log = () => {}
const dir=process.argv[2]
let request=''
for await (const chunk of process.stdin) request+=chunk
let {op,value}=JSON.parse(request)
const scope=op.startsWith('search:')?op.slice(7):null
if(scope)op='search'
const useArchive=op==='archive'||op==='item'
const modules=useArchive?{archive}:{}
const exists=async path=>{try{return await readFile(join(dir,path),'utf8')}catch(e){if(e.code!=='ENOENT')throw e}}
const catalog=!useArchive&&await exists('catalog.json')
if(catalog){
 const records=JSON.parse(catalog)
 const tracks=records.filter(t=>!['album','playlist'].includes(t.type))
 const groups=records.filter(t=>['album','playlist'].includes(t.type))
 const byUrl=url=>tracks.find(t=>t.url===url)
 for(const host of new Set(records.map(t=>new URL(t.url).hostname))){
 modules['owned-'+host]={
  hostnames:[host],
  async search(q,n){return {query:q,artists:[],albums:[],tracks:tracks.filter(t=>new URL(t.url).hostname===host&&[t.title,t.album?.title,...t.artists.map(x=>x.name)].join(' ').toLowerCase().includes(q.toLowerCase())).slice(0,n)}},
  async isrcLookup(code){return tracks.find(t=>t.isrc===code&&new URL(t.url).hostname===host)},
  async getTypeFromUrl(){return 'track'},
  async getByUrl(url){
   const group=groups.find(g=>g.url===url)
   if(group)return {type:group.type,metadata:group,tracks:group.tracks.map(byUrl)}
   const t=byUrl(url)
   if(!t)throw Error('Missing recording')
   return {type:'track',metadata:t,async getStream(){
    const u=new URL(t.audioUrl??t.url)
    if(u.username||u.password||/(^|\.)(soundcloud|spotify|deezer|qobuz|tidal|youtube|apple)\.com$/.test(u.hostname))throw Error('Use an independent authorized audio source')
    if(u.protocol!=='https:'&&!(u.protocol==='http:'&&u.hostname==='127.0.0.1'))throw Error()
    const res=await fetch(u,{redirect:'error'})
    if(res.status!==200||!res.body)throw Error()
    return {stream:Readable.fromWeb(res.body),sizeBytes:Number(res.headers.get('content-length')),mimeType:res.headers.get('content-type')}
   }}
  }
 }
}
}
const modulePath=process.env.LUCIDA_DOWNLOADER_MODULES || process.env.CADENZA_MODULES
if(!useArchive&&modulePath){
 const mod=await import(pathToFileURL(modulePath).href)
 Object.assign(modules,await mod.default())
}
if(scope){
 for(const [id,m] of Object.entries(modules))
  if(!m.hostnames.some(h=>provider(h)===scope))delete modules[id]
 if(!Object.keys(modules).length&&scope==='Apple Music')modules.apple=publicModule(scope)
}
if(op==='resolve'||op==='direct'){
 const host=new URL(value).hostname
 const name=provider(host)
 if(!Object.values(modules).some(m=>m.hostnames.includes(host))){
  if(name)modules.public=publicModule(name)
  else if(op==='direct')modules.direct={hostnames:[host],async getByUrl(url){
   const file=decodeURIComponent(new URL(url).pathname.split('/').pop())
   return {type:'track',metadata:{url,title:file.replace(/\.[^.]+$/,''),format:file.split('.').pop().toLowerCase(),direct:true}}
  }}
 }
}
if(!Object.keys(modules).length)process.exit(41)
const api=new Lucida({modules})
const names=a=>a?.map(x=>x.name).join('; ')
function song(t){
 const a=t.album??{}
 return {MetadataOnly:!!t.metadataOnly,Origin:t.origin,License:t.license,VariantGroup:t.group,ArchiveHash:t.sha1,Bytes:t.bytes,Original:t.source==='original',Url:t.url,Title:t.title,Album:a.title,...credits(t),Isrc:t.isrc,Copyright:t.copyright??a.copyright,Upc:a.upc,Explicit:String(t.explicit??''),ServiceId:String(t.id??''),Track:t.trackNumber,Disc:t.discNumber,Ms:t.durationMs,Lucida:!t.direct,Format:t.format??'',Kbps:t.kbps??0,Hz:t.hz??0,Bits:t.bits??0}
}
try{
 let items=[]
 if(op==='archive')items=(await api.search(value,25)).archive.albums
 else if(op==='search')items=Object.values(await api.search(value,50)).flatMap(r=>r.tracks)
 else if(op==='isrc')items=Object.values(await api.isrcLookup(value)).filter(Boolean)
 else {
  const r=await api.getByUrl(value)
  if(op==='stream'){
   if(r.type!=='track'||typeof r.getStream!=='function')throw Error()
   const {stream}=await r.getStream()
   await pipeline(stream,process.stdout,{end:false})
  }else if(r.type==='track')items=[r.metadata]
  else if(['album','playlist'].includes(r.type))items=r.tracks
  else throw Error()
 }
 if(op!=='stream')process.stdout.write(JSON.stringify(items.map(song),(k,v)=>v===null?undefined:v))
} catch(error){process.exitCode=process.exitCode||1} finally {await api.disconnect()}
