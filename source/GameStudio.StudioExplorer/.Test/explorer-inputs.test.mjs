import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import vm from 'node:vm';

const source=readFileSync(new URL('../checks.js',import.meta.url),'utf8');
const {validateExample,referenceDocument,sameInputs,exportProblem,simulationProblem}=vm.runInNewContext(
  source+'\n;({validateExample,referenceDocument,sameInputs,exportProblem,simulationProblem})',
  {TextDecoder,MAX_FILE_BYTES:2*1024*1024,classification:()=>({}),sizeOf:text=>Buffer.byteLength(text)});

test('Prompt follows game creation state and allows read-only demos',()=>{
 const game={label:'Games',references:[{}],ref:{},intent:'change',pathProblem:''};
 assert.equal(simulationProblem(game),'');
 assert.equal(simulationProblem({...game,label:'Demos'}),'');
 assert.match(simulationProblem({...game,label:'Demos',stale:true}),/Refresh/);
 assert.match(simulationProblem({...game,label:'Demos',references:[]}),/repository/);
 assert.match(simulationProblem({...game,intent:'unknown'}),/creation/);
 assert.equal(sameInputs(game,{...game,intent:'create'}),false);
});

test('invalid reference bytes never become replacement text',async()=>{
  await assert.rejects(referenceDocument('bad.txt',new Blob([Uint8Array.of(255)])),/bad.txt.*UTF-8/);
  await assert.rejects(referenceDocument('large.txt',{size:2097153}),/large.txt.*2 MiB/);
  const good=await referenceDocument('ok.txt',new Blob(['\ufeffa\r\nb\n']));
  assert.equal(good.text,'a\r\nb\n');
});

test('refresh compares actual text and path even when size and timestamp agree',()=>{
  const input={stamp:'one',references:[{path:'one.txt',text:'a',size:1,modified:1}],problem:''};
  assert.ok(sameInputs(input,structuredClone(input)));
  for(const change of [{text:'b'},{path:'two.txt'}]){
    assert.ok(!sameInputs(input,{...input,references:[{...input.references[0],...change}]}));
  }
  assert.ok(!sameInputs(input,{...input,stamp:'two'}));
  assert.ok(!sameInputs(input,{...input,problem:'different formatter'}));
  assert.ok(!sameInputs(input,{...input,references:[]}));
  assert.match(simulationProblem({...input,stale:true}),/Refresh/);
  assert.match(simulationProblem(input),/agent-reference/);
});

test('simulation distinguishes empty changes, ports and attachment-only requests',()=>{
  for(const intent of ['change','create'])assert.throws(()=>validateExample('project',intent,'  ',[]),/task/);
  validateExample('project','port','',[]);
  assert.throws(()=>validateExample('prompt','change','',[]),/prompt/);
  validateExample('prompt','change','',[{name:'snap.png'}]);
  assert.throws(()=>validateExample('prompt','change','',[{name:'x'},{name:'X'}]),/Duplicate/);
  assert.throws(()=>validateExample('prompt','change','',[{name:'big',size:128*1024*1024+1}]),/limit/);
  for(const path of ['bad?.js','a/con.txt','a/test.','x/lpt¹.md'])assert.ok(exportProblem([{path}]));
  assert.equal(exportProblem([{path:'host/main.js'}]),'');
});
