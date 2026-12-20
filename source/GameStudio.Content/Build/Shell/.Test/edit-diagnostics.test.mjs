import {test} from 'node:test';
import assert from 'node:assert/strict';
import {parseSearchReplace,applySearchReplaceText} from '../search-replace.js';
import {validateProjectModules} from '../module-validation.js';

test('malformed later SEARCH delimiter identifies the real document, block and response body line',()=>{
 const text='source/engine.js\n<<<<<<< SEARCH\na\n=======\nb\n>>>>>>> REPLACE\n\n<<<<<<<:\nx\n=======\ny\n>>>>>>> REPLACE\n';
 assert.throws(()=>parseSearchReplace(text),error=>{
  assert.equal(error.diffDiagnostic.code,'malformed-delimiter');assert.equal(error.diffDiagnostic.path,'source/engine.js');
  assert.equal(error.diffDiagnostic.block,2);assert.equal(error.diffDiagnostic.responseLine,8);
  assert.match(error.message,/Use exactly <<<<<<< SEARCH/);assert.doesNotMatch(error.message,/Forbidden/);return true;
 });
});

test('whitespace-only near-match gives a bounded location hint but still rejects without repairing',()=>{
 const text='source/a.js\n<<<<<<< SEARCH\nconst x = 1;\nreturn x;\n=======\nconst x = 2;\nreturn x;\n>>>>>>> REPLACE\n';
 const block=parseSearchReplace(text)[0],source='// prefix\n  const x = 1;\n\n  return x;\n';
 assert.throws(()=>applySearchReplaceText(source,block),error=>{
  assert.equal(error.diffDiagnostic.code,'search-not-found');assert.equal(error.diffDiagnostic.sourceLine,2);
  assert.equal(error.diffDiagnostic.sourceEndLine,4);assert.equal(error.diffDiagnostic.responseLine,2);
  assert.match(error.message,/whitespace is significant/);assert.doesNotMatch(JSON.stringify(error.diffDiagnostic),/const x/);return true;
 });
 assert.equal(source,'// prefix\n  const x = 1;\n\n  return x;\n');
});

test('ambiguous whitespace hints do not pretend to identify one source location',()=>{
 const block=parseSearchReplace('a.js\n<<<<<<< SEARCH\nx\n=======\ny\n>>>>>>> REPLACE\n')[0];
 assert.throws(()=>applySearchReplaceText(' x\n\t x\n',block),error=>error.diffDiagnostic.sourceLine===undefined&&error.diffDiagnostic.matches===0);
});

test('exact ambiguity reports actual source lines and never chooses one',()=>{
 const block=parseSearchReplace('a.js\n<<<<<<< SEARCH\nx\n=======\ny\n>>>>>>> REPLACE\n')[0];
 assert.throws(()=>applySearchReplaceText('x\nother\nx\n',block),error=>{
  assert.match(error.message,/source lines 1 and 3/);assert.equal(error.diffDiagnostic.matches,2);return true;
 });
});

test('resulting module syntax errors carry a source line and column',()=>{
 assert.throws(()=>validateProjectModules({entries:[{path:'a.js',mediaType:'text/javascript',lines:['export const valid=1;','const broken = ;']}]}),error=>error.diffDiagnostic.sourceLine===2&&error.diffDiagnostic.column>0);
});
