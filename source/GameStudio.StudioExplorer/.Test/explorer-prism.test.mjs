import assert from 'node:assert/strict';
import {test} from 'node:test';
import vm from 'node:vm';
import {workerSource} from '../../GameStudio.Content/Build/Highlighting/worker-source.mjs';

test('the shared Prism worker returns offsets into compact source without reformatting it',()=>{
 const data=[
  {language:'js',text:'function inc(n){return n+1;}'},
  {language:'json',text:'{"items":[1,2,3],"ok":true}'},
  {language:'html',text:'<section><b id="test">Hi</b></section>'},
  {language:'css',text:'a{color:#fff;margin:0}'}
 ];
 const before=structuredClone(data);
 let results;
 const worker={postMessage:value=>{results=value;}};
 worker.self=worker;
 vm.runInNewContext(workerSource,worker);
 worker.onmessage({data});
 assert.deepEqual(data,before);
 for(const [index,ranges] of results.entries()){
  assert.ok(ranges.length>0);
  assert.equal(ranges.length%3,0);
  for(let at=0;at<ranges.length;at+=3){
   assert.ok(ranges[at]<ranges[at+1]&&ranges[at+1]<=data[index].text.length);
  }
 }
});
