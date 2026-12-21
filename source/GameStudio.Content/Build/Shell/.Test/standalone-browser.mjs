// Real standalone file-picker/drop and empty-workspace checks. Never writes a game.
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {openBrowser,sleep} from './browser-session.mjs';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
// Requires a current game exposing the scene-layout Data document.
const gameFile=process.env.GAMESTUDIO_GAME_HTML;
if(!gameFile)throw new Error('Set GAMESTUDIO_GAME_HTML to a current Willowmere game.html for this browser check.');
const output=path.join(root,'artifacts/App/check/host-startup');
const browser=await openBrowser(path.join(output,'standalone-'+Date.now()));
const {call,evaluate}=browser;
async function wait(expression,label){for(let n=0;n<600;n++){if(await evaluate(expression))return;await sleep(50);}for(const context of browser.contexts.values()){try{console.log('FRAME DEBUG',context.id,context.name,await evaluate(`({url:location.href,body:document.body?.innerText,host:document.getElementById('gamestudio-host')?.textContent,storage:typeof gameStorage})`,context));}catch{}}throw new Error(label+': '+JSON.stringify(await evaluate(`({body:document.body.innerText,errors:window.errors})`)));}
async function picker(file){const doc=await call('DOM.getDocument');const node=await call('DOM.querySelector',{nodeId:doc.root.nodeId,selector:'#gameFileInput'});await call('DOM.setFileInputFiles',{nodeId:node.nodeId,files:[file]});await evaluate(`document.getElementById('gameFileInput').dispatchEvent(new Event('change',{bubbles:true}))`);}
async function shot(name){const image=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(output,name+'.png'),Buffer.from(image.data,'base64'));}
try{
 await call('Page.addScriptToEvaluateOnNewDocument',{source:`if(window===top){window.errors=[];addEventListener('error',e=>errors.push(e.message));}`});
 await call('Page.navigate',{url:pathToFileURL(path.join(root,'source/GameStudio.Content/Data/index.html')).href});
 await wait(`!!window.gameStudioShell&&!document.getElementById('localToolbar').hidden`,'standalone ready');
 assert.equal(await evaluate(`document.getElementById('emptyWorkspace').hidden`),false);
 assert.equal(await evaluate(`document.getElementById('gameFrame').hidden`),true);
 assert.equal(await evaluate("document.getElementById('emptyTitle').textContent"),'Open a game');
 assert.equal(await evaluate("document.getElementById('localSaveStatus').hidden && document.getElementById('openGameBtn').hidden && !!document.getElementById('emptyOpenBtn').offsetWidth"),true);
 assert.equal(await evaluate("getComputedStyle(document.querySelector('.empty-card')).borderStyle"),'dashed');
 assert.equal(await evaluate("(()=>{let clicked=false;document.getElementById('gameFileInput').addEventListener('click',e=>{e.preventDefault();clicked=true},{once:true});document.getElementById('emptyOpenBtn').click();return clicked})()"),true);
 await shot('standalone-empty');
 await call('Emulation.setDeviceMetricsOverride',{width:430,height:760,deviceScaleFactor:1,mobile:false});
 assert.equal(await evaluate(`document.documentElement.scrollWidth<=innerWidth`),true);await shot('standalone-empty-narrow');
 await call('Emulation.clearDeviceMetricsOverride');
 await evaluate("(()=>{const transfer=new DataTransfer();transfer.items.add(new File(['invalid'],'Harbour.html',{type:'text/html'}));dispatchEvent(new DragEvent('drop',{dataTransfer:transfer,cancelable:true}));return document.getElementById('loadingCaption').textContent})()").then(text=>assert.equal(text,'Opening Harbour\u2026'));
 await wait("document.querySelector('.file-rejected') && document.getElementById('workspaceLoading').hidden",'file rejection');
 assert.equal(await evaluate("document.getElementById('emptyOpenBtn').textContent"),'Choose another file');
 assert.equal(await evaluate("document.getElementById('emptyDescription').textContent.includes('Harbour.html') && document.getElementById('projectNotice').hidden"),true);
 await shot('standalone-rejected');
 // A late host object must never acquire this document or receive its operations.
 await evaluate(`window.gameStudioDesktop={protocol:'gamestudio.wrapper-host/v1',request:()=>{throw new Error('Late host used');}}`);
 await picker(path.join(root,'source/GameStudio.Content/Data/Template/game-template.html'));
 await wait(`gameStudioShell.currentProject()==='game-template'&&!document.getElementById('gameFullscreenBtn').disabled`,'starter fully ready');
 assert.equal(await evaluate(`document.getElementById('editorModeBtn').getAttribute('aria-checked')`),'true');
 assert.equal(await evaluate(`document.getElementById('emptyWorkspace').hidden`),true);
 assert.equal(await evaluate("!!document.getElementById('openGameBtn').offsetWidth && !document.getElementById('localSaveStatus').hidden"),true);
 const before=await evaluate(`document.getElementById('gameFrame').srcdoc`);
 await evaluate(`(()=>{const dt=new DataTransfer();dt.items.add(new File(['<html>not a game</html>'],'wrong.html',{type:'text/html'}));dispatchEvent(new DragEvent('drop',{dataTransfer:dt,cancelable:true}));})()`);
 await wait(`document.getElementById('projectNotice').textContent.includes('not a self-contained')`,'invalid file warning');
 assert.equal(await evaluate(`document.getElementById('gameFrame').srcdoc`),before,'invalid replacement preserves running game');
 const twoD=fs.readFileSync(gameFile,'utf8');
 await evaluate(`(()=>{const dt=new DataTransfer();dt.items.add(new File([${JSON.stringify(twoD)}],'Willowmere.html',{type:'text/html'}));dispatchEvent(new DragEvent('dragenter',{dataTransfer:dt,cancelable:true}));})()`);
 assert.equal(await evaluate(`document.body.classList.contains('drop-ready')`),true);
 await shot('standalone-drop');
 await evaluate(`(()=>{const dt=new DataTransfer();dt.items.add(new File([${JSON.stringify(twoD)}],'Willowmere.html',{type:'text/html'}));dispatchEvent(new DragEvent('drop',{dataTransfer:dt,cancelable:true}));})()`);
 await wait(`gameStudioShell.currentProject()==='Willowmere'&&!document.getElementById('gameFullscreenBtn').disabled`,'2D fully ready');
 assert.equal(await evaluate(`document.body.classList.contains('drop-ready')`),false);
 assert.equal(await evaluate(`document.getElementById('editorModeBtn').getAttribute('aria-checked')`),'true');
 // Use the game's actual public storage SDK to verify embedded records and local progress.
 let gameContext;
 for(const context of browser.contexts.values()){
  try{if(await evaluate(`typeof window.gameStorage==='object'`,context)){gameContext=context;break;}}catch{}
 }
 assert.ok(gameContext,'real game storage SDK context');
 const state=await evaluate(`(async()=>{const client=await gameStorage.ready();return {status:await client.getAuthoringStatus(),record:client.getInitial('data','scene-layout')};})()`,gameContext);
 assert.equal(state.status.canSave,true);assert.ok(state.record?.payload,'2D embedded scene layout remains readable');
 await shot('standalone-2d-editor');
 const progress=await evaluate(`(async()=>{const client=await gameStorage.ready();const existing=await client.read('user','index-test');await client.save('user','index-test',{test:1},{expectedRevision:existing?.revision??null});return (await client.read('user','index-test')).payload;})()`,gameContext);
 assert.deepEqual(progress,{test:1});
 assert.equal(fs.readFileSync(gameFile,'utf8'),twoD,'source file untouched');
 await picker(path.join(root,'source/GameStudio.Engine/.Test/Fixtures/Games/virtual-village.html'));
 await wait(`gameStudioShell.currentProject()==='virtual-village'&&!document.getElementById('gameFullscreenBtn').disabled`,'3D fully ready');
 assert.equal(await evaluate(`document.getElementById('editorModeBtn').getAttribute('aria-checked')`),'true');
 await shot('standalone-3d-editor');
 await evaluate(`document.getElementById('gameMuteBtn').click()`);
 assert.equal(await evaluate(`document.getElementById('gameMuteBtn').getAttribute('aria-pressed')`),'true');
 await call('Page.bringToFront');
 await call('Emulation.setFocusEmulationEnabled',{enabled:true});
 const fullPoint=await evaluate(`(()=>{const r=document.getElementById('gameFullscreenBtn').getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2};})()`);
 await call('Input.dispatchMouseEvent',{type:'mousePressed',...fullPoint,button:'left',clickCount:1});
 await call('Input.dispatchMouseEvent',{type:'mouseReleased',...fullPoint,button:'left',clickCount:1});
 await sleep(300);
 assert.equal(await evaluate(`document.fullscreenElement===document.getElementById('gameSurface')`),true,JSON.stringify(await evaluate(`({notice:document.getElementById('projectNotice').textContent,enabled:document.fullscreenEnabled,allow:document.getElementById('gameFrame').allow})`)));
 await evaluate(`document.exitFullscreen()`);
 await evaluate(`document.getElementById('publishedModeBtn').click()`);
 await wait(`document.getElementById('publishedModeBtn').getAttribute('aria-checked')==='true'`,'published switch');
 await evaluate(`gameStudioShell.reloadGame()`);
 await wait(`!document.getElementById('gameFullscreenBtn').disabled`,'local reload');
 assert.equal(await evaluate(`document.getElementById('publishedModeBtn').getAttribute('aria-checked')`),'true','explicit reload retains selected mode');
 assert.deepEqual(await evaluate('errors'),[]);
 console.log('PASS Standalone empty/narrow layout, late-host exclusion, real picker/drop, invalid replacement, starter/2D/3D startup, Editor default, authored defaults, local progress, untouched original files, mode/audio/reload.');
}finally{await browser.close();}
