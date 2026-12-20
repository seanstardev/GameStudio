import {test} from 'node:test';
import assert from 'node:assert/strict';
import {filesystem} from './memory-folder.mjs';
import {serializeBundle} from '../bundle.js';
import {historyRangeNames,redoRow} from '../history-range.js';

const paths=['project-manifest.json','host/bridge.js','host/shell.html','host/main.js','host/theme.css','host/utilities.css','a.js'];
const base=serializeBundle({format:'gamestudio.single-file/v1',gameUid:'uid_container',entries:paths.map((path,i)=>({uid:'uid_'+i,path,mediaType:'text/plain',lines:path.endsWith('.js')?['old','']:['']}))});
async function fixture(){
 const f=filesystem();await f.put('game.html',base);
 await f.store.importResponse({diffId:'diff-source',patch:'a.js\n<<<<<<< SEARCH\nold\n=======\nnew\n>>>>>>> REPLACE\n'});
 await f.store.commitAuthored('save','layout',{x:1},null,'editor');
 await f.store.commitAuthored('save','config',{speed:2},null,'data');
 const rows=await f.store.list();
 return {...f,rows,names:rows.map(row=>row.name),final:await f.text('game.html')};
}

test('inclusive mixed history range undoes newest-first and redoes original order under one boundary each',async()=>{
 const f=await fixture();let boundaries=0;f.store.beforeApply=async()=>{boundaries++;};
 assert.deepEqual(historyRangeNames(f.rows,'undo',f.names[0]),[f.names[0]]);
 assert.deepEqual(historyRangeNames(f.rows,'undo',f.names.at(-1)),f.names);
 assert.ok(Object.isFrozen(historyRangeNames(f.rows,'undo',f.names.at(-1))));
 assert.deepEqual(await f.store.changeRange('undo',f.names),{direction:'undo',completed:3,total:3});
 assert.equal(await f.text('game.html'),base);assert.equal(boundaries,1);
 const undone=await f.store.list();assert.ok(undone.every(row=>row.record.undo.state==='undone'));
 assert.deepEqual(historyRangeNames(undone,'redo',f.names[0]),[...f.names].reverse());
 assert.equal(redoRow(undone).name,f.names.at(-1));
 await f.store.changeRange('redo',[...f.names].reverse());
 assert.equal(await f.text('game.html'),f.final);assert.equal(boundaries,2);
 assert.ok((await f.store.list()).every(row=>row.record.undo.state==='applied'));
});

test('broken middle snapshot rejects the entire plan before unloading or any journal write',async()=>{
 const f=await fixture();let boundaries=0;f.store.beforeApply=async()=>{boundaries++;};
 const row=await f.store.read(f.names[1]);row.undo.after[0].node.base64=btoa('unrelated');
 await f.put('diffs/history/'+f.names[1],JSON.stringify(row));
 const prior=await Promise.all(f.names.map(name=>f.text('diffs/history/'+name)));
 await assert.rejects(f.store.changeRange('undo',f.names),/exact chain/);
 assert.equal(boundaries,0);assert.equal(await f.text('game.html'),f.final);
 assert.deepEqual(await Promise.all(f.names.map(name=>f.text('diffs/history/'+name))),prior);
});

test('stale selection and mismatched pending original cannot silently expand or partially undo',async()=>{
 const f=await fixture();let boundaries=0;f.store.beforeApply=async()=>{boundaries++;};
 await f.put('diffs/'+f.names.at(-1).replace('.json','.patch'),'changed download');
 await assert.rejects(f.store.changeRange('undo',f.names),/pending original/);
 assert.equal(boundaries,0);assert.equal(await f.text('game.html'),f.final);
 const other=await fixture();await other.store.commitAuthored('save','later',{x:2},null,'editor');
 const latest=await other.text('game.html');
 await assert.rejects(other.store.changeRange('undo',other.names),/range changed/);
 assert.equal(await other.text('game.html'),latest);
});

test('a failed middle restore stops, reports verified completed steps and retains individual recovery',async()=>{
 const f=await fixture();let writes=0;f.setFailure(name=>name==='game.html'&&++writes===2);
 await assert.rejects(f.store.changeRange('undo',f.names),error=>{
   assert.deepEqual(error.historyProgress,{direction:'undo',completed:1,total:3,failedName:f.names[1]});return true;
 });
 assert.equal((await f.store.read(f.names[0])).undo.state,'undone');
 assert.equal((await f.store.read(f.names[1])).undo.state,'undoing');
 assert.equal((await f.store.read(f.names[2])).undo.state,'applied');
 assert.deepEqual(historyRangeNames(await f.store.list(),'undo',f.names[2]),[]);
 f.setFailure(null);await f.store.undoLatest(f.names[1]);await f.store.changeRange('undo',[f.names[2]]);
 assert.equal(await f.text('game.html'),base);
});

test('external edits after preflight remain untouched and no first journal is admitted',async()=>{
 const f=await fixture(),external=f.final+'<!-- outside edit -->';
 f.store.beforeApply=async()=>{await f.put('game.html',external);};
 await assert.rejects(f.store.changeRange('undo',f.names),error=>{
   assert.equal(error.historyProgress.completed,0);assert.match(error.message,/later edits/);return true;
 });
 assert.equal(await f.text('game.html'),external);
 assert.ok((await f.store.list()).every(row=>row.record.undo.state==='applied'));
});

test('changed journal metadata between preflight and execution is detected before that step',async()=>{
 const f=await fixture();
 f.store.beforeApply=async()=>{const record=await f.store.read(f.names[1]);record.summary='External change';await f.put('diffs/history/'+f.names[1],JSON.stringify(record));};
 await assert.rejects(f.store.changeRange('undo',f.names),error=>{
   assert.equal(error.historyProgress.completed,1);assert.match(error.message,/record changed/);return true;
 });
 assert.equal((await f.store.read(f.names[1])).undo.state,'applied');
});

test('batch holds the store FIFO so authored writes cannot interleave between undo steps',async()=>{
 const f=await fixture();let enter,release;
 const entered=new Promise(resolve=>{enter=resolve;}),blocked=new Promise(resolve=>{release=resolve;});
 f.store.beforeApply=async()=>{enter();await blocked;};
 const batch=f.store.changeRange('undo',f.names);await entered;
 const later=f.store.commitAuthored('save','later',{ok:true},null,'editor');
 release();await batch;await later;
 assert.ok((await f.store.list()).filter(row=>f.names.includes(row.name)).every(row=>row.record.undo.state==='undone'));
 assert.deepEqual((await f.store.readAuthored('later')).payload,{ok:true});
});

test('redo ranges do not cross a replaced branch; duplicate or empty selections reject',async()=>{
 const f=await fixture();await f.store.changeRange('undo',f.names.slice(0,2));
 await f.store.commitAuthored('save','branch',{ok:true},null,'data');
 assert.deepEqual(historyRangeNames(await f.store.list(),'redo',f.names[0]),[]);
 await assert.rejects(f.store.changeRange('redo',[f.names[1],f.names[0]]),/range changed/);
 await assert.rejects(f.store.changeRange('undo',[]),/nonempty/);
 await assert.rejects(f.store.changeRange('undo',[f.names[0],f.names[0]]),/distinct/);
});
