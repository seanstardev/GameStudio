import {test} from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import {applyV4a,parseV4a,applyV4aText} from '../v4a.js';
import {validateReturnDiff} from '../return-contract.js';
import {patchMetadata} from '../search-replace.js';
import {serializeBundle,parseBundle,entryText} from '../bundle.js';
import {filesystem} from './memory-folder.mjs';

const wrap=body=>'*** Begin Patch\n'+body+'*** End Patch\n';
const update=(before,after,path='x.js')=>wrap('*** Update File: '+path+'\n@@\n-'+before+'\n+'+after+'\n');
function fixture(){
 const paths=['project-manifest.json','host/bridge.js','host/shell.html','host/main.js','host/theme.css','host/utilities.css','x.js'];
 return parseBundle(serializeBundle({format:'gamestudio.single-file/v1',gameUid:'uid_container',projectName:'Test',entries:paths.map((path,i)=>({uid:'uid_'+i,path,mediaType:'text/plain',lines:path==='x.js'?['a','b','c','']:['']}))}));
}
const content=(b,path='x.js')=>entryText(b.entries.find(e=>e.path===path));
const text=(source,patch)=>applyV4aText(source,parseV4a(patch)[0]);

test('V4A literal context and sequential hunks retain unique exact matching',()=>{
 assert.equal(content(applyV4a(fixture(),update('b','B')).bundle),'a\nB\nc\n');
 assert.equal(text('a\nb\nc\n',wrap('*** Update File: x.js\n@@\n a\n-b\n+B\n@@\n-c\n+C\n')),'a\nB\nC\n');
 assert.throws(()=>text('b\nb\n',update('b','B')),/more than once/);
 assert.throws(()=>text(' b\n',update('b','B')),/does not match/);
 assert.throws(()=>text('B\n',update('b','B')),/does not match/);
});
test('V4A exact anchors and EOF contexts disambiguate without fuzzy matching',()=>{
 assert.equal(text('first\nb\nlast\nb\n',wrap('*** Update File: x.js\n@@ last\n-b\n+B\n*** End of File\n')),'first\nb\nlast\nB\n');
 assert.throws(()=>text('last\nb\nextra\n',wrap('*** Update File: x.js\n@@ last\n-b\n+B\n*** End of File\n')),/does not match/);
 assert.throws(()=>text('last\nlast\nb\n',wrap('*** Update File: x.js\n@@ last\n-b\n+B\n')),/anchor/);
 assert.equal(text('a\n',wrap('*** Update File: x.js\n@@\n+tail\n')),'a\ntail\n');
});
test('V4A additions, empty documents, deletion and moves use the existing bundle protections',()=>{
 const added=applyV4a(fixture(),wrap('*** Add File: source/new.js\n+export const x=1;\n*** Add File: empty.txt\n'));
 assert.equal(content(added.bundle,'source/new.js'),'export const x=1;\n');assert.equal(content(added.bundle,'empty.txt'),'');
 const moved=applyV4a(fixture(),wrap('*** Update File: x.js\n*** Move to: moved.js\n@@\n-b\n+B\n')).bundle;
 assert.equal(content(moved,'moved.js'),'a\nB\nc\n');assert.equal(moved.entries.find(e=>e.path==='moved.js').uid,'uid_6');
 assert.equal(applyV4a(fixture(),wrap('*** Delete File: x.js\n')).bundle.entries.some(e=>e.path==='x.js'),false);
 assert.throws(()=>applyV4a(fixture(),wrap('*** Add File: X.js\n+bad\n')),/already exists/);
 assert.throws(()=>applyV4a(fixture(),wrap('*** Delete File: missing.js\n')),/does not exist/);
 assert.throws(()=>applyV4a(fixture(),wrap('*** Delete File: host/main.js\n')));
});
test('V4A CRLF, whitespace, blank lines, missing final newline and literal prefixes are preserved',()=>{
 assert.equal(text('a\r\nb\r\nc',update('b','B')),'a\r\nB\r\nc');
 assert.equal(text('b',update('b','B')),'B');
 assert.equal(text('a\n\nb\n',wrap('*** Update File: x.js\n@@\n a\n \n-b\n+B\n')),'a\n\nB\n');
 assert.equal(text('-old\n',update('-old','+new')),'+new\n');
});
test('V4A malformed, unsafe, ambiguous and mixed patches reject atomically with coordinates',()=>{
 const b=fixture(),saved=JSON.stringify(b);
 for(const patch of [update('b','B').replace('*** End Patch',''),wrap('*** Update File: x.js\n@@ -1,1 +1,1 @@\n-b\n+B\n'),wrap('*** Add File: ../escape.js\n+bad\n'),wrap('*** Add File: x.js\nbad\n'),wrap('*** Update File: x.js\n@@\n\n-b\n+B\n'),wrap('*** Update File: x.js\n@@\n-b\n+B\n*** Delete File: missing.js\n')])assert.throws(()=>applyV4a(b,patch));
 assert.equal(JSON.stringify(b),saved);
 assert.throws(()=>parseV4a(wrap('*** Update File: x.js\n@@\nwrong\n')),e=>e.diffDiagnostic.path==='x.js'&&e.diffDiagnostic.responseLine>0);
 assert.throws(()=>parseV4a('x'.repeat(2097153)),/limit/);
 assert.throws(()=>parseV4a(wrap('*** Update File: x.js\n'+('@@\n-a\n+A\n').repeat(3000)+'*** Update File: other.js\n'+('@@\n-b\n+B\n').repeat(1097))),/Too many hunks/);
 assert.throws(()=>applyV4a(b,update('b','b')),/no change/);
});
test('V4A permits bare formatting separators without changing exact source context',()=>{
 const patch=wrap('\n*** Add File: new.txt\n+new\n\n\n*** Delete File: new.txt\n\n*** Update File: x.js\n\n@@\n-b\n+B\n\n@@\n-c\n+C\n\n*** End of File\n\n');
 assert.equal(content(applyV4a(fixture(),patch).bundle),'a\nB\nC\n');
 assert.equal(text('a\n\nb\n',wrap('*** Update File: x.js\n@@\n a\n\n-b\n+B\n')),'a\n\nB\n');
 assert.throws(()=>text('a\n \nb\n',wrap('*** Update File: x.js\n@@\n a\n\n-b\n+B\n')),/does not match/);
 assert.throws(()=>text('a\nb\n',wrap('*** Update File: x.js\n@@\n a\n \n-b\n+B\n')),/does not match/);
 assert.equal(text('a\nb\n',wrap('*** Update File: x.js\n@@\n a\n-b\n+B\n+\n\n')),'a\nB\n\n');
 assert.throws(()=>parseV4a(wrap('*** Add File: new.txt\n\n+data\n')),/must start with/);
 assert.throws(()=>parseV4a(wrap('*** Update File: x.js\n@@\n-b\n+B\n \nprose\n')),/leading space/);
});
test('V4A reports the actual offending body line after blank separators',()=>{
 const broken=wrap('\n*** Update File: x.js\n\n@@\n-b\n+B\n\n@@\nnot-prefixed\n');
 assert.throws(()=>parseV4a(broken),error=>error.diffDiagnostic.responseLine===10&&error.diffDiagnostic.path==='x.js'&&error.diffDiagnostic.block===1);
 const badHeader=wrap('\n*** Update File: x.js\n\n@@ -1 +1 @@\n-b\n+B\n');
 assert.throws(()=>parseV4a(badHeader),error=>error.diffDiagnostic.responseLine===5);
 assert.throws(()=>parseV4a(update('b','B')+'Summary: prose\n'),error=>/ordinary prose such as Summary:/.test(error.message)&&error.diffDiagnostic.responseLine===7);
});
test('V4A ending errors distinguish missing marker from trailing text and locate the offending line',()=>{
 const patch=update('b','B');
 assert.throws(()=>parseV4a(patch.replace('*** End Patch\n','')),error=>
  /Missing \*\*\* End Patch after the file edits/.test(error.message)&&
  /before GAMESTUDIO_DIFF_END \(inside the outer routing markers\)/.test(error.message)&&error.diffDiagnostic.responseLine===5);
 assert.throws(()=>parseV4a(patch+'\nSummary: description\nMore prose\n'),error=>
  /Unexpected text after \*\*\* End Patch/.test(error.message)&&
  !/Missing/.test(error.message)&&error.diffDiagnostic.responseLine===8);
 const labeled=patch+'GAMESTUDIO_DIFF_SUMMARY: Update the player.\n';
 assert.equal(applyV4a(fixture(),labeled).summary,'Update the player.');
 assert.equal(content(applyV4a(fixture(),labeled).bundle),'a\nB\nc\n');
});

