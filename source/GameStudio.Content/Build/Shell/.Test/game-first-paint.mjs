import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {openBrowser,sleep} from './browser-session.mjs';

const root=fileURLToPath(new URL('../../../../../',import.meta.url));
const template=fs.readFileSync(path.join(root,'source/GameStudio.Content/Data/Template/game-template.html'),'utf8');
const output=fs.mkdtempSync(path.join(root,'artifacts/check/boot-'));
const browser=await openBrowser(path.join(output,'profile'));
try {
  // Pause before the bridge runs and inspect the actual first paint, without modifying a game.
  const paused=template.split('<script data-gs-executable="bridge">')[0];
  const documents=[['standalone',paused],...process.argv.slice(2).map((file,index)=>
    ['patch-'+index,fs.readFileSync(file,'utf8').split('<script data-gs-executable="bridge">')[0]])];
  for (const [name,html] of documents) {
    const file=path.join(output,name+'.html');
    fs.writeFileSync(file,html);
    await browser.call('Page.navigate',{url:pathToFileURL(file).href});
    for(let i=0;i<100;i++){
      if(await browser.evaluate('location.pathname.endsWith("/'+name+'.html") && !!document.getElementById("boot-status")'))break;
      await sleep(50);
    }
    assert.equal(await browser.evaluate('getComputedStyle(document.getElementById("boot-status")).display'),'none');
    assert.equal(await browser.evaluate('getComputedStyle(document.documentElement).backgroundColor'),'rgb(0, 0, 0)');
    assert.equal(await browser.evaluate('document.body.innerText.trim()'),'');
    await browser.evaluate('document.body.innerHTML="<main>Ready</main>"');
    assert.equal(await browser.evaluate('getComputedStyle(document.documentElement).backgroundColor'),'rgba(0, 0, 0, 0)');
    await browser.evaluate('document.body.innerHTML="<pre role=alert>Game could not start</pre>"');
    assert.equal(await browser.evaluate('getComputedStyle(document.querySelector("pre")).color'),'rgb(238, 238, 238)');
    console.log('PASS',name,'black startup, handover and readable failure');
  }
} finally {
  await browser.close();
}
