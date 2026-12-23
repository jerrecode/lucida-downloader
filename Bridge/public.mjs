// Public metadata only. Never load returned embed HTML, stream links or preview audio.
const hosts = {
 Spotify:['open.spotify.com','spotify.link'],
 'YouTube Music':['music.youtube.com','www.youtube.com','youtube.com','youtu.be'],
 'Apple Music':['music.apple.com'],
 SoundCloud:['soundcloud.com','www.soundcloud.com','m.soundcloud.com','on.soundcloud.com'],
 TIDAL:['tidal.com','listen.tidal.com','www.tidal.com'],
 Deezer:['deezer.com','www.deezer.com','deezer.page.link'],
 Qobuz:['qobuz.com','www.qobuz.com','open.qobuz.com','play.qobuz.com']
}
export const provider = host => Object.keys(hosts).find(k=>hosts[k].includes(host))
async function json(url){
 const r=await fetch(url,{redirect:'error',signal:AbortSignal.timeout(12000)})
 if(!r.ok){
  if([429,503].includes(r.status)){
   const h=r.headers.get('retry-after')
   const delay=Number(h)||Math.ceil((Date.parse(h)-Date.now())/1000)||60
   process.stderr.write('COOLDOWN '+Math.max(1,delay)+'\n')
   process.exitCode=43
  }
  throw Error('Public metadata unavailable')
 }
 let bytes=0,parts=[]
 for await(const buf of r.body){
  bytes+=buf.length
  if(bytes>2000000)throw Error('Oversize response')
  parts.push(buf)
 }
 return JSON.parse(Buffer.concat(parts))
}
function apple(t){
 const u=new URL(t.trackViewUrl)
 if(u.protocol!=='https:'||u.hostname!=='music.apple.com')throw Error('Unexpected catalog link')
 return {url:u.href,title:t.trackName,artists:[{name:t.artistName}],album:{title:t.collectionName},
 durationMs:t.trackTimeMillis,releaseDate:t.releaseDate,metadataOnly:true}
}
export function publicModule(name){
 return {
  hostnames:hosts[name],
  async search(q,n){
   if(name!=='Apple Music')return {tracks:[]}
   const r=await json('https://itunes.apple.com/search?'+new URLSearchParams({term:q,entity:'song',limit:String(Math.min(n,25))}))
   return {tracks:r.results.filter(x=>x.trackViewUrl).map(apple)}
  },
  async getByUrl(url){
   const u=new URL(url)
   const fallback={url,title:name+' · '+u.pathname.split('/').filter(Boolean).slice(-2).join(' '),metadataOnly:true}
   if(name==='Apple Music'){
    const id=u.searchParams.get('i')||u.pathname.split('/').pop()
    if(/^\d+$/.test(id)){
     const country=u.pathname.split('/')[1]
     const q=new URLSearchParams({id,entity:'song',country:/^[a-z]{2}$/.test(country)?country:'us'})
     const r=await json('https://itunes.apple.com/lookup?'+q)
     const tracks=r.results.filter(x=>x.trackViewUrl).map(apple)
     if(tracks.length)return {type:'album',tracks}
    }
   }
   const endpoints={Spotify:'https://open.spotify.com/oembed?',TIDAL:'https://oembed.tidal.com/?',
    SoundCloud:'https://soundcloud.com/oembed?format=json&','YouTube Music':'https://www.youtube.com/oembed?format=json&'}
   if(endpoints[name]){
    if(name==='YouTube Music'&&u.hostname==='music.youtube.com')u.hostname='www.youtube.com'
    if(name==='TIDAL'){u.hostname='tidal.com';u.pathname=u.pathname.replace(/^\/browse\//,'/')}
    const r=await json(endpoints[name]+'url='+encodeURIComponent(u.href))
    if(typeof r.title==='string')fallback.title=r.title
    if(r.author_name)fallback.artists=[{name:r.author_name}]
   }
   return {type:'track',metadata:fallback}
  }
 }
}
