import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readGameHost} from '../game-startup.js';

const valid={channel:'gamestudio.storage/v1',sessionId:'one',lifecycle:'gamestudio.lifecycle/v1',
 modes:{channel:'gamestudio.mode/v1',initialMode:'editor',requestId:'initial'}};
const page=text=>({getElementById:()=>text===undefined?null:{textContent:text}});

test('only direct play without Host configuration selects standalone',()=>{
 const view={}; view.parent=view;
 for(const text of [undefined,'','  ']) assert.equal(readGameHost(view,page(text)),null);
 assert.throws(()=>readGameHost(view,page(JSON.stringify(valid))));
});

test('an unexpected frame, malformed Host or missing service fails closed',()=>{
 for(const text of [undefined,'','  ','{','null','{}',...[{channel:'other'},{sessionId:' '},{lifecycle:null},
  {modes:null},{modes:{...valid.modes,initialMode:'bad'}}].map(overrides=>JSON.stringify({...valid,...overrides}))]){
  assert.throws(()=>readGameHost({parent:{}},page(text)));
 }
});

test('all three clients share the original Host for the life of the document',()=>{
 const document=page(JSON.stringify(valid));
 const view={parent:{}};
 const host=readGameHost(view,document);
 document.getElementById=()=>null;
 assert.equal(readGameHost(view,document),host);
 assert.equal(host.sessionId,'one');
 assert.ok(Object.isFrozen(host)&&Object.isFrozen(host.modes));
});

import {createHash} from 'node:crypto';
import fs from 'node:fs';
import {runtimeModule} from '../../publisher-runtime.mjs';
import {createPublishingTools} from '../../publishing-tools.mjs';
import modules from '../../game-api.mjs';
import {parseBundle,entryText} from '../bundle.js';
import {sourceDocuments} from '../source-export.js';
import {safePath} from '../search-replace.js';

async function unpack(bytes, runtime) {
 const html = new TextDecoder().decode(bytes);
 const packed = html.split('id="gamestudio-bundle">')[1].split('</script>')[0];
 const catalog = await runtime.decodeCatalog(packed);
 // Preserve the original bridge and manifest checks after decoding the compressed catalog.
 return parseBundle(html.replace(packed,()=>JSON.stringify(catalog).replaceAll('<','\\u003c')));
}

test('starter embeds approved Game API modules and publishing refreshes them outside patch inputs',async()=>{
 const template = fs.readFileSync(new URL('../../../Data/Template/game-template.html',import.meta.url));
 const runtime = await import('data:text/javascript;base64,' + Buffer.from(runtimeModule).toString('base64'));
 const {publish} = createPublishingTools(runtime);
 const published = await publish(template);
 // Only these two shipped modules predate the index reset handshake.
 const prior = {
  'host/storage.js':'aba54851426a88b2f62263d36cae7f5b01a7ce95bf7281b44d50672d5a91933e',
  'host/data-document.js':'b3a0b8faaefb43c9a4a43be3bbc98704e52f9b8ba18efbb678b0380cc94dbd9c'
 };
 for(const bytes of [template,published.bytes]){
  const bundle = await unpack(bytes,runtime);
  const visible = new Set(sourceDocuments(bundle).map(entry=>entry.path));
  for(const [path,module] of Object.entries(modules)){
   const text = entryText(bundle.entries.find(entry=>entry.path===path));
   if(bytes === template && text !== module.text){
    const hash = createHash('sha256').update(text).digest('hex');
    assert.equal(hash,prior[path],path);
    assert.ok(module.previous?.includes(hash),path);
   }else assert.equal(text,module.text,path);
   assert.equal(visible.has(path),false,path);
   assert.throws(()=>safePath(path));
   assert.throws(()=>safePath(path.toUpperCase()));
  }
  assert.equal(visible.has('host/main.js'),true);
 }
});
