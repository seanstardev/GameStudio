// Test the released API with disposable files and a browser profile owned by this run.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {tools,starter,fixture} from './publisher-fixtures.mjs';

const [browser,driver,metroidvania]=process.argv.slice(2);
const {chromium}=await import(pathToFileURL(driver).href);
const root=fileURLToPath(new URL('../../../../artifacts/check/',import.meta.url));
fs.mkdirSync(root,{recursive:true});
const dir=fs.mkdtempSync(path.join(root,'direct-user-'));
const profile=path.join(dir,'profile');
const game=path.join(dir,'player.html');
const {bytes,report}=await tools.publish(starter);
fs.writeFileSync(game,bytes);
const errors=[];
const start=()=>chromium.launchPersistentContext(profile,{executablePath:browser,headless:true,offline:true});
let context=await start();
async function open(file=game,setup=null){
  const page=await context.newPage();
  page.on('pageerror',error=>errors.push(error.message));
  if(setup)await page.addInitScript(setup);
  await page.goto(pathToFileURL(file).href);
  await page.waitForFunction(()=>!!window.gameStorage,null,{timeout:10000});
  await page.evaluate(async()=>{window.client=await gameStorage.ready();});
  return page;
}
const initial=page=>page.evaluate(()=>client.getInitial('user','slot-1'));
const read=page=>page.evaluate(()=>client.read('user','slot-1'));
const write=(page,score,revision=null)=>page.evaluate(async ({score,revision})=>{
  try{return (await client.save('user','slot-1',{score},{expectedRevision:revision})).revision;}
  catch(error){return error.code;}
},{score,revision});
try {
  const a=await open(), b=await open();
  assert.equal(await initial(a),null);
  assert.equal(await a.evaluate(()=>client.userStatus().canSave),true);
  assert.equal(await a.evaluate(async()=>(await client.getAuthoringStatus()).canSave),false);
  const outcomes=await Promise.all([write(a,31),write(b,32)]);
  assert.equal(outcomes.filter(value=>value==='conflict').length,1);
  const loser=outcomes[0]==='conflict'?a:b;
  const winner=await read(loser);
  assert.ok(outcomes.includes(winner.revision));
  assert.equal(await write(loser,99,winner.revision),'conflict');
  assert.equal(await loser.evaluate(async()=>{
    await client.save('user','other',{score:5},{expectedRevision:null});
    return (await client.list('user')).length;
  }),2);
  const converted=await loser.evaluate(()=>client.loadUser('slot-1',old=>({level:old.score+1})));
  assert.equal(converted.payload.level,winner.payload.score+1);
  assert.deepEqual(await read(a),winner);
  const revision=await write(loser,43,converted.revision);
  assert.equal((await read(a)).revision,revision);
  assert.equal(await write(a,60,winner.revision),'conflict');
  assert.deepEqual(await b.evaluate(async()=>{
    try{await client.loadUser('slot-1',()=>{throw new Error('Bad schema');});}
    catch(error){return [error.code,client.userStatus().canSave];}
  }),['incompatible',false]);
  assert.equal(await write(b,12,revision),'incompatible');
  assert.equal((await read(b)).payload.score,43);
  await context.close();
  context=await start();
  const resumed=await open();
  assert.equal((await initial(resumed)).revision,revision);
  assert.equal((await initial(resumed)).payload.score,43);
  await resumed.close();
  assert.deepEqual(fs.readFileSync(game),Buffer.from(bytes));
  fs.mkdirSync(path.join(dir,'moved'));
  for(const name of ['renamed.html','moved/player.html']){
    const file=path.join(dir,name);
    fs.copyFileSync(game,file);
    const page=await open(file);
    console.log(name,'record accessible:',(await initial(page))?.revision===revision);
    await page.close();
  }
  const changed=await fixture((catalog,set)=>set('data/test.json','{"v":2}','application/json'));
  fs.writeFileSync(game,(await tools.publish(changed)).bytes);
  const updated=await open();
  assert.equal((await initial(updated)).revision,revision);
  const load=await updated.evaluate(async()=>{
    const start=performance.now();
    let rev=null;
    for(let i=0;i<100;i++)rev=(await client.save('user','auto',{i},{expectedRevision:rev})).revision;
    return {ms:Math.round(performance.now()-start),i:(await client.read('user','auto')).payload.i};
  });
  assert.equal(load.i,99);
  console.log('100 sequential commits',load.ms,'ms');
  await updated.close();
  const different=await fixture(catalog=>catalog.gameUid='uid_different');
  fs.writeFileSync(game,(await tools.publish(different)).bytes);
  const isolated=await open();
  assert.equal(await initial(isolated),null);
  await isolated.close();
  fs.writeFileSync(game,bytes);
  const denied=await open(game,()=>Object.defineProperty(window,'indexedDB',{get(){throw new DOMException('Denied','SecurityError');}}));
  assert.equal(await denied.evaluate(()=>client.userStatus().reason),'unavailable');
  assert.equal(await write(denied,7),'unavailable');
  const noSpace=await open(game,()=>{
    const add=IDBObjectStore.prototype.add;
    IDBObjectStore.prototype.add=function(...args){
      if(this.name==='sizes')throw new DOMException('Full','QuotaExceededError');
      return add.apply(this,args);
    };
  });
  assert.equal(await noSpace.evaluate(()=>client.userStatus().canSave),false);
  const abort=await open(game,()=>{
    const put=IDBObjectStore.prototype.put;
    IDBObjectStore.prototype.put=function(...args){
      const result=put.apply(this,args);
      if(this.name==='progress')this.transaction.abort();
      return result;
    };
  });
  assert.equal(await write(abort,90,revision),'storage-error');
  assert.equal((await read(abort)).revision,revision);
  const damaged=await open();
  await damaged.evaluate(async uid=>{
    const db=await new Promise(resolve=>{const r=indexedDB.open('gamestudio.player');r.onsuccess=()=>resolve(r.result);});
    const tx=db.transaction('progress','readwrite');
    tx.objectStore('progress').put('{broken',[uid,'slot-1']);
    await new Promise(resolve=>tx.oncomplete=resolve);
    db.close();
  },report.gameUid);
  const again=await open();
  assert.equal(await again.evaluate(()=>client.userStatus().reason),'corrupt-record');
  assert.equal(await write(again,8),'corrupt-record');
  assert.equal(await again.evaluate(async()=>{
    const rec=await client.read('user','other');
    await client.delete('user','other',{expectedRevision:rec.revision});
    return client.read('user','other');
  }),null);
  if(metroidvania){
    const file=path.join(dir,'metroidvania.html');
    const source=fs.readFileSync(metroidvania);
    const {catalog}=await tools.open(source);
    // Instrument only the disposable fixture to drive its own checkpoint
    // function and observe the value consumed by the next engine startup.
    const engine=catalog.entries.find(entry=>entry.path==='game/engine.js');
    const insert=engine.lines.indexOf('    prepare() {');
    assert.ok(insert>0);
    engine.lines.splice(insert+1,0,
      '      window.loadedX=progress.checkpointX;',
      '      window.saveCheckpointForTest=async x=>{progress.checkpointX=x;await saveUserProgress();};');
    // Stop at prepare so gameplay cannot hit a shrine and supersede our test save.
    const main=catalog.entries.find(entry=>entry.path==='host/main.js');
    const start=main.lines.indexOf('    engine.start();');
    assert.ok(start>=0);
    main.lines[start]='    window.testPrepared=true;';
    const bridge=catalog.entries.find(entry=>entry.path==='host/bridge.js').lines.join('\n');
    const input=Buffer.from('<script type="application/json" id="gamestudio-bundle">'+
      JSON.stringify(catalog).replaceAll('<','\\u003c')+'</script><script data-gs-executable="bridge">\n'+bridge+'\n</script>');
    fs.writeFileSync(file,(await tools.publish(input)).bytes);
    const page=await open(file);
    await page.waitForFunction(()=>typeof window.saveCheckpointForTest==='function');
    const x=await page.evaluate(async()=>{
      const value=Math.round(window.loadedX)+1;
      await window.saveCheckpointForTest(value);
      if ((await client.read("user","progress"))?.payload.checkpointX!==value) throw Error("Uncommitted checkpoint");
      return value;
    });
    await page.close();
    const replay=await open(file);
    await replay.waitForFunction(()=>typeof window.loadedX==='number');
    assert.equal(await replay.evaluate(()=>window.loadedX),x);
    console.log('Metroidvania restored its own saved checkpoint',x);
    assert.deepEqual(fs.readFileSync(metroidvania),source);
  }
  assert.deepEqual(errors,[]);
  console.log('PASS direct User saves',browser,dir);
} finally {await context.close();}
