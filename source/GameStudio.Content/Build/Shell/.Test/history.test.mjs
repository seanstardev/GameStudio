import {test} from 'node:test';
import assert from 'node:assert/strict';
import {filesystem} from './memory-folder.mjs';
import {serializeBundle,parseBundle,entryText} from '../bundle.js';

const paths=['project-manifest.json','host/bridge.js','host/shell.html','host/main.js','host/theme.css','host/utilities.css','a.js','b.js'];
const base=serializeBundle({format:'gamestudio.single-file/v1',gameUid:'uid_container',entries:paths.map((path,i)=>({uid:'uid_'+i,path,mediaType:'text/plain',lines:path.endsWith('.js')?['top','old','bottom','']:['']}))});
const patch=(path,value)=>`${path}\n<<<<<<< SEARCH\ntop\nold\nbottom\n=======\ntop\n${value}\nbottom\n>>>>>>> REPLACE\n`;
const response=(id,path,value)=>({diffId:'diff-'+id,patch:patch(path,value),summary:id});
async function fixture(){const f=filesystem();await f.put('game.html',base);return f;}
async function value(f,path){return entryText(parseBundle(await f.text('game.html')).entries.find(e=>e.path===path));}

test('history uses optional summaries and summary wording cannot replay edits after Undo',async()=>{
 const f=await fixture(),body=patch('a.js','changed'),summary='Make scene props movable.';
 const text=body+'GAMESTUDIO_DIFF_SUMMARY: '+summary+'\n',name='diff-binding.patch';
 await f.put('diffs/'+name,text);assert.equal(await f.store.importInbox({name,text}),true);
 const row=(await f.store.list())[0];assert.equal(row.record.summary,summary);
 assert.equal(row.record.undo.sourceText,text);
 await f.store.undoLatest(row.name);assert.equal(await f.text('game.html'),base);
 for(const trailer of ['', 'GAMESTUDIO_DIFF_SUMMARY: Different wording.\n', 'GAMESTUDIO_DIFF_SUMMARY:\n']){
  const replay=body+trailer;await f.put('diffs/'+name,replay);
  assert.equal(await f.store.importInbox({name,text:replay}),false);
  assert.equal(await f.text('game.html'),base);assert.equal((await f.store.list()).length,1);
 }
 await f.store.redoLatest(row.name);assert.equal((await f.store.list())[0].record.summary,summary);
 assert.equal(await value(f,'a.js'),'top\nchanged\nbottom\n');
 const plain=await fixture();await plain.store.importResponse(response('plain','a.js','plain'));
 assert.equal((await plain.store.list())[0].record.summary,'Source update');
 const direct=await fixture();await direct.store.importResponse({diffId:'diff-direct',patch:text,summary:'Ignored transport default'});
 assert.equal((await direct.store.list())[0].record.summary,summary);
});
test('independent concurrent patches commit in order and exact Undo/Redo preserves corpus',async()=>{
 const f=await fixture(),a=response('graphics','a.js','graphics'),b=response('actor','b.js','actor');
 const result=await Promise.allSettled([f.store.importResponse(a),f.store.importResponse(b)]);
 assert.deepEqual(result.map(x=>x.status),['fulfilled','fulfilled']);
 const both=await f.text('game.html');
 assert.equal(await value(f,'a.js'),'top\ngraphics\nbottom\n');
 assert.equal(await value(f,'b.js'),'top\nactor\nbottom\n');
 await f.store.undoLatest('diff-actor.json');assert.equal(await value(f,'b.js'),'top\nold\nbottom\n');
 await f.store.undoLatest('diff-graphics.json');assert.equal(await f.text('game.html'),base);
 await f.store.redoLatest('diff-graphics.json');await f.store.redoLatest('diff-actor.json');assert.equal(await f.text('game.html'),both);
 assert.ok((await f.text('source/project.txt')).includes('actor'));
});
test('conflicting middle patch fails without blocking independent bookends',async()=>{
 const f=await fixture();
 const result=await Promise.allSettled([f.store.importResponse(response('first','a.js','first')),f.store.importResponse(response('conflict','a.js','second')),f.store.importResponse(response('last','b.js','last'))]);
 assert.deepEqual(result.map(x=>x.status),['fulfilled','rejected','fulfilled']);assert.equal((await f.store.list()).length,2);
 assert.equal(await f.text('diffs/diff-conflict.patch'),null);
});
test('data saves during an outstanding source task do not invalidate unrelated patches',async()=>{
 const f=await fixture();await f.store.commitAuthored('save','layout',{x:1},null,'editor');
 await f.store.importResponse(response('source','a.js','source'));
 const rows=await f.store.list();assert.equal(rows.length,2);assert.equal(rows[1].record.historyKind,'editor');
 assert.equal(await value(f,'data/layout.json'),'{\n  "x": 1\n}\n');
});
test('same document accepts non-overlapping changes from concurrent agent requests',async()=>{
 const f=await fixture();const a={diffId:'diff-top',patch:'a.js\n<<<<<<< SEARCH\ntop\nold\n=======\nTOP\nold\n>>>>>>> REPLACE\n'};
 const b={diffId:'diff-bottom',patch:'a.js\n<<<<<<< SEARCH\nold\nbottom\n=======\nold\nBOTTOM\n>>>>>>> REPLACE\n'};
 await f.store.importResponse(a);await f.store.importResponse(b);assert.equal(await value(f,'a.js'),'TOP\nold\nBOTTOM\n');
});
test('duplicate exact delivery does not reapply; different same-ID content rejects',async()=>{
 const f=await fixture(),diff=response('once','a.js','first');await f.store.importResponse(diff);await f.store.importResponse(diff);
 assert.equal((await f.store.list()).length,1);await assert.rejects(()=>f.store.importResponse({...diff,patch:patch('a.js','other')}),/different/);
});

