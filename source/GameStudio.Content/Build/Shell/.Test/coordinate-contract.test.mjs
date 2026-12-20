import {test} from 'node:test';
import assert from 'node:assert/strict';
import {parseV4a,applyV4aText} from '../v4a.js';
import {parseSearchReplace,applySearchReplaceText} from '../search-replace.js';
import {validateProjectModules} from '../module-validation.js';

const begin='*** Begin Patch',end='*** End Patch',file='*** Update File: x.js';
const cases=[
 ['first marker',["wrong begin",end],1,'wrong begin'],
 ['last marker',[begin,file,'@@','-old','+new','wrong end'],6,'wrong end'],
 ['file header after blanks',[begin,'','*** Wrong File: x.js',end],3,'*** Wrong File: x.js'],
 ['add-line prefix',[begin,'*** Add File: x.js','unprefixed',end],3,'unprefixed'],
 ['hunk heading',[begin,file,'wrong heading',end],3,'wrong heading'],
 ['numeric heading',[begin,file,'','@@ -1 +1 @@','-old','+new',end],4,'@@ -1 +1 @@'],
 ['content prefix',[begin,file,'@@','-old','+new','unprefixed',end],6,'unprefixed'],
 ['empty hunk',[begin,file,'@@',end],4,end],
 ['missing hunk',[begin,file,end],3,end],
 ['hunk after EOF',[begin,file,'@@','-old','+new','*** End of File','','@@','-x','+y',end],8,'@@'],
 ['later file content',[begin,'*** Add File: first.txt','+first','',file,'','@@','-old','+new','bad',end],10,'bad'],
];
for(const [name,lines,expected,token] of cases){
 test('V4A coordinate: '+name,()=>{
  for(const eol of ['\n','\r\n'])for(const bom of ['','\uFEFF']){
   const body=bom+lines.join(eol)+eol;
   assert.throws(()=>parseV4a(body),error=>{
    assert.equal(error.diffDiagnostic.responseLine,expected);
    assert.equal(lines[error.diffDiagnostic.responseLine-1],token);
    if(name!=='first marker'&&name!=='last marker')assert.ok(error.message.includes('line '+expected+'.'));
    return true;
   });
  }
 });
}
test('V4A count-limit coordinates identify the exceeding heading, not the next token',()=>{
 const hunks=[begin,file,...Array.from({length:4097},()=>['@@','-old','+new']).flat(),end];
 assert.throws(()=>parseV4a(hunks.join('\n')),e=>e.diffDiagnostic.responseLine===12291&&hunks[12290]==='@@');
 const files=[begin,...Array.from({length:4097},(_,i)=>'*** Delete File: x'+i+'.js'),end];
 assert.throws(()=>parseV4a(files.join('\n')),e=>e.diffDiagnostic.responseLine===4098&&files[4097]==='*** Delete File: x4096.js');
});
const search='<<<<<<< SEARCH',separator='=======',replace='>>>>>>> REPLACE';
const aider=[
 ['missing SEARCH',['x.js','not SEARCH'],2,'not SEARCH'],
 ['malformed SEARCH',['x.js','', '<<<<<<<:','old',separator,'new',replace],3,'<<<<<<<:'],
 ['missing separator',['x.js',search,'old',replace],4,replace],
 ['missing terminator',['x.js',search,'old',separator,'new',search],6,search],
 ['SEARCH truncated',['x.js',search,'old'],2,search],
 ['REPLACE truncated',['x.js',search,'old',separator,'new'],2,search],
 ['body fence counted',['```text','x.js',search,'old',replace],5,replace],
 ['second block',['x.js',search,'old',separator,'new',replace,'','<<<<<<<:'],8,'<<<<<<<:'],
];
for(const [name,lines,expected,token] of aider){
 test('Aider coordinate: '+name,()=>{
  for(const eol of ['\n','\r\n'])for(const bom of ['','\uFEFF']){
   assert.throws(()=>parseSearchReplace(bom+lines.join(eol)+eol),error=>{
    assert.equal(error.diffDiagnostic.responseLine,expected);assert.equal(lines[expected-1],token);
    if(name.endsWith('truncated'))assert.match(error.message,/beginning at response body line 2/);
    return true;
   });
  }
 });
}
test('source-match coordinates identify block openings separately from exact source hints',()=>{
 const source='first\nold\nlast\n';
 const patch=[begin,'',file,'','@@','-missing','+new',end].join('\n');
 const edit=parseV4a(patch)[0];
 assert.throws(()=>applyV4aText(source,edit),e=>e.diffDiagnostic.responseLine===5&&e.diffDiagnostic.sourceLine===undefined);
 const block=parseSearchReplace(['','x.js',search,'old',separator,'new',replace].join('\n'))[0];
 assert.throws(()=>applySearchReplaceText('prefix\n old\n',block),e=>e.diffDiagnostic.responseLine===3&&e.diffDiagnostic.sourceLine===2&&e.diffDiagnostic.sourceEndLine===2);
 assert.throws(()=>validateProjectModules({entries:[{path:'x.js',mediaType:'text/javascript',lines:['// first line','const broken = ;']}]}),e=>e.diffDiagnostic.sourceLine===2&&e.diffDiagnostic.column===16);
});


test('V4A references identify the actual operation and hunk across syntax and context failures',()=>{
 for(const eol of ['\n','\r\n']){
  const lines=[begin,'*** Add File: first.txt','+ok',file,'@@','-first','+FIRST','@@','-absent','+new',end];
  const operation=parseV4a(lines.join(eol))[1];
  assert.throws(()=>applyV4aText('first\nlast\n',operation),error=>{
   assert.deepEqual(error.diffDiagnostic,{code:'search-not-found',path:'x.js',block:2,responseLine:8,hunk:2,matches:0});
   return true;
  });
  lines[8]='invalid prefix';
  assert.throws(()=>parseV4a(lines.join(eol)),error=>{
   assert.equal(error.diffDiagnostic.path,'x.js');assert.equal(error.diffDiagnostic.block,2);
   assert.equal(error.diffDiagnostic.hunk,2);assert.equal(error.diffDiagnostic.responseLine,9);
   return true;
  });
 }
 const anchor=parseV4a([begin,file,'@@ missing','-a','+A',end].join('\n'))[0];
 assert.throws(()=>applyV4aText('a\n',anchor),e=>e.diffDiagnostic.hunk===1&&e.diffDiagnostic.responseLine===3);
 // A new-file operation has no hunk; previous file's hunk must not leak into it.
 assert.throws(()=>parseV4a([begin,file,'@@','-a','+A','*** Add File: new.txt','bad',end].join('\n')),
  e=>e.diffDiagnostic.block===2&&e.diffDiagnostic.hunk===undefined&&e.diffDiagnostic.responseLine===7);
});

test('unsafe paths retain known file-operation and response-line references for both formats',()=>{
 assert.throws(()=>parseV4a([begin,'','*** Update File: ../x.js','@@','-a','+A',end].join('\n')),
  e=>e.diffDiagnostic.code==='unsafe-path'&&e.diffDiagnostic.block===1&&e.diffDiagnostic.responseLine===3&&e.diffDiagnostic.hunk===undefined);
 assert.throws(()=>parseSearchReplace(['','../x.js',search,'a',separator,'A',replace].join('\n')),
  e=>e.diffDiagnostic.code==='unsafe-path'&&e.diffDiagnostic.block===1&&e.diffDiagnostic.responseLine===2);
});
