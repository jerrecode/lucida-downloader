import {test} from 'node:test'
import assert from 'node:assert/strict'
import {parseItem} from '../Bridge/archive.mjs'
const licenseurl='https://creativecommons.org/publicdomain/zero/1.0/'
const metadata={title:'Test',identifier:'demo',licenseurl,mediatype:'audio'}
const file={name:'1 A.flac',length:'01:40',sha1:'a'.repeat(40),size:'123456',source:'original',track:'01'}
function fails(m,f){
 try{assert.throws(()=>parseItem({metadata:m,files:[f]},'demo'))}
 finally{process.exitCode=0}
}
test('original, derivative, encoding and duration',()=>{
 const tracks=parseItem({metadata,files:[file,{...file,name:'1.mp3',original:file.name,source:'derivative'}]},'demo').tracks
 assert.equal(tracks[0].group,tracks[1].group)
 assert.equal(tracks[0].url,'https://archive.org/download/demo/1%20A.flac')
 assert.equal(tracks[0].durationMs,100000)
})
test('restricted item',()=>fails({...metadata,'access-restricted-item':'true'},file))
test('wrong identifier',()=>fails({...metadata,identifier:'other'},file))
test('unverified license',()=>fails({...metadata,licenseurl:'https://creativecommons.org.example.org/publicdomain/zero/1.0/'},file))
test('private file',()=>fails(metadata,{...file,private:true}))
test('unsafe file name',()=>fails(metadata,{...file,name:'../audio.mp3'}))
test('missing checksum',()=>fails(metadata,{...file,sha1:''}))
test('file-specific restrictions',()=>fails(metadata,{...file,licenseurl:'https://example.org/other'}))
