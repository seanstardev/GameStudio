import {test} from 'node:test';
import assert from 'node:assert/strict';
import {ApplyDiagnostics} from '../apply-diagnostics.js';
import {desktopFolderAccess} from '../desktop-folder.js';

function fixture(write) {
  let now=0,sequence=0;const timers=new Map(),events=[];
  const trace=new ApplyDiagnostics(write||((record)=>events.push(record)),{
    clock:()=>now,utc:()=>new Date(now).toISOString(),
    schedule:(fn,delay)=>{const id=++sequence;timers.set(id,{fn,delay});return id;},
    cancel:id=>timers.delete(id)
  });
  return {trace,events,timers,advance:value=>{now=value;}};
}

test('slow stages emit one pending observation and retain the operation until real completion',async()=>{
  const f=fixture(),scope=f.trace.begin('source-apply','diff-test');let complete;
  const original=new Promise(resolve=>complete=resolve);
  const running=f.trace.step('write-game',()=>original);
  f.advance(10500);
  const timer=[...f.timers.values()][0];assert.equal(timer.delay,10000);timer.fn();
  assert.equal(f.events.at(-1).event,'still-waiting');
  assert.equal(f.trace.active,scope);
  assert.equal(f.events.at(-1).durationMs,10500);
  f.advance(14000);complete('committed');assert.equal(await running,'committed');
  assert.equal(f.events.at(-1).event,'completed');assert.equal(f.timers.size,0);
  f.trace.finish(scope,'completed');assert.equal(f.trace.active,null);
  assert.equal(new Set(f.events.map(e=>e.operation)).size,1);
});

test('throwing, rejected and never-resolving writers cannot block or replace operation outcomes',async()=>{
  for(const write of [()=>{throw Error('log disk unavailable');},()=>Promise.reject(Error('offline')),()=>new Promise(()=>{})]){
    const f=fixture(write),scope=f.trace.begin('source-apply'),failure=Error('original failure');
    assert.equal(await f.trace.step('read-preview',()=>42),42);
    await assert.rejects(f.trace.step('write-game',()=>{throw failure;}),error=>error===failure);
    assert.equal(f.timers.size,0);f.trace.finish(scope,'failed');
  }
});

test('idle work emits nothing; diagnostic records are bounded and do not contain request payloads',async()=>{
  const f=fixture();await f.trace.step('read-history',()=>1);assert.equal(f.events.length,0);
  const scope=f.trace.begin('source-apply','not-safe/private?value');
  for(let i=0;i<300;i++)await f.trace.step('read-history',()=>({source:'SECRET_SOURCE'}));
  f.trace.finish(scope,'completed');
  assert.ok(f.events.length<=513);assert.ok(f.events.at(-1).suppressed>0);
  assert.equal(f.events.at(-1).event,'completed');
  assert.ok(!JSON.stringify(f.events).includes('SECRET_SOURCE'));
  assert.ok(!JSON.stringify(f.events).includes('not-safe'));
});

test('desktop round-trip stages preserve native errors and hide paths and contents',async()=>{
  const f=fixture(),scope=f.trace.begin('source-apply');
  const bridge={request:async(action)=>action==='choose'
    ? {ok:true,value:{path:'',name:'project',kind:'directory',projectName:'test'}}
    : {ok:false,error:{name:'IOError',message:'original IO error'}}};
  const directory=await desktopFolderAccess(bridge,f.trace).choose();
  await assert.rejects(directory.getFileHandle('secret-file-name.json'),{name:'IOError',message:'original IO error'});
  f.trace.finish(scope,'failed');
  assert.ok(f.events.some(e=>e.stage==='bridge-stat-workspace'));
  assert.ok(!JSON.stringify(f.events).includes('secret-file-name'));
});
