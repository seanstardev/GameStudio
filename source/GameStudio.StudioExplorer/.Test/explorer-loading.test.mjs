import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import vm from 'node:vm';

const source=readFileSync(new URL('../loading.js',import.meta.url),'utf8');
function fixture(){
 const panel={hidden:true},label={},frames=new Map(),timers=new Map();
 let id=0;
 function schedule(queue,fn){queue.set(++id,fn);return id;}
 function tick(queue){
  for(const [key,fn] of [...queue])if(queue.delete(key))fn();
 }
 const api=vm.runInNewContext(source+';({startLoading,showDocument,trackLoading})',{
  $:key=>key==='explorer-loading'?panel:label,
  document:{hidden:false,documentElement:{dataset:{}},querySelector:()=>({setAttribute(){}})},performance:{now:()=>0},
  requestAnimationFrame:fn=>schedule(frames,fn),cancelAnimationFrame:key=>frames.delete(key),
  setTimeout:fn=>schedule(timers,fn),clearTimeout:key=>timers.delete(key)
 });
 return {...api,panel,label,frame:()=>tick(frames),advance:()=>tick(timers)};
}

test('short operations stay quiet, overlapping work and errors release their own loading state',async()=>{
 const ui=fixture();
 ui.startLoading('quick')();
 ui.advance();
 assert.ok(ui.panel.hidden);
 const finish=ui.startLoading('folder');
 const end=ui.startLoading('game',0);
 ui.advance();
 assert.equal(ui.label.textContent,'game');
 end();
 assert.equal(ui.label.textContent,'folder');
 finish();
 assert.ok(ui.panel.hidden);
 await assert.rejects(ui.trackLoading('failed',Promise.reject(new Error('denied'))),/denied/);
 ui.advance();
 assert.ok(ui.panel.hidden);
});

test('large sources yield a paint, rapid navigation cancels stale work and restores small files immediately',()=>{
 const ui=fixture(),large={title:'large.js',text:'x'.repeat(150000)},seen=[];
 ui.showDocument(large,()=>seen.push('first'));
 assert.equal(ui.panel.hidden,false);
 ui.frame();
 assert.deepEqual(seen,[]);
 ui.showDocument(large,()=>seen.push('second'));
 ui.frame();ui.frame();
 assert.deepEqual(seen,['second']);
 ui.showDocument({text:'small'},()=>seen.push('small'));
 assert.ok(ui.panel.hidden);
 ui.showDocument(large,()=>seen.push('last'));
 ui.advance();ui.frame();ui.frame();ui.advance();
 assert.deepEqual(seen,['second','small','last']);
 assert.ok(ui.panel.hidden);
});
