import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {createHash} from 'node:crypto';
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
const digest=packet=>createHash('sha256').update(JSON.stringify(packet),'utf8').digest('hex');

// SHA-256 of the complete pre-highlighting Studio JSON payload, including attachment order.
const baseline={
  "ask": "2dcc6a762d49a7052b3da616ff96dc0c24fe4749db676a9b7d226cc896c62e06",
  "aider change": "41236445ee8d54a6be417f26981ed47779fcc7156a3c85e618764efdd847173a",
  "aider create": "9b05f894d7db38a7c8d8ca89d43c778691cd275e2c11d6724b8596c3b1145d88",
  "aider port": "5081f9d57703d59d403a4860908f740cbb8f1e9901dcfd2134f91def65774324",
  "aider multipart": "8009302e154883a66bf0b7190d13e23e02dd634f4ced11b5f28d0ecc6afa3cde",
  "aider-explicit change": "be95d37d23cb7c98689e892ace228ff748f4fbfbe1df14964723f4422e956690",
  "aider-explicit create": "2955c8989eb1a88703b926e6b2c5031c451e7cb7b0c97fb3e49c9aa3f62e8740",
  "aider-explicit port": "0b2dfc0274a69868fb00b014ffaf9ae561cc2c66a16654936d01137c5ad4c496",
  "aider-explicit multipart": "90acecba053da4bdea91a39704a349e17160f216057da30b67245a16ac78176e",
  "v4a change": "2ea3fe7295bb7f48cd80ca36065bdd5f8cf92d614833148a0b7817bdc05d9f2c",
  "v4a create": "48809c5be31d803ef448548a663dd3ed0d0333ee0411c7e86b135279010b8314",
  "v4a port": "66955c792828d70668fb7d87f8e1930f310a240e81f3d3df97b2fbe6457afea1",
  "v4a multipart": "228463d7ce53f6fe55e1d88acb05c02a788f552aae8ebfc1beb844f8d4992566"
};

for(const [name,input] of Object.entries(cases)){
 test(name+' keeps pre-change outgoing bytes and Explorer matches the Studio bridge',async()=>{
  const trace={extraKinds:['screenshot','resource']};
  const packet=composeRequest(input,trace);
  assert.equal(digest(packet),baseline[name]);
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
