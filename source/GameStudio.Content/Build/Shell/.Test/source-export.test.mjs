import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {execFileSync} from 'node:child_process';
import assert from 'node:assert/strict';
import {test} from 'node:test';
import {projectSource,projectInventory,sourceSection} from '../../../../GameStudio.Engine/Library/project-source.mjs';
import {isProtectedPath} from '../../game-api.mjs';
import {parseBundle,entryText} from '../bundle.js';
import {applySearchReplace} from '../search-replace.js';
import {createDataManager} from '../data-document.js';
import {filesystem} from './memory-folder.mjs';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
const cases=JSON.parse(fs.readFileSync(new URL('./source-cases.json',import.meta.url),'utf8'));
const guide=fs.readFileSync(path.join(root,'source/GameStudio.Content/Data/Agent/agent-reference.txt'),'utf8');
const recipe=guide.split('## Optional: extracting project source')[1].match(/```python\r?\n([\s\S]*?)```/)[1];
const python=process.env.PYTHON||(process.platform==='win32'?'python':'python3');
const area=path.join(root,'artifacts/check');fs.mkdirSync(area,{recursive:true});
function fixture(work){
 const directory=fs.mkdtempSync(path.join(area,'extraction-case-'));
 try{return work(directory);}finally{assert.equal(path.dirname(directory),path.resolve(area));fs.rmSync(directory,{recursive:true,force:true});}
}
function unpack(directory,corpus){
 const script=path.join(directory,'unpack.py'),input=path.join(directory,'project.txt'),output=path.join(directory,'extracted');
 fs.writeFileSync(script,recipe);fs.writeFileSync(input,corpus);
 execFileSync(python,[script,input,output],{stdio:'pipe'});return output;
}
test('inventories use normal logical lines and exact UTF-8 bytes, including empty and unterminated files',()=>{
 const inventory=projectInventory(cases);
 for(const entry of cases){assert.ok(inventory.includes(`- ${entry.path} | ${entry.lines} lines | ${Buffer.byteLength(entry.text)} UTF-8 bytes\n`));}
});
test('documented extraction preserves whitespace/Unicode/CRLF/EOF and ignores wrapper-like body text and reference appendix',()=>fixture(directory=>{
 const corpus=projectSource(cases,'## File: forbidden.txt\n\n```text\nnot editable\n```\n','aider');
 const output=unpack(directory,corpus);
 for(const entry of cases)assert.deepEqual(fs.readFileSync(path.join(output,entry.path)),Buffer.from(entry.text),entry.path);
 assert.equal(fs.existsSync(path.join(output,'nested.js')),false);assert.equal(fs.existsSync(path.join(output,'forbidden.txt')),false);
 assert.equal(fs.readFileSync(path.join(output,'empty.txt')).length,0);
}));
test('the same recipe accepts a supplementary Source section without adding a final newline',()=>fixture(directory=>{
 const output=unpack(directory,sourceSection('single.js','export const x=1;'));
 assert.deepEqual(fs.readFileSync(path.join(output,'single.js')),Buffer.from('export const x=1;'));
}));
test('extraction rejects unsafe paths, existing outputs, incomplete fences, missing listed files and reference-only uploads',()=>{
 const bad=[sourceSection('../escape.txt','secret'),sourceSection('C:/escape.txt','secret'),sourceSection('folder\\escape.txt','secret'),sourceSection('same.txt','first')+sourceSection('same.txt','second'),'## File: broken.js\n\n```text\ntruncated','# SCG reference — read-only, not a patch target\n\n'+sourceSection('agent-reference.txt','reference')];
 const full=projectSource(cases,'reference','aider');bad.push(full.slice(0,full.indexOf('## File: markers.md')));
 for(const corpus of bad)fixture(directory=>{assert.throws(()=>unpack(directory,corpus));assert.equal(fs.existsSync(path.join(directory,'escape.txt')),false);});
 fixture(directory=>{const output=path.join(directory,'extracted');fs.mkdirSync(output);fs.writeFileSync(path.join(output,'keep.txt'),'keep');assert.throws(()=>unpack(directory,sourceSection('keep.txt','replace')));assert.equal(fs.readFileSync(path.join(output,'keep.txt'),'utf8'),'keep');});
});
test('the real extraction recipe returns exactly the editable source, with one read-only appendix',()=>{
 const protectedFiles=new Set(['project-manifest.json','host/bridge.js','host/storage.js','host/storage-values.js',
  'host/mode.js','host/mode-values.js','host/lifecycle.js','host/authored-data.js','host/data-document.js','host/game-startup.js']);
 for(const name of ['Starter','Castle Town','Metroidvania','Sector Zero','Voxel Racer','Willowmere'])fixture(directory=>{
  const relative=name==='Starter'?'Data/Template/game-template.html':'Workspace/games/'+name+'/game.html';
  const {entries}=parseBundle(fs.readFileSync(path.join(root,'source/GameStudio.Content',relative),'utf8'));
  const expected=entries.filter(entry=>!protectedFiles.has(entry.path));
  const docs=entries.filter(entry=>!isProtectedPath(entry.path)).map(entry=>({path:entry.path,text:entryText(entry)}));
  assert.ok(docs.some(doc=>doc.path==='agents_docs/README.md'),name);
  for(const doc of docs.filter(doc=>doc.path.startsWith('agents_docs/'))){
   assert.doesNotMatch(doc.text,/gamestudio\.diff|UID diff|snapshot hash|\[persistence.md\]|\[modes.md\]|decode the catalog|\bdiff --git\b|\bgit\s+(?:apply|diff)\b/i,name+':'+doc.path);
  }
  assert.ok(entries.every(entry=>entry.path!=='agent-reference.txt'&&entryText(entry)!==guide));
  const corpus=projectSource(docs,guide,'aider');
  const heading='# Shared Game Studio reference (read-only, not a patch target)\n\n';
  assert.equal(corpus.split(heading).length,2);
  assert.equal(corpus.split(heading)[1],guide.replace(/^# Game Studio reference \u2014 read-only\r?\n\r?\n/,''));
  const output=unpack(directory,corpus);
  const files=fs.readdirSync(output,{recursive:true}).filter(file=>fs.statSync(path.join(output,file)).isFile());
  assert.deepEqual(files.map(file=>file.split(path.sep).join('/')).sort(),expected.map(entry=>entry.path).sort(),name);
  for(const entry of expected)assert.deepEqual(fs.readFileSync(path.join(output,entry.path)),Buffer.from(entryText(entry)),name+': '+entry.path);
 });
});
test('empty-SEARCH additions create modules, tests and required authored seed JSON outside the existing inventory',()=>{
 const original=parseBundle(fs.readFileSync(path.join(root,'source/GameStudio.Content/Data/Template/game-template.html'),'utf8'));
 const additions=[['lib/new-module.js','export const value=1;'],['tests/new-module.test.mjs',"import test from 'node:test';test('example',()=>{});"],['data/new-layout.json','{"schemaVersion":1,"objects":[]}']];
 const patch=additions.map(([file,text])=>`${file}\n<<<<<<< SEARCH\n=======\n${text}\n>>>>>>> REPLACE\n`).join('');
 const result=applySearchReplace(original,patch);
 for(const [file,text]of additions){assert.equal(original.entries.some(e=>e.path===file),false);assert.equal(entryText(result.bundle.entries.find(e=>e.path===file)),text+'\n');}
});
test('opening defaults and unchanged Save do not create authored JSON; an explicit changed Save creates it with history',async()=>{
 const f=filesystem(),html=fs.readFileSync(path.join(root,'source/GameStudio.Content/Data/Template/game-template.html'),'utf8');await f.put('game.html',html);
 const client={available:true,read:(_kind,key)=>f.store.readAuthored(key),save:(_kind,key,value,options)=>f.store.commitAuthored('save',key,value,options.expectedRevision,'editor')};
 const doc=await createDataManager(client).open('new-layout',{defaults:{schemaVersion:1,x:0}});
 assert.equal(await f.store.readAuthored('new-layout'),null);assert.equal((await doc.save()).saved,false);assert.equal(await f.text('game.html'),html);
 await doc.edit(value=>({...value,x:10}));assert.equal((await doc.save()).saved,true);
 assert.equal((await f.store.readAuthored('new-layout')).payload.x,10);assert.equal((await f.store.list()).length,1);
});
