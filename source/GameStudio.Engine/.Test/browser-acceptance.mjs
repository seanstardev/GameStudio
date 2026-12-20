// Optional emitted-runtime acceptance. Owns a fresh private Chromium profile only.
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {randomUUID} from 'node:crypto';
import {openBrowser,sleep} from '../../GameStudio.Content/Build/Shell/.Test/browser-session.mjs';

const here=path.dirname(fileURLToPath(import.meta.url));
const emitted=path.resolve(process.argv[2]||path.join(here,'bin/Release/net9.0/Emitted'));
const files=fs.readdirSync(emitted).filter(name=>name.endsWith('.html')).sort();
assert.equal(files.length,3,'Run the independent C# test executable first to emit all three frozen games.');
const profile=path.join(here,'BrowserProfiles',randomUUID());
const browser=await openBrowser(profile);
const wait=async predicate=>{
 for(let i=0;i<300;i++){if(await predicate())return;await sleep(50);}
 throw new Error('Emitted game did not finish standalone startup.');
};
try{
 await browser.call('Network.enable');
 await browser.call('Network.setBlockedURLs',{urls:['http://*','https://*']});
 for(const name of files){
  await browser.call('Page.navigate',{url:pathToFileURL(path.join(emitted,name)).href});
  await wait(()=>browser.evaluate('!!window.gameHost&&!!window.gameMode&&!!window.gameStudioProject'));
  assert.equal(await browser.evaluate('window.gameHost.hosted'),false,'No hidden native host: '+name);
  assert.equal(await browser.evaluate('window.gameMode.current'),'published','Standalone published mode: '+name);
  const result=await browser.evaluate(`(async()=>{
   await gameStudioProject.importModule('host/main.js');
   const probe=await gameStudioProject.importModule('lib/engine-probe.js');
   return {label:probe.label,answer:(await probe.late()).answer,paths:gameStudioProject.inventory().map(x=>x.path)};
  })()`);
  assert.equal(result.label,'café');assert.equal(result.answer,42);
  assert.ok(result.paths.includes('host/main.js')&&result.paths.includes('lib/engine-late.js'));
  await sleep(150);
  assert.equal(await browser.evaluate('Array.from(document.querySelectorAll("[role=alert]")).some(x=>x.textContent.includes("Game could not start"))'),false,'No startup failure: '+name);
  assert.deepEqual(await browser.evaluate('performance.getEntriesByType("resource").filter(x=>/^https?:/.test(x.name)).map(x=>x.name)'),[],'No HTTP runtime dependency: '+name);
  assert.equal(await browser.evaluate('typeof window.gameStudioShell'), 'undefined','Game receives no Studio shell: '+name);
  console.log('PASS '+name+': C# emitted container starts offline, preserves Unicode, imports embedded dynamic modules, and has no Studio host.');
 }
}finally{
 await browser.close();
 assert.equal(path.dirname(path.resolve(profile)),path.resolve(here,'BrowserProfiles'));
 for(let attempt=0;attempt<5;attempt++){
  try{fs.rmSync(profile,{recursive:true,force:true});break;}
  catch(error){if(attempt===4)throw error;await sleep(200);}
 }
}
