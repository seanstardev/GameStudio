// Run with node --experimental-websocket and a local Firefox installation.
// Use a new test profile, and a loopback WebDriver BiDi session owned by this test.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import {spawn} from 'node:child_process';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {setTimeout as wait} from 'node:timers/promises';
import {tools,starter} from './publisher-fixtures.mjs';

const [firefox]=process.argv.slice(2);
const root=fileURLToPath(new URL('../../../../artifacts/check/',import.meta.url));
fs.mkdirSync(root,{recursive:true});
const dir=fs.mkdtempSync(path.join(root,'player-firefox-'));
const profile=path.join(dir,'profile');
fs.mkdirSync(profile);
// Remote automation can otherwise relax file origins and hide lost progress.
fs.writeFileSync(path.join(profile,'user.js'),[
  'user_pref("remote.prefs.recommended", false);',
  'user_pref("security.fileuri.strict_origin_policy", true);',
  ''
].join('\n'));
const {bytes}=await tools.publish(starter);
fs.writeFileSync(path.join(dir,'game.html'),bytes);

async function session(test) {
  const child=spawn(firefox,['-headless','-no-remote','-profile',profile,'--remote-debugging-port','0','about:blank'],
    {windowsHide:true,stdio:['ignore','pipe','pipe']});
  let output='',socket;
  for(const stream of [child.stderr,child.stdout])stream.on('data',part=>output+=part);
  const closed=new Promise(resolve=>child.on('exit',resolve));
  try{
    for(let i=0;i<160&&!output.includes('WebDriver BiDi listening on');i++)await wait(100);
    const port=output.match(/WebDriver BiDi listening on ws:\/\/[^:]+:(\d+)/)?.[1];
    assert.ok(port,output.slice(-350));
    socket=new WebSocket('ws://127.0.0.1:'+port+'/session');
    await new Promise((resolve,reject)=>{socket.onopen=resolve;socket.onerror=()=>reject(Error('Firefox connection failed'));});
    let id=0;
    function call(method,params){
      return new Promise((resolve,reject)=>{
        const timer=setTimeout(()=>reject(Error('Firefox timeout '+method)),20000);
        socket.onmessage=event=>{
          const reply=JSON.parse(event.data);
          if(reply.method==='log.entryAdded')console.log(JSON.stringify(reply.params).slice(0,680));if(reply.id!==id)return;
          clearTimeout(timer);
          if(reply.type==='error')reject(Error(reply.message));else resolve(reply.result);
        };
        socket.send(JSON.stringify({method,params,id:++id}));
      });
    }
    const {capabilities}=await call('session.new',{capabilities:{alwaysMatch:{}}});
    console.log('Firefox',capabilities.browserVersion,'strict file-origin check');
    await call('session.subscribe',{events:['log.entryAdded']});
    const {contexts}=await call('browsingContext.getTree',{});
    const {context}=contexts[0];
    await call('script.addPreloadScript',{functionDeclaration:'()=>{addEventListener("error",e=>console.warn("startup",e.message,e.lineno,e.colno,e.filename))}'});
    const run=async(name,expression)=>{
      await call('browsingContext.navigate',{context,url:pathToFileURL(path.join(dir,name)).href,wait:'complete'});
      const reply=await call('script.evaluate',{target:{context},awaitPromise:true,
        expression:'(async()=>{for(let i=0;i<200&&!window.gameStorage;i++)await new Promise(r=>setTimeout(r,40));if(!window.gameStorage)throw Error(location.href+" "+document.body?.innerText.slice(0,400));const c=await window.gameStorage.ready();return '+expression+';})()'});
      assert.equal(reply.type,'success',reply.exceptionDetails?.text);
      return reply.result.value;
    };
    await test(run);
    await call('browser.close',{});
    await Promise.race([closed,wait(3000)]);
  }finally{
    socket?.close();
    if(child.exitCode===null)child.kill();
    await closed;
  }
}

await session(async run=>{
  assert.equal(await run('game.html',"(await c.save('user','slot-1',{score:123},{expectedRevision:null})).record.payload.score"),123);
});
fs.mkdirSync(path.join(dir,'moved'));
await session(async run=>{
  for (const [name,expected] of [['game.html',123],['renamed.html',null],['moved/game.html',null],['game.html',123]]) {
    if (name!=='game.html') fs.copyFileSync(path.join(dir,'game.html'),path.join(dir,name));
    const score=await run(name,`(async()=>{
      const status=c.userStatus();
      if(!status.canSave) throw Error(status.reason);
      const record=await c.read('user','slot-1');
      return record===null ? 'empty' : record.payload.score;
    })()`);
    console.log(name,score);
    assert.equal(score,expected??'empty','Unexpected file-origin behaviour for '+name);
  }
});
console.log('PASS Firefox restart and strict file isolation. Renamed and moved copies cannot see the original save.');
