// Windows integration. Build NativeUi into a private artifacts/check directory first.
import {spawn} from 'node:child_process';
import {randomUUID} from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import {createInterface} from 'node:readline';
import {pathToFileURL} from 'node:url';
import assert from 'node:assert/strict';
import {starter,catalogOf,fixture} from './publisher-fixtures.mjs';
import {encodeGame} from '../../Library/game-html.mjs';

const [exe,browser,driver]=process.argv.slice(2);
const {chromium}=await import(pathToFileURL(driver).href);
const id=randomUUID().replaceAll('-','');
const root=path.resolve(path.dirname(exe),'isolation-'+id);
const project=path.join(root,'Workspace/games/Fixture');
const game=path.join(project,'game.html');
const index=pathToFileURL(path.join(root,'Data/index.html')).href;
const uid=(await catalogOf(starter)).gameUid;
// The starter can be compressed. Update both identity and manifest before encoding.
const alternate=await catalogOf(await fixture(root=>{root.gameUid='uid_'+randomUUID().replaceAll('-','');}));
const loader=alternate.entries.find(entry=>entry.path==='host/bridge.js').lines.join('\n');
const other=Buffer.from(await encodeGame(JSON.stringify(alternate),loader));
assert.notEqual((await catalogOf(other)).gameUid,uid);
console.log('Private fixture',root,'game',uid,'slot-1');

let native,lines,exit,context,direct,editor,control;
async function expectNative(command,expected){
  if(command)native.stdin.write(command+'\n');
  for(;;){
    const line=await lines.next();
    assert.ok(!line.done,'Native fixture closed before '+command);
    if(line.value.startsWith('ISOLATION ')){
      assert.equal(line.value,'ISOLATION '+expected,command);
      break;
    }
  }
}

async function startNative(){
  native=spawn(exe,['--save-isolation',id],{windowsHide:true,stdio:['pipe','pipe','inherit']});
  exit=new Promise(resolve=>native.once('exit',resolve));
  lines=createInterface({input:native.stdout})[Symbol.asyncIterator]();
  await expectNative(null,'ready');
  assert.deepEqual(fs.readFileSync(game),starter);
}

async function stopNative(){
  if(native.exitCode===null)native.stdin.end('close\n');
  const code=await exit;
  assert.equal(code,0,'Native fixture failed. See native diagnostics above.');
}

async function open(buffer){
  const page=await context.newPage();
  await page.goto(index);
  const chooser = page.waitForEvent('filechooser');
  await page.locator('#emptyOpenBtn').click();
  await (await chooser).setFiles({name:'game.html',mimeType:'text/html',buffer});
  await page.waitForFunction(()=>document.getElementById('editorModeBtn').getAttribute('aria-checked')==='true');
  const frame=await (await page.locator('#gameFrame').elementHandle()).contentFrame();
  await initialize(frame,'editor');
  return frame;
}

async function initialize(frame,mode){
  await frame.waitForFunction(()=>window.gameStorage && window.gameMode?.current);
  assert.equal(await frame.evaluate(async()=>{
    window.client=await gameStorage.ready();
    if(!client.userStatus().canSave)throw Error(client.userStatus().reason);
    return gameMode.current;
  }),mode);
}

async function startBrowser(){
  context=await chromium.launchPersistentContext(path.join(root,'profile'),{
    executablePath:browser,headless:true,offline:true
  });
  console.log(browser,context.browser().version());
  direct=await context.newPage();
  await direct.goto(pathToFileURL(game).href);
  await initialize(direct,'published');
  editor=await open(starter);
  control=await open(other);
  // Ensure file-origin separation alone cannot explain this result.
  for (const page of [direct,editor.page()]){
    const names=await page.evaluate(async()=>(await indexedDB.databases()).map(db=>db.name));
    assert.ok(names.includes('gamestudio.player') && names.includes('gamestudio.index'),
      'This check needs a shared file storage namespace');
  }
  console.log('Both browser pages see the same two databases');
}

async function write(frame,score){
  await frame.evaluate(async score=>{
    await client.save('user','slot-1',{score},{expectedRevision:null});
  },score);
}

async function check(label,studio,local,player,second){
  await expectNative('read',studio??'empty');
  const file=path.join(project,'user/slot-1.json');
  assert.equal(fs.existsSync(file)?JSON.parse(fs.readFileSync(file)).payload.score:null,studio);
  for(const [frame,score] of [[editor,local],[direct,player],[control,second]]){
    assert.equal(await frame.evaluate(async()=>{
      const record=await client.loadUser('slot-1',value=>value);
      return record===null?null:record.payload.score;
    }),score,label);
  }
  assert.deepEqual(fs.readFileSync(game),starter);
  console.log(label,{studio,local,player,second});
}

async function restart(){
  await context.close();
  await stopNative();
  await startNative();
  await startBrowser();
}

try{
  await startNative();
  await startBrowser();
  await check('fresh',null,null,null,null);
  await Promise.all([expectNative('save',101),write(editor,201),write(direct,301),write(control,401)]);
  await check('concurrent writes',101,201,301,401);
  await restart();
  await check('restart',101,201,301,401);
  await expectNative('reset','empty');
  await check('Studio reset',null,201,301,401);
  await restart();
  await check('Studio reset persisted',null,201,301,401);
  await expectNative('recreate',102);
  await check('Studio recreate',102,201,301,401);
  const page=editor.page();
  await editor.evaluate(()=>window.beforeReset=true);
  await page.click('#userSavesBtn');
  await page.click('#resetProgress');
  await page.waitForSelector('#userSavesBtn',{state:'hidden'});
  editor=await (await page.locator('#gameFrame').elementHandle()).contentFrame();
  await editor.waitForFunction(()=>!window.beforeReset && window.gameStorage && window.gameMode?.current==='editor');
  await initialize(editor,'editor');
  await check('index reset',102,null,301,401);
  await restart();
  await check('index reset persisted',102,null,301,401);
  await write(editor,202);
  await restart();
  await check('index recreate persisted',102,202,301,401);
}finally{
  try{await context?.close();}finally{if(native)await stopNative();}
}
console.log('PASS save isolation');
