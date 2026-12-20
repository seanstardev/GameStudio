// Historical HTML sidebar fixture. Current acceptance is NativeUi --native-history.
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {openBrowser,sleep} from './browser-session.mjs';
const root=fileURLToPath(new URL('../../../../../',import.meta.url)),output=path.join(root,'artifacts/App/check/fullscreen');
const browser=await openBrowser(path.join(output,'history-profile-'+Date.now()));
try{
 await browser.call('Page.navigate',{url:pathToFileURL(process.env.GAMESTUDIO_SHELL_HTML||path.join(root,'artifacts/App/check/portable-engine-audit/baseline/index.html')).href});
 for(let n=0;n<100&&!await browser.evaluate('!!window.gameStudioShell');n++)await sleep(50);
 await browser.evaluate(`(async()=>{
 const sources=JSON.parse(document.getElementById('gamestudio-shell').textContent);
 const dependency=URL.createObjectURL(new Blob([sources['history-range.js']],{type:'text/javascript'}));
 const url=URL.createObjectURL(new Blob([sources['studio-panel.js'].replace("'./history-range.js'",JSON.stringify(dependency))],{type:'text/javascript'}));
 const {StudioPanel}=await import(url);const panel=new StudioPanel();panel.setCollapsed(false);
 panel.renderHistory(Array.from({length:6},(_,i)=>({name:'fixture-'+i,record:{summary:'History entry '+(i+1),createdAt:'2026-11-29T10:00:00Z',undo:{state:i<3?'undone':'applied'},operations:[]}})));
 document.querySelectorAll('.diff-row')[5].click();
 })()`);
 await sleep(100);
 const result=await browser.evaluate(`(()=>{const b=document.querySelector('.diff-info'),s=b.querySelector('svg'),r=b.getBoundingClientRect(),q=s.getBoundingClientRect();return {circles:s.querySelectorAll('circle').length,dx:q.x+q.width/2-r.x-r.width/2,dy:q.y+q.height/2-r.y-r.height/2,fits:q.width<=r.width-8&&q.height<=r.height-8,selection:[...document.querySelectorAll('.diff-row')].map(b=>b.getAttribute('aria-pressed'))};})()`);
 assert.equal(result.circles,0);assert.ok(result.fits);assert.ok(Math.abs(result.dx)<.1&&Math.abs(result.dy)<.1);
 assert.deepEqual(result.selection,['false','false','false','true','true','true']);
 const clip=await browser.evaluate(`(()=>{const r=document.getElementById('studioPane').getBoundingClientRect();return {x:r.x,y:r.y,width:r.width,height:r.height,scale:1};})()`);
 const image=await browser.call('Page.captureScreenshot',{format:'png',clip});fs.writeFileSync(path.join(output,'history-info.png'),Buffer.from(image.data,'base64'));
 fs.writeFileSync(path.join(output,'history-info.json'),JSON.stringify(result,null,2));
 console.log('PASS Information glyph has no inner circle, fits and centres exactly; applied selection excludes already-undone entries.');
}finally{await browser.close();}
