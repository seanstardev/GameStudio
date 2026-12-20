// Explicit local test. Run with paths to esbuild, a Chromium browser and playwright-core/index.mjs.
// Execute only the controlled starter fixture created here, never input games.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {spawnSync} from 'node:child_process';
import {runtimeModule} from '../../../GameStudio.Content/Build/publisher-runtime.mjs';
import {fixture,tools} from './publisher-fixtures.mjs';

const [esbuild,browser,driver] = process.argv.slice(2);
if (!driver) throw new Error('Supply esbuild, a Chromium executable and playwright-core/index.mjs.');
const {chromium} = await import(pathToFileURL(driver).href);
const root = fileURLToPath(new URL('../../../../artifacts/check/',import.meta.url));
fs.mkdirSync(root,{recursive:true});
const dir = fs.mkdtempSync(path.join(root,'publish-offline-'));
const toolsPath = fileURLToPath(new URL('../../../GameStudio.Content/Build/publishing-tools.mjs',import.meta.url));
const starter = await fixture((_,set,get) => {
  set('host/main.js',get('host/main.js').lines.join('\n') + [
    '', 'const storage = await window.gameStorage.ready();',
    'const map = await storage.read("data","map");',
    'document.body.dataset.proof = [gameMode.current,gameMode.hosted,map.payload.door].join("-");'
  ].join('\n'));
});
fs.writeFileSync(path.join(dir,'runtime.mjs'),runtimeModule);
const source = [
  'import * as runtime from "./runtime.mjs";',
  'import {createPublishingTools} from ' + JSON.stringify(toolsPath) + ';',
  'const {inspect,plan,publish} = createPublishingTools(runtime);',
  'const input = Uint8Array.from(atob("' + starter.toString('base64') + '"), c => c.charCodeAt(0));',
  'try {',
  'const {gameUid,hash} = await inspect(input);',
  'const change = await plan({kind:"data",key:"map",operation:"put",current:null,',
  'payload:JSON.stringify({door:42}),expectedRevision:null,id:"offline",count:0});',
  'const {bytes} = await publish(input,{gameUid,hash,changes:[change]});',
  'document.body.textContent = btoa(Array.from(bytes,b => String.fromCharCode(b)).join(""));',
  '} catch (error) {document.body.textContent = String(error);}'
].join('\n');

const built = spawnSync(esbuild,['--bundle','--platform=browser','--format=esm','--target=es2022'],{
  input:source,cwd:dir,windowsHide:true,maxBuffer:8*1024*1024
});
assert.equal(built.status,0,built.stderr?.toString() ?? built.error?.message);
async function open(name,bytes,check) {
  const file = path.join(dir,name);
  fs.writeFileSync(file,bytes);
  // Each launch owns its temporary profile. No access to the publisher's storage on replay.
  const instance = await chromium.launch({executablePath:browser,headless:true});
  try {
    const context = await instance.newContext({offline:true});
    const page = await context.newPage();
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.goto(pathToFileURL(file).href);
    const result = await check(page);
    assert.deepEqual(errors,[]);
    return result;
  } finally {
    await instance.close();
  }
}
const html = '<!doctype html><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src \'none\';script-src data:"><script type="module" src="data:text/javascript;base64,'
  + built.stdout.toString('base64') + '"></script><body>pending</body>';
const result = await open('publish.html',html,async page => {
  await page.waitForFunction(() => document.body.textContent !== 'pending');
  return page.locator('body').textContent();
});
assert.ok(result.startsWith('PCFET0NUWVB'),result.slice(0,180));
const bytes = Buffer.from(result,'base64');
const report = await tools.inspect(bytes);
assert.equal(report.data[0].key,'map');
await open('game.html',bytes,async page => {
  await page.waitForFunction(() => document.body.dataset.proof || document.querySelector('pre[role=alert]'));
  assert.equal(await page.locator('body').getAttribute('data-proof'),'published-false-42');
});
console.log('PASS offline publish and direct Published play with embedded Data',report.hash,dir);
