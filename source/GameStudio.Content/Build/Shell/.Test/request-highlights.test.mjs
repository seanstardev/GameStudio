import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {composeRequest} from '../../../../GameStudio.Engine/Library/request-composer.mjs';

import {runtimeModule} from '../../publisher-runtime.mjs';
import {createPublishingTools} from '../../publishing-tools.mjs';

const runtime=await import('data:text/javascript;base64,'+Buffer.from(runtimeModule).toString('base64'));
const host=createPublishingTools(runtime);
const read=name=>readFileSync(new URL('../../../Data/Agent/'+name+'.txt',import.meta.url),'utf8').replaceAll('\r\n','\n');
const task='**Aider SEARCH/REPLACE**\n\n{{TASK}} & diff-test \u{1F680}\r\nscreenshot-000000000001.png';
const uploadId='123456789abc';
const extras=['screenshot-000000000001.png','notes & \u{1F30D}.txt'];
function example(format,scenario){
 const port=scenario==='port',multipart=scenario==='multipart';
 return {mode:'project',id:'diff-test',uploadId,format,task:port?'':task,extras,
  template:read('Prompt/project-prompt'),syntax:read('Patch/'+format),
  common:format==='v4a'?undefined:read('Patch/aider-common'),
  creation:port||scenario==='create'?read('Prompt/'+scenario+'-game-prompt'):null,
  prototype:port?{name:'starter.html',entries:['three.html']}:null,
  screenshot:scenario==='change',multipart,
  inventory:'- game.js | 1 lines | 8 UTF-8 bytes\n',
  sources:(multipart?['part1.txt','part2.txt']:['project-'+uploadId+'.txt']).map(name=>({name,bytes:250}))};
}
const cases={ask:{mode:'prompt',task,extras}};
for(const format of ['aider','aider-explicit','v4a'])
 for(const scenario of ['change','create','port','multipart'])cases[format+' '+scenario]=example(format,scenario);
// Highlighting must never alter the wire bytes, even when the shared prompt
// templates change. Compare against an uninstrumented call using fresh inputs.
for(const [name,input] of Object.entries(cases)){
 test(name+' preserves unhighlighted outgoing bytes and Explorer matches the Studio bridge',async()=>{
  const trace={extraKinds:['screenshot','resource']};
  const plain=JSON.stringify(composeRequest(structuredClone(input)));
  const packet=composeRequest(structuredClone(input),trace);
  assert.equal(JSON.stringify(packet),plain);
  const reply=await host.processDocument('request',JSON.stringify(input));
  const bytes=reply.split('\n').slice(2).join('\n');
  assert.equal(bytes,JSON.stringify(packet));
  for(const field of ['launch','instructions']){
   let end=0;
   for(const span of trace[field]){
    assert.ok(span.start>=end&&span.end>span.start&&span.end<=packet[field].length);
    end=span.end;
   }
  }
  const parts=kind=>trace.launch.filter(r=>r.kind===kind).map(r=>packet.launch.slice(r.start,r.end));
  if(name==='ask')assert.deepEqual(parts('task'),[task]);
  else{
   assert.ok(parts('screenshot').includes(JSON.stringify(extras[0])));
   assert.ok(parts('resource').some(name=>name.includes('notes \\u0026')));
   assert.equal(parts('task').filter(s=>s==='diff-test').length,2);
   assert.equal(parts('task').includes(task),!!input.task);
   assert.equal(parts('format').length,1);
  }
 });
}

test('nested routing IDs override patch rules without colouring identical words in the brief or inventory',()=>{
 const input=example('aider-explicit','create');
 input.inventory+='diff-test Aider Explicit\n';
 const trace={};
 const packet=composeRequest(input,trace);
 for(const field of ['launch','instructions']){
  const ranges=trace[field],text=packet[field];
  const extract=r=>text.slice(r.start,r.end);
  assert.equal(ranges.filter(r=>r.kind==='task'&&extract(r)===task).length,1);
  for(const match of text.matchAll(/diff-test/g)){
   const range=ranges.find(r=>r.start<=match.index&&r.end>match.index);
   if(match.index>=text.indexOf(input.inventory)&&text.includes(input.inventory))assert.equal(range,undefined);
   else assert.equal(range.kind,'task');
  }
 }
});

test('a prototype name and a matching user change are separate insertions',()=>{
 const input=example('v4a','port');
 input.task=input.prototype.name;
 const trace={};
 const {launch}=composeRequest(input,trace);
 assert.deepEqual(trace.launch.filter(r=>launch.slice(r.start,r.end)===input.task).map(r=>r.kind),['resource','task']);
});
