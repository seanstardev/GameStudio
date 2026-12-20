import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {openBrowser,sleep} from './browser-session.mjs';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
const game=fs.readFileSync(path.join(root,'source/GameStudio.Content/Data/Template/game-template.html'),'utf8');
const output=path.join(root,'artifacts/App/check/thin-wrapper-20261130');
const browser=await openBrowser(path.join(output,'chromium-'+Date.now()));
try{
 await browser.call('Page.addScriptToEvaluateOnNewDocument',{source:`if(window===top){
 window.errors=[];window.calls=[];addEventListener('error',e=>errors.push(e.message));
 window.gameStudioDesktop={protocol:'gamestudio.wrapper-host/v1',request:async(action,o={})=>{
 calls.push(action);
 if(action==='host-startup')return {ok:true,value:{protocol:'gamestudio.wrapper-host/v1',hostSessionId:'fixture-host',host:{name:'Fixture',kind:'test'},game:{id:'fixture-game',title:'Fixture'},modes:{allowed:['editor','published'],initial:'editor'},storage:{owner:'host',access:{data:'read-write',user:'read-write',settings:'read-write'}},controls:{reload:true,fullscreen:'host',audio:true},audio:{muted:true,volume:1},ui:{studioWarnings:'host'}}};
 if(action==='game-source')return {ok:true,value:{hostSessionId:'fixture-host',gameId:'fixture-game',loadId:'fixture-load',name:'Fixture',html:${JSON.stringify(game)}}};
 if(action==='game-audio-state')return {ok:true,value:{muted:true,volume:1}};
 if(action==='engine'){
  if(o.command!=='storage')throw new Error('Unexpected engine command');
  const request=JSON.parse(o.json);
  const result=request.action==='ready'?{available:true,records:[],deferred:[],capabilities:{kinds:['data','user','settings'],maxRecordBytes:2097152,historyKinds:['data']},status:{version:1,canSave:true,changesAtRisk:false}}:request.action==='list'?[]:null;
  return {ok:true,value:JSON.stringify({channel:request.channel,sessionId:request.sessionId,requestId:request.requestId,ok:true,result})};
 }
 if(['log','game-startup-state','game-reload-ready','game-audio','game-fullscreen'].includes(action))return {ok:true,value:{accepted:true}};
 throw new Error('Obsolete wrapper route: '+action);
 }};
 }`});
 await browser.call('Page.navigate',{url:pathToFileURL(path.join(root,'source/GameStudio.Content/Data/index.html')).href});
 let ready=false;
 for(let n=0;n<200;n++){
  ready=await browser.evaluate(`document.getElementById('editorModeBtn')?.getAttribute('aria-checked')==='true'&&document.getElementById('workspaceLoading').hidden&&document.getElementById('gamePane').getAttribute('aria-busy')==='false'`);
  if(ready)break;await sleep(50);
 }
 assert.equal(ready,true,JSON.stringify(await browser.evaluate(`({errors,body:document.body.innerText,calls})`)));
 assert.deepEqual(await browser.evaluate('errors'),[]);
 assert.equal(await browser.evaluate(`['validate','importDiff','changeHistory','history','renameProject','projectSettings','openProject'].some(key=>key in gameStudioShell)`),false);
 assert.equal(await browser.evaluate(`!!document.getElementById('projectSettingsDialog')`),false);
 assert.equal(await browser.evaluate(`document.getElementById('authoringRisk')===null`),true);
 await browser.evaluate(`gameStudioShell.reloadGame()`);
 const reloaded=`calls.filter(action=>action==='game-source').length>=2&&
  document.getElementById('gameModeStatus').hidden&&document.getElementById('workspaceLoading').hidden&&
  document.getElementById('gameVolume').getAttribute('aria-disabled')==='false'`;
 for(let n=0;n<200&&!await browser.evaluate(reloaded);n++)await sleep(50);
 assert.equal(await browser.evaluate(reloaded),true,'Reload must finish before testing the audio controls');
 assert.equal(await browser.evaluate(`gameStudioShell.currentProject()`),'Fixture');
 // Offline validation uses the shared parser modules. Check the embedded sources
 // independently of the restricted desktop API asserted above.
 for(const name of ['module-validation.js','vendor/acorn.js','vendor/module-lexer.js']){
  const expected=fs.readFileSync(new URL('../'+name,import.meta.url),'utf8');
  const embedded=await browser.evaluate(`JSON.parse(document.getElementById('gamestudio-shell').textContent)[${JSON.stringify(name)}]`);
  assert.ok(embedded===expected,'Offline validation source differs from '+name);
 }
 await browser.call('Page.bringToFront');
 const mute=await browser.evaluate(`(()=>{const r=document.getElementById('gameMuteBtn').getBoundingClientRect();return {x:r.left+r.width/2,y:r.top+r.height/2};})()`);
 await browser.call('Input.dispatchMouseEvent',{type:'mouseMoved',...mute});
 for(const [fraction,expected] of [[0,0],[.5,50],[1,100]]){
  const point=await browser.evaluate(`(()=>{const r=document.querySelector('#gameVolume svg').getBoundingClientRect();return {x:r.left+Math.max(.05,Math.min(r.width-.05,r.width*${fraction})),y:r.top+r.height/2};})()`);
  await browser.call('Input.dispatchMouseEvent',{type:'mousePressed',...point,button:'left',clickCount:1});
  await browser.call('Input.dispatchMouseEvent',{type:'mouseReleased',...point,button:'left',clickCount:1});
  assert.equal(await browser.evaluate(`Number(document.getElementById('gameVolume').getAttribute('aria-valuenow'))`),expected,'Pointer maps actual bar bounds to '+expected+'%');
 }
 console.log('PASS Thin wrapper loads a real game, completes storage/mode startup, reloads, forwards only narrow operations and exposes no diff/history/workspace API.');
}finally{await browser.close();}
