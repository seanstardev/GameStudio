// Historical HTML sidebar fixture; reads the frozen pre-retirement shell only.
// Private Chromium UI fixture; no live projects/providers or OS clipboard/editor actions.
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {openBrowser,sleep} from './browser-session.mjs';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
const owner=path.join(root,'artifacts/App/check/ui-feedback');
fs.mkdirSync(owner,{recursive:true});
const archived=process.env.GAMESTUDIO_SHELL_HTML||path.join(root,'artifacts/App/check/portable-engine-audit/baseline/index.html');
const shell=fs.readFileSync(archived,'utf8').replace(/<script>[\s\S]*?<\/script>/g,'');
const fixture=path.join(owner,'fixture.html');fs.writeFileSync(fixture,shell);
const browser=await openBrowser(fs.mkdtempSync(path.join(owner,'browser-profile-')));
const {call,evaluate}=browser;
const checkToggleAlignment=async id=>{
 const offsets=await evaluate(`(()=>{const button=document.getElementById(${JSON.stringify(id)}),svg=button.querySelector('svg'),path=svg.querySelector('path'),b=button.getBoundingClientRect(),s=svg.getBoundingClientRect(),ink=path.getBBox(),matrix=path.getScreenCTM(),center=new DOMPoint(ink.x+ink.width/2,ink.y+ink.height/2).matrixTransform(matrix);return [s.x+s.width/2-b.x-b.width/2,s.y+s.height/2-b.y-b.height/2,center.x-b.x-b.width/2,center.y-b.y-b.height/2]})()`);
 assert.ok(offsets.every(offset=>Math.abs(offset)<.1),`${id}: SVG and visible chevrons centred within button (${offsets})`);
};
try{
 await call('Emulation.setDeviceMetricsOverride',{width:1200,height:850,deviceScaleFactor:1,mobile:false});
 await call('Page.navigate',{url:pathToFileURL(fixture).href});
 for(let attempt=0;attempt<150;attempt++){
  if(await evaluate('!!document.getElementById("gamestudio-shell")'))break;
  await sleep(50);
 }
 assert.equal(await evaluate('!!document.getElementById("gamestudio-shell")'),true,'Private shell document is loaded before importing its modules');
 await evaluate(`(async()=>{
  const modules=JSON.parse(document.getElementById('gamestudio-shell').textContent);
  const url=code=>URL.createObjectURL(new Blob([code],{type:'text/javascript'}));
  const rangeUrl=url(modules['history-range.js']);
  const {StudioPanel}=await import(url(modules['studio-panel.js'].replace("'./history-range.js'",JSON.stringify(rangeUrl))));
  const {ProjectTabs}=await import(url(modules['project-tabs.js']));
  window.requests=[];const native={request:async(action,options)=>{requests.push({action,options});return {ok:true};}};
  localStorage.setItem('gamestudio-studio-collapsed','false');
  window.panel=new StudioPanel();
  window.tabs=new ProjectTabs(native,()=>{},()=>{},()=>{},()=>{});
  tabs.render({sessionId:'first',tabs:[{id:'first',name:'First Game'},{id:'second',name:'Second Game'},{id:'third',name:'Third Game'},{id:'fourth',name:'Fourth Game'}]});
  panel.showTab('history');
 })()`);
 await sleep(200);
 assert.equal(await evaluate(`document.getElementById('activityPane')`),null);
 assert.equal(await evaluate(`document.getElementById('studioActivityTab')`),null);
 assert.equal(await evaluate(`document.getElementById('railActivity')`),null);
 assert.equal(await evaluate(`JSON.parse(document.getElementById('gamestudio-shell').textContent)['activity-panel.js']`),undefined);
 assert.equal(await evaluate('panel.collapsed'),true,'Every shell starts collapsed, including with an older expanded preference');
 await checkToggleAlignment('expandStudio');
 await evaluate(`document.getElementById('expandStudio').click()`);
 assert.equal(await evaluate('panel.collapsed'),false);
 await checkToggleAlignment('collapseStudio');
 await call('Emulation.setDeviceMetricsOverride',{width:600,height:850,deviceScaleFactor:1,mobile:false});await sleep(300);
 assert.equal(await evaluate('panel.collapsed'),true);
 await checkToggleAlignment('expandStudio');
 assert.equal(await evaluate(`(()=>{const r=document.getElementById('gamePane').getBoundingClientRect();return r.width>480&&r.height>450})()`),true);
 assert.equal(await evaluate(`(()=>{const rows=[...document.querySelectorAll('.project-tab')],active=document.querySelector('.project-tab.selected');return document.getElementById('projectTabs').classList.contains('wrapped')&&active.offsetTop===Math.max(...rows.map(row=>row.offsetTop))})()`),true);
 const shot=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(owner,'compact.png'),Buffer.from(shot.data,'base64'));
 await evaluate(`document.getElementById('expandStudio').click()`);assert.equal(await evaluate('panel.collapsed'),false);
 await checkToggleAlignment('collapseStudio');
 await call('Emulation.setDeviceMetricsOverride',{width:1200,height:850,deviceScaleFactor:1,mobile:false});await sleep(300);
 assert.equal(await evaluate('panel.collapsed'),false);
 assert.equal(await evaluate(`document.querySelector('.project-tab.selected').offsetTop===document.querySelector('.project-tab:not(.selected)').offsetTop`),true);
 for(const scale of [1,1.25,1.5,2]){
  await call('Emulation.setDeviceMetricsOverride',{width:1200,height:850,deviceScaleFactor:scale,mobile:false});
  await evaluate(`panel.setCollapsed(false)`);await sleep(80);
  await checkToggleAlignment('collapseStudio');
  const collapse=await evaluate(`(()=>{const b=document.getElementById('collapseStudio').getBoundingClientRect(),p=document.getElementById('studioPane').getBoundingClientRect();return {y:b.y+b.height/2-p.y,path:document.querySelector('#collapseStudio path').getAttribute('d'),size:document.querySelector('#collapseStudio svg').getBoundingClientRect().width}})()`);
  await evaluate(`panel.setCollapsed(true)`);await sleep(80);
  await checkToggleAlignment('expandStudio');
  const expand=await evaluate(`(()=>{const b=document.getElementById('expandStudio').getBoundingClientRect(),p=document.getElementById('studioPane').getBoundingClientRect();return {y:b.y+b.height/2-p.y,path:document.querySelector('#expandStudio path').getAttribute('d'),size:document.querySelector('#expandStudio svg').getBoundingClientRect().width}})()`);
  assert.equal(expand.path,collapse.path,'Expand and collapse use identical artwork');
  assert.equal(expand.size,collapse.size,'Expand and collapse use identical icon frames');
  assert.ok(Math.abs(expand.y-collapse.y)<=1,`Matching header/rail alignment at scale ${scale}: ${expand.y} vs ${collapse.y}`);
 }
 await call('Emulation.setDeviceMetricsOverride',{width:1200,height:850,deviceScaleFactor:1,mobile:false});
 await evaluate(`panel.setCollapsed(false)`);await sleep(80);
 const wide=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(owner,'wide.png'),Buffer.from(wide.data,'base64'));
 console.log('PASS Native-only activities leave no HTML tab/rail/module; History/Logs, compact rail, centred toggles and wrapped tabs remain functional.');
}finally{await browser.close();}
