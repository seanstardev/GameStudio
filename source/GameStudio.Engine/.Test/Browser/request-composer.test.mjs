import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import {composeRequest} from '../../Library/request-composer.mjs';

const read = path => fs.readFileSync(new URL('../../../GameStudio.Content/Data/Agent/'+path+'.txt', import.meta.url),'utf8');
const base = {
  mode:'project', id:'diff-example', uploadId:'123456789abc', task:'Keep {{TASK}} and $& verbatim.',
  template:read('Prompt/project-prompt'), format:'v4a', syntax:read('Patch/v4a'),
  inventory:'- a.js | 1 lines | 7 UTF-8 bytes\n', sources:[{name:'project-123456789abc.txt',bytes:99}]
};

test('Simulated requests preserve task placeholders and ordered draft references',()=>{
  const result=composeRequest({...base,extras:['map.png','café.txt']});
  assert.ok(result.launch.includes(base.task));
  assert.ok(result.launch.endsWith('["map.png","caf\\u00E9.txt"]'));
  assert.ok(result.instructions.includes(base.inventory));
  assert.deepEqual(result.files,['instruction-123456789abc.txt',base.sources[0].name,'map.png','café.txt']);
  assert.throws(()=>composeRequest({...base,template:base.template+'{{UNKNOWN}}'}));
  assert.throws(()=>composeRequest({...base,inventory:''}));
});
test('A multipart prototype remains separate from the source and snapshot',()=>{
  const sources=[1,2].map(i=>({name:'project-123456789abc-000'+i+'-of-0002.txt',bytes:2000+i}));
  const prototype={name:'starting-point-123456789abc.zip',entries:['demo.html','image.png']};
  const result=composeRequest({...base,sources,prototype,creation:read('Prompt/port-game-prompt'),
    screenshot:true,multipart:true,task:''});
  assert.deepEqual(result.files,['instruction-123456789abc.txt',...sources.map(x=>x.name),prototype.name,'screenshot-123456789abc.png']);
  assert.match(result.instructions,/ascending filename order/);
  assert.match(result.launch,/No additional changes/);
  assert.match(result.launch,/archive entries: demo.html, image.png/);
});
test('Prompt-only and Resource simulations do not attach game source',()=>{
  const prompt=composeRequest({...base,mode:'prompt'});
  assert.deepEqual(prompt,{launch:base.task,instructions:'',files:[]});
  const id='resource-'+'a'.repeat(32);
  const resource=composeRequest({...base,mode:'resource',id,template:read('Prompt/resource-prompt')});
  assert.ok(resource.instructions.includes('GAMESTUDIO_RESOURCE_BEGIN:'+id));
  assert.deepEqual(resource.files,['instruction.txt']);
});
