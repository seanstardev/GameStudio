import {test} from 'node:test';
import assert from 'node:assert/strict';
import {parseV4a,applyV4aText} from '../v4a.js';
import {rows} from '../search-replace.js';
import {v4aContextFeedback} from '../v4a-context-feedback.js';
import {validateReturnDiff} from '../return-contract.js';
import {serializeBundle,parseBundle} from '../bundle.js';

const patch=body=>'*** Begin Patch\n*** Update File: x.txt\n'+body+'*** End Patch\n';
const operation=body=>parseV4a(patch(body))[0];
function rejected(source,body){
 try{applyV4aText(source,operation(body));}catch(error){return error;}
 assert.fail('Whitespace diagnostic must never turn rejection into application');
}
const compared=error=>/Context matches working-file line/.test(error.message);

test('missing indentation reports exact source counts and distinct response/working-file coordinates',()=>{
 const error=rejected('before\n  old\nafter\n','@@\n-old\n+new\n');
 assert.equal(error.diffDiagnostic.responseLine,3);assert.equal(error.diffDiagnostic.hunk,1);
 assert.equal(error.diffDiagnostic.matches,0);assert.equal(error.diffDiagnostic.sourceLine,undefined);
 assert.match(error.message,/working-file line 2 only/);
 assert.match(error.message,/response body line 4: none; working-file line 2: 2 spaces/);
 assert.doesNotMatch(error.message,/would pass|repair|Request the current/);
 assert.equal(applyV4aText('before\n  old\nafter\n',operation('@@\n-  old\n+  new\n')),'before\n  new\nafter\n');
});

test('tabs, spaces, mixed order and trailing spaces are classified without copying source text',()=>{
 for(const [source,body,proof] of [
  ['\told\n','@@\n-  old\n+new\n',/line 4: 2 spaces; working-file line 1: 1 tab/],
  ['old  \n','@@\n-old\n+new\n',/Trailing whitespace.*line 4: none; working-file line 1: 2 spaces/],
  [' \told\n','@@\n-\t old\n+new\n',/line 4: "\\t "; working-file line 1: " \\t"/],
 ]){
  const error=rejected(source,body);assert.match(error.message,proof);assert.ok(compared(error));
  assert.doesNotMatch(error.message,/Received:|old/);
 }
});

test('extra and missing internal blank context identify counts and real response lines',()=>{
 const extra=rejected('a\nb\n','@@\n a\n \n-b\n+B\n');
 assert.match(extra.message,/working-file lines 1–2/);
 assert.match(extra.message,/response body lines 4 and 6, patch has 1 blank line; working file has 0/);
 const missing=rejected('a\n\n\nb\n','@@\n a\n-b\n+B\n');
 assert.match(missing.message,/working-file lines 1–4/);
 assert.match(missing.message,/response body lines 4 and 5, patch has 0 blank lines; working file has 2/);
 assert.equal(applyV4aText('a\n\n\nb\n',operation('@@\n a\n \n \n-b\n+B\n')),'a\n\n\nB\n');
});

test('whitespace on an actual blank line is distinguished from a missing blank line',()=>{
 const error=rejected('a\n\t\nb\n','@@\n a\n  \n-b\n+B\n');
 assert.match(error.message,/Blank-line whitespace at response body line 5: 1 space; working-file line 2: 1 tab/);
 assert.doesNotMatch(error.message,/patch has.*blank line/);
});

test('combined differences stay concise and report the first proven mismatch',()=>{
 const error=rejected('  a\n\nb  \n','@@\n a\n-b\n+B\n');
 assert.match(error.message,/edge whitespace and blank-line spacing/);
 assert.match(error.message,/Leading whitespace.*response body line 4: none/);
 assert.ok(error.message.length<500);
});

test('added lines do not distort response coordinates or become search context',()=>{
 const error=rejected('a\n  b\n','@@\n a\n+inserted\n-b\n+B\n');
 assert.match(error.message,/response body line 6: none; working-file line 2: 2 spaces/);
 assert.equal(applyV4aText('a\nb\n',operation('@@\n a\n+\n-b\n+B\n')),'a\n\nB\n');
});

test('two relaxed regions anywhere in the eligible search range suppress the hint',()=>{
 for(const source of ['  a\nb\n\ta\nb\n','  a\nb\nother\n  a\n\nb\n']){
  const error=rejected(source,'@@\n a\n-b\n+B\n');assert.equal(compared(error),false);
  assert.match(error.message,/does not match current source at or after/);
 }
});

test('unchanged exact ambiguity remains an exact ambiguity, without relaxed hints',()=>{
 const error=rejected('a\nb\na\nb\n','@@\n a\n-b\n+B\n');
 assert.equal(error.diffDiagnostic.code,'ambiguous-match');assert.equal(compared(error),false);
});

