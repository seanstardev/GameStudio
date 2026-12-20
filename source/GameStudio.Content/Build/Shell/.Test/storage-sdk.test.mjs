import {readGameHost} from '../game-startup.js';
import fs from 'node:fs';
import vm from 'node:vm';
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {authoredRecord,authoredRecords} from '../authored-data.js';
import {openPlayerStore} from '../player-store.js';
import {validateKey,validateJson} from '../storage-values.js';
import {createDataManager} from '../data-document.js';
const source=fs.readFileSync(new URL('../game-storage-sdk.js',import.meta.url),'utf8').replace(/^import [^\n]*\n/gm, '').replace('export const gameStorage=','const gameStorage=');
function fixture(hosted,receipts=false){
 const listeners={},timers=new Map(),sent=[],periods=[];let next=0;
 const parent={postMessage:text=>sent.push(JSON.parse(text))};const window={addEventListener:(name,fn)=>listeners[name]=fn};window.parent=hosted?parent:window;
 vm.runInNewContext(source,{readGameHost,authoredRecord,authoredRecords,createDataManager,validateKey,validateJson,openPlayerStore,window,document:{getElementById:id=>id==='gamestudio-host'&&hosted?{textContent:JSON.stringify({channel:'gamestudio.storage/v1',sessionId:'session',lifecycle:'gamestudio.lifecycle/v1',modes:{channel:'gamestudio.mode/v1',initialMode:'editor',requestId:'initial'},receipts})}:null},structuredClone,TextEncoder,Map,Error,JSON,Object,Promise,Number,setTimeout:(fn,delay)=>{periods.push(delay);timers.set(++next,fn);return next;},clearTimeout:id=>timers.delete(id)});
 const reply=(request,result,foreign=false)=>listeners.message({source:foreign?{}:parent,data:JSON.stringify({...request,ok:true,result})});
 return {window,listeners,timers,sent,reply,periods};
}
test('standalone ready preserves defaults while saving explicitly rejects as unavailable',async()=>{
 const f=fixture(false),storage=await f.window.gameStorage.ready();assert.equal(storage.available,false);assert.equal(await storage.read('data','layout'),null);await assert.rejects(storage.list('user'),{code:'unavailable'});
 await assert.rejects(storage.save('user','layout',{}, {expectedRevision:null}),e=>e.code==='unavailable');assert.equal(f.sent.length,0);
});

test('a User timeout pauses its slot without reloading or replaying',async()=>{
 const f=fixture(true,true),ready=f.window.gameStorage.ready();f.reply(f.sent[0],{records:[]});const storage=await ready;
 const save=storage.save('user','layout',{x:5},{expectedRevision:null}),original=f.sent.at(-1);
 assert.equal(f.periods.at(-1),30000);const rejection=assert.rejects(save,e=>e.code==='timeout');
 f.timers.values().next().value();await rejection;
 assert.equal(f.sent.filter(r=>r.action==='save').length,1);assert.equal(f.sent.filter(r=>r.action==='result').length,0);
 assert.equal(f.sent.at(-1).action,'save');assert.equal(storage.userStatus('layout').reason,'timeout');
 f.reply(original,{revision:'late'});assert.equal(f.sent.filter(r=>r.action==='save').length,1);
 await assert.rejects(storage.save('user','layout',{}, {expectedRevision:null}),e=>e.code==='timeout');
});

test('status snapshots are generic, monotonic, owned and isolated from presentation errors',async()=>{
 const f=fixture(true),ready=f.window.gameStorage.ready();f.reply(f.sent[0],{records:[],status:{version:1,canSave:true,changesAtRisk:false}});const storage=await ready;
 const states=[];storage.subscribeAuthoringStatus(s=>{states.push(s);s.canSave=false;});storage.subscribeAuthoringStatus(()=>{throw Error('UI');});
 const query=storage.getAuthoringStatus();f.reply(f.sent.at(-1),{version:2,canSave:true,changesAtRisk:true});
 assert.deepEqual(JSON.parse(JSON.stringify(await query)),{version:2,canSave:true,changesAtRisk:true});
 f.listeners.message({source:f.window.parent,data:JSON.stringify({channel:'gamestudio.storage/v1',sessionId:'session',action:'status',status:{version:3,canSave:true,changesAtRisk:false}})});
 f.listeners.message({source:f.window.parent,data:JSON.stringify({channel:'gamestudio.storage/v1',sessionId:'session',action:'status',status:{version:1,canSave:false,changesAtRisk:true}})});
 f.reply({action:'status',sessionId:'session',channel:'gamestudio.storage/v1'},null);
 const pending=storage.read('data','layout');f.listeners.pagehide();await assert.rejects(pending,e=>e.code==='session-ended');
 assert.equal(states.length,3);assert.equal(states.at(-1).changesAtRisk,false);
});

