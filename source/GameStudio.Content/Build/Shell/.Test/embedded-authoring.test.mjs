import {test} from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {webcrypto,createHash} from 'node:crypto';
import {parseBundle,entryText} from '../bundle.js';
import {nodeFolder} from '../node-folder.mjs';
import {DiffHistoryStore} from '../diff-history-store.js';
import {StorageStore} from '../storage-store.js';
import {createDataManager} from '../data-document.js';
import {authoredRecord} from '../authored-data.js';
globalThis.crypto??=webcrypto;
const base=fs.readFileSync(new URL('../../../Data/Template/game-template.html',import.meta.url),'utf8');
const digest=text=>createHash('sha256').update(text).digest('hex');
async function fixture(work){
 const directory=fs.mkdtempSync(path.join(os.tmpdir(),'gs-embedded-'));
 try{
  fs.writeFileSync(path.join(directory,'game.html'),base);let transitions=0;
  const history=new DiffHistoryStore(nodeFolder(directory),'game.html',async()=>{transitions++;});
  const storage=new StorageStore(nodeFolder(directory),history);
  const client={available:true,read:storage.read.bind(storage),save:(kind,key,payload,o)=>storage.write('save',kind,key,payload,o.expectedRevision,o.historyKind)};
  await work({directory,history,storage,client,html:()=>fs.readFileSync(path.join(directory,'game.html'),'utf8'),transitions:()=>transitions});
 }finally{assert.ok(path.basename(directory).startsWith('gs-embedded-'));fs.rmSync(directory,{recursive:true});}
}
const options={defaults:{schemaVersion:1,x:1},validate:p=>p.schemaVersion===1&&Number.isFinite(p.x)};
function sourceDiff(html,id,p,content){
 const before=entryText(parseBundle(html).entries.find(e=>e.path===p));
 const framed=text=>text.endsWith('\n')?text:text+'\n';
 return {diffId:'diff-'+id,summary:id,patch:p+'\n<<<<<<< SEARCH\n'+(before?framed(before):'')+'=======\n'+(content?framed(content):'')+'>>>>>>> REPLACE\n'};
}
test('actual helper Save embeds full authored JSON, keeps runtime alive, reopens and ships in the HTML',()=>fixture(async f=>{
 const doc=await createDataManager(f.client).open('layout',options);await doc.edit(p=>({...p,x:7}));await doc.save();
 assert.equal(f.transitions(),0);assert.equal(fs.existsSync(path.join(f.directory,'storage/data')),false);
 const exported=f.html(),record=await authoredRecord(parseBundle(exported).entries,'layout');assert.equal(record.payload.x,7);
 assert.equal((await createDataManager(f.client).open('layout',options)).snapshot.x,7);
 const rows=await f.history.list();assert.equal(rows.length,1);assert.equal(rows[0].record.historyKind,'data');
 await f.history.undoLatest(rows[0].name);assert.equal(f.html(),base);assert.equal(f.transitions(),1);
 await f.history.redoLatest(rows[0].name);assert.equal(f.html(),exported);assert.equal(f.transitions(),2);
}));
test('Cancel and no-op Save create no commits; duplicate saves do not reload',()=>fixture(async f=>{
 const doc=await createDataManager(f.client).open('layout',options);await doc.save();await doc.edit(p=>({...p,x:3}));await doc.discard();await doc.save();
 assert.equal(f.html(),base);assert.equal((await f.history.list()).length,0);
 const first=await f.storage.write('save','data','layout',{x:4},null);const same=await f.storage.write('save','data','layout',{x:4},first.revision);
 assert.equal(same.saved,false);assert.equal((await f.history.list()).length,1);assert.equal(f.transitions(),0);
}));
test('FIFO accepts bookend saves around a rejected stale save',()=>fixture(async f=>{
 const jobs=[f.history.commitAuthored('save','a',{v:1},null),f.history.commitAuthored('save','a',{v:2},null),f.history.commitAuthored('save','c',{v:3},null)];
 const result=await Promise.allSettled(jobs);assert.deepEqual(result.map(x=>x.status),['fulfilled','rejected','fulfilled']);assert.equal(result[1].reason.code,'revision-conflict');
 assert.equal((await f.history.list()).length,2);assert.equal((await f.storage.read('data','a')).payload.v,1);assert.equal((await f.storage.read('data','c')).payload.v,3);
}));
test('mixed source/editor/data commits undo and redo one complete version at a time',()=>fixture(async f=>{
 const original=f.html(),code=entryText(parseBundle(original).entries.find(e=>e.path==='host/main.js'));
 await f.history.importResponse(sourceDiff(original,'engine','host/main.js',code+'\n// engine change'));
 const engine=f.html();await f.history.commitAuthored('save','layout',{x:2},null,'editor');const editor=f.html();
 await f.history.commitAuthored('save','config',{schemaVersion:2},null,'data');const data=f.html();
 const rows=await f.history.list();assert.deepEqual(rows.map(r=>r.record.historyKind??'regular'),['data','editor','regular']);
 for(const expected of [editor,engine,original]){await f.history.undoLatest((await f.history.latest()).name);assert.equal(f.html(),expected);}
 for(const expected of [engine,editor,data]){await f.history.redoLatest((await f.history.redoCandidate()).name);assert.equal(f.html(),expected);}
}));
test('AI changes invalidate document revisions; unrelated responses can follow a collision',()=>fixture(async f=>{
 const created=await f.history.commitAuthored('save','layout',{schemaVersion:1},null);const original=f.html();
 const change=sourceDiff(original,'schema','data/layout.json','{"schemaVersion":2}');
 const conflict=sourceDiff(original,'collision','data/layout.json','{"schemaVersion":3}');
 const code=entryText(parseBundle(original).entries.find(e=>e.path==='host/main.js'));
 const independent=sourceDiff(original,'independent','host/main.js',code+'\n// unrelated');
 const result=await Promise.allSettled([f.history.importResponse(change),f.history.importResponse(conflict),f.history.importResponse(independent)]);
 assert.deepEqual(result.map(x=>x.status),['fulfilled','rejected','fulfilled']);
 await assert.rejects(f.history.commitAuthored('save','layout',{schemaVersion:1},created.revision),e=>e.code==='revision-conflict');
 assert.equal((await f.storage.read('data','layout')).payload.schemaVersion,2);assert.equal((await f.history.list()).length,3);
}));
test('delete and recreate use a new UID; stale revisions cannot overwrite a recreated document',()=>fixture(async f=>{
 const a=await f.history.commitAuthored('save','layout',{x:1},null);await f.history.commitAuthored('delete','layout',undefined,a.revision);
 const b=await f.history.commitAuthored('save','layout',{x:1},null);assert.notEqual(a.revision,b.revision);
 await assert.rejects(f.history.commitAuthored('save','layout',{x:2},a.revision),e=>e.code==='revision-conflict');
}));
test('write failure preserves exact HTML, leaves recovery journal and blocks later mutations until Undo',()=>fixture(async f=>{
 const restore=f.history.restore.bind(f.history);f.history.restore=async()=>{throw Error('disk unavailable');};
 await assert.rejects(f.history.commitAuthored('save','layout',{x:3},null),/disk unavailable/);assert.equal(f.html(),base);
 await assert.rejects(f.history.commitAuthored('save','other',{x:4},null),e=>e.code==='busy');
 await assert.rejects(f.history.clearHistory(),/Recover/);
 f.history.restore=restore;await f.history.undoLatest((await f.history.latest()).name);
 await f.history.commitAuthored('save','other',{x:4},null);assert.equal((await f.storage.read('data','other')).payload.x,4);
}));
test('late external file changes are caught by the guarded atomic writer',()=>fixture(async f=>{
 const restore=f.history.restore.bind(f.history);
 f.history.restore=async(...args)=>{
  fs.appendFileSync(path.join(f.directory,'game.html'),'\n<!-- external edit -->');
  return restore(...args);
 };
 await assert.rejects(f.history.commitAuthored('save','layout',{x:3},null),/changed before restore/);
 assert.ok(f.html().endsWith('<!-- external edit -->'));assert.equal((await f.history.latest()).record.undo.state,'applying');
 await assert.rejects(f.history.undoLatest((await f.history.latest()).name),/later edits/);
}));
test('interrupted final journal write recovers the fully committed HTML without losing private player saves',()=>fixture(async f=>{
 await f.storage.write('save','user','slot-1',{level:9},null);
 const write=f.history.write.bind(f.history);let calls=0;f.history.write=async(...args)=>{if(++calls===2)throw Error('journal unavailable');return write(...args);};
 await assert.rejects(f.history.commitAuthored('save','layout',{x:3},null),/journal unavailable/);assert.equal((await f.storage.read('data','layout')).payload.x,3);
 f.history.write=write;await f.history.undoLatest((await f.history.latest()).name);assert.equal(f.html(),base);assert.equal((await f.storage.read('user','slot-1')).payload.level,9);
}));
test('invalid JSON/schema/quota cannot overwrite committed authored data',()=>fixture(async f=>{
 await assert.rejects(f.history.commitAuthored('save','layout',{x:Infinity},null));
 await assert.rejects(f.history.commitAuthored('save','layout',{x:'x'.repeat(2*1024*1024)},null),e=>e.code==='quota');
 assert.equal((await f.history.list()).length,0);assert.equal(f.html(),base);
}));
