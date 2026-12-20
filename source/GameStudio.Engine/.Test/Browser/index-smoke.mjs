// Run against the actual generated file and an isolated offline browser profile.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {fixture,tools} from './publisher-fixtures.mjs';

const [browser,driver]=process.argv.slice(2);
const {chromium}=await import(pathToFileURL(driver).href);
const index=new URL('../../../GameStudio.Content/Data/index.html',import.meta.url);
const root=fileURLToPath(new URL('../../../../artifacts/check/',import.meta.url));
fs.mkdirSync(root,{recursive:true});
const dir=fs.mkdtempSync(path.join(root,'index-'));
// Exercise the original index schema in a separate disposable profile.
async function verifyUpgrade() {
  const instance=await chromium.launch({executablePath:browser,headless:true});
  try {
    const page=await instance.newPage({offline:true});
    const blank=path.join(dir,'upgrade.html');
    fs.writeFileSync(blank,'<!doctype html><title>Index upgrade</title>');
    await page.goto(pathToFileURL(blank).href);
    const shell=new URL('../../../GameStudio.Content/Build/Shell/',import.meta.url);
    const shared=fs.readFileSync(new URL('browser-store.js',shell)).toString('base64');
    const source=Buffer.from(fs.readFileSync(new URL('index-store.js',shell),'utf8')
      .replace('./browser-store.js','data:text/javascript;base64,'+shared));
    const result=await page.evaluate(async url=>{
      const request=indexedDB.open('gamestudio.index',1);
      request.onupgradeneeded=()=>{
        const db=request.result;
        const data=db.createObjectStore('drafts');
        const metadata=db.createObjectStore('metadata');
        for (const hash of ['one','two']) {
          data.put({version:hash},['game',hash]);
          metadata.put({originalFilename:hash,draftFormatVersion:1},['game',hash]);
        }
        db.createObjectStore('progress').put({version:'player'},'game');
      };
      await new Promise((resolve,reject)=>{
        request.onsuccess=()=>{request.result.close();resolve();};
        request.onerror=()=>reject(request.error);
      });
      const {openIndexStore,snapshot}=await import(url);
      const db=await openIndexStore();
      const rows=await Promise.all(['one','two'].map(hash=>snapshot(db,{gameUid:'game',hash})));
      db.close();
      return {names:[...db.objectStoreNames],rows};
    },'data:text/javascript;base64,'+source.toString('base64'));
    assert.deepEqual(result.names,['data','metadata','progress']);
    assert.deepEqual(result.rows,['one','two'].map(hash=>({
      data:{version:hash},metadata:{originalFilename:hash,dataFormatVersion:1},user:{version:'player'}
    })));
  } finally { await instance.close(); }
}
await verifyUpgrade();
const game=await fixture((_,set,get)=>{
  set('data/map.json','{"door":1}','application/json');
  set('host/main.js',get('host/main.js').lines.join('\n')+[
    '', 'window.client=await window.gameStorage.ready();',
    'window.map=await client.openDataDocument("map",{defaults:{door:0}});',
    'document.body.dataset.proof=[gameMode.current,gameMode.hosted,map.snapshot.door].join("-");'
  ].join('\n'));
});
const original=Buffer.from((await tools.publish(game)).bytes);
const profile=path.join(dir,'profile');
const errors=[];
async function start(){
  return chromium.launchPersistentContext(profile,{executablePath:browser,headless:true,offline:true});
}
let context=await start();
async function open(buffer,name='game.html'){
  const page=await context.newPage();
  page.setDefaultTimeout(5500);
  page.on('pageerror',error=>errors.push(error.message));
  page.on('console',m=>{if(m.type()==='error')console.error(m.text().slice(0,200));});
  await page.goto(index.href);
  const chooser = page.waitForEvent('filechooser');
  await page.locator('#emptyOpenBtn').click();
  await (await chooser).setFiles({name,mimeType:'text/html',buffer});
  try {
    await page.frameLocator('#gameFrame').locator('body[data-proof]').waitFor({state:'attached'});
    await page.waitForFunction(()=>document.getElementById('editorModeBtn').getAttribute('aria-checked')==='true');
  } catch(error) {
    console.error(await page.locator('body').innerText(),errors);
    throw error;
  }
  return {page,frame:page.frames()[1]};
}
async function verifyEarlyOpen(route){
  const page=await context.newPage();
  try {
    await page.addInitScript(()=>{
      const open=IDBFactory.prototype.open;
      IDBFactory.prototype.open=function(...args){
        const request=open.apply(this,args);
        if(args[0]==='gamestudio.index')request.addEventListener('success',event=>{
          event.stopImmediatePropagation();
          window.finishOpen=()=>request.onsuccess.call(request,event);
        },{once:true});
        return request;
      };
    });
    await page.goto(index.href);
    await page.waitForFunction(()=>!!window.finishOpen);
    if(route==='picker'){
      await page.setInputFiles('#gameFileInput',{name:'early.html',mimeType:'text/html',buffer:original});
    }else{
      await page.evaluate(data=>{
        const transfer=new DataTransfer();
        transfer.items.add(new File([Uint8Array.from(atob(data),c=>c.charCodeAt(0))],'early.html',{type:'text/html'}));
        const drop=new DragEvent('drop',{bubbles:true,cancelable:true,dataTransfer:transfer});
        window.dispatchEvent(drop);
        if(!drop.defaultPrevented)throw Error('Drop would navigate away');
      },original.toString('base64'));
    }
    await page.evaluate(()=>{
      window.loads=0;
      new MutationObserver(records=>window.loads+=records.length)
        .observe(document.getElementById('gameFrame'),{attributes:true,attributeFilter:['srcdoc']});
      window.finishOpen();
    });
    await page.frameLocator('#gameFrame').locator('body[data-proof="editor-true-1"]').waitFor({state:'attached'});
    assert.equal(await page.evaluate(()=>window.loads),1);
    console.log('PASS early '+route+' opened once after storage became ready');
  } finally {await page.close();}
}
async function verifyReset(original,edited){
  const {page,frame}=await open(original);
  const start=async()=>{
    await page.click('#userSavesBtn');
    await page.waitForSelector('#resetProgress:enabled');
  };
  const confirm=()=>page.click('#resetProgress');
  const dismiss=()=>page.click('#closeSaves');
  const warning='Resetting clears progress for every version of the game in this editor.';
  await page.setViewportSize({width:360,height:720});
  await start();
  assert.equal(await page.textContent('#saveCount'),'1');
  assert.equal(await page.locator('#backSaves').count(),0);
  assert.equal(await page.textContent('#resetScope'),warning);
  assert.ok(await page.isVisible('#saveDate'));
  assert.match(await page.textContent('#saveSize'),/ B$/);
  assert.ok(await page.evaluate(()=>userSaves.scrollWidth<=userSaves.clientWidth));
  await page.mouse.click(2,2);
  assert.equal(await page.isVisible('#userSaves'),false);
  await frame.evaluate(()=>map.edit(()=>({door:84})));
  await start();
  await confirm();
  await page.waitForFunction(()=>document.querySelector('#resetNotice').textContent.includes('Save or discard'));
  await dismiss();
  assert.deepEqual(await frame.evaluate(()=>[map.snapshot.door,map.state.dirty]),[84,true]);
  await frame.evaluate(async()=>{await map.edit(()=>({door:85}));await map.save();});
  await start();
  const other=await open(edited);
  await other.frame.evaluate(()=>client.save('user','second',{score:123},{expectedRevision:null}));
  await confirm();
  await page.waitForFunction(()=>document.querySelector('#saveCount').textContent==='2');
  assert.match(await page.textContent('#resetNotice'),/changed/);
  assert.equal(await page.textContent('#resetScope'),warning);
  await page.keyboard.press('Escape');
  await page.waitForSelector('#userSaves',{state:'hidden'});
  await start();
  await page.evaluate(()=>{
    const remove=IDBObjectStore.prototype.delete;
    IDBObjectStore.prototype.delete=function(...args){
      IDBObjectStore.prototype.delete=remove;
      const result=remove.apply(this,args);
      this.transaction.abort();
      return result;
    };
  });
  await confirm();
  await page.waitForFunction(()=>document.querySelector('#resetNotice').textContent.includes('Could not reset'));
  await dismiss();
  assert.equal(await frame.evaluate(()=>map.snapshot.door),85);
  await start();
  assert.equal(await page.textContent('#saveCount'),'2');
  assert.equal(await page.textContent('#resetScope'),warning);
  await frame.evaluate(()=>window.oldGame=true);
  await confirm();
  await page.waitForSelector('#userSavesBtn',{state:'hidden'});
  await page.frameLocator('#gameFrame').locator('body[data-proof="editor-true-85"]').waitFor({state:'attached'});
  assert.equal(await page.frames()[1].evaluate(()=>!!window.oldGame),false);
  assert.equal(await page.frames()[1].evaluate(()=>client.read('user','slot-1')),null);
  const check=await open(edited);
  assert.equal(await check.frame.evaluate(()=>client.read('user','second')),null);
  assert.equal(await check.frame.evaluate(()=>map.snapshot.door),42);
  assert.equal(await check.page.isVisible('#userSavesBtn'),false);
  console.log('PASS reset, dirty edits, version conflict, abort, separate Data per HTML and clean reload');
}