test('handshake and acknowledgements match frame/session/request, return independent snapshots and clean pending work',async()=>{
 const f=fixture(true),ready=f.window.gameStorage.ready();const req=f.sent[0];assert.equal(req.action,'ready');
 f.reply(req,{records:[]},true);assert.equal(f.timers.size,1);
 f.reply(req,{records:[{kind:'data',key:'layout',payload:{x:4}}]});const storage=await ready;
 const copy=storage.getInitial('data','layout');copy.payload.x=99;assert.equal(storage.getInitial('data','layout').payload.x,4);
 const save=storage.save('user','layout',{x:5},{expectedRevision:'revision'});const write=f.sent.at(-1);assert.equal(write.expectedRevision,'revision');
 f.reply({...write,sessionId:'old'},{});assert.equal(f.timers.size,1);f.reply(write,{revision:'next'});assert.equal((await save).revision,'next');
 const pending=storage.read('user','slot-1');f.listeners.pagehide();await assert.rejects(pending,e=>e.code==='session-ended');assert.equal(f.timers.size,0);
});
test('invalid payload and missing revisions never issue a write or discard',async()=>{
 for(const [payload,options,code]of [[{}, {}, 'revision-required'],[{x:NaN},{expectedRevision:null},'invalid-payload']]){
  const f=fixture(true),ready=f.window.gameStorage.ready();f.reply(f.sent[0],{records:[]});const storage=await ready;
  await assert.rejects(storage.save('user','layout',payload,options),e=>e.code===code);
  assert.equal(f.sent.filter(r=>r.action==='save').length,0);assert.equal(f.sent.filter(r=>r.action==='discard').length,0);
 }
});

test('storage is explicit and first-call slot configuration cannot be silently replaced',async()=>{
 const f=fixture(true);assert.equal(f.sent.length,0);
 const ready=f.window.gameStorage.ready({userKey:'slot-2'});assert.equal(f.sent[0].userKey,'slot-2');f.reply(f.sent[0],{records:[]});await ready;
 await assert.rejects(f.window.gameStorage.ready({userKey:'slot-3'}),e=>e.code==='already-initialized');assert.equal(f.sent.filter(r=>r.action==='ready').length,1);
});

test('only Data/User are exposed and direct public Data mutation is refused before transport',async()=>{
 const f=fixture(true),ready=f.window.gameStorage.ready();f.reply(f.sent[0],{records:[]});const storage=await ready;
 assert.equal(typeof storage.openDataDocument,'function');assert.equal('openEditorDocument' in storage,false);
 await assert.rejects(storage.read('settings','audio'),error=>error.code==='invalid-kind');
 await assert.rejects(storage.list('settings'),error=>error.code==='invalid-kind');
 await assert.rejects(storage.save('data','layout',{}, {expectedRevision:null}),error=>error.code==='invalid-request');
 assert.equal(f.sent.filter(request=>request.action==='save').length,0);
});

test('the Data helper alone submits authored mutation without a history category',async()=>{
 const f=fixture(true),ready=f.window.gameStorage.ready();f.reply(f.sent[0],{records:[]});const storage=await ready;
 const opening=storage.openDataDocument('layout',{defaults:{x:1}});f.reply(f.sent.at(-1),null);const doc=await opening;
 assert.equal('cancel' in doc,false);assert.equal(typeof doc.discard,'function');
 await doc.save();assert.equal(f.sent.filter(request=>request.action==='save').length,0,'opening and unchanged defaults never write');
 await doc.edit(value=>({...value,x:2}));const saving=doc.save();await new Promise(resolve=>setImmediate(resolve));
 const write=f.sent.at(-1);assert.equal(write.kind,'data');assert.equal(write.action,'save');assert.equal('historyKind' in write,false);
 assert.equal(f.timers.size,0,'Data confirmation has no rejection timer');
 assert.equal(doc.state.saving,true);
 f.reply(write,{revision:'r1'});assert.equal((await saving).saved,true);
});

