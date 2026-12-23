const list = x => (Array.isArray(x)?x:[x]).map(v=>typeof v==='string'?v:v?.name).filter(Boolean)
const join = x => [...new Set(list(x))].join('; ')
function art(x){
 const images=[x?.artworkUrl,x?.coverUrl,x?.thumbnail,x?.coverArtwork,x?.images,x?.pictures,x?.artwork,x?.cover].flat(2)
 return images.filter(Boolean).sort((a,b)=>(b.width||0)-(a.width||0))
  .map(i=>typeof i==='string'?i:i.url).filter(u=>{
   try {const v=new URL(u);return u.length<2048&&v.protocol==='https:'&&!v.username&&!v.password&&!v.port&&!v.search&&!v.hash}
   catch{return false}
  }).slice(0,3)
}
export function credits(t){
 const a=t.album??{}, artists=[t.mainArtist,...(t.artists??[]),...(t.featuredArtists??[]),...(t.otherArtists??[])].filter(Boolean)
 const date=String(t.releaseDate??a.releaseDate??'').match(/^\d{4}(?:-\d\d(?:-\d\d)?)?/)?.[0]??''
 return {Artist:join(artists),AlbumArtist:join(a.artists),Genre:join(t.genres??t.genre??a.genres??a.genre),
  Subgenre:join(t.subgenres??t.subgenre??a.subgenres??a.subgenre),ReleaseDate:date,Year:Number(date.slice(0,4))||0,
  Composer:join(t.composers??t.composer),Producer:join(t.producers??t.producer),Publisher:join(t.publisher??a.publisher),
  Label:join(t.label??a.label),Key:join(t.key),Bpm:Math.max(0,Math.round(Number(t.bpm)||0)),
  TrackArt:art(t),AlbumArt:art(a),ArtistArt:[...new Set([...artists,...(a.artists??[])].flatMap(art))].slice(0,3)}
}
