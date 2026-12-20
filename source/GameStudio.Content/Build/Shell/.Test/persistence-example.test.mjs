import fs from 'node:fs';
import vm from 'node:vm';
import assert from 'node:assert/strict';
import {test} from 'node:test';
import {createDataManager} from '../data-document.js';

const guide=fs.readFileSync(process.env.GAMESTUDIO_GUIDE_ROOT ? process.env.GAMESTUDIO_GUIDE_ROOT+'/agent-reference.txt' : new URL('../../../Data/Agent/agent-reference.txt',import.meta.url),'utf8');
const example=guide.split('### Complete integration example')[1].match(/```js\r?\n([\s\S]*?)```/)[1];
async function fixture(available=true){
 let record=null,applied,writes=0,message;
 const client={available,read:async()=>record,save:async(kind,key,payload,{expectedRevision})=>{
  assert.equal(kind,'data');assert.equal(key,'scene-layout');assert.equal(expectedRevision,record?.revision??null);writes++;
  record={revision:'r'+writes,payload:structuredClone(payload)};return {revision:record.revision,record};
 }};
 client.openDataDocument=createDataManager(client).open;
 const context=vm.createContext({window:{gameStorage:{ready:async()=>client},gameMode:{initialize:async fn=>fn()},gameHost:{ready:async()=>{}}},crypto:{randomUUID:()=> 'tree-1'},applyLayout:value=>{applied=structuredClone(value);},showSaveResult:value=>{message=value;},gameMode:{initialize:async handler=>handler()},gameHost:{ready:async()=>{}},applyGameMode:()=>({accepted:true}),prepareGameplay:async()=>{},startGameLoop:()=>{}});
 await vm.runInContext('(async()=>{'+example+';globalThis.editor={layout,addTree,saveData,discardData};})()',context);
 return {editor:context.editor,get writes(){return writes;},get record(){return record;},get applied(){return applied;},get message(){return message;}};
}

test('the handbook example starts read-only, then saves and cancels only explicit Editor actions',async()=>{
 const f=await fixture();assert.equal(f.writes,0);assert.equal(f.applied.trees.length,0);assert.equal(f.editor.layout.state.dirty,false);
 await f.editor.addTree(10,20);assert.equal(f.writes,0);assert.equal(f.editor.layout.state.dirty,true);
 await f.editor.saveData();assert.equal(f.writes,1);assert.equal(f.record.payload.trees[0].x,10);assert.equal(f.message,'Changes saved');assert.equal(f.editor.layout.state.dirty,false);
 await f.editor.addTree(30,40);await f.editor.discardData();assert.equal(f.applied.trees.length,1);assert.equal(f.writes,1);assert.equal(f.editor.layout.state.dirty,false);
 await f.editor.saveData();assert.equal(f.message,'No changes to save');assert.equal(f.writes,1);
});

test('standalone handbook startup still loads; an unavailable save discards its draft and never claims success',async()=>{
 const f=await fixture(false);assert.equal(f.writes,0);await f.editor.addTree(10,20);await f.editor.saveData();assert.equal(f.writes,0);assert.equal(f.editor.layout.state.dirty,false);assert.match(f.message,/discarded/);
});
