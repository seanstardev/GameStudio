import {test} from 'node:test';
import assert from 'node:assert/strict';
import {parseV4a,applyV4aText} from '../v4a.js';
import {parseSearchReplace} from '../search-replace.js';
import {validateReturnDiff,inboxPatch} from '../return-contract.js';
import {serializeBundle,parseBundle,entryText} from '../bundle.js';

const wrap=body=>'*** Begin Patch\n'+body+'*** End Patch\n';
const edit=body=>wrap('*** Update File: x.txt\n'+body);
const apply=(source,body)=>applyV4aText(source,parseV4a(edit(body))[0]);
const caught=work=>{try{work();}catch(error){return error;}assert.fail('Expected rejection');};
function fixture(){
 const paths=['project-manifest.json','host/bridge.js','host/shell.html','host/main.js','host/theme.css','host/utilities.css','x.txt'];
 return parseBundle(serializeBundle({format:'gamestudio.single-file/v1',gameUid:'uid_container',projectName:'Test',entries:paths.map((path,i)=>({uid:'uid_'+i,path,mediaType:'text/plain',lines:path==='x.txt'?['a','b','c','']:['']}))}));
}

test('ordering hint identifies operation, hunk, working-file occurrence and cursor without repairing',()=>{
 const source='a\nb\nc\nd\n';
 const error=caught(()=>apply(source,'@@\n-c\n+C\n@@\n-a\n+A\n'));
 assert.equal(error.diffDiagnostic.responseLine,6);
 assert.equal(error.diffDiagnostic.code,'search-not-found');
 assert.equal(error.diffDiagnostic.matches,undefined); // avoid displaying a contradictory global zero beside an earlier match
 assert.match(error.message,/File operation 1, hunk 2/);
 assert.match(error.message,/exact context occurs at working-file line 1/);
 assert.match(error.message,/search position \(working-file line 4\)/);
 assert.match(error.message,/listed order, moving from top to bottom/);
 assert.match(error.message,/not patch-response line numbers/);
 assert.doesNotMatch(error.message,/Received:|unique|would pass|request the current/i);
 assert.equal(source,'a\nb\nc\nd\n');
 assert.equal(apply(source,'@@\n-a\n+A\n@@\n-c\n+C\n'),'A\nb\nC\nd\n');
});

test('earlier insertion and deletion change the reported working-file coordinates accurately',()=>{
 for(const [first,line,cursor] of [['-a\n+a\n+inserted\n',3,6],['-a\n',1,4]]){
  const error=caught(()=>apply('a\nb\nc\nd\ne\n','@@\n'+first+'@@\n-d\n+D\n@@\n-b\n+B\n'));
  assert.match(error.message,new RegExp('occurs at working-file line '+line+','));
  assert.match(error.message,new RegExp('search position \\(working-file line '+cursor+'\\)'));
  assert.match(error.message,/include preceding edits/);
 }
});

test('earlier exact occurrence does not claim uniqueness when context is repeated',()=>{
 const error=caught(()=>apply('a\na\nc\n','@@\n-c\n+C\n@@\n-a\n+A\n'));
 assert.match(error.message,/occurs at working-file line 1/);
 assert.doesNotMatch(error.message,/uniqu|only match|reordering.*pass/i);
 assert.equal(error.diffDiagnostic.matches,undefined); // no uniqueness or global match count claimed
});

test('overlap can yield a verified earlier occurrence but altered or absent context cannot',()=>{
 const overlap=caught(()=>apply('a\nb\nc\n','@@\n a\n-b\n+B\n@@\n a\n-B\n+BB\n'));
 assert.match(overlap.message,/occurs at working-file line 1/);
 assert.match(overlap.message,/overlapping edits/);
 for(const body of ['@@\n-b\n+B\n@@\n-b\n+BB\n','@@\n-c\n+C\n@@\n-missing\n+M\n']){
  const error=caught(()=>apply('a\nb\nc\n',body));
  assert.doesNotMatch(error.message,/exact context occurs|Received:/);
 }
});

