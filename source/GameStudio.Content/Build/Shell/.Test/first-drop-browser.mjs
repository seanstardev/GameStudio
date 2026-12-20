import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {openBrowser,sleep} from './browser-session.mjs';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
const output=path.join(root,'artifacts/App/check/first-drop');
const browser=await openBrowser(path.join(output,'profile-'+Date.now()));
const game=fs.readFileSync(path.join(root,'source/GameStudio.Content/Workspace/games/Willowmere/game.html'),'utf8');
async function ready(expression,attempts=120){for(let n=0;n<attempts;n++){if(await browser.evaluate(expression))return true;await sleep(50);}return false;}
try{
 await browser.call('Log.enable');
 for(let attempt=0;attempt<12;attempt++){
  await browser.call('Page.navigate',{url:pathToFileURL(path.join(root,'source/GameStudio.Content/Data/index.html')).href});
  assert.equal(await ready(`!!window.gameStudioShell&&!document.getElementById('localToolbar').hidden`),true);
  await browser.evaluate(`(()=>{const dt=new DataTransfer();dt.items.add(new File([${JSON.stringify(game)}],'Willowmere.html',{type:'text/html'}));dispatchEvent(new DragEvent('dragenter',{dataTransfer:dt,cancelable:true}));dispatchEvent(new DragEvent('drop',{dataTransfer:dt,cancelable:true}));})()`);
  const ok=await ready(`document.getElementById('editorModeBtn').getAttribute('aria-checked')==='true'&&!document.getElementById('gameFullscreenBtn').disabled`,240);
  if(!ok){
   const contexts=[];for(const context of browser.contexts.values()){try{contexts.push(await browser.evaluate(`({url:location.href,ready:document.readyState,body:document.body?.innerText,html:document.documentElement?.outerHTML.slice(0,1500),bootstrap:document.getElementById('gamestudio-host')?.textContent,storage:typeof gameStorage})`,context));}catch{}}
   fs.writeFileSync(path.join(output,'failure.json'),JSON.stringify({attempt,contexts,diagnostics:browser.diagnostics},null,2));
   console.log(JSON.stringify({attempt,contexts,diagnostics:browser.diagnostics},null,2));throw new Error('First drop failed');
  }
  if(attempt===0){
   let painted=false;
   for(let tick=0;tick<160&&!painted;tick++){
    for(const context of browser.contexts.values()){
     try{painted=await browser.evaluate(`location.href==='about:srcdoc'&&!!document.querySelector('canvas')&&!document.getElementById('bootLoader')`,context);if(painted)break;}catch{}
    }
    if(!painted)await sleep(50);
   }
   assert.equal(painted,true,'The actual game paints and dismisses its own loading screen');
   const shot=await browser.call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(output,'first-drop-success.png'),Buffer.from(shot.data,'base64'));}
  console.log('PASS First drop into fresh page '+(attempt+1));
 }
}finally{await browser.close();}
