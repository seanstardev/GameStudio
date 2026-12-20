import {readFileSync} from 'node:fs';
import assert from 'node:assert/strict';
import test from 'node:test';
import {explicitSourceSection,projectSource,sourceSection,projectInventory,projectParts,exportSource} from '../../Library/project-source.mjs';

test('Explicit preserves literal escape sequences, edge whitespace and mixed endings',()=>{
 const text='  \\u00b7\t\r\n\n\u000b🌲';
 const section=explicitSourceSection('script.js',text);
 assert.ok(section.includes('["\\r\\n","\\n","\\u000B",""]'));
 assert.ok(section.includes('"\\u0020\\u0020\\\\u00b7\\t"'));
 assert.deepEqual(JSON.parse(section.split('```')[1].slice(4)),['  \\u00b7\t','','','🌲']);
});

test('Project source counts original UTF-8, orders paths and protects embedded fences',()=>{
 const docs=[{path:'z.js',text:'🌲\n'},{path:'a.md',text:'```'}];
 assert.equal(projectInventory(docs),'- z.js | 1 lines | 5 UTF-8 bytes\n- a.md | 1 lines | 3 UTF-8 bytes\n');
 assert.equal(sourceSection('a.md','```'),'## File: a.md\n\n````text\n```\n````\n');
 const text=projectSource(docs,'reference','v4a');
 assert.ok(text.indexOf('## File: a.md')<text.indexOf('## File: z.js'));
 assert.ok(text.endsWith('reference'));
 assert.equal(text,projectSource(docs,'reference','aider'));
 assert.throws(()=>projectSource(docs,'reference','unknown'));
});

test('Bridge and Explorer share multipart boundaries, names and index-only flags',()=>{
 const uploadSet='0123456789abcdef0123456789abcdef';
 const documents=Array.from({length:45},(_,i)=>({path:'scripts/'+i+'.js',text:'let x = 1;\n'}));
 const reference='🍃'.repeat(1400);
 const request={documents,reference,uploadSet,action:'parts',explicitLines:true,maxBytes:4096};
 const parts=exportSource(request);
 assert.deepEqual(parts,projectParts(documents,reference,'aider-explicit',4096,uploadSet));
 assert.ok(parts[0].readOnly);
 assert.ok(parts.length>2);
 assert.ok(parts.at(-1).text.includes(reference));
 assert.ok(parts.at(-1).text.includes('## File: agent-reference.txt\n\n```text'));
 for(const [i,part] of parts.entries()){
  assert.ok(part.text.includes('Part: '+part.filename+'\nUpload set: '+uploadSet));
  assert.ok(part.filename.endsWith(String(i+1).padStart(4,'0')+'-of-'+String(parts.length).padStart(4,'0')+'.txt'));
 }
 assert.throws(()=>exportSource({...request,maxBytes:4095}));
 assert.throws(()=>exportSource({...request,uploadSet:'invalid'}));
});

test('one read-only boundary for inline reference, separate reference still complete',()=>{
 const reference=readFileSync(new URL('../../../GameStudio.Content/Data/Agent/agent-reference.txt',import.meta.url),'utf8');
 const title='# Game Studio reference \u2014 read-only';
 const boundary='# Shared Game Studio reference (read-only, not a patch target)\n\n';
 const documents=[{path:'game/main.js',text:'export const x=1;'}];
 for(const format of ['aider','v4a','aider-explicit']){
  for(const eol of ['\n','\r\n']){
   const original=reference.replace(/\r?\n/g,eol);
   const prefix=title+eol+eol;
   assert.ok(original.startsWith(prefix));
   const before=projectSource(documents,'',format);
   assert.ok(before.endsWith(boundary));
   assert.equal(projectSource(documents,original,format),before+original.slice(prefix.length));
   const custom=title+' (custom)'+eol+eol+original;
   assert.equal(projectSource(documents,custom,format),before+custom);
  }
 }
 const separate=exportSource({action:'prepare',documents,reference}).referenceSection;
 assert.ok(separate.endsWith(sourceSection('agent-reference.txt',reference)));
});
