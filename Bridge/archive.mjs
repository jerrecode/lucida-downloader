// Lucida adapter for voluntarily CC0-labelled audio. Transfers use the native range client.
const base = 'https://archive.org'
const license = 'https://creativecommons.org/publicdomain/zero/1.0/'
const allowed = x => /^https?:\/\/creativecommons\.org\/publicdomain\/zero\/1\.0\/?$/i.test(String(x))
const safeId = x => /^[a-zA-Z0-9][a-zA-Z0-9._-]{0,180}$/.test(x)
const text = v => (Array.isArray(v)?v.join('; '):String(v??'')).trim().slice(0,600)
const number = v => Math.max(0,parseInt(v)||0)
const artists = v => [{name:text(v)}]
async function json(url){
 const r=await fetch(url,{headers:{'User-Agent':'lucida-downloader/1.0.0 (desktop music manager)'},redirect:'error',signal:AbortSignal.timeout(25000)})
 if(!r.ok){
  if([429,503].includes(r.status)){
   let h=r.headers.get('retry-after')
   let delay=Number(h)||Math.ceil((Date.parse(h)-Date.now())/1000)||60
   process.stderr.write('COOLDOWN '+Math.max(1,delay)+'\n')
   process.exitCode=43
  }
  throw Error('HTTP '+r.status)
 }
 let size=0,chunks=[]
 for await(const part of r.body){
  size+=part.length
  if(size>12000000)throw Error('Metadata too large')
  chunks.push(part)
 }
 return JSON.parse(Buffer.concat(chunks).toString('utf8'))
}
export function parseItem(data,id,name=''){
 const m=data.metadata
 if(!m||m.identifier!==id||!safeId(id)||m.mediatype!=='audio'||!allowed(m.licenseurl)
    ||[m['access-restricted-item'],m['access-restricted'],m.private,data.is_dark,data.dark,m['noindex']].some(v=>v&&!['false','0'].includes(String(v).toLowerCase()))){
   process.exitCode=42; throw Error('Item is not eligible')
 }
 const album={title:text(m.title)||id,artists:artists(m.creator),releaseDate:text(m.date??m.year),url:base+'/details/'+id}
 const pictures=data.files.filter(f=>!f.private&&!f.restricted&&(!f.licenseurl||allowed(f.licenseurl))&&/^[^/\\]+\.(png|jpe?g)$/i.test(f.name)&&Number(f.size)<=8388608)
 const image=f=>f?base+'/download/'+id+'/'+encodeURIComponent(f.name):undefined
 album.artworkUrl=image(pictures.find(p=>/^(cover|front|folder)\./i.test(p.name))??pictures.find(p=>p.name==='__ia_thumb.jpg')??(pictures.length===1?pictures[0]:undefined))
 const tracks=[]
 const files=new Map(data.files.map(f=>[f.name,f]))
 for(const f of data.files){
  const ext=f.name.split('.').pop().toLowerCase()
  if(name&&name!==f.name)continue
  if(!['flac','mp3','m4a','wav','ogg','aiff','wma'].includes(ext)||f.private||f.restricted||(f.licenseurl&&!allowed(f.licenseurl))||!Number(f.size)
   ||!f.name.split('/').every(p=>p&&p!=='.'&&p!=='..'&&!/[\\\x00-\x1f]/.test(p))
   ||!/^([a-f0-9]{40})$/i.test(f.sha1))continue
  const root=files.get(f.original)??f
  const seconds=String(f.length??0).split(':').reduce((n,t)=>n*60+Number(t),0)
  tracks.push({
   id:id+'/'+f.name,url:base+'/download/'+id+'/'+f.name.split('/').map(encodeURIComponent).join('/'),
   title:text(f.title||root.title||f.name.slice(0,-ext.length-1)),
   artworkUrl:image(pictures.find(p=>p.name.replace(/\.[^.]+$/,'')===root.name.replace(/\.[^.]+$/,''))),
   genre:f.genre||root.genre||m.genre,subgenre:f.subgenre||root.subgenre||m.subgenre,composer:f.composer||root.composer||m.composer,
   label:m.label,publisher:m.publisher,releaseDate:f.date||root.date||album.releaseDate,isrc:f.isrc||root.isrc,
   artists:artists(f.artist||f.creator||root.creator||m.creator),
   album:{...album,title:text(f.album||root.album||album.title)},
   trackNumber:number(f.track||root.track),discNumber:number(f.disc),durationMs:seconds>0&&seconds<2000000?Math.round(seconds*1000):0,
   kbps:number(f.bitrate),bits:number(String(f.format).match(/(16|24|32)bit/i)?.[1]),format:ext,
   group:id+'/'+root.name,source:f.source,bytes:Number(f.size),sha1:f.sha1,license,origin:album.url
  })
 }
 if(!tracks.length){process.exitCode=44;throw Error('No matching files')}
 return {type:'album',metadata:album,tracks}
}
export const archive={
 hostnames:['archive.org','www.archive.org'],
 async search(query,limit){
  const terms=query.normalize().match(/[\p{L}\p{N}]+/gu)?.slice(0,10)
  if(!terms?.length)throw Error('Enter a search term')
  const q='mediatype:audio AND (licenseurl:"'+license+'" OR licenseurl:"'+license.replace('https','http')+'") AND '+terms.map(w=>'(title:"'+w+'" OR creator:"'+w+'")').join(' AND ')
  const params=new URLSearchParams({q,output:'json',rows:String(Math.min(25,limit))})
  for(const field of ['title','creator','identifier','licenseurl','year'])params.append('fl[]',field)
  const data=await json(base+'/advancedsearch.php?'+params)
  const albums=data.response.docs.filter(d=>allowed(d.licenseurl)&&safeId(d.identifier)).map(d=>({
    url:base+'/details/'+d.identifier,title:text(d.title),artists:artists(d.creator),releaseDate:text(d.year),license,origin:base+'/details/'+d.identifier
  }))
  return {query,albums,tracks:[],artists:[]}
 },
 async getByUrl(value){
  const u=new URL(value)
  const [,kind,id,...rest]=u.pathname.split('/')
  if(!safeId(id)||!['details','download'].includes(kind))throw Error('Unsupported address')
  const name=rest.map(decodeURIComponent).join('/')
  return parseItem(await json(base+'/metadata/'+id),id,name)
 }
}
