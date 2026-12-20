// Physical-pixel geometry regression for normal, narrow and zoom/DPI-scaled controls.
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {openBrowser,sleep} from './browser-session.mjs';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
const output=path.join(root,'artifacts/check/volume-bars');
const browser=await openBrowser(path.join(output,'profile-'+Date.now()));
const results=[];
try{
 await browser.call('Page.navigate',{url:pathToFileURL(path.join(root,'source/GameStudio.Content/Data/index.html')).href});
 for(let n=0;n<100&&!await browser.evaluate('!!window.gameStudioShell');n++)await sleep(30);
 await browser.evaluate(`for(const id of ['gameModeControls','gamePlaybackControls']){const el=document.getElementById(id);el.hidden=false;el.style.setProperty('display','flex','important')}`);
 for(const width of [1440,430])for(const ratio of [.8,1,1.1,1.25,1.5,1.75,2]){
  await browser.call('Emulation.setDeviceMetricsOverride',{width,height:700,deviceScaleFactor:ratio,mobile:false});
  await browser.evaluate(`new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)))`);
  const move=(x,y)=>browser.call('Input.dispatchMouseEvent',{type:'mouseMoved',x,y});
  const opacity=async()=>{await browser.evaluate('new Promise(resolve=>requestAnimationFrame(()=>resolve()))');return browser.evaluate("getComputedStyle(document.getElementById('gameVolume')).opacity")};
  await move(1,1);
  assert.equal(await opacity(),'0');
  await browser.evaluate("document.getElementById('gameVolume').focus()");
  assert.equal(await opacity(),'1');
  await browser.evaluate("document.getElementById('gameVolume').blur()");
  const mute=await browser.evaluate("document.getElementById('gameMuteBtn').getBoundingClientRect().toJSON()");
  await move(mute.x+10,mute.y+10);
  assert.equal(await opacity(),'1');
  await move(mute.x-20,mute.y+10);
  assert.equal(await opacity(),'1');
  const result=await browser.evaluate(`(()=>{const slider=document.getElementById('gameVolume');const bars=[...slider.querySelectorAll('rect:not([hidden])')];const boxes=bars.map(bar=>bar.getBoundingClientRect());const buttons=['gameMuteBtn','gameReloadBtn','gameFullscreenBtn'].map(id=>document.getElementById(id).getBoundingClientRect());return {controlGaps:[buttons[0].left-boxes.at(-1).right,buttons[1].left-buttons[0].right,buttons[2].left-buttons[1].right],ratio:devicePixelRatio,widths:boxes.map(r=>r.width*devicePixelRatio),gaps:boxes.slice(1).map((r,i)=>(r.left-boxes[i].right)*devicePixelRatio),attributes:bars.map(bar=>['x','y','width','height'].map(key=>Number(bar.getAttribute(key)))),clip:{x:slider.getBoundingClientRect().x-1,y:slider.getBoundingClientRect().y,width:slider.clientWidth+2,height:slider.clientHeight,scale:1}};})()`);
  assert.equal(result.widths.length,24);
  assert.ok(result.controlGaps.every(gap=>Math.abs(gap-6)<.02),'Equal visible 6px control gaps '+width+' @ '+ratio+' '+JSON.stringify(result.controlGaps));
  assert.ok(Math.max(...result.widths)-Math.min(...result.widths)<.02,'Equal physical widths '+width+' @ '+ratio);
  assert.ok(Math.max(...result.gaps)-Math.min(...result.gaps)<.02,'Equal physical gaps '+width+' @ '+ratio);
  assert.ok(result.attributes.flat().every(Number.isInteger),'Whole physical-pixel geometry');
  const image=await browser.call('Page.captureScreenshot',{format:'png',clip:result.clip});
  fs.writeFileSync(path.join(output,'bars-'+width+'-'+ratio+'.png'),Buffer.from(image.data,'base64'));
  results.push({width,...result});
 }
 fs.writeFileSync(path.join(output,'geometry.json'),JSON.stringify(results,null,2));
 console.log('PASS 24 equal-width, equal-gap bars at desktop/narrow widths across 80%, 100%, 110%, 125%, 150%, 175% and 200% pixel scales, with equal 6px visible control gaps.');
}finally{await browser.close();}
