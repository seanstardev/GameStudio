// Private Chromium layout/boundary regression. No provider pages or live game writes.
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {openBrowser,sleep} from './browser-session.mjs';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
const output=process.env.GAMESTUDIO_FULLSCREEN_EVIDENCE||path.join(root,'artifacts/App/check/fullscreen');
fs.mkdirSync(output,{recursive:true});
const browser=await openBrowser(path.join(output,'profile-'+Date.now()));
const {evaluate,call}=browser;
try{
 await call('Page.navigate',{url:pathToFileURL(process.env.GAMESTUDIO_SHELL_HTML||path.join(root,'source/GameStudio.Content/Data/index.html')).href});
 for(let n=0;n<100&&!await evaluate('!!window.gameStudioShell');n++)await sleep(50);
 assert.equal(await evaluate('!!window.gameStudioShell'),true);
 const game='<style>html,body{margin:0;height:100%;background:#136858;color:white;font:32px system-ui}body{display:grid;place-items:center}</style><div>Isolated game frame</div><script>let parentBlocked=false;try{parent.document.body}catch{parentBlocked=true}parent.postMessage({fixtureBoundary:true,parentBlocked,bridge:typeof window.gameStudioDesktop,shell:typeof window.gameStudioShell,token:Math.random()},"*");</script>';
 await evaluate(`(()=>{
 window.fixtureBoundary=null;window.gameStudioDesktop={privateFixture:true};
 addEventListener('message',e=>{if(e.source===document.getElementById('gameFrame').contentWindow&&e.data?.fixtureBoundary)window.fixtureBoundary=e.data;});
 const frame=document.getElementById('gameFrame');window.fixtureFrame=frame;frame.hidden=false;document.getElementById('gameSurface').hidden=false;document.getElementById('emptyWorkspace').hidden=true;frame.srcdoc=${JSON.stringify(game)};
 for(const id of ['gameModeControls','authoringRisk'])document.getElementById(id)?.removeAttribute('hidden');
 const next=document.createElement('div');next.id='futureGameControl';next.textContent='Future Studio control';next.style.cssText='height:40px;background:#821';document.getElementById('gamePane').prepend(next);
 const sibling=document.createElement('div');sibling.id='futureWorkspaceControl';sibling.textContent='Future workspace control';document.getElementById('workspace').append(sibling);
 })()`);
 for(let n=0;n<100&&!await evaluate('!!window.fixtureBoundary');n++)await sleep(50);
 const before=await evaluate('fixtureBoundary');
 assert.equal(before.parentBlocked,true);assert.equal(before.bridge,'undefined');assert.equal(before.shell,'undefined');
 assert.equal(await evaluate('!!document.getElementById("projectSettingsDialog")'),false,'Native settings has no duplicate HTML modal');
 await evaluate('gameStudioShell.setPresentation(true)');await sleep(100);

 const result=await evaluate(`(()=>{const visible=id=>{const e=document.getElementById(id);return !!e&&getComputedStyle(e).display!=='none'&&e.getBoundingClientRect().width>0&&e.getBoundingClientRect().height>0;};const frame=document.getElementById('gameFrame'),r=frame.getBoundingClientRect();return {mode:visible('gameModeControls'),risk:visible('authoringRisk'),futureGame:visible('futureGameControl'),futureWorkspace:visible('futureWorkspaceControl'),history:visible('studioPane'),frame:[r.x,r.y,r.width,r.height],viewport:[innerWidth,innerHeight],sameFrame:frame===fixtureFrame,sandbox:frame.getAttribute('sandbox'),boundary:fixtureBoundary};})()`);
 fs.writeFileSync(path.join(output,'layout.json'),JSON.stringify(result,null,2));
 const shot=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(output,'fullscreen.png'),Buffer.from(shot.data,'base64'));
 assert.deepEqual([result.mode,result.risk,result.futureGame,result.futureWorkspace,result.history],[false,false,false,false,false],'Only the game frame occupies fullscreen; present/future host controls stay hidden');
 assert.deepEqual(result.frame,[0,0,...result.viewport],'Game fills the viewport without host padding');
 assert.equal(result.sameFrame,true);assert.equal(result.boundary.token,before.token);assert.equal(result.sandbox,'allow-scripts allow-pointer-lock');
 await evaluate('document.getElementById("applicationBusy").hidden=false');
 assert.equal(await evaluate('getComputedStyle(document.getElementById("applicationBusy")).display'), 'flex','Required commit cover remains visible');
 await evaluate('document.getElementById("applicationBusy").hidden=true;gameStudioShell.setPresentation(false)');await sleep(100);
 assert.equal(await evaluate('getComputedStyle(document.getElementById("gameModeControls")).display'), 'flex');
 assert.equal(await evaluate('document.getElementById("authoringRisk")===null'), true);
 assert.equal(await evaluate('document.getElementById("gameFrame")===fixtureFrame&&fixtureBoundary.token==='+JSON.stringify(before.token)),true);
 await evaluate('gameStudioShell.setPresentation(true);gameStudioShell.setPresentation(false)');
 assert.equal(await evaluate('document.getElementById("authoringRisk")===null'),true);
 console.log('PASS Fullscreen host exclusion, full viewport, retained frame/sandbox/state, isolated game globals/parent access, commit cover and exact exit visibility.');
}finally{await browser.close();}
