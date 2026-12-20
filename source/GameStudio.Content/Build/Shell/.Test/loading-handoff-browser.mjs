// Loading covers source acquisition, never the game's own startup or delayed readiness.
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {openBrowser,sleep} from './browser-session.mjs';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
const output=path.join(root,'artifacts/check/loading-handoff-20261204');
const config={protocol:'gamestudio.wrapper-host/v1',hostSessionId:'host',host:{name:'Fixture',kind:'test'},
 game:{id:'game',title:'Own startup'},modes:{allowed:['published'],initial:'published'},
 storage:{owner:'host',access:{data:'read-only',user:'none',settings:'none'}},
 controls:{reload:true,fullscreen:'browser',audio:false},audio:{muted:true,volume:1},ui:{studioWarnings:'host'}};
const game=`<!doctype html><style>body{margin:0;background:#103c40;color:white;display:grid;place-content:center;height:100vh;font:32px sans-serif}</style>
 <h1>The game's own startup screen</h1><script>
 const host=JSON.parse(document.getElementById('gamestudio-host').textContent);
 parent.postMessage({fixture:'own-startup'},'*');
 addEventListener('message',event=>{
  if(event.data==='confirm-mode')parent.postMessage(JSON.stringify({channel:host.modes.channel,sessionId:host.sessionId,requestId:'initial',action:'ready',mode:'published',accepted:true}),'*');
  if(event.data==='finish-startup')parent.postMessage(JSON.stringify({channel:host.lifecycle,sessionId:host.sessionId,requestId:'boot',action:'ready'}),'*');
 });</script>`;
const source={hostSessionId:'host',gameId:'game',loadId:'load',name:'Own startup',html:game};
const browser=await openBrowser(path.join(output,'chrome-'+Date.now()));
const {call,evaluate}=browser;
async function wait(expression){
 for(let n=0;n<300;n++){if(await evaluate(expression))return;await sleep(20);}
 throw new Error('Timed out: '+expression+' '+JSON.stringify(await evaluate('document.body.innerText')));
}
const visible=`!document.getElementById('gameFrame').hidden&&document.getElementById('workspaceLoading').hidden&&document.getElementById('emptyWorkspace').hidden`;
try{
 await call('Page.addScriptToEvaluateOnNewDocument',{source:`if(window===top){
 window.reports=[];window.errors=[];window.boots=0;window.emptyShown=false;
 addEventListener('error',e=>errors.push(e.message));
 addEventListener('message',e=>{if(e.data?.fixture==='own-startup')boots++;});
 new MutationObserver(()=>{if(document.getElementById('emptyWorkspace')?.hidden===false)emptyShown=true;}).observe(document,{subtree:true,attributes:true,childList:true});
 window.gameStudioDesktop={protocol:'gamestudio.wrapper-host/v1',request:async(action,options)=>{
  if(action==='host-startup')return new Promise(resolve=>window.releaseHost=()=>resolve({ok:true,value:${JSON.stringify(config)}}));
  if(action==='game-source')return new Promise(resolve=>window.releaseSource=()=>resolve({ok:true,value:${JSON.stringify(source)}}));
  if(action==='game-startup-state')reports.push(options.phase);
  return {ok:true,value:{accepted:true}};
 }};}`});
 await call('Page.navigate',{url:pathToFileURL(path.join(root,'source/GameStudio.Content/Data/index.html')).href});
 await wait(`!!window.releaseHost`);
 assert.equal(await evaluate(`!document.getElementById('workspaceLoading').hidden&&document.getElementById('emptyWorkspace').hidden`),true);
 await evaluate('releaseHost()');await wait('!!window.releaseSource');
 assert.equal(await evaluate(`!document.getElementById('workspaceLoading').hidden`),true,'source acquisition remains covered');
 await evaluate('releaseSource()');await wait('boots===1');
 assert.equal(await evaluate(visible),true,'game is uncovered before mode confirmation or final readiness');
 assert.equal(await evaluate(`document.getElementById('gamePane').getAttribute('aria-busy')`),'true');
 assert.equal(await evaluate(`document.getElementById('publishedModeBtn').disabled&&document.getElementById('gameFullscreenBtn').disabled`),true);
 assert.equal(await evaluate(`reports.includes('ready')`),false,'showing startup cannot fabricate readiness');
 await evaluate(`document.getElementById('gameFrame').contentWindow.postMessage('confirm-mode','*')`);
 await wait(`document.getElementById('publishedModeBtn').getAttribute('aria-checked')==='true'`);
 assert.equal(await evaluate(`reports.includes('ready')`),false);
 await sleep(250);
 assert.equal(await evaluate(visible),true,'pending startup remains visible');
 const shot=await call('Page.captureScreenshot',{format:'png'});
 fs.writeFileSync(path.join(output,'own-game-startup.png'),Buffer.from(shot.data,'base64'));
 await evaluate(`document.getElementById('gameFrame').contentWindow.postMessage('finish-startup','*')`);
 await wait(`reports.includes('ready')`);
 assert.equal(await evaluate(visible),true);
 assert.equal(await evaluate(`document.getElementById('gamePane').getAttribute('aria-busy')`),'false');
 assert.equal(await evaluate(`document.getElementById('gameReloadBtn').disabled||document.getElementById('gameFullscreenBtn').disabled`),false);
 await evaluate(`void gameStudioShell.reloadGame()`);
 await wait(`!document.getElementById('workspaceLoading').hidden`);
 await evaluate('releaseSource()');await wait('boots===2');
 assert.equal(await evaluate(visible),true,'reload also hands startup back to the game');
 assert.equal(await evaluate(`document.getElementById('gameFullscreenBtn').disabled`),true);
 assert.equal(await evaluate('emptyShown'),false,'loading/reload must not flash the new workspace');
 assert.deepEqual(await evaluate('errors'),[]);
 console.log('PASS Delayed handshake/source stay covered; game startup is visible before readiness; readiness and reload gating remain independent; no empty-workspace flash.');
}finally{await browser.close();}
