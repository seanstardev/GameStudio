import assert from 'node:assert/strict';
import fs from 'node:fs';
import {test} from 'node:test';
import vm from 'node:vm';
import {gzipSync} from 'node:zlib';

const source=fs.readFileSync(new URL('../../Container/Runtime/catalog-codec.js',import.meta.url),'utf8');
const decoder=vm.runInNewContext(source+';decodeCatalog',{Blob,DecompressionStream,TextDecoder,Uint8Array,atob,btoa,JSON,Number,Object,Error});
const raw=JSON.stringify({format:'gamestudio.single-file/v1',gameUid:'uid_test',entries:[
  {path:'unicode.js',lines:['\t// 雪 😀 <script>','\r','export const x="é";','']}
]});
const envelope=bytes=>({encoding:'gzip-base64/v1',decodedBytes:bytes.length,payload:gzipSync(bytes).toString('base64')});

test('plain and compressed catalogs preserve exact Unicode, CR and source lines',async()=>{
  assert.deepEqual(await decoder(raw),JSON.parse(raw));
  assert.deepEqual(await decoder(JSON.stringify(envelope(Buffer.from(raw)))),JSON.parse(raw));
});

test('unknown envelopes, noncanonical base64 and oversized declarations are rejected',async()=>{
  const valid=envelope(Buffer.from(raw));
  for(const invalid of [{...valid,encoding:'gzip-base64-prototype'},{...valid,encoding:'gzip-base64/v2'},
    {...valid,decodedBytes:-1},{...valid,decodedBytes:67108865},{...valid,decodedBytes:1},
    {...valid,payload:'invalid!'},{...valid,payload:valid.payload+'\n'},{...valid,extra:true}])
    await assert.rejects(()=>decoder(JSON.stringify(invalid)));
});

test('truncated gzip, bad CRC and malformed UTF-8 are rejected',async()=>{
  const valid=envelope(Buffer.from(raw)),bytes=Buffer.from(valid.payload,'base64');
  for(let cut=1;cut<=16;cut++)await assert.rejects(()=>decoder(JSON.stringify({...valid,payload:bytes.subarray(0,-cut).toString('base64')})));
  const corrupt=Buffer.from(bytes);corrupt[corrupt.length-8]^=128;
  await assert.rejects(()=>decoder(JSON.stringify({...valid,payload:corrupt.toString('base64')})));
  await assert.rejects(()=>decoder(JSON.stringify(envelope(Buffer.from([255,254,253])))));
});

test('a decoded expansion cannot exceed its declaration',async()=>{
  const value=envelope(Buffer.from('x'.repeat(2*1024*1024)));value.decodedBytes=16;
  await assert.rejects(()=>decoder(JSON.stringify(value)));
});

test('lack of decompression support gives a clear failure while plain catalogs still work',async()=>{
  const decode=vm.runInNewContext(source+';decodeCatalog',{JSON,Number,Object,Error});
  assert.deepEqual(await decode(raw),JSON.parse(raw));
  await assert.rejects(()=>decode(JSON.stringify(envelope(Buffer.from(raw)))),/cannot decompress/);
});

test('the standalone viewer embeds the same maintained decoder',()=>{
  const html=fs.readFileSync(new URL('../../../../StudioExplorer.html',import.meta.url),'utf8');
  const start='/* shared-catalog-codec:start */',end='/* shared-catalog-codec:end */';
  assert.equal(html.slice(html.indexOf(start)+start.length,html.indexOf(end)).trim(),source.trim());
});
