import {test} from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {webcrypto} from 'node:crypto';
import {StorageStore,validateKey,validateJson} from '../storage-store.js';
import {DiffHistoryStore} from '../diff-history-store.js';
import {nodeFolder} from '../node-folder.mjs';
import {StorageSession,STORAGE_CHANNEL} from '../storage-session.js';
globalThis.crypto??=webcrypto;
async function fixture(fn){const folder=fs.mkdtempSync(path.join(os.tmpdir(),'gamestudio-storage-'));try{fs.writeFileSync(path.join(folder,'game.html'),fs.readFileSync(new URL('../../../Data/Template/game-template.html',import.meta.url)));const root=nodeFolder(folder),history=new DiffHistoryStore(root);await fn(new StorageStore(root,history),history,folder);}finally{assert.ok(path.basename(folder).startsWith('gamestudio-storage-'));fs.rmSync(folder,{recursive:true});}}
test('editor CRUD is journaled with exact undo redo; player progress survives editor history',()=>fixture(async(store,history,folder)=>{
 const first=await store.write('save','data','layout',{x:3},null);
 await store.write('save','user','slot-1',{level:8},null);
 const rows=await history.list();assert.equal(rows.length,1);
 await history.undoLatest(rows[0].name);assert.equal(await store.read('data','layout'),null);assert.equal((await store.read('user','slot-1')).payload.level,8);
 await history.redoLatest(rows[0].name);assert.equal((await store.read('data','layout')).revision,first.revision);
 await store.write('delete','data','layout',undefined,first.revision);assert.equal(await store.read('data','layout'),null);
 const latest=await history.latest(await history.list());await history.undoLatest(latest.name);assert.deepEqual((await store.read('data','layout')).payload,{x:3});
 assert.equal(fs.existsSync(path.join(folder,'storage/data/layout.json')),false);
}));
test('stale and missing revisions reject before mutation; delete recreate cannot reuse an old revision',()=>fixture(async(store)=>{
 const first=await store.write('save','user','slot-1',{a:1},null);
 await assert.rejects(store.write('save','user','slot-1',{a:2},null),e=>e.code==='revision-conflict');
 await assert.rejects(store.write('save','user','slot-1',{a:2},undefined),e=>e.code==='revision-required');
 await store.write('delete','user','slot-1',undefined,first.revision);
 const next=await store.write('save','user','slot-1',{a:4},null);assert.notEqual(next.revision,first.revision);
 await assert.rejects(store.write('save','user','slot-1',{a:9},first.revision),e=>e.code==='revision-conflict');
 assert.equal((await store.read('user','slot-1')).payload.a,4);
}));
test('concurrent writes with the same revision cannot both commit',()=>fixture(async(store)=>{
 const results=await Promise.allSettled([store.write('save','user','sound',{on:true},null),store.write('save','user','sound',{on:false},null)]);
 assert.equal(results.filter(r=>r.status==='fulfilled').length,1);assert.equal(results.find(r=>r.status==='rejected').reason.code,'revision-conflict');
}));
test('initial handshake loads Data and and only selected player slot; backups stay private and bounded',()=>fixture(async(store,history,folder)=>{
 await store.write('save','data','layout',{items:[]},null);
 await store.write('save','user','slot-1',{one:1},null);await store.write('save','user','slot-2',{two:2},null);
 const initial=await store.initial();assert.deepEqual(initial.records.map(r=>r.kind+'/'+r.key),['data/layout','user/slot-1']);
 for(let i=0;i<20;i++){let r=await store.write('save','user','save-'+i,{i},null);await store.write('save','user','save-'+i,{i:i+1},r.revision);}
 assert.equal(fs.readdirSync(path.join(folder,'user')).filter(n=>n.endsWith('.bak')).length,16);
 assert.equal((await store.list('user')).length,22);assert.equal((await history.list()).length,1);
}));
test('paths, non JSON, oversized records and corrupt files are rejected without overwrite',()=>fixture(async(store,history,folder)=>{
 for(const key of ['../escape','CON','con','lpt1','a/b','A',''])assert.throws(()=>validateKey('data',key));
 assert.throws(()=>history.validatePath('user/slot-1.json'));assert.throws(()=>history.validatePath('storage/data/con.json'));
 for(const payload of [NaN,undefined,new Date(),{value:Infinity}])assert.throws(()=>validateJson(payload));
 const cycle={};cycle.x=cycle;assert.throws(()=>validateJson(cycle));
 await assert.rejects(store.write('save','user','large','x'.repeat(2*1024*1024),null),e=>e.code==='quota');
 fs.mkdirSync(path.join(folder,'user'),{recursive:true});const bad=path.join(folder,'user/bad.json');fs.writeFileSync(bad,'{broken');
 await assert.rejects(store.read('user','bad'),e=>e.code==='corrupt-record');assert.equal(fs.readFileSync(bad,'utf8'),'{broken');
}));
test('session rejects foreign/stale frames, unsupported fields and paths before IO',()=>{
 const replies=[],frame={contentWindow:{postMessage:(text)=>replies.push(JSON.parse(text))},setAttribute(){}};const session=new StorageSession(frame);session.launch('<html><head></head><body></body></html>');
 const request={channel:STORAGE_CHANNEL,sessionId:session.id,requestId:'request-1',action:'read',kind:'data',key:'layout'};
 const event={source:frame.contentWindow,data:JSON.stringify(request)};assert.equal(session.accept({...event,source:{}}),null);
 const accepted=session.accept(event);assert.ok(accepted);session.validate(request);session.reply(accepted,true,null);assert.equal(replies.length,1);
 assert.throws(()=>session.validate({...request,path:'../other'}));session.launch('<html></html>');assert.equal(session.accept(event),null);session.reply(accepted,true,null);assert.equal(replies.length,1);
});

