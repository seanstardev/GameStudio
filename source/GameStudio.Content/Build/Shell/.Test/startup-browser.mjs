// Frozen pre-retirement startup oracle. Current host startup is covered separately.
// Actual generated shell + real game/SDK startup, isolated in-memory filesystem.
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {parseBundle,serializeBundle} from '../bundle.js';
import {openBrowser,sleep} from './browser-session.mjs';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
const projects=process.env.GAMESTUDIO_PROJECT_ROOT||path.join(root,'source/GameStudio.Content'),shell=process.env.GAMESTUDIO_SHELL_HTML||path.join(root,'source/GameStudio.Content/Build/Shell/.Test/LegacyShell/index.html');
// Keep the archived shell paired with immutable games. Explicit project roots still exercise local exports.
const examples=[['Willowmere','willowmere'],['Virtual Village','virtual-village'],['Starter','template']].map(([name,file])=>{
 const relative=name==='Starter'?'Data/Template/game-template.html':'Workspace/games/'+name+'/game.html';
 return [name,process.env.GAMESTUDIO_PROJECT_ROOT?path.join(projects,relative):path.join(root,'source/GameStudio.Engine/.Test/Fixtures/Games',file+'.html')];
});
const profile=path.join(root,'artifacts/App/browser-fixture','startup-'+Date.now());
const browser=await openBrowser(profile);
const wait=async(predicate,label='startup fixture')=>{for(let i=0;i<300;i++){if(await predicate())return;await sleep(50);}throw new Error('Timed out waiting for '+label+'.');};
let init;
async function gameContext(){
 for(const context of browser.contexts.values()){
  if(!context.sessionId||!context.auxData?.isDefault)continue;
  try{if(await browser.evaluate('!!window.gameStudioProject',context))return context;}catch{}
 }
 return null;
}
function bridge(html){
 // The frozen host validates the former header key. Only its in-memory input needs that alias.
 html=html.replace(/(<script type="application\/json" id="gamestudio-bundle">)([\s\S]*?)(<\/script>)/,(_,a,json,b)=>{
  const bundle=JSON.parse(json);
  return a+JSON.stringify({...bundle,containerUid:bundle.gameUid}).replace(/</g,'\\u003c')+b;
 });
 return `(()=>{if(window!==top)return;
 const files=new Map([['game.html',${JSON.stringify(html)}]]),dirs=new Set(['','diffs','diffs/history']);
 window.fixtureStartupMessages=[];window.fixtureWrites=0;
 window.addEventListener('message',event=>{try{const m=JSON.parse(event.data);if(m.channel==='gamestudio.lifecycle/v1')fixtureStartupMessages.push(m);}catch{}});
 const metadata=(p,kind)=>({path:p,name:p.split('/').pop()||'Fixture',kind,projectName:'Fixture'});
 window.gameStudioDesktop={async request(action,o={}){let value=null;
 if(action==='workspace-state'||action==='workspace-list')value={name:'Fixture',names:['Fixture'],busy:false,changesAtRisk:false};
 else if(action==='choose'||action==='restore')value=metadata('','directory');
 else if(action==='stat'){if(o.create){if(o.kind==='directory')dirs.add(o.path);else if(!files.has(o.path))files.set(o.path,'');}if(!files.has(o.path)&&!dirs.has(o.path))return {ok:false,error:{name:'NotFoundError',message:'Missing fixture file'}};value=metadata(o.path,dirs.has(o.path)?'directory':'file');}
 else if(action==='read'){if(!files.has(o.path))return {ok:false,error:{name:'NotFoundError',message:'Missing fixture file'}};value=Array.from(new TextEncoder().encode(files.get(o.path)));}
 else if(action==='entries'){value=[];const prefix=o.path?o.path+'/':'';for(const p of files.keys())if(p.startsWith(prefix)&&!p.slice(prefix.length).includes('/'))value.push(metadata(p,'file'));for(const p of dirs)if(p&&p!==o.path&&p.startsWith(prefix)&&!p.slice(prefix.length).includes('/'))value.push(metadata(p,'directory'));}
 else if(action==='write'||action==='storage-commit'){fixtureWrites++;throw new Error('Startup must not save.');}
 return {ok:true,value};}};
})();`;}
try{
 for(const [name,relative]of examples){
  for(const failed of [false,true]){
   const bundle=parseBundle(fs.readFileSync(relative,'utf8'));
   const main=bundle.entries.find(entry=>entry.path==='host/main.js');let source=main.lines.join('\n');
   const ready='await gameHost.ready();';assert.equal(source.split(ready).length,2,'Unique final ready call');
   if(name!=='Starter'){
    assert.equal(source.split('function frame(now){').length,2,'Unique gameplay loop');
    source=source.replace('function frame(now){','function frame(now){window.__startupFrames=(window.__startupFrames||0)+1;');
   }
   const reason='Fixture required service failed';
   if(failed)source=source.replace(ready,`await new Promise(resolve=>{window.__releaseStartup=resolve;});throw new Error('${reason}');`);
   main.lines=source.split('\n');
   if(init)await browser.call('Page.removeScriptToEvaluateOnNewDocument',{identifier:init});
   init=(await browser.call('Page.addScriptToEvaluateOnNewDocument',{source:bridge(serializeBundle(bundle))})).identifier;
   await browser.call('Page.navigate',{url:pathToFileURL(shell).href});
   await wait(()=>browser.evaluate('window.gameStudioShell?.currentProject()==="Fixture"'));
   let context;await wait(async()=>!!(context=await gameContext()));
   if(failed){
    await wait(()=>browser.evaluate('typeof window.__releaseStartup==="function"',context));
    await wait(()=>browser.evaluate('document.getElementById("gameModeStatus").textContent==="Preparing game…"'));
    await browser.evaluate('window.__releaseStartup()',context);
    await wait(()=>browser.evaluate('document.getElementById("gameModeStatus").textContent==='+JSON.stringify(reason)),'Studio failure reason for '+name);
    assert.equal(await browser.evaluate('document.getElementById("gameModeStatus").classList.contains("mode-refused")'),true);
    assert.equal(await browser.evaluate('fixtureStartupMessages.filter(m=>m.action==="failed").length'),1,'One failure reporter');
    assert.equal(await browser.evaluate('fixtureStartupMessages.some(m=>m.action==="ready")'),false,'Failed startup is never ready');
    await sleep(200);
    const frames=await browser.evaluate('window.__startupFrames||0',context);assert.equal(frames,0,'No gameplay loop survives failed startup');
    const error=await browser.evaluate('document.querySelector("[role=alert]")?.textContent||""',context);
    assert.match(error,/Game could not start: Fixture required service failed/);assert.ok(!error.includes('WebGL'));
    if(name==='Virtual Village'){
     await browser.evaluate('window.dispatchEvent(new KeyboardEvent("keydown",{code:"ArrowUp"}));document.getElementById("game").click()',context);
     assert.equal(await browser.evaluate('document.getElementById("start").hidden',context),false,'Normal input cannot dismiss fatal startup error');
     const output=path.join(root,'artifacts/App/check/startup-failure');fs.mkdirSync(output,{recursive:true});
     const shot=await browser.call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(output,'startup-failure-hosted.png'),Buffer.from(shot.data,'base64'));
    }
    console.log('PASS '+name+': non-WebGL failure reaches actual Studio UI once, clears preparation, shows game error and starts no gameplay loop.');
   }else{
    await wait(()=>browser.evaluate('document.getElementById("gameModeStatus").textContent==="Authoring tools enabled"'));
    assert.equal(await browser.evaluate('fixtureStartupMessages.filter(m=>m.action==="ready").length'),1);
    assert.equal(await browser.evaluate('fixtureStartupMessages.some(m=>m.action==="failed")'),false);
    if(name!=='Starter')await wait(()=>browser.evaluate('(window.__startupFrames||0)>0',context));
    console.log('PASS '+name+': successful startup acknowledges readiness and gameplay runs normally.');
   }
   assert.equal(await browser.evaluate('fixtureWrites'),0,'Startup makes no saves');
  }
 }
 if(init){await browser.call('Page.removeScriptToEvaluateOnNewDocument',{identifier:init});init=null;}
 for(const [name,relative]of examples){
  const bundle=parseBundle(fs.readFileSync(relative,'utf8')),main=bundle.entries.find(entry=>entry.path==='host/main.js');
  let source=main.lines.join('\n');
  if(name!=='Starter')source=source.replace('function frame(now){','function frame(now){window.__startupFrames=(window.__startupFrames||0)+1;');
  source=source.replace('await gameHost.ready();',"throw new Error('Standalone required service failed');");main.lines=source.split('\n');
  const file=path.join(profile,name.replaceAll(' ','-')+'-failed.html');fs.writeFileSync(file,serializeBundle(bundle));
  await browser.call('Page.navigate',{url:pathToFileURL(file).href});
  await wait(()=>browser.evaluate('document.querySelector("[role=alert]")?.textContent.includes("Game could not start: Standalone required service failed")'));
  assert.equal(await browser.evaluate('window.gameHost.hosted'),false);
  assert.equal(await browser.evaluate('window.gameMode.current'),'published');
  await sleep(100);assert.equal(await browser.evaluate('window.__startupFrames||0'),0);
  console.log('PASS '+name+': standalone startup failure shows actual error without a host or gameplay loop.');
 }
}finally{await browser.close();}