test('an unavailable or unresponsive Host cannot become standalone on retry', async () => {
 const f=fixture(true);
 const denied=f.window.gameStorage.ready();
 const first=f.sent[0];
 f.listeners.message({source:f.window.parent,data:JSON.stringify({...first,ok:false,error:{code:'unavailable'}})});
 await assert.rejects(denied,e=>e.code==='unavailable');
 const timed=f.window.gameStorage.ready();
 const failed=assert.rejects(timed,e=>e.code==='timeout');
 f.timers.values().next().value();
 await failed;
 const retry=f.window.gameStorage.ready();
 assert.deepEqual(f.sent.map(item=>item.action),['ready','ready','ready']);
 f.reply(f.sent.at(-1),{records:[]});
 assert.equal((await retry).available,true);
});

test('a User failure leaves dirty Data usable, and recovery checks the winning revision',async()=>{
 const f=fixture(true);
 const ready=f.window.gameStorage.ready();
 f.reply(f.sent.at(-1),{records:[]});
 const client=await ready;
 const open=client.openDataDocument('layout',{defaults:{x:1}});
 f.reply(f.sent.at(-1),null);
 const data=await open;
 await data.edit(()=>({x:9}));
 const save=client.save('user','progress',{points:7},{expectedRevision:null});
 const request=f.sent.at(-1);
 f.listeners.message({source:f.window.parent,data:JSON.stringify({...request,ok:false,error:{code:'conflict'}})});
 await assert.rejects(save,{code:'conflict'});
 assert.equal(client.userStatus('progress').canSave,false);
 assert.equal(client.userStatus('other').canSave,true);
 assert.equal(data.state.dirty,true);
 assert.equal(data.snapshot.x,9);
 assert.equal(f.sent.filter(item=>item.action==='discard').length,0);
 const reload=client.loadUser('progress',value=>({score:value.points}));
 f.reply(f.sent.at(-1),{revision:'new',payload:{points:12}});
 const record=await reload;
 assert.equal(record.revision,'new');
 assert.equal(record.payload.score,12);
 assert.equal(client.userStatus('progress').canSave,true);
 assert.equal(f.sent.filter(item=>item.action==='save').length,1);
});

test('a lost Data reply uses a fresh read and keeps newer edits without discarding or writing again',async()=>{
 const f=fixture(true,true);
 const ready=f.window.gameStorage.ready();
 f.reply(f.sent[0],{records:[]});
 const client=await ready;
 const opening=client.openDataDocument('layout',{defaults:{x:0}});
 f.reply(f.sent.at(-1),{revision:'old',payload:{x:1}});
 const doc=await opening;
 await doc.edit(()=>({x:2}));
 const saving=doc.save();
 await new Promise(resolve=>setImmediate(resolve));
 const write=f.sent.at(-1);
 await doc.edit(()=>({x:3}));
 f.listeners.message({source:f.window.parent,data:JSON.stringify({...write,ok:false,error:{code:'unconfirmed'}})});
 await new Promise(resolve=>setImmediate(resolve));
 assert.equal(f.sent.at(-1).action,'read');
 f.reply(f.sent.at(-1),{revision:'old',payload:{x:2}});
 await assert.rejects(saving,{code:'unconfirmed'});
 assert.equal(doc.snapshot.x,3);
 const checking=doc.save();
 await new Promise(resolve=>setImmediate(resolve));
 assert.equal(f.sent.at(-1).action,'read');
 f.reply(f.sent.at(-1),{revision:'next',payload:{x:2}});
 assert.equal((await checking).newerEdits,true);
 assert.equal(doc.committed.x,2);
 assert.equal(doc.snapshot.x,3);
 assert.equal(f.sent.filter(r=>r.action==='save').length,1);
 assert.equal(f.sent.some(r=>r.action==='discard'),false);
});

test('an authored save failure still requests the Studio discard policy',async()=>{
 const f=fixture(true);
 const ready=f.window.gameStorage.ready();
 f.reply(f.sent.at(-1),{records:[]});
 const client=await ready;
 const open=client.openDataDocument('layout',{defaults:{x:1}});
 f.reply(f.sent.at(-1),null);
 const data=await open;
 await data.edit(()=>({x:9}));
 const save=data.save();
 await new Promise(resolve=>setImmediate(resolve));
 const request=f.sent.at(-1);
 f.listeners.message({source:f.window.parent,data:JSON.stringify({...request,ok:false,error:{code:'quota'}})});
 await assert.rejects(save,{code:'quota'});
 assert.equal(f.sent.filter(item=>item.action==='discard').length,1);
});