test('duplicate delivery after Undo leaves source undone and preserves Redo',async()=>{
 const f=await fixture(),diff=response('undo-replay','a.js','first');await f.store.importResponse(diff);
 await f.store.undoLatest('diff-undo-replay.json');const before=await f.text('game.html');
 assert.match(await f.store.importResponse(diff),/Already received/);
 assert.equal(await f.text('game.html'),before);assert.equal((await f.store.list())[0].record.undo.state,'undone');
 await f.store.redoLatest('diff-undo-replay.json');assert.equal(await value(f,'a.js'),'top\nfirst\nbottom\n');
});

test('manual downloads reuse their stable filename but receive distinct content-derived history IDs',async()=>{
 const f=await fixture(),name='diff-binding.patch',a=patch('a.js','first'),b=patch('b.js','second');
 await f.put('diffs/'+name,a);assert.equal(await f.store.importInbox({name,text:a}),true);
 const first=(await f.store.list())[0].name;assert.match(first,/^diff-[a-f0-9]{64}\.json$/);assert.equal(await f.text('diffs/'+name),null);
 await f.put('diffs/'+name,b);assert.equal(await f.store.importInbox({name,text:b}),true);
 const latest=(await f.store.list())[0].name;assert.notEqual(latest,first);
 await f.store.undoLatest(latest);await f.store.undoLatest(first);assert.equal(await f.text('game.html'),base);
 const replay=a.replaceAll('\n','\r\n')+'\r\n';await f.put('diffs/'+name,replay);
 assert.equal(await f.store.importInbox({name,text:replay}),false);assert.equal(await f.text('game.html'),base);
 assert.equal(await f.text('diffs/'+name),null);assert.equal((await f.store.list()).length,2);
 await f.store.redoLatest(first);assert.equal(await value(f,'a.js'),'top\nfirst\nbottom\n');
});
test('failed source write leaves recoverable journal and Undo restores original',async()=>{
 const f=await fixture();f.setFailure(name=>name==='game.html');
 await assert.rejects(()=>f.store.importResponse(response('broken','a.js','changed')),/Injected/);
 const rows=await f.store.list();assert.equal(rows[0].record.undo.state,'applying');
 f.setFailure(null);await f.store.undoLatest(rows[0].name);assert.equal(await f.text('game.html'),base);
 assert.equal(await f.text('diffs/diff-broken.patch'),null);
});
test('current-file race guard prevents overwrite after journal admission',async()=>{
 const f=await fixture();f.store.beforeApply=async()=>{await f.put('game.html',base+'<!-- external -->');};
 await assert.rejects(()=>f.store.importResponse(response('race','a.js','changed')),/Files changed/);
 assert.equal(await f.text('game.html'),base+'<!-- external -->');
});
test('complete multi-document patch rejects atomically when one target mismatches',async()=>{
 const f=await fixture(),before=await f.text('game.html');
 await assert.rejects(()=>f.store.importResponse({diffId:'diff-multi',patch:patch('a.js','changed')+patch('missing.js','bad')}));
 assert.equal(await f.text('game.html'),before);assert.equal((await f.store.list()).length,0);
});