async function publish(page){
  const download=page.waitForEvent('download');
  await page.click('#publishHtmlBtn');
  return fs.readFileSync(await (await download).path());
}

try {
  await verifyEarlyOpen('drop');
  await verifyEarlyOpen('picker');
  const first=await open(original);
  await first.page.setViewportSize({width:360,height:720});
  assert.equal(await first.page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
  const second=await open(original);
  await first.frame.evaluate(async()=>{
    await map.edit(()=>({door:42}));
    await map.save();
    await client.save('user','slot-1',{secret:'private-progress'},{expectedRevision:null});
    await map.edit(()=>({door:88}));
  });
  assert.equal(await first.page.textContent('#localSaveStatus'),'Saved in this browser');
  assert.deepEqual(await second.frame.evaluate(async()=>{
    await map.edit(()=>({door:7}));
    try {await map.save();} catch(error) {return [error.code,map.snapshot.door,map.state.dirty];}
  }),['conflict',7,true]);
  const result=await publish(first.page);
  assert.equal(await first.frame.evaluate(()=>map.snapshot.door),88);
  const {catalog,report}=await tools.open(result);
  assert.ok(!JSON.stringify(catalog).includes('private-progress'));
  assert.notEqual(report.hash,(await tools.inspect(original)).hash);
  assert.equal(report.gameUid,(await tools.inspect(original)).gameUid);
  await first.page.evaluate(()=>gameStudioShell.reloadGame());
  await first.page.frameLocator('#gameFrame').locator('body[data-proof="editor-true-42"]').waitFor({state:'attached'});
  await context.close();
  context=await start();
  const reopened=await open(original,'renamed.html');
  assert.deepEqual(await reopened.frame.evaluate(()=>[map.snapshot.door,client.getInitial('user','slot-1').payload.secret]),[42,'private-progress']);
  await reopened.frame.evaluate(async()=>{await map.edit(()=>({door:55}));await map.save();});
  const info=await reopened.page.evaluate(async()=>{
    const request=indexedDB.open('gamestudio.index');
    const db=await new Promise(resolve=>request.onsuccess=()=>resolve(request.result));
    const all=db.transaction('metadata').objectStore('metadata').getAll();
    return new Promise(resolve=>all.onsuccess=()=>resolve(all.result));
  });
  assert.equal(info.length,1);
  assert.equal(info[0].originalFilename,'game.html');
  assert.equal(info[0].lastSavedFilename,'renamed.html');
  assert.equal(info[0].sourceBytes,original.length);
  assert.equal(info[0].dataFormatVersion,1);
  assert.ok(Date.parse(info[0].updatedAt)>Date.parse(info[0].createdAt));
  const other=await open(result);
  assert.deepEqual(await other.frame.evaluate(()=>[map.snapshot.door,client.getInitial('user','slot-1').payload.secret]),[42,'private-progress']);
  const direct=await context.newPage();
  const copy=path.join(dir,'copy.html');
  fs.writeFileSync(copy,result);
  await direct.goto(pathToFileURL(copy).href);
  await direct.locator('body[data-proof="published-false-42"]').waitFor({state:'attached',timeout:5500});
  assert.equal(await direct.evaluate(()=>client.getInitial('user','slot-1')),null);
  await verifyReset(original,result);
  await context.addInitScript(()=>{
    if (window===top) Object.defineProperty(window,'indexedDB',{get(){throw new DOMException('Blocked','SecurityError');}});
  });
  const blocked=await open(original);
  assert.match(await blocked.page.textContent('#localSaveStatus'),/unavailable/);
  assert.deepEqual(await blocked.frame.evaluate(async()=>{
    if (client.userStatus().reason!=='unavailable') throw Error('Blocked index cannot supply progress');
    await map.edit(()=>({door:73}));
    const failures=[];
    for (const operation of [()=>map.save(),()=>client.save('user','slot-1',{}, {expectedRevision:null})]) {
      try {await operation();} catch(error){failures.push(error.code);}
    }
    return [map.snapshot.door,map.state.dirty,failures];
  }),[73,true,['unavailable','unavailable']]);
  const fallback=await publish(blocked.page);
  const embedded=(await tools.open(fallback)).catalog.entries.find(entry=>entry.path==='data/map.json');
  assert.equal(JSON.parse(embedded.lines.join('\\n')).door,1);
  assert.deepEqual(errors,[]);
  console.log('PASS offline editor, conflict, download, reload, restart, rename, revision isolation and direct play',browser);
} finally {await context.close();}