test('hard session cutoff invalidates accepted requests and clears receipts without a game acknowledgement',()=>{
 const replies=[],frame={contentWindow:{postMessage:text=>replies.push(JSON.parse(text))},setAttribute(){}};
 const session=new StorageSession(frame);session.launch('<html></html>');session.setStatus(true,true);
 assert.deepEqual(replies.at(-1).status,{version:1,canSave:true,changesAtRisk:true});
 const request={channel:STORAGE_CHANNEL,sessionId:session.id,requestId:'old-save',action:'save',receipt:true,kind:'data',key:'layout',expectedRevision:null,payload:{x:1}};
 const context=session.accept({source:frame.contentWindow,data:JSON.stringify(request)});assert.equal(session.begin(context),true);
 const count=replies.length;session.end();session.reply(context,true,{revision:'late'});
 assert.equal(frame.srcdoc,'');assert.equal(session.id,null);assert.equal(session.receipts.size,0);assert.equal(replies.length,count);assert.equal(session.current(context),false);
});

test('session retains bounded uncertain mutation receipts, deduplicates and returns the committed outcome',()=>{
 const replies=[],frame={contentWindow:{postMessage:text=>replies.push(JSON.parse(text))},setAttribute(){}};
 const session=new StorageSession(frame);session.launch('<html></html>');
 const context=(id,action,fields={})=>session.accept({source:frame.contentWindow,data:JSON.stringify({channel:STORAGE_CHANNEL,sessionId:session.id,requestId:id,action,...fields})});
 const original=context('original','save',{kind:'data',key:'layout',payload:{x:1},expectedRevision:null,receipt:true});session.validate(original.request);
 assert.equal(session.begin(original),true);assert.equal(session.begin(original),false);
 assert.equal(session.begin(context('original','save',{receipt:true})),false);assert.equal(session.receipts.size,1);
 session.reply(original,true,{revision:'committed'});assert.equal(session.begin(original),false);assert.equal(replies.at(-1).requestId,'original');
 assert.equal(session.begin(context('original','save',{receipt:true})),false);assert.deepEqual(replies.at(-1).result,{revision:'committed'});
 session.acknowledge(context('ack','ack',{targetRequestId:'original'}));assert.equal(session.receipts.size,0);
 for(let i=0;i<32;i++)session.begin(context('pending-'+i,'save',{receipt:true}));
 assert.throws(()=>session.begin(context('overflow','save',{receipt:true})),e=>e.code==='busy');
 assert.equal(session.receipts.size,32);session.launch('<html></html>');assert.equal(session.receipts.size,0);
});
