// Run against freshly built offline artifacts. Only use trusted games for the playable index test.
import assert from 'node:assert/strict';
import {createHash} from 'node:crypto';
import {execFile} from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {promisify} from 'node:util';
import {starter,fixture,tools} from './publisher-fixtures.mjs';

const [browser,driver,harness,...games]=process.argv.slice(2);
const {chromium}=await import(pathToFileURL(driver).href);
const root=fileURLToPath(new URL('../../../../',import.meta.url));
const native=path.resolve(harness);
const index=new URL('../../../GameStudio.Content/Data/index.html',import.meta.url);
const explorer=new URL('../../../../StudioExplorer.html',import.meta.url);
const dir=fs.mkdtempSync(path.join(path.dirname(native),'parity-'));
const digest=bytes=>createHash('sha256').update(bytes).digest('hex');
const instance=await chromium.launch({executablePath:browser,headless:true});
async function compare(name,input){
 console.log('Checking',name);
 const file=path.join(dir,'input.html');
 fs.writeFileSync(file,input);
 const context=await instance.newContext({offline:true});
 try{
  const pe=await context.newPage();
  await pe.goto(explorer.href);
  const measurement=await pe.evaluate(base64=>measurePublication(Uint8Array.from(atob(base64),c=>c.charCodeAt(0))).result,
   input.toString('base64'));
  assert.equal(measurement.error,undefined,name+' could not be measured');
  const page=await context.newPage();
  page.setDefaultTimeout(90000);
  await page.goto(index.href);
  await page.waitForSelector('#emptyOpenBtn');
  await page.setInputFiles('#gameFileInput',file);
  const [download]=await Promise.all([
   page.waitForEvent('download'),page.click('#publishHtmlBtn')
  ]);
  const published=fs.readFileSync(await download.path());
  await page.close();
  assert.equal(measurement.total,published.length,name+' PE size');
  assert.equal(measurement.hash,digest(published),name+' PE digest');
  const run=await promisify(execFile)(native,['--publishing'],{
   cwd:root,env:{...process.env,GAMESTUDIO_PUBLISH_GAME:file},windowsHide:true,timeout:150000
  });
  assert.match(run.stdout,/PASS Actual publisher exported/);
  const output=fs.readFileSync(path.join(path.dirname(native),'Published-Game.html'));
  assert.equal(digest(output),measurement.hash,name+' Studio digest');
  assert.ok(output.equals(published),name+' Studio and index bytes differ');
  assert.ok(output.equals((await tools.publish(output)).bytes),name+' republishing changed the bytes');
  console.log('PASS',name,output.length,measurement.hash);
 }finally{await context.close();}
}
try{
 await compare('starter',starter);
 await compare('unicode and mixed line endings',await fixture((catalog,set)=>{
  set('agents_docs/parity.md','Café 🌊\r\n雪\n</script>\n','text/markdown');
  set('data/test.json','{"title":"λ"}','application/json');
 }));
 for(const file of games)await compare(path.basename(path.dirname(file)),fs.readFileSync(file));
}finally{
 await instance.close();
 fs.rmSync(path.join(dir,'input.html'),{force:true});
 fs.rmdirSync(dir);
}