test('anchor and EOF restrictions do not produce misleading ordering hints',()=>{
 for(const body of ['@@\n-c\n+C\n@@ a\n-b\n+B\n','@@\n-c\n+C\n@@\n-a\n+A\n*** End of File\n']){
  const error=caught(()=>apply('a\nb\nc\n',body));
  assert.doesNotMatch(error.message,/exact context occurs/);
 }
 assert.throws(()=>apply('a\nb\nb\n','@@\n-b\n+B\n'),/more than once/);
 assert.throws(()=>apply(' a\nb\n','@@\n-b\n+B\n@@\n-a\n+A\n'),error=>!/exact context occurs/.test(error.message));
});

test('ordering diagnostics preserve CRLF and unterminated-line coordinates',()=>{
 for(const source of ['a\r\nb\r\nc','a\nb\nc']){
  const error=caught(()=>apply(source,'@@\n-c\n+C\n@@\n-a\n+A\n'));
  assert.match(error.message,/working-file line 1/);
  assert.match(error.message,/search position \(working-file line 4\)/);
 }
});

test('diagnostic budget exhaustion omits hints without changing rejection or claiming an earlier search completed',()=>{
 const source='x'.repeat(2097153)+'\na\nc\n';
 const error=caught(()=>apply(source,'@@\n-c\n+C\n@@\n-a\n+A\n'));
 assert.equal(error.diffDiagnostic.code,'search-not-found');
 assert.doesNotMatch(error.message,/exact context occurs|no earlier|whole file|not found anywhere/i);
});

test('line-comparison allowance cannot turn an unseen earlier occurrence into a definitive absence claim',()=>{
 const source='x\n'.repeat(100000)+'x\nx\ny\nmarker\n';
 const error=caught(()=>apply(source,'@@\n-marker\n+Marker\n@@\n x\n x\n-y\n+Y\n'));
 assert.equal(error.diffDiagnostic.code,'search-not-found');
 assert.doesNotMatch(error.message,/exact context occurs|no earlier|whole file|not found anywhere/i);
});

test('multiple operations reset hunk numbering and use actual intermediate content',()=>{
 const patch=wrap('*** Update File: x.txt\n@@\n-a\n+a\n+inserted\n*** Update File: x.txt\n@@\n-c\n+C\n@@\n-b\n+B\n');
 const bundle=fixture(),before=JSON.stringify(bundle);
 const error=caught(()=>validateReturnDiff(bundle,{diffId:'diff-test',patch}));
 assert.match(error.message,/File operation 2, hunk 2/);
 assert.match(error.message,/occurs at working-file line 3/);
 assert.match(error.message,/search position \(working-file line 5\)/);
 assert.equal(JSON.stringify(bundle),before);
});

test('V4A syntax excerpts identify the actual line, preserve visible whitespace and stay bounded',()=>{
 const cases=[
  ['*** Add File: new.txt\nbare\n','"bare"',3],
  ['*** Add File: new.txt\n\n+data\n','an empty line (no prefix)',3],
  ['*** Update File: x.txt\n@@\n\tbad\n','"\\tbad"',4],
  ['*** Update File: x.txt\n@@ -1 +1 @@\n-a\n+A\n','"@@ -1 +1 @@"',3],
  ['*** Wrong File: x.txt\n','"*** Wrong File: x.txt"',2],
 ];
 for(const [body,received,line] of cases)for(const eol of ['\n','\r\n']){
  const error=caught(()=>parseV4a(wrap(body).replaceAll('\n',eol)));
  assert.equal(error.diffDiagnostic.responseLine,line);
  assert.ok(error.message.includes('Received: '+received+'.'),error.message);
  assert.doesNotMatch(JSON.stringify(error.diffDiagnostic),/bare|bad|Received/);
 }
 const long=caught(()=>parseV4a(wrap('*** Add File: new.txt\n'+'x'.repeat(10000)+'\n')));
 assert.match(long.message,/\(excerpt\)/);assert.ok(long.message.length<400);
 const emptyHunk=caught(()=>parseV4a(edit('@@\n')));
 assert.doesNotMatch(emptyHunk.message,/Received:/); // boundary is not an offending content line
});

