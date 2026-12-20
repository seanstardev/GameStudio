import assert from 'node:assert/strict';
import {test} from 'node:test';
import {createDataManager} from '../data-document.js';

const deferred=()=>{let resolve,reject;const promise=new Promise((a,b)=>{resolve=a;reject=b;});return {promise,resolve,reject};};
const tick=()=>new Promise(resolve=>setImmediate(resolve));
async function fixture(){
 const holds=[],writes=[];let revision=0,delaySave=null,records=new Map();
 const storage={available:true,read:async(_,key)=>structuredClone(records.get(key)||null),
  save:async(_,key,payload,options)=>{
   writes.push({key,payload:structuredClone(payload),options});if(delaySave)await delaySave.promise;
   const old=records.get(key);if((old?.revision??null)!==options.expectedRevision)throw Object.assign(new Error('conflict'),{code:'revision-conflict'});
   const record={payload:structuredClone(payload),revision:'r'+(++revision)};records.set(key,record);return {revision:record.revision,record};
  }};
 const manager=createDataManager(storage),options={defaults:{schemaVersion:1,x:1},validate:p=>p.schemaVersion===1&&Number.isFinite(p.x)};
 const doc=await manager.open('layout',options);
 return {doc,manager,options,holds,writes,storage,records,delay:()=>delaySave=deferred()};
}
test('fresh open and no-op edits stay clean; save/reopen round trips owned authored JSON',async()=>{
 const f=await fixture();assert.equal(f.doc.state.dirty,false);assert.deepEqual(f.holds,[]);
 await f.doc.edit(p=>p);assert.deepEqual(f.holds,[]);assert.equal(f.doc.state.dirty,false);
 await f.doc.edit(p=>({...p,x:2}));const detached=f.doc.snapshot;detached.x=999;
 assert.equal(f.doc.snapshot.x,2);const saved=await f.doc.save();assert.equal(saved.saved,true);assert.equal(f.doc.state.dirty,false);assert.deepEqual(f.holds,[]);
 const restored=await createDataManager(f.storage).open('layout',f.options);assert.equal(restored.snapshot.x,2);
});
test('newer edits during a slow save retain their immutable snapshot, then save at the new revision',async()=>{
 const f=await fixture();await f.doc.edit(p=>({...p,x:2}));const delayed=f.delay(),save=f.doc.save();await tick();
 await f.doc.edit(p=>({...p,x:3}));assert.equal(f.writes[0].payload.x,2);delayed.resolve();
 assert.equal((await save).newerEdits,true);assert.equal(f.doc.state.dirty,true);assert.equal(f.holds.includes(false),false);
 await f.doc.save();assert.equal(f.writes[1].options.expectedRevision,'r1');assert.equal(f.records.get('layout').payload.x,3);assert.deepEqual(f.holds,[]);
});

test('Undo to the old baseline during a save remains dirty after that pending snapshot commits',async()=>{
 const f=await fixture();await f.doc.edit(p=>({...p,x:2}));const delayed=f.delay(),save=f.doc.save();await tick();
 await f.doc.edit(p=>({...p,x:1}));assert.equal(f.holds.includes(false),false);
 delayed.resolve();assert.equal((await save).newerEdits,true);assert.equal(f.doc.state.dirty,true);assert.equal(f.holds.includes(false),false);
 await f.doc.save();assert.equal(f.records.get('layout').payload.x,1);assert.deepEqual(f.holds,[]);
});
test('conflicting save discards unsaved edits and never advances revision ',async()=>{
 const f=await fixture();await f.doc.edit(p=>({...p,x:2}));f.records.set('layout',{revision:'external',payload:{schemaVersion:1,x:9}});
 await assert.rejects(f.doc.save(),e=>e.code==='revision-conflict');assert.equal(f.doc.state.dirty,false);assert.equal(f.doc.snapshot.x,1);assert.equal(f.doc.state.phase,'discarded');assert.equal(f.doc.state.revision,null);assert.equal(f.holds.includes(false),false);
});

test('an unconfirmed write retains newer edits and checks the stored version without repeating the write',async()=>{
 const f=await fixture();let writes=0;
 f.storage.save=async()=>{writes++;throw Object.assign(new Error('unconfirmed'),{code:'timeout'});};
 await f.doc.edit(p=>({...p,x:2}));await assert.rejects(f.doc.save(),{code:'unconfirmed'});
 assert.equal(f.doc.state.dirty,true);assert.equal(f.doc.snapshot.x,2);assert.equal(f.doc.state.phase,'unconfirmed');
 await assert.rejects(f.doc.discard(),{code:'unconfirmed'});
 await f.doc.edit(p=>({...p,x:3}));
 f.records.set('layout',{revision:'r2',payload:{schemaVersion:1,x:4}});
 await assert.rejects(f.doc.save(),{code:'unconfirmed'});
 f.records.set('layout',{revision:'r3',payload:{schemaVersion:1,x:2}});
 assert.deepEqual(await f.doc.save(),{saved:true,newerEdits:true,revision:'r3'});
 assert.equal(f.doc.committed.x,2);assert.equal(f.doc.snapshot.x,3);assert.equal(writes,1);
});

test('cancel restores confirmed data, not an aliased or runtime-mutated snapshot',async()=>{
 const f=await fixture();await f.doc.edit(p=>({...p,x:2}));await f.doc.save();await f.doc.edit(p=>({...p,x:3}));
 let applied;await f.doc.discard(p=>{applied=p;p.x=99;});assert.equal(applied.x,99);assert.equal(f.doc.snapshot.x,2);assert.deepEqual(f.holds,[]);
});
test('invalid loaded schema is not overwritten; duplicate owners and invalid callback results are rejected',async()=>{
 const f=await fixture();await assert.rejects(f.manager.open('layout',f.options),e=>e.code==='already-open');
 f.records.set('bad',{revision:'r0',payload:{schemaVersion:99}});await assert.rejects(f.manager.open('bad',f.options),e=>e.code==='invalid-payload');assert.equal(f.writes.length,0);
 await assert.rejects(f.doc.edit(()=>undefined),e=>e.code==='invalid-payload');assert.equal(f.doc.state.dirty,true);
 await assert.rejects(f.doc.save(),e=>e.code==='invalid-payload');assert.equal(f.writes.length,0);await f.doc.discard();assert.equal(f.doc.state.dirty,false);
});
test('standalone editing is honest about unavailable saving; presentation callbacks cannot invalidate a commit',async()=>{
 const f=await fixture();f.storage.available=false;await f.doc.edit(p=>({...p,x:2}));await assert.rejects(f.doc.save(),e=>e.code==='unavailable');assert.equal(f.doc.state.dirty,false);assert.equal(f.doc.snapshot.x,1);
 const good=await fixture();good.doc.subscribe(()=>{throw new Error('broken UI');});await good.doc.edit(p=>({...p,x:2}));await good.doc.save();assert.equal(good.doc.state.dirty,false);assert.equal(good.records.get('layout').payload.x,2);
});
