import fs from 'node:fs';
import vm from 'node:vm';
import assert from 'node:assert/strict';
import {test} from 'node:test';
const guide=fs.readFileSync(process.env.GAMESTUDIO_GUIDE_ROOT?process.env.GAMESTUDIO_GUIDE_ROOT+'/agent-reference.txt':new URL('../../../Data/Agent/agent-reference.txt',import.meta.url),'utf8');
const example=guide.split('### Startup error boundary')[1].match(/```js\r?\n([\s\S]*?)```/)[1];
for(const failure of [null,'initialise','acknowledge'])test('startup reference example: '+(failure||'success'),async()=>{
 const calls=[],error=new Error('Required startup fixture failed');
 await vm.runInNewContext('(async()=>{'+example+'})()',{
  initialiseGame:async()=>{calls.push('initialise');if(failure==='initialise')throw error;},
  gameHost:{ready:async()=>{calls.push('ready');if(failure==='acknowledge')throw error;},fail:reason=>{assert.equal(reason,error);calls.push('failed');}},
  startGameLoop:()=>calls.push('loop'),showStartupError:message=>{assert.equal(message,'Game could not start: '+error.message);calls.push('shown');}
 });
 assert.deepEqual(calls,failure==='initialise'?['initialise','failed','shown']:failure==='acknowledge'?['initialise','ready','failed','shown']:['initialise','ready','loop']);
});