test('EOF is distinguished from an actual blank line and block-opening coordinates remain honest',()=>{
 const v4a=caught(()=>parseV4a('*** Begin Patch\n*** Add File: new.txt\n+data\n'));
 assert.match(v4a.message,/Received: end of response/);
 const aider=caught(()=>parseSearchReplace('x.txt\n<<<<<<< SEARCH\na'));
 assert.match(aider.message,/beginning at response body line 2/);
 assert.match(aider.message,/Received: end of response/);
 assert.doesNotMatch(aider.message,/Received: "<<<<<<< SEARCH"/);
});

test('Aider delimiter excerpts use actual detection line, not the block opening',()=>{
 const error=caught(()=>parseSearchReplace('x.txt\n<<<<<<< SEARCH\na\n>>>>>>> REPLACE\n'));
 assert.equal(error.diffDiagnostic.responseLine,4);
 assert.match(error.message,/Received: ">>>>>>> REPLACE"/);
 assert.match(error.message,/Missing =======/);
});

test('routing bookends do not enter body coordinates or syntax excerpts',()=>{
 const body=wrap('*** Add File: new.txt\nbare\n');
 const routed='GAMESTUDIO_DIFF_BEGIN:diff-test\n'+body+'GAMESTUDIO_DIFF_END:diff-test\n';
 const error=caught(()=>validateReturnDiff(fixture(),{diffId:'diff-test',patch:inboxPatch(routed)}));
 assert.equal(error.diffDiagnostic.responseLine,3);
 assert.match(error.message,/Received: "bare"/);
 assert.equal((error.message.match(/Validation stopped/g)||[]).length,1);
});

test('both canonical formats retain first-error coverage without validating or applying later operations',()=>{
 for(const patch of [edit('@@\n-missing\n+new\n') , 'x.txt\n<<<<<<< SEARCH\nmissing\n=======\nnew\n>>>>>>> REPLACE\n']){
  const bundle=fixture(),before=JSON.stringify(bundle);
  const error=caught(()=>validateReturnDiff(bundle,{diffId:'diff-test',patch}));
  assert.match(error.message,/Validation stopped at this error; additional issues may remain\.$/);
  assert.doesNotMatch(error.message,/all.*checked|later.*passed|Received:/i);
  assert.equal(JSON.stringify(bundle),before);
 }
 for(const patch of [edit('@@\n-b\n+B\n'),'x.txt\n<<<<<<< SEARCH\nb\n=======\nB\n>>>>>>> REPLACE\n']){
  const result=validateReturnDiff(fixture(),{diffId:'diff-test',patch});
  assert.equal(entryText(result.bundle.entries.find(e=>e.path==='x.txt')),'a\nB\nc\n');
 }
 const malformed=caught(()=>validateReturnDiff(fixture(),{diffId:'diff-test',patch:wrap('*** Add File: new.txt\nbare\n*** Delete File: missing.txt\n')}));
 assert.match(malformed.message,/Every new-file content line/);
 assert.doesNotMatch(malformed.message,/Document does not exist/);
});


test('file-level failures retain response locations without inventing a hunk',()=>{
 const cases=[
  [wrap('*** Update File: absent.txt\n@@\n-old\n+new\n'),2],
  ['absent.txt\n<<<<<<< SEARCH\nold\n=======\nnew\n>>>>>>> REPLACE\n',2],
  [wrap('*** Add File: x.txt\n+new\n'),2],
 ];
 for(const [patch,responseLine] of cases){
  const error=caught(()=>validateReturnDiff(fixture(),{diffId:'diff-test',patch}));
  assert.equal(error.diffDiagnostic.block,1);assert.equal(error.diffDiagnostic.responseLine,responseLine);
  assert.equal(error.diffDiagnostic.hunk,undefined);
 }
});
