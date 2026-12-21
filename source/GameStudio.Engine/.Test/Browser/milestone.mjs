import {instrument} from './milestone-probe.mjs';
import {spawn} from 'node:child_process';
import {randomUUID} from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import {createInterface} from 'node:readline';
import {pathToFileURL} from 'node:url';
import assert from 'node:assert/strict';

const [exe,browser,driver]=process.argv.slice(2);
const {chromium}=await import(pathToFileURL(driver).href);
const id=randomUUID().replaceAll('-','');
const root=path.resolve(path.dirname(exe),'isolation-'+id);
const project=path.join(root,'Workspace/games/Fixture');
const game=path.join(project,'game.html');
const data=path.resolve('source/GameStudio.Content/Data');
const source=process.env.GAMESTUDIO_GAME_HTML;
if(!source)throw new Error('Set GAMESTUDIO_GAME_HTML to the Metroidvania game.html for this probe.');
const original=fs.readFileSync(source);
const buffer=await instrument(source);
console.log('Private fixture',root);
for(const dir of [project,'Data/Agent/Prompt','Data/Agent/Patch','Data/Template'])
  fs.mkdirSync(path.resolve(root,dir),{recursive:true});
for(const file of ['index.html','Agent/agent-reference.txt'])
  fs.copyFileSync(path.join(data,file),path.join(root,'Data',file));
fs.writeFileSync(game,buffer);
const directFile=path.join(root,'direct.html');
fs.writeFileSync(directFile,buffer);

async function run(action,expected){
  const native=spawn(exe,['--save-isolation',id],{windowsHide:true,stdio:['pipe','pipe','inherit']});
  const exit=new Promise(resolve=>native.once('close',resolve));
  const lines=createInterface({input:native.stdout})[Symbol.asyncIterator]();
  async function receive(){
    for(;;){
      const line=await lines.next();
      assert.ok(!line.done,'Native fixture ended early');
      if(line.value.startsWith('ISOLATION '))return line.value.slice(10);
    }
  }
  let context;
  try{
    assert.equal(await receive(),'ready');
    context=await chromium.launchPersistentContext(path.join(root,'profile'),{
      executablePath:browser,headless:true,offline:true
    });
    await context.addInitScript(()=>window.addEventListener('message',event=>window.milestoneIntercept?.(event)));
    const direct=await context.newPage();
    await direct.goto(pathToFileURL(directFile).href);
    const index=await context.newPage();
    await index.goto(pathToFileURL(path.join(root,'Data/index.html')).href);
    const chooser = index.waitForEvent('filechooser');
    await index.locator('#emptyOpenBtn').click();
    await (await chooser).setFiles(directFile);
    await index.waitForFunction(()=>document.getElementById('editorModeBtn').getAttribute('aria-checked')==='true',null,{timeout:12000}).catch(async error=>{
      console.error(await index.locator('body').innerText());throw error;
    });
    const frame=await (await index.locator('#gameFrame').elementHandle()).contentFrame();
    const test=async (target,command)=>{
      await target.waitForFunction(()=>typeof window.milestoneTest==='function');
      return target.evaluate(name=>window.milestoneTest(name,false),command);
    };
    native.stdin.write(action+'\n');
    const results=await Promise.allSettled([receive(),test(frame,action),test(direct,action==='lost'?'resume':action)]);
    const values=results.map(r=>r.status==='fulfilled'?r.value:r.reason.message);
    console.log(action,values);
    assert.deepEqual(values,expected);
    const record=JSON.parse(fs.readFileSync(path.join(project,'user/progress.json')));
    assert.equal(record.payload.checkpointRoom,expected[0].startsWith('temple')||action==='lost'?'temple-observatory':'chrono-mines');
  }finally{
    native.stdin.end('close\n');
    await context?.close();
    assert.equal(await exit,0);
    assert.deepEqual(fs.readFileSync(source),original);
  }
}

const rooms=['chrono-mines','sanctum-approach','bio-dome'];
const initial='SHATTERED NAVE';
const resume=(name,first=rooms[0],second=rooms[1])=>run('resume',[first+'|'+name,second+'|'+name,rooms[2]+'|'+initial]);
await run('shrine',rooms);
await resume(initial);
for(const failure of ['conflict','quota']){
  await run(failure,Array(3).fill(failure));
  await resume('CHECK '+failure.toUpperCase()+' OK');
}
await run('lost',['lost','lost',rooms[2]+'|'+initial]);
await resume('CHECK LOST OK','temple-observatory','temple-observatory');
console.log('PASS gameplay and failure recovery');
