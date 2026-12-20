import fs from 'node:fs';
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {parseBundle,serializeBundle,entryText} from '../bundle.js';
import {validateProjectName,presentGame} from '../workspace.js';
const root=new URL('../../../../../',import.meta.url);
const html=fs.readFileSync(new URL('source/GameStudio.Content/Workspace/games/Willowmere/game.html',root),'utf8'),bundle=parseBundle(html);
test('retained JS serializer preserves authored resources and identity from native containers',()=>{
 // Native containers use ordinal paths; this retired oracle uses localeCompare
 // and rebuilds generated loader/manifest text. Compare authored bytes and the
 // parsed manifest, not incidental catalog ordering or generated whitespace.
 const generated=new Set(['project-manifest.json','host/bridge.js']);
 const authored=b=>b.entries.filter(e=>!generated.has(e.path)).sort((a,b)=>a.path<b.path?-1:a.path>b.path?1:0);
 for(const file of ['source/GameStudio.Content/Workspace/games/Willowmere/game.html','source/GameStudio.Content/Workspace/games/Castle Town/game.html','source/GameStudio.Content/Data/Template/game-template.html']){
  const before=parseBundle(fs.readFileSync(new URL(file,root),'utf8'));
  const after=parseBundle(serializeBundle(before));
  const {entries:beforeEntries,projectName,...beforeIdentity}=before;
  const {entries:afterEntries,...afterIdentity}=after;
  assert.deepEqual(afterIdentity,beforeIdentity);
  assert.deepEqual(authored(after),authored(before));
  const manifest=b=>JSON.parse(entryText(b.entries.find(e=>e.path==='project-manifest.json')));
  const {project,...expected}=manifest(before);
  assert.deepEqual(manifest(after),expected);
  assert.ok(!Object.hasOwn(after,'projectName')&&!Object.hasOwn(manifest(after),'project'));
  assert.equal(manifest(after).container.path,'game.html');
 }
});

test('game runtime has no canonical patcher or privileged host access',()=>{
 for(const p of ['host/bridge.js','host/main.js'])assert.doesNotMatch(entryText(bundle.entries.find(e=>e.path===p)),/window\.parent|gameStudioDesktop|showDirectoryPicker/);
 assert.ok(!bundle.entries.some(e=>e.path==='source_editor/return-contract.js'));
});
test('filename rules reject traversal, reserved names and invalid characters',()=>{for(const name of ['', '.', '..', '../escape','A/B','A\\B','CON','con.txt','LPT1','COM¹','name.','name ',' space','bad:name','A?B','A\0B'])assert.throws(()=>validateProjectName(name));for(const name of ['Willowmere','My Game','Ocean & Sky','夏の森'])assert.equal(validateProjectName(name),name);});
test('presentation grants only script/pointer capabilities and enforces network and parent isolation',()=>{const attrs={};const frame={setAttribute:(k,v)=>attrs[k]=v};presentGame(frame,html);assert.equal(attrs.sandbox,'allow-scripts allow-pointer-lock');assert.doesNotMatch(attrs.sandbox,/allow-same-origin|allow-top-navigation|allow-popups|allow-downloads/);assert.match(frame.srcdoc,/connect-src &#39;none&#39;/);assert.ok(frame.srcdoc.endsWith(html));});
