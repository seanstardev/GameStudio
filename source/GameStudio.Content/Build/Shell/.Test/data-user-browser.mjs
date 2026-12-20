// Actual generated wrapper + actual template SDK; private memory transport, no live project writes.
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {openBrowser,sleep} from './browser-session.mjs';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
const game=fs.readFileSync(path.join(root,'source/GameStudio.Content/Data/Template/game-template.html'),'utf8');
const output=path.join(root,'artifacts/check/data-user-cutover-20261204/browser');
const browser=await openBrowser(path.join(output,'chrome-'+Date.now()));
const {call,evaluate}=browser;
let injection;
async function wait(expression){for(let n=0;n<400;n++){if(await evaluate(expression))return;await sleep(25);}throw new Error('Timed out: '+expression);}
async function frame(){
 for(const context of browser.contexts.values()){
  try{if(await evaluate(`typeof gameStorage==='object'`,context))return context;}catch{}
 }
 throw new Error('Actual template SDK context unavailable');
}
async function mode(value){await evaluate(`document.getElementById('${value}ModeBtn').click()`);await wait(`document.getElementById('${value}ModeBtn').getAttribute('aria-checked')==='true'`);}
async function raw(context,kind,action){
 return evaluate(`new Promise(resolve=>{const id='probe-'+crypto.randomUUID();const h=JSON.parse(document.getElementById('gamestudio-host').textContent);function reply(e){let r;try{r=JSON.parse(e.data)}catch{return}if(r.requestId!==id)return;removeEventListener('message',reply);resolve(r)}addEventListener('message',reply);parent.postMessage(JSON.stringify({channel:h.channel,sessionId:h.sessionId,requestId:id,action:'${action}',kind:'${kind}',key:'probe',...('${action}'==='save'?{payload:{x:1}}:{}),expectedRevision:null}),'*')})`,context);
}
async function page(readOnly){
 if(injection)await call('Page.removeScriptToEvaluateOnNewDocument',{identifier:injection});
 injection=(await call('Page.addScriptToEvaluateOnNewDocument',{source:`if(window===top){window.writes=[];window.reports=[];window.errors=[];addEventListener('error',e=>errors.push(e.message));
 const config={protocol:'gamestudio.wrapper-host/v1',hostSessionId:'host',host:{name:'Fixture',kind:'test'},game:{id:'game',title:'Game'},modes:{allowed:['editor','published'],initial:'editor'},storage:{owner:'host',access:{data:'${readOnly?'read-only':'read-write'}',user:'${readOnly?'read-only':'read-write'}'}},controls:{reload:true,audio:false,fullscreen:'disabled'},audio:{muted:true,volume:1},ui:{studioWarnings:'host'}};
 window.gameStudioDesktop={protocol:config.protocol,async request(action,options={}){
 if(action==='host-startup')return {ok:true,value:config};
 if(action==='game-source')return {ok:true,value:{hostSessionId:'host',gameId:'game',loadId:'load',name:'Game',html:${JSON.stringify(game)}}};
 if(action==='game-startup-state')reports.push(options.phase);
 if(action!=='engine')return {ok:true,value:{accepted:true}};
 const r=JSON.parse(options.json);let result=null;
 if(r.action==='ready')result={available:true,records:[],deferred:[],capabilities:{kinds:['data','user'],maxRecordBytes:2097152,historyKinds:['data']},status:{version:1,canSave:true,changesAtRisk:false}};
 if(r.action==='list')result=[];
 if(r.action==='authoring-status')result={version:1,canSave:true,changesAtRisk:false};
 if(r.kind==='data'&&r.action==='save'&&window.holdSave)await new Promise(resolve=>window.finishSave=resolve);
 if(r.action==='save'||r.action==='delete'){writes.push(r);result={saved:true,revision:'r'+writes.length,deleted:r.action==='delete'};}
 return {ok:true,value:JSON.stringify({channel:r.channel,sessionId:r.sessionId,requestId:r.requestId,ok:true,result})};
 }};}`})).identifier;
 await call('Page.navigate',{url:pathToFileURL(path.join(root,'source/GameStudio.Content/Data/index.html')).href});
 await wait(`window.reports?.includes('ready')`);
}
try{
 await page(false);let context=await frame();
 assert.equal(await evaluate('writes.length'),0,'startup never writes Data defaults');
 const delayed=process.argv.includes('--late-save');
 await evaluate('window.holdSave='+delayed);
 await evaluate(`void(window.saving=(async()=>{const s=await gameStorage.ready();const d=await s.openDataDocument('layout',{defaults:{x:1}});await d.edit(p=>({...p,x:2}));return d.save()})())`,context);
 if(delayed){
  await wait('typeof window.finishSave==="function"');
  await sleep(32000);
  assert.equal(await evaluate('!document.getElementById("gameModeStatus").hidden && document.getElementById("gameModeStatus").textContent.includes("Still saving")'),true);
  await evaluate('window.holdSave=false;window.finishSave()');
 }
 const saved=await evaluate('window.saving',context);
 if(delayed)assert.equal(await evaluate('document.getElementById("gameModeStatus").hidden'),true);
 assert.equal(saved.saved,true);assert.equal(await evaluate('writes[0].kind'),'data');
 assert.equal(await evaluate(`'historyKind' in writes[0]`),false);
 await mode('published');
 assert.equal((await raw(context,'data','save')).error.code,'read-only');
 assert.equal((await raw(context,'data','delete')).error.code,'read-only');
 assert.equal(await evaluate('writes.length'),1,'Published Data writes stop inside trusted wrapper');
 assert.equal((await raw(context,'user','save')).ok,true);
 await mode('editor');assert.equal((await raw(context,'user','delete')).ok,true);
 assert.deepEqual(await evaluate('errors'),[]);
 assert.deepEqual(await evaluate("(async()=>{const c=await gameStorage.ready();return c.userStatus('progress')})()",context),{canSave:true,reason:null});
 await page(true);context=await frame();
 assert.deepEqual(await evaluate("(async()=>{const c=await gameStorage.ready();return c.userStatus('progress')})()",context),{canSave:false,reason:'read-only'});
 assert.equal(await evaluate("(async()=>{const c=await gameStorage.ready();try{await c.save('user','progress',{}, {expectedRevision:null})}catch(e){return e.code}})()",context),'read-only');
 for(const value of ['editor','published']){
  await mode(value);
  for(const kind of ['data','user'])for(const action of ['save','delete']){
   const result=await raw(context,kind,action);assert.equal(result.ok,false);assert.equal(result.error.code,'read-only');
  }
 }
 assert.equal(await evaluate('writes.length'),0,'all forbidden writes fail without reaching host transport');
 assert.deepEqual(await evaluate('errors'),[]);
 console.log('PASS Actual Data helper, no startup writes, Editor-only Data, User in both modes, and all eight read-only write/delete combinations blocked before host mutation.');
}finally{await browser.close();}
