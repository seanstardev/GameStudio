import {test} from 'node:test';
import assert from 'node:assert/strict';
import {parseSearchReplace,applySearchReplaceText,applySearchReplace,patchMetadata,PATCH_LIMIT} from '../search-replace.js';
import {serializeBundle,parseBundle,entryText} from '../bundle.js';
import {sourceCorpus,sourceSection,sourceInventory} from '../source-export.js';

const edit=(before,after,path='x.js')=>`${path}\n<<<<<<< SEARCH\n${before}=======\n${after}>>>>>>> REPLACE\n`;
const apply=(source,text)=>parseSearchReplace(text).reduce((value,block)=>applySearchReplaceText(value,block),source);
test('optional history summary is presentation metadata with a safe fallback',()=>{
 const body=edit('b\n','B\n');
 for(const value of ['', '   ', 'x'.repeat(181), 'bad\u0000title']){
  const text=body+'GAMESTUDIO_DIFF_SUMMARY:'+value+'\n';
  assert.equal(apply('b\n',text),'B\n');assert.equal(patchMetadata(text).summary,'Source update');
 }
 const text=body+'GAMESTUDIO_DIFF_SUMMARY: Move grass and seaweed.\n';
 assert.equal(patchMetadata(text).summary,'Move grass and seaweed.');
 assert.equal(patchMetadata(body).summary,'Source update');
 assert.deepEqual(parseSearchReplace(text),parseSearchReplace(body));
 assert.equal(patchMetadata('```text\n'+text+'```\n').summary,'Move grass and seaweed.');
 assert.equal(patchMetadata(text.replaceAll('\n','\r\n')).summary,'Move grass and seaweed.');
 const literal=edit('b\n','GAMESTUDIO_DIFF_SUMMARY: literal source\n');
 assert.equal(apply('b\n',literal),'GAMESTUDIO_DIFF_SUMMARY: literal source\n');
 assert.equal(patchMetadata(literal).summary,'Source update');
 assert.throws(()=>parseSearchReplace(text.replace('=======','======')));
});
function fixture(){
 const paths=['project-manifest.json','host/bridge.js','host/shell.html','host/main.js','host/theme.css','host/utilities.css','x.js'];
 return parseBundle(serializeBundle({format:'gamestudio.single-file/v1',gameUid:'uid_container',projectName:'Test',entries:paths.map((path,i)=>({uid:'uid_'+i,path,mediaType:'text/plain',lines:path==='x.js'?['a','b','c','']:['']}))}));
}
test('documented Aider diff and diff-fenced blocks apply without line counts',()=>{
 const plain=edit('b\n','B\n');assert.equal(apply('a\nb\nc\n',plain),'a\nB\nc\n');
 assert.equal(apply('prefix\na\nb\nc\n',plain),'prefix\na\nB\nc\n');
 assert.equal(apply('a\nb\nc\n','x.js\n```js\n<<<<<<< SEARCH\nb\n=======\nB\n>>>>>>> REPLACE\n```\n'),'a\nB\nc\n');
 assert.equal(apply('a\nb\nc\n','```text\n'+plain+'```\n'),'a\nB\nc\n');
});
test('ambiguous occurrences reject and surrounding lines disambiguate the second occurrence',()=>{
 assert.throws(()=>apply('a\nb\nc\na\nb\nc\n',edit('b\n','B\n')),e=>e.diffDiagnostic.code==='ambiguous-match'&&e.diffDiagnostic.matches===2);
 assert.equal(apply('first\nb\nsecond\nb\n',edit('second\nb\n','second\nB\n')),'first\nb\nsecond\nB\n');
});
test('no whitespace, indentation, approximate or other-file matching',()=>{
 for(const source of ['a\n b\nc\n','a\nB\nc\n','a\nbb\nc\n'])assert.throws(()=>apply(source,edit('b\n','B\n')),/does not match/);
 const b=fixture();assert.throws(()=>applySearchReplace(b,edit('b\n','B\n','missing.js')),/does not exist/);
});
test('all delimiters are required and truncated responses fail with path/block diagnostics',()=>{
 const value=edit('b\n','B\n');
 for(const broken of [value.replace('=======','======'),value.replace('>>>>>>> REPLACE',''),value.replace('<<<<<<< SEARCH','<<<<<< SEARCH'),value+'unexpected prose'])assert.throws(()=>parseSearchReplace(broken));
 assert.throws(()=>parseSearchReplace('x.js\n<<<<<<< SEARCH\nb\n=======\nB\n'),e=>e.diffDiagnostic.path==='x.js'&&e.diffDiagnostic.block===1);
 assert.throws(()=>parseSearchReplace('--- a/x.js\n+++ b/x.js\n@@ -1 +1 @@\n-b\n+B\n'));
});
test('multiple blocks use sequential Aider semantics and may reuse an explicit path',()=>{
 assert.equal(apply('a\nb\nc\n',edit('b\n','B\n')+edit('B\nc\n','B\nC\n')),'a\nB\nC\n');
 assert.equal(apply('a\nb\nc\n',edit('b\n','B\n')+'<<<<<<< SEARCH\nc\n=======\nC\n>>>>>>> REPLACE\n'),'a\nB\nC\n');
});
test('empty SEARCH creates a document but cannot silently append into a nonempty existing document',()=>{
 const result=applySearchReplace(fixture(),edit('','new\n','new.txt'));
 assert.equal(entryText(result.bundle.entries.find(e=>e.path==='new.txt')),'new\n');
 assert.equal(result.operations[0].op,'add');assert.throws(()=>apply('existing\n',edit('','new\n')),/Empty SEARCH/);
 const empty=applySearchReplace(fixture(),edit('','','empty.txt'));assert.equal(entryText(empty.bundle.entries.find(e=>e.path==='empty.txt')),'');
});
test('empty REPLACE removes selected lines; emptying a complete authored document removes its container entry',()=>{
 assert.equal(apply('a\nb\nc\n',edit('b\n','')),'a\nc\n');
 const original=fixture(),removed=applySearchReplace(original,edit('a\nb\nc\n',''));
 assert.equal(removed.bundle.entries.some(e=>e.path==='x.js'),false);assert.equal(removed.operations[0].op,'delete');
 assert.equal(original.entries.some(e=>e.path==='x.js'),true);
});
test('LF blocks preserve CRLF source and unchanged mixed line endings',()=>{
 assert.equal(apply('a\r\nb\r\nc\r\n',edit('b\n','B\n')),'a\r\nB\r\nc\r\n');
 assert.equal(apply('a\r\nb\nc\r\n',edit('b\n','B\n')),'a\r\nB\r\nc\r\n');
});
test('existing missing final newline is preserved without an agent-specific escape convention',()=>{
 assert.equal(apply('old',edit('old\n','new\n')),'new');
 assert.equal(apply('old\n',edit('old\n','new\n')),'new\n');
 assert.equal(apply('old',edit('old\n','one\ntwo\n')),'one\ntwo');
});
test('blank source lines and content whitespace are literal',()=>{
 assert.equal(apply('a\n\nb\n',edit('a\n\nb\n','a\n  \nB\n')),'a\n  \nB\n');
 assert.throws(()=>apply('a\n \nb\n',edit('a\n\nb\n','A\n')),/does not match/);
});
test('safe Unicode and internal spaces are accepted; unsafe/generated paths reject',()=>{
 assert.equal(parseSearchReplace(edit('a\n','b\n','source/café scene.js'))[0].path,'source/café scene.js');
 for(const path of ['../x.js','/x.js','C:/x.js','a\\x.js','game.html','project-manifest.json','agent-reference.txt','host/bridge.js','diffs/x.patch','storage/a.json','CON.js','a/../x.js','a./x.js',' x.js'])assert.throws(()=>parseSearchReplace(edit('a\n','b\n',path)),path);
});
test('case-only collisions cannot create an ambiguous document',()=>{
 assert.throws(()=>applySearchReplace(fixture(),edit('','data\n','X.js')),/casing/);
});
test('multi-document requests validate completely before any input mutation',()=>{
 const original=fixture(),before=JSON.stringify(original);
 assert.throws(()=>applySearchReplace(original,edit('b\n','B\n')+edit('missing\n','new\n','missing.js')));
 assert.equal(JSON.stringify(original),before);
});
test('modification retains UID; creation gets a fresh UID; delete/recreate does not reuse it',()=>{
 const b=fixture(),old=b.entries.find(e=>e.path==='x.js').uid;
 const updated=applySearchReplace(b,edit('b\n','B\n')).bundle;assert.equal(updated.entries.find(e=>e.path==='x.js').uid,old);
 const removed=applySearchReplace(b,edit('a\nb\nc\n','')).bundle;
 const created=applySearchReplace(removed,edit('','export const value=1;\n')).bundle;assert.notEqual(created.entries.find(e=>e.path==='x.js').uid,old);
});
test('required boot resources and invalid resulting modules cannot be removed or committed',()=>{
 const required=fixture();required.entries.find(e=>e.path==='host/main.js').lines=['export const boot=true;',''];assert.throws(()=>applySearchReplace(required,edit('export const boot=true;\n','','host/main.js')));
 const b=fixture();b.entries.find(e=>e.path==='x.js').mediaType='text/javascript';assert.throws(()=>applySearchReplace(b,edit('a\nb\nc\n','const broken = ;\n')),/syntax/);
});
test('unchanged responses create no history plan and limits reject before application',()=>{
 assert.throws(()=>applySearchReplace(fixture(),edit('b\n','b\n')),/no change/);
 assert.throws(()=>parseSearchReplace('x'.repeat(PATCH_LIMIT+1)),/limit/);
});
test('corpus remains exact and unchanged by the output-format cutover',()=>{
 const b=fixture(),entry=b.entries.find(e=>e.path==='x.js');entry.lines=['```text','café\t  ','',''];
 const source=entryText(entry),section=sourceSection(entry.path,source);assert.ok(section.includes('````text\n'+source+'\n````\n'));
 const corpus=sourceCorpus(b,'Shared contract');assert.ok(corpus.includes(sourceInventory(b)));assert.ok(!corpus.includes('## File: project-manifest.json'));
});