test('code, interior whitespace, Unicode whitespace and blank-only contexts are never diagnosed as edge whitespace',()=>{
 for(const [source,body] of [
  ['different\n','@@\n-old\n+new\n'],
  ['a  b\n','@@\n-a b\n+new\n'],
  ['\u00a0old\n','@@\n-old\n+new\n'],
  ['old\u200b\n','@@\n-old\n+new\n'],
  ['x\n','@@\n-\n+new\n'],
  ['\n  old\n','@@\n \n-old\n+new\n'],
 ])assert.equal(compared(rejected(source,body)),false);
});

test('valid anchors restrict diagnostic search; failed anchors and EOF constraints do not get guessed hints',()=>{
 const anchored=rejected('  old\nanchor\n\told\n','@@ anchor\n-old\n+new\n');
 assert.match(anchored.message,/working-file line 3 only/);
 assert.equal(compared(rejected('  old\n','@@ missing\n-old\n+new\n')),false);
 assert.equal(compared(rejected('  old\nlast\n','@@\n-old\n+new\n*** End of File\n')),false);
});

test('earlier exact ordering evidence takes precedence over later relaxed context',()=>{
 const error=rejected('a\nb\nc\n  a\nb\n','@@\n-c\n+C\n@@\n a\n-b\n+B\n');
 assert.match(error.message,/exact context occurs at working-file line 1/);assert.equal(compared(error),false);
});

test('forward cursor and preceding insertions/deletions use actual intermediate working-file positions',()=>{
 for(const [first,expected] of [['-a\n+a\n+extra\n',4],['-a\n',2]]){
  const error=rejected('a\nmarker\n  old\n','@@\n'+first+'@@\n-old\n+new\n');
  assert.match(error.message,new RegExp('working-file line '+expected+' only'));
  assert.equal(error.diffDiagnostic.hunk,2);
 }
});

test('operation-local hunk and response references remain correct across repeated file operations',()=>{
 const body='*** Begin Patch\n*** Update File: x.txt\n@@\n-a\n+a\n+extra\n*** Update File: x.txt\n@@\n-old\n+new\n*** End Patch\n';
 const operations=parseV4a(body);
 const intermediate=applyV4aText('a\n  old\n',operations[0]);
 assert.throws(()=>applyV4aText(intermediate,operations[1]),error=>{
  assert.equal(error.diffDiagnostic.block,2);assert.equal(error.diffDiagnostic.hunk,1);
  assert.equal(error.diffDiagnostic.responseLine,8);assert.match(error.message,/response body line 9/);
  assert.match(error.message,/working-file line 3 only/);return true;
 });
});

test('CRLF transport/source and missing final newline do not create false whitespace faults',()=>{
 for(const eol of ['\n','\r\n'])for(const final of ['',eol]){
  const source='a'+eol+'  old'+final;
  const error=rejected(source,'@@\n a\n-old\n+new\n');
  assert.match(error.message,/response body line 5: none; working-file line 2: 2 spaces/);
  assert.equal(applyV4aText(source,operation('@@\n a\n-  old\n+  new\n')),'a'+eol+'  new'+final);
 }
});

test('comparison budgets omit incomplete evidence even after a first apparent region',()=>{
 for(const source of ['  old\n'+'x\n'.repeat(200001),'  old\n'+'x'.repeat(2097153)+'\n']){
  assert.equal(compared(rejected(source,'@@\n-old\n+new\n')),false);
 }
 // Source fits preprocessing allowance, but repeated prefixes exceed comparison work.
 const context=Array(1000).fill('a').concat('missing');
 const chunk={search:context,searchResponseLines:context.map((_,i)=>i+4),eof:false};
 const source=rows('a\n'.repeat(10000));
 assert.equal(v4aContextFeedback(source,chunk,0),null);
});

test('large mixed whitespace gets bounded escaped proof, not source snippets',()=>{
 const error=rejected((' \t').repeat(1000)+'old\n','@@\n-old\n+new\n');
 assert.ok(compared(error));assert.match(error.message,/2000 characters/);assert.ok(error.message.length<500);
});

test('full canonical rejection is atomic and never claims the whole patch would pass',()=>{
 const paths=['project-manifest.json','host/bridge.js','host/shell.html','host/main.js','host/theme.css','host/utilities.css','x.txt'];
 const bundle=parseBundle(serializeBundle({format:'gamestudio.single-file/v1',gameUid:'uid_fixture',projectName:'Test',entries:paths.map((path,i)=>({uid:'uid_'+i,path,mediaType:'text/plain',lines:path==='x.txt'?['a','  old','']:['']}))}));
 const before=JSON.stringify(bundle);
 assert.throws(()=>validateReturnDiff(bundle,{diffId:'diff-fixture',patch:patch('@@\n-a\n+A\n@@\n-old\n+new\n')}),error=>{
  assert.ok(compared(error));assert.equal(error.diffDiagnostic.hunk,2);
  assert.match(error.message,/Validation stopped at this error; additional issues may remain/);
  assert.doesNotMatch(error.message,/would pass|automatically fixed/);return true;
 });
 assert.equal(JSON.stringify(bundle),before);
});
