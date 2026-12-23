import test from 'node:test'
import assert from 'node:assert/strict'
import {provider,publicModule} from '../Bridge/public.mjs'
test('public routing and metadata isolation',async t=>{
 assert.equal(provider('open.spotify.com.evil.example'),undefined)
 assert.equal(provider('music.youtube.com'),'YouTube Music')
 t.mock.method(globalThis,'fetch',async u=>{
  assert.equal(new URL(u).searchParams.get('url'),'https://www.youtube.com/watch?v=abc')
  return Response.json({title:'Example',html:'ignored',audioUrl:'ignored'})
 })
 const {metadata:m}=await publicModule('YouTube Music').getByUrl('https://music.youtube.com/watch?v=abc')
 assert.equal(m.title,'Example')
 assert.equal(m.metadataOnly,true)
 assert.ok(!m.html&&!m.audioUrl)
})
test('untrusted catalog URL and oversized body refused',async t=>{
 const a=publicModule('Apple Music')
 const f=t.mock.method(globalThis,'fetch',async()=>Response.json({results:[{trackViewUrl:'https://example.org'}]}))
 await assert.rejects(a.search('music',100),/Unexpected catalog/)
 f.mock.mockImplementation(async()=>new Response(new Uint8Array(2000001)))
 await assert.rejects(a.search('music',1),/Oversize/)
})
import {credits} from '../Bridge/credits.mjs'
test('ordered credits and covers, full date, no signed URLs',()=>{
 const c=credits({artists:[{name:'Lead',pictures:[{url:'https://example.org/artist'}]}],
  featuredArtists:[{name:'Guest'}],coverArtwork:[{url:'https://example.org/track'},{url:'https://example.org/track?token=secret'}],
  album:{releaseDate:'2024-01-21',coverUrl:'https://example.org/album',subgenre:'Ambient'}})
 assert.equal(c.Artist,'Lead; Guest')
 assert.equal(c.ReleaseDate,'2024-01-21')
 assert.equal(c.Subgenre,'Ambient')
 assert.deepEqual([...c.TrackArt,...c.AlbumArt,...c.ArtistArt],['https://example.org/track','https://example.org/album','https://example.org/artist'])
})
