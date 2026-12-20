import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {openBrowser,sleep} from './browser-session.mjs';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
const output=path.join(root,'artifacts/App/check/host-startup');
const html=fs.readFileSync(path.join(root,'source/GameStudio.Content/Data/Template/game-template.html'),'utf8');
const config={protocol:'gamestudio.wrapper-host/v1',hostSessionId:'host',host:{name:'Player',kind:'player'},game:null,modes:{allowed:['published'],initial:'published'},storage:{owner:'none',access:{data:'read-only',user:'none',settings:'none'}},controls:{reload:false,fullscreen:'disabled',audio:false},audio:{muted:true,volume:.4},ui:{studioWarnings:'host'}};
const browser=await openBrowser(path.join(output,'host-protocol-'+Date.now()));
const {call,evaluate}=browser;
let injection;
async function page(setup){
 if(injection)await call('Page.removeScriptToEvaluateOnNewDocument',{identifier:injection});
 const result=await call('Page.addScriptToEvaluateOnNewDocument',{source:`if(window===top){window.calls=[];window.errors=[];addEventListener('error',e=>errors.push(e.message));${setup}}`});injection=result.identifier;
 await call('Page.navigate',{url:pathToFileURL(path.join(root,'source/GameStudio.Content/Data/index.html')).href});
 await wait(`!!window.gameStudioShell`);
}
async function wait(expression){for(let n=0;n<300;n++){if(await evaluate(expression))return;await sleep(30);}throw new Error('Timed out: '+expression+' '+await evaluate('document.body.innerText'));}
const transport=(packet,extra='')=>`window.packet=${JSON.stringify(packet)};window.gameStudioDesktop={protocol:'gamestudio.wrapper-host/v1',request:async(action,options)=>{calls.push(action);${extra}if(action==='host-startup')return {ok:true,value:packet};if(action==='game-source')return {ok:true,value:{name:packet.game?'Player game':'',html:packet.game?${JSON.stringify(html)}:'',hostSessionId:'host',gameId:packet.game?.id??null,loadId:'fixture'}};if(['game-startup-state','log'].includes(action))return {ok:true};throw new Error('Forbidden route '+action);}};`;
try{
 await page(transport(config));await wait(`calls.includes('game-startup-state')`);
 assert.equal(await evaluate(`document.getElementById('emptyTitle').textContent`),'No game is open');
 assert.equal(await evaluate(`document.getElementById('emptyOpenBtn').hidden&&document.getElementById('localToolbar').hidden&&document.getElementById('gameFrame').hidden`),true);
 const image=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(output,'host-empty.png'),Buffer.from(image.data,'base64'));
 const player=structuredClone(config);player.game={id:'game',title:'Player game'};
 await page(transport(player));await wait(`document.getElementById('gameModeStatus').textContent==='Playing the game'`);
 assert.equal(await evaluate(`document.getElementById('editorModeBtn').hidden`),true);
 assert.equal(await evaluate(`['gameReloadBtn','gameFullscreenBtn','gameMuteBtn'].every(id=>document.getElementById(id).disabled)`),true);
 assert.equal(await evaluate(`document.getElementById('gameVolume').getAttribute('aria-disabled')`),'true');
 assert.equal(await evaluate(`calls.includes('engine')`),false,'no-storage host must not receive storage operations');
 await evaluate(`document.getElementById('publishedModeBtn').dispatchEvent(new KeyboardEvent('keydown',{key:'Home',bubbles:true,cancelable:true}))`);
 assert.equal(await evaluate(`document.getElementById('publishedModeBtn').getAttribute('aria-checked')`),'true','keyboard navigation honours allowed modes');
 assert.deepEqual(await evaluate('errors'),[]);
 const invalid=structuredClone(config);invalid.protocol='v999';
 await page(transport(invalid));await wait(`!document.getElementById('hostRetryBtn').hidden`);
 assert.equal(await evaluate(`calls.includes('game-source')`),false);
 assert.equal(await evaluate(`document.getElementById('localToolbar').hidden`),true);
 // Correct the host response and retry, retaining the declared host role.
 await evaluate(`packet.protocol='gamestudio.wrapper-host/v1';document.getElementById('hostRetryBtn').click()`);
 await wait(`document.getElementById('emptyTitle').textContent==='No game is open'`);
 await page(`window.gameStudioDesktop=null;`);await wait(`!document.getElementById('hostRetryBtn').hidden`);
 assert.equal(await evaluate(`document.getElementById('emptyOpenBtn').hidden`),true,'invalid declaration is not absence');
 await page(transport(config,`if(action==='host-startup')await new Promise(resolve=>setTimeout(resolve,200));`));
 assert.equal(await evaluate(`document.getElementById('localToolbar').hidden`),true);
 await wait(`document.getElementById('emptyTitle').textContent==='No game is open'`);
 // Shorten only the outer host timeout in this private fixture; no real-time 30s sleep.
 await page(`const nativeTimer=window.setTimeout;window.setTimeout=(fn,delay,...args)=>nativeTimer(fn,delay===30000?40:delay,...args);window.gameStudioDesktop={protocol:'gamestudio.wrapper-host/v1',request:()=>new Promise(()=>{})};`);
 await wait(`!document.getElementById('hostRetryBtn').hidden`);
 assert.equal(await evaluate(`document.getElementById('emptyDescription').textContent.includes('did not respond')`),true);
 assert.equal(await evaluate(`document.getElementById('localToolbar').hidden`),true);
 // Wrong-source packets are errors, never launched into the iframe.
 await page(transport(player,`if(action==='game-source'&&!window.correctSource)return {ok:true,value:{hostSessionId:'old-host',gameId:'game',loadId:'old',name:'Wrong game',html:'<script>top.bad=true</script>'}};`));
 await wait(`!document.getElementById('hostRetryBtn').hidden`);
 assert.equal(await evaluate(`document.getElementById('gameFrame').srcdoc`),'');
 assert.equal(await evaluate(`typeof bad`),'undefined');
 await evaluate(`window.correctSource=true;packet.storage.owner='host';document.getElementById('hostRetryBtn').click()`);
 await wait(`document.getElementById('gameModeStatus').textContent==='Playing the game'`);
 assert.equal(await evaluate(`calls.filter(action=>action==='host-startup').length`),1,'source retry cannot renegotiate the configured persistence owner');
 assert.equal(await evaluate(`calls.includes('engine')`),false);
 console.log('PASS Hosted empty view, restricted Published player, no-persistence adapter, invalid/null/slow/timed-out host with no standalone fallback, Retry and stale source rejection.');
}finally{await browser.close();}