test('both self-identifying formats stay accepted regardless of the outgoing default',()=>{
 const aider='x.js\n<<<<<<< SEARCH\nb\n=======\nB\n>>>>>>> REPLACE\n';
 for(const patch of [aider,update('b','B')])assert.equal(content(validateReturnDiff(fixture(),{diffId:'diff-test',patch}).bundle),'a\nB\nc\n');
 assert.throws(()=>validateReturnDiff(fixture(),{diffId:'diff-test',patch:wrap(aider)}));
});
test('V4A optional history label never changes edits and cannot strip source content',()=>{
 const patch=update('b','B'),withLabel=patch+'GAMESTUDIO_DIFF_SUMMARY: Update the player.\n';
 assert.equal(patchMetadata(withLabel).patch.trimEnd(),patch.trimEnd());assert.equal(applyV4a(fixture(),withLabel).summary,'Update the player.');
 assert.equal(applyV4a(fixture(),patch+'GAMESTUDIO_DIFF_SUMMARY: '+ 'x'.repeat(181)+'\n').summary,'Source update');
 assert.equal(content(applyV4a(fixture(),update('b','GAMESTUDIO_DIFF_SUMMARY: literal')).bundle),'a\nGAMESTUDIO_DIFF_SUMMARY: literal\nc\n');
});
test('both formats share durable history, exact Undo/Redo and replay prevention after Undo',async()=>{
 for(const format of ['v4a','aider']){
  const f=filesystem();await f.put('game.html',serializeBundle(fixture()));
  const patch=format==='v4a'?update('b','B'):'x.js\n<<<<<<< SEARCH\nb\n=======\nB\n>>>>>>> REPLACE\n';
  await f.store.importInbox({name:'diff-first.patch',text:patch});
  const row=(await f.store.list())[0],after=await f.text('game.html');
  assert.equal(content(parseBundle(after)),'a\nB\nc\n');
  await f.store.undoLatest(row.name);assert.equal(content(parseBundle(await f.text('game.html'))),'a\nb\nc\n');
  await f.store.importInbox({name:'diff-copy.patch',text:patch+'GAMESTUDIO_DIFF_SUMMARY: Different label.\n'});
  assert.equal(content(parseBundle(await f.text('game.html'))),'a\nb\nc\n');
  await f.store.redoLatest(row.name);assert.equal(await f.text('game.html'),after);
 }
});
test('both authoritative format examples compose without exposing the other format',()=>{
 const template=fs.readFileSync(new URL('../../../Data/Agent/Prompt/project-prompt.txt',import.meta.url),'utf8');
 for(const format of ['v4a','aider']){
  const syntax=fs.readFileSync(new URL('../../../Data/Agent/Patch/'+format+'.txt',import.meta.url),'utf8');
  const instructions=template.replaceAll('{{PATCH_FORMAT}}',format==='v4a'?'OpenAI V4A (apply_patch)':'Aider SEARCH/REPLACE').replace('{{PATCH_SYNTAX}}',syntax);
  assert.ok(instructions.split(/\s+/).length<1850);
  assert.equal(instructions.includes(format==='v4a'?'<<<<<<< SEARCH':'*** Begin Patch'),false);
  const example=instructions.match(/(`{3,})text\r?\n([\s\S]*?)\r?\n\1/)[2].replaceAll('\r\n','\n')+'\n';
  const patch=example.split('\n').slice(1,-2).join('\n')+'\n';
  const bundle=fixture();bundle.entries.find(e=>e.path==='x.js').path='example.js';const lines=format==='aider'
    ? ['export function count() {','  const enabled = true;','','  if (enabled) {','    return 1;','  }','  return 0;','}','']
    : ['export function count() {','  return 1;','}',''];
  bundle.entries.find(e=>e.path==='example.js').lines=lines;
  const expected=lines.join('\n').replace('return 1;', 'return 2;');
  bundle.entries.push({...bundle.entries.find(e=>e.path==='example.js'),uid:'uid_example_test_fixture',path:'example.test.js',lines:["assert.equal(count(), 1);",'']});
  assert.equal(content(validateReturnDiff(bundle,{diffId:'diff-doc',patch}).bundle,'example.js'),expected);
 }
});

test('V4A new-file blank content requires plus while framing blanks remain allowed',()=>{
 const added=applyV4a(fixture(),wrap('*** Add File: new.txt\n+one\n+\n+two\n\n'));
 assert.equal(content(added.bundle,'new.txt'),'one\n\ntwo\n');
 assert.throws(()=>parseV4a(wrap('*** Add File: new.txt\n+one\n\n+two\n')),error=>error.diffDiagnostic.responseLine===4&&/Every new-file content line/.test(error.message));
 assert.equal(parseV4a(wrap('*** Add File: new.txt\n+one\n\n*** Add File: other.txt\n+two\n')).length,2);
});

test('marked downloadable files and raw local inbox patches share edit identity in both formats',async()=>{
 for(const patch of [update('b','B'),'x.js\n<<<<<<< SEARCH\nb\n=======\nB\n>>>>>>> REPLACE\n']){
  const f=filesystem();await f.put('game.html',serializeBundle(fixture()));
  await f.store.importInbox({name:'diff-download.patch',text:'GAMESTUDIO_DIFF_BEGIN:pair-a\n'+patch+'GAMESTUDIO_DIFF_END:pair-a\n'});
  const row=(await f.store.list())[0];assert.equal(content(parseBundle(await f.text('game.html'))),'a\nB\nc\n');
  await f.store.undoLatest(row.name);
  await f.store.importInbox({name:'diff-copy.patch',text:patch});
  assert.equal(content(parseBundle(await f.text('game.html'))),'a\nb\nc\n');
  await assert.rejects(()=>f.store.importInbox({name:'diff-bad.patch',text:'GAMESTUDIO_DIFF_BEGIN:pair-a\n'+patch+'GAMESTUDIO_DIFF_END:pair-b'}),/complete matching/);
  assert.equal(content(parseBundle(await f.text('game.html'))),'a\nb\nc\n');
 }
});
