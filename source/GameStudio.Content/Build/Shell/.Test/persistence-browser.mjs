// Frozen pre-retirement backend oracle; current hosted behavior is covered by NativeUi and thin-wrapper-browser.
// Isolated Chromium integration test. Uses an in-memory project bridge; never opens provider pages or writes real games.
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath,pathToFileURL} from 'node:url';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
let game=fs.readFileSync(process.env.GAMESTUDIO_GAME_HTML||root+'/source/GameStudio.Content/Workspace/games/Willowmere/game.html','utf8'),template=fs.readFileSync(root+'/source/GameStudio.Content/Data/Template/game-template.html','utf8');
const late=process.argv.includes('--late-replies'),historyFault=process.argv.includes('--history-fault');
const corrupt=process.argv.includes('--corrupt-record'),failSave=process.argv.includes('--save-failure');
const batchHistory=process.argv.includes('--history-range');
const catalog=JSON.parse(game.match(/<script type="application\/json" id="gamestudio-bundle">([\s\S]*?)<\/script>/)[1]);
if(corrupt)catalog.entries.find(e=>e.path==='data/editor/scene-layout.json').lines=['{"schemaVersion":999,"layout":{}}'];
catalog.entries.find(e=>e.path==='host/main.js').lines.push('const riskStates=[];storage.subscribeAuthoringStatus(s=>riskStates.push(s));window.__persistenceProbe={game,storage,riskStates,layoutDocument,saveEdit,cancelEdit,runEditCommand,get blocked(){return layoutBlocked;}};window.parent.postMessage("fixture-game-boot","*");');
if(late){const sdk=catalog.entries.find(e=>e.path==='host/storage.js');sdk.lines=sdk.lines.join('\n').replace('},30000);','},fields.receipt?50:30000);').split('\n');}
game=game.replace(/(<script type="application\/json" id="gamestudio-bundle">)[\s\S]*?(<\/script>)/,(_,a,b)=>a+JSON.stringify(catalog).replace(/</g,'\\u003c')+b);
const setup=`(()=>{if(window!==top)return;
 const files=new Map([['Willowmere:game.html',${JSON.stringify(game)}]]),dirs=new Set(['Willowmere:','Willowmere:diffs','Willowmere:diffs/history']);let selected='Willowmere',busy=sessionStorage.getItem('fixture-busy')==='true',storageBusy=false;
 window.fixtureGameBoots=0;window.addEventListener("message",e=>{if(e.data==="fixture-game-boot")window.fixtureGameBoots++;});
 window.fixtureSaveRequests=0;window.fixtureBusy=[];window.addEventListener('message',e=>{try{const m=JSON.parse(e.data);if(m.channel==='gamestudio.storage/v1'&&m.action==='save'&&m.kind==='data')window.fixtureSaveRequests++;}catch{}});
 window.fixtureFiles=files;window.fixtureSetBusy=v=>busy=v;
 window.gameStudioDesktop={async request(action,o={}){try{let value=null;
 if(action==='workspace-state'||action==='workspace-list')value={name:selected,names:[...dirs].filter(k=>k.endsWith(':')).map(k=>k.slice(0,-1)),busy:busy||storageBusy,changesAtRisk:busy};
 else if(action==='workspace-create'){if(busy)throw new Error('busy');files.set(o.name+':game.html',${JSON.stringify(template)});for(const p of ['', 'diffs','diffs/history'])dirs.add(o.name+':'+p);value={name:o.name};}
 else if(action==='workspace-rename'){if(busy)throw new Error('busy');const old=selected,previous=old+':',next=o.name+':';if([...dirs].some(key=>key.toLowerCase()===next.toLowerCase()&&key.toLowerCase()!==previous.toLowerCase()))throw new Error('exists');for(const [key,content]of [...files])if(key.startsWith(previous)){files.delete(key);files.set(next+key.slice(previous.length),content);}for(const key of [...dirs])if(key.startsWith(previous)){dirs.delete(key);dirs.add(next+key.slice(previous.length));}selected=o.name;value={name:selected};}
 else if(action==='workspace-select'){if(busy)throw new Error('busy');selected=o.name;value={name:selected};}
 else if(action==='log')return {ok:true};
 else if(action==='storage-busy'){window.fixtureBusy.push(o.busy);storageBusy=o.busy;window.gameStudioShell?.setBusy(busy||storageBusy,busy);return {ok:true};}
 else if(action==='choose'||action==='restore')value={path:'',name:selected,kind:'directory',projectName:selected};
 else{if(o.projectName&&o.projectName!==selected)throw new Error('stale project');const key=selected+':'+o.path;
 const metadata=(p,kind)=>({path:p,name:p.split('/').pop(),kind,projectName:selected});
 if(action==='stat'){if(o.create){if(o.kind==='directory')dirs.add(key);else if(!files.has(key))files.set(key,'');}if(!files.has(key)&&!dirs.has(key))return {ok:false,error:{name:'NotFoundError',message:'not found'}};value=metadata(o.path,o.kind);}
 else if(action==='read'){if(!files.has(key))return {ok:false,error:{name:'NotFoundError',message:'not found'}};value=new TextEncoder().encode(files.get(key));}
 else if(action==='write'){if(o.path==='game.html'&&window.fixtureFailRangeWrite&&--window.fixtureFailRangeWrite===0)throw new Error('Injected range write failure');if(window.fixtureFailSave&&o.path==='game.html'){window.fixtureFailSave=false;throw new Error('Injected disk write failure');}if(${late}&&o.path==='game.html')await new Promise(r=>setTimeout(r,140));files.set(key,typeof o.content==='string'?o.content:new TextDecoder().decode(Uint8Array.from(o.content)));}
 else if(action==='storage-commit'){if(${late})await new Promise(r=>setTimeout(r,140));
  if(action==='storage-commit'&&(files.has(key)?JSON.parse(files.get(key)).revision:null)!==o.expectedRevision)throw new Error('STORAGE_CONFLICT');
  if(o.content===null)files.delete(key);else{files.set(key,o.content);dirs.add(selected+':storage');dirs.add(selected+':'+o.path.split('/').slice(0,-1).join('/'));}
 }
 else if(action==='remove')files.delete(key);
 else if(action==='entries'){value=[];const prefix=o.path?o.path+'/':'';for(const file of files.keys()){if(file.startsWith(selected+':'+prefix)){const p=file.slice(selected.length+1);if(!p.slice(prefix.length).includes('/'))value.push(metadata(p,'file'));}}for(const dir of dirs){if(dir.startsWith(selected+':'+prefix)){const p=dir.slice(selected.length+1);if(p!==o.path&&p&&!p.slice(prefix.length).includes('/'))value.push(metadata(p,'directory'));}}}
 }return {ok:true,value};}catch(e){return {ok:false,error:{message:e.message}};}}};})();`;
for(const dir of ['artifacts/check','artifacts/check/authoring-risk','artifacts/check/embedded-authoring'])fs.mkdirSync(path.join(root,dir),{recursive:true});
import {spawn} from 'node:child_process';
import assert from 'node:assert/strict';

const profile=path.join(root,'artifacts/check/persistence-browser','profile-'+Date.now());fs.mkdirSync(profile,{recursive:true});
const chrome=spawn(process.env.CHROME_BIN||path.join(process.env.ProgramFiles||'C:/Program Files','Google/Chrome/Application/chrome.exe'),[
 '--headless=new','--disable-gpu','--disable-extensions','--no-first-run','--remote-debugging-address=127.0.0.1','--remote-debugging-port=0',
 '--user-data-dir='+profile,'--window-size=1440,900','about:blank'
],{windowsHide:true,stdio:'ignore'});
const sleep=ms=>new Promise(resolve=>setTimeout(resolve,ms));
let socket,id=0;const pending=new Map();
const call=(method,params={},sessionId)=>new Promise((resolve,reject)=>{
 const number=++id;const timer=setTimeout(()=>{pending.delete(number);reject(new Error('Fixture CDP timeout: '+method));},10000);
 pending.set(number,{resolve:value=>{clearTimeout(timer);resolve(value);},reject:error=>{clearTimeout(timer);reject(error);}});
 socket.send(JSON.stringify({id:number,method,params,sessionId}));
});
const evaluate=async expression=>{const reply=await call('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true,userGesture:true});if(reply.exceptionDetails)throw Error(JSON.stringify(reply.exceptionDetails));return reply.result.value;};
try {
 const portFile=profile+'/DevToolsActivePort';
 for(let i=0;i<600&&!fs.existsSync(portFile);i++)await sleep(100);
 assert.ok(fs.existsSync(portFile),'Private headless browser started');
 let port='';
 for(let attempt=0;attempt<30;attempt++){
  try{port=fs.readFileSync(portFile,'utf8').split('\n')[0].trim();if(/^\d+$/.test(port))break;}
  catch(error){if(!['EBUSY','ENOENT'].includes(error.code))throw error;}
  await sleep(100);
 }
 assert.match(port,/^\d+$/,'Private browser published its complete debugging port');
 const targets=await(await fetch('http://127.0.0.1:'+port+'/json/list')).json();
 socket=new WebSocket(targets.find(target=>target.type==='page').webSocketDebuggerUrl);
 socket.addEventListener('message',event=>{const value=JSON.parse(event.data);if(value.id&&pending.has(value.id)){const request=pending.get(value.id);pending.delete(value.id);value.error?request.reject(new Error(value.error.message)):request.resolve(value.result);}});
 socket.addEventListener('close',()=>{for(const value of pending.values())value.reject(new Error('Fixture closed'));pending.clear();});
 await new Promise((resolve,reject)=>{socket.addEventListener('open',resolve,{once:true});socket.addEventListener('error',reject,{once:true});});
 await call('Page.enable');await call('Runtime.enable');
 await call('Page.addScriptToEvaluateOnNewDocument',{source:setup});
 const contexts=new Map();socket.addEventListener('message',event=>{const m=JSON.parse(event.data);if(m.method==='Runtime.executionContextCreated')contexts.set((m.sessionId||'')+':'+m.params.context.id,{...m.params.context,sessionId:m.sessionId});if(m.method==='Runtime.executionContextDestroyed')contexts.delete((m.sessionId||'')+':'+m.params.executionContextId);if(m.method==='Target.attachedToTarget'&&m.params.targetInfo.type==='iframe')call('Runtime.enable',{},m.params.sessionId).catch(()=>{});});
 await call('Target.setAutoAttach',{autoAttach:true,waitForDebuggerOnStart:false,flatten:true});
 let shellFile=process.env.GAMESTUDIO_SHELL_HTML||path.join(root,'source/GameStudio.Content/Build/Shell/.Test/LegacyShell/index.html');
 if(historyFault){
  let shell=fs.readFileSync(shellFile,'utf8');const m=shell.match(/(<script type="application\/json" id="gamestudio-shell">)([\s\S]*?)(<\/script>)/);const modules=JSON.parse(m[2]);
  modules['main.js']=modules['main.js'].replace('async function refreshHistory(){',"async function refreshHistory(){if(window.fixtureFailRefresh)throw new Error('Injected display failure');");
  shell=shell.replace(m[0],()=>m[1]+JSON.stringify(modules).replace(/</g,'\\u003c')+m[3]);shellFile=path.join(profile,'fault-shell.html');fs.writeFileSync(shellFile,shell);
 }

 await call('Page.navigate',{url:pathToFileURL(shellFile).href});
 for(let i=0;i<100;i++){if(await evaluate('!!window.gameStudioShell && gameStudioShell.currentProject()==="Willowmere"'))break;await sleep(100);}
 assert.equal(await evaluate('gameStudioShell.currentProject()'),'Willowmere');
 let gameContext,gameSession;for(let i=0;i<100;i++){for(const [key,c] of contexts)if(c.sessionId&&c.auxData?.isDefault){let r;try{r=await call('Runtime.evaluate',{expression:'(!!document.getElementById("game") || !!document.querySelector("pre[role=alert]")) && !!window.gameStudioProject',contextId:c.id,returnByValue:true},c.sessionId);}catch{contexts.delete(key);continue;}if(r.result.value){gameContext=c.id;gameSession=c.sessionId;break;}}if(gameContext)break;await sleep(100);}
 if(!gameContext){console.log('CONTEXTS',JSON.stringify([...contexts]));console.log('FRAMES',JSON.stringify(await call('Page.getFrameTree')));const shot=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(root,'artifacts/check/split-debug.png'),Buffer.from(shot.data,'base64'));}
 assert.ok(gameContext,'Game runtime initialized in its isolated frame');await sleep(750);

 const run=async expression=>{const reply=await call('Runtime.evaluate',{expression,contextId:gameContext,returnByValue:true,awaitPromise:true},gameSession);if(reply.exceptionDetails)throw new Error(JSON.stringify(reply.exceptionDetails));return reply.result.value;};
 const wait=async predicate=>{for(let i=0;i<100;i++){if(await run(predicate))return;await sleep(50);}throw new Error('Timed out '+predicate);};
 await wait('!!window.__persistenceProbe||!!document.querySelector("pre[role=alert]")');
 assert.equal(await evaluate(`document.getElementById('activityPane')`),null,'Activity UI is native-only');


 if(batchHistory){
  const owner=path.join(root,'artifacts/check/history-range');fs.mkdirSync(owner,{recursive:true});
  const shellWait=async expression=>{for(let i=0;i<150;i++){if(await evaluate(expression))return;await sleep(75);}throw new Error('Shell wait: '+expression+' '+JSON.stringify(await evaluate('({status:document.getElementById("undoDiffStatus").textContent,log:document.getElementById("studioLog").textContent.slice(-1600),busy:window.fixtureBusy,boot:window.fixtureGameBoots})')));};
  const reloadContext=async()=>{
   const oldId=gameContext,oldSession=gameSession;
   for(let i=0;i<150;i++){
    for(const [key,c]of contexts)if(c.sessionId&&c.auxData?.isDefault&&!(c.id===oldId&&c.sessionId===oldSession)){
     try{const reply=await call('Runtime.evaluate',{expression:'!!window.__persistenceProbe',contextId:c.id,returnByValue:true},c.sessionId);if(reply.result.value){gameContext=c.id;gameSession=c.sessionId;return;}}catch{contexts.delete(key);}
    }
    await sleep(75);
   }
   throw new Error('No completed game reload');
  };
  const initial=await evaluate('fixtureFiles.get("Willowmere:game.html")');
  const x=await run('__persistenceProbe.game.trees[0].x');
  assert.equal(await evaluate('fixtureSaveRequests'),0);
  for(let i=0;i<3;i++)await run('(async()=>{const p=__persistenceProbe;if(!p.game.editMode)document.getElementById("saveEditBtn").click();await p.runEditCommand(()=>{const g=p.game;g.setEntityPosition({kind:"tree",group:"trees",index:0,item:g.trees[0]},g.trees[0].x+15,g.trees[0].y);});await p.saveEdit();return true})()');
  await shellWait('document.querySelectorAll(".diff-row").length===3&&!document.getElementById("undoDiffBtn").disabled');
  const final=await evaluate('fixtureFiles.get("Willowmere:game.html")');
  await evaluate('document.getElementById("expandStudio").click();document.querySelectorAll(".diff-row")[0].click()');
  assert.equal(await evaluate('document.querySelectorAll(".diff-row[aria-pressed=true]").length'),1);
  await sleep(180);
  const singleShot=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(owner,'single-selection.png'),Buffer.from(singleShot.data,'base64'));
  await evaluate('document.querySelectorAll(".diff-row")[2].click()');
  assert.equal(await evaluate('document.querySelectorAll(".diff-row[aria-pressed=true]").length'),3);
  assert.equal(await evaluate('document.getElementById("diffDetails").hidden'),true);
  assert.equal(await evaluate('document.getElementById("undoDiffBtn").textContent'),'Undo 3 changes');
  await evaluate('document.getElementById("undoDiffBtn").click();document.querySelectorAll(".diff-row")[0].click()');
  assert.equal(await evaluate('document.getElementById("historyConfirm").hidden'),true,'Changing the selected range cancels an older confirmation');
  await evaluate('document.querySelectorAll(".diff-row")[2].click()');
  assert.equal(await evaluate('(()=>{const b=document.querySelector(".diff-info"),r=b.getBoundingClientRect();return document.elementFromPoint(r.x+r.width/2,r.y+r.height/2).closest("button")===b;})()'),true,'Information icon has its own usable pointer target');
  const anchor=await evaluate('document.querySelector(".diff-row.range-anchor").dataset.name');
  await evaluate('document.querySelectorAll(".diff-info")[0].click()');
  assert.equal(await evaluate('document.getElementById("diffDetails").hidden'),false);
  await evaluate('document.querySelector(".diff-back").click()');
  assert.equal(await evaluate('document.querySelector(".diff-row.range-anchor").dataset.name'),anchor);
  assert.equal(await evaluate('document.querySelectorAll(".diff-row[aria-pressed=true]").length'),3);
  assert.equal(await evaluate('document.querySelectorAll(".diff-row button").length'),0,'Information buttons are siblings, never nested controls');
  await sleep(180);
  const shot=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(owner,'selected-range.png'),Buffer.from(shot.data,'base64'));
  for(const width of [900,1200]){
   await call('Emulation.setDeviceMetricsOverride',{width,height:850,deviceScaleFactor:1,mobile:false});await sleep(100);
   await evaluate('document.getElementById("expandStudio").click()');
   if(await evaluate('document.getElementById("historyPane").inert'))await evaluate('document.getElementById("expandStudio").click()');
   assert.equal(await evaluate('(()=>{const p=document.getElementById("studioPane").getBoundingClientRect();return ["undoDiffBtn","redoDiffBtn","clearDiffsBtn"].every(id=>{const b=document.getElementById(id).getBoundingClientRect();return b.left>=p.left&&b.right<=p.right+1;});})()'),true,'Count labels fit the pane at '+width);
  }
  const narrowShot=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(owner,'narrow-history.png'),Buffer.from(narrowShot.data,'base64'));
  await call('Emulation.clearDeviceMetricsOverride');
  const boots=await evaluate('fixtureGameBoots');await evaluate('fixtureBusy=[]');
  await evaluate('document.getElementById("undoDiffBtn").click();document.getElementById("confirmHistoryBtn").click()');
  await reloadContext();await shellWait('!document.getElementById("redoDiffBtn").disabled');
  assert.equal(await run('__persistenceProbe.game.trees[0].x'),x);
  assert.equal(await evaluate('fixtureFiles.get("Willowmere:game.html")'),initial);
  assert.equal(await evaluate('fixtureGameBoots'),boots+1,'One actual game boot for a three-step Undo');
  assert.deepEqual(await evaluate('fixtureBusy'),[true,false],'One native commit/apply scope for the batch');
  assert.equal(await evaluate('fixtureSaveRequests'),3,'No game save between Undo steps or on reload');
  await evaluate('document.querySelectorAll(".diff-row")[0].click()');
  assert.equal(await evaluate('document.getElementById("redoDiffBtn").textContent'),'Redo 3 changes');
  const redoBoots=await evaluate('fixtureGameBoots');await evaluate('fixtureBusy=[]');
  await evaluate('document.getElementById("redoDiffBtn").click();document.getElementById("confirmHistoryBtn").click()');
  await reloadContext();await shellWait('!document.getElementById("undoDiffBtn").disabled');
  assert.equal(await run('__persistenceProbe.game.trees[0].x'),x+45);
  assert.equal(await evaluate('fixtureFiles.get("Willowmere:game.html")'),final);
  assert.equal(await evaluate('fixtureGameBoots'),redoBoots+1);
  assert.deepEqual(await evaluate('fixtureBusy'),[true,false]);
  await evaluate('document.querySelectorAll(".diff-row")[2].click();window.fixtureFailRangeWrite=2;fixtureBusy=[];document.getElementById("undoDiffBtn").click();document.getElementById("confirmHistoryBtn").click()');
  await reloadContext();await shellWait('document.getElementById("undoDiffStatus").textContent.includes("stopped after 1 of 3")');
  assert.equal(await run('__persistenceProbe.game.trees[0].x'),x+30);
  assert.deepEqual(await evaluate('fixtureBusy'),[true,false]);
  assert.equal(await evaluate('fixtureSaveRequests'),3);
  await sleep(2200);
  assert.equal(await evaluate('document.getElementById("undoDiffStatus").textContent.includes("stopped after 1 of 3")'),true,'The failure result survives normal polling');
  assert.equal(await evaluate('[...fixtureFiles].filter(([k])=>k.includes(":diffs/history/")).length'),3);
  if(historyFault){
   await evaluate('document.querySelectorAll(".diff-row")[1].click()');
   await shellWait('!document.getElementById("undoDiffBtn").disabled');
   await evaluate('window.fixtureFailRefresh=true;fixtureBusy=[];document.getElementById("undoDiffBtn").click();document.getElementById("confirmHistoryBtn").click()');
   await reloadContext();await shellWait('document.getElementById("undoDiffStatus").textContent.includes("History view could not refresh")');
   assert.equal(await run('__persistenceProbe.game.trees[0].x'),x+15,'Interrupted entry remains recoverable even if the History display fails');
   assert.deepEqual(await evaluate('fixtureBusy'),[true,false],'A failed History refresh still releases the native commit scope');
   assert.equal(await evaluate('fixtureSaveRequests'),3);
   console.log('PASS Presentation failure does not turn a completed recovery into another save, lose its result or retain the commit scope.');
  }
  console.log('PASS Range highlight, separate information, count labels/narrow layout, mixed-journal unit coverage, exact batch Undo/Redo, one boot/commit scope per sequence and visible partial-failure reporting without re-save.');
 }else if(corrupt){
  assert.match(await run('document.querySelector("pre[role=alert]")?.textContent||""'),/Game could not start/);
  assert.equal(await run('!!window.__persistenceProbe'),false);assert.equal(await evaluate('fixtureSaveRequests'),0);
  console.log('PASS Corrupt authored data stops startup visibly without creating defaults or writing a replacement.');
 }else if(failSave||late){
  const initial=await evaluate('fixtureFiles.get("Willowmere:game.html")'),before=await run('__persistenceProbe.game.trees[0].x');
  await run('document.getElementById("saveEditBtn").click()');
  await run('(async()=>{const p=__persistenceProbe;if(!p.game.editMode)document.getElementById("saveEditBtn").click();await p.runEditCommand(()=>{const g=p.game;g.setEntityPosition({kind:"tree",group:"trees",index:0,item:g.trees[0]},g.trees[0].x+15,g.trees[0].y);});return true})()');
  const moved=await run('__persistenceProbe.game.trees[0].x'),oldContext=gameContext,oldSession=gameSession;
  await evaluate('window.fixtureFailSave='+(!late));await run('void __persistenceProbe.saveEdit()');
  let refreshed=false;
  for(let i=0;i<150&&!refreshed;i++){
   for(const [key,c]of contexts)if(c.sessionId&&c.auxData?.isDefault&&!(c.id===oldContext&&c.sessionId===oldSession)){
    try{const r=await call('Runtime.evaluate',{expression:'!!window.__persistenceProbe',contextId:c.id,returnByValue:true},c.sessionId);if(r.result.value){gameContext=c.id;gameSession=c.sessionId;refreshed=true;break;}}catch{contexts.delete(key);}
   }
   if(!refreshed)await sleep(100);
  }
  assert.ok(refreshed,'Failure discards the editing frame and reloads committed source');
  assert.equal(await run('__persistenceProbe.layoutDocument.state.dirty'),false);assert.equal(await run('__persistenceProbe.game.trees[0].x'),late?moved:before);
  assert.equal(await evaluate('fixtureSaveRequests'),1);assert.match(await evaluate('document.getElementById("gameModeStatus").textContent'),/Unsaved edits were discarded/);
  if(!late)assert.equal(await evaluate('fixtureFiles.get("Willowmere:game.html")'),initial);
  console.log('PASS Actual save failure/timeout discards edits, reloads actual committed state, reports clearly and never repeats a write; late committed acknowledgement='+late);
 }else{
 assert.equal(await evaluate('fixtureSaveRequests'),0,'Startup must not write authored data');
 assert.equal(await run('__persistenceProbe.layoutDocument.state.dirty'),false);
 assert.equal(await run('!!document.getElementById("authoringRiskNotice")'),false,'No duplicate warning in the game');
 assert.equal(await evaluate('document.getElementById("authoringRisk").hidden'),true,'Host warning starts hidden');
 assert.equal(await evaluate('!!document.getElementById("storageStatus")'),false);
 await run('__persistenceProbe.saveEdit()');
 assert.equal(await evaluate('fixtureSaveRequests'),0,'No-op Edit mode does not write or acquire a hold');
 await run('document.getElementById("saveEditBtn").click()');
 const before=await run('__persistenceProbe.game.trees[0].x');
 if(historyFault)await evaluate('window.fixtureFailRefresh=true');
 await run('(async()=>{const p=__persistenceProbe;if(!p.game.editMode)document.getElementById("saveEditBtn").click();await p.runEditCommand(()=>{const g=p.game;g.setEntityPosition({kind:"tree",group:"trees",index:0,item:g.trees[0]},g.trees[0].x+15,g.trees[0].y);});await p.saveEdit();return true})()');
 assert.equal(await run('__persistenceProbe.layoutDocument.state.phase'),'ready');
 assert.equal(await run('__persistenceProbe.layoutDocument.state.dirty'),false);
 
 assert.equal(await evaluate('!!document.getElementById("storageStatus")'),false);
 assert.equal(await evaluate('fixtureSaveRequests'),1,'A late or lost acknowledgement never duplicates a write');
 assert.equal(await run('__persistenceProbe.riskStates.some(s=>s.changesAtRisk)'),false,'Ordinary editor Save never warns about an incoming update');
 const position=await evaluate('JSON.parse(JSON.parse(fixtureFiles.get("Willowmere:game.html").match(/<script type="application\\/json" id="gamestudio-bundle">([\\s\\S]*?)<\\/script>/)[1]).entries.find(e=>e.path==="data/editor/scene-layout.json").lines.join("\\n")).layout.trees[0].x');
 assert.equal(position,Math.round(before+15));
 assert.deepEqual(await evaluate('fixtureBusy'),[true,false]);
 await evaluate('window.fixtureFailRefresh=false;gameStudioShell.reloadGame()');
 let reloaded=false;
 for(let i=0;i<100&&!reloaded;i++){
  for(const [key,c]of contexts)if(c.sessionId&&c.auxData?.isDefault&&!(c.id===gameContext&&c.sessionId===gameSession)){try{const r=await call('Runtime.evaluate',{expression:'!!window.__persistenceProbe',contextId:c.id,returnByValue:true},c.sessionId);if(r.result.value){gameContext=c.id;gameSession=c.sessionId;reloaded=true;break;}}catch{contexts.delete(key);}}
  if(!reloaded)await sleep(100);
 }
 assert.ok(reloaded);assert.equal(await run('__persistenceProbe.game.trees[0].x'),position);assert.equal(await run('__persistenceProbe.layoutDocument.state.generation'),0);
 await run('(async()=>{const p=__persistenceProbe;if(!p.game.editMode)document.getElementById("saveEditBtn").click();await p.runEditCommand(()=>{const g=p.game;g.setEntityPosition({kind:"tree",group:"trees",index:0,item:g.trees[0]},g.trees[0].x+25,g.trees[0].y);});await p.cancelEdit();return true})()');
 assert.equal(await run('__persistenceProbe.game.trees[0].x'),position);assert.equal(await evaluate('fixtureSaveRequests'),1);
 // Busy is only advisory: experiments continue, but source apply hard-replaces the frame.
 await evaluate('fixtureSetBusy(true);gameStudioShell.setBusy(true,true)');
 assert.equal(await evaluate('document.getElementById("authoringRisk").hidden'),false,'Host displays the source-update warning');
 assert.equal(await run('!!document.getElementById("authoringRiskNotice")'),false);
 const riskShot=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(root,'artifacts/check/authoring-risk/host-warning-wide.png'),Buffer.from(riskShot.data,'base64'));
 await evaluate('gameStudioShell.setPresentation(true)');
 assert.equal(await evaluate('document.getElementById("authoringRisk").hidden'),false,'Fullscreen preserves underlying risk state for restoration');
 assert.equal(await evaluate('(()=>{const n=document.getElementById("authoringRisk").getBoundingClientRect(),f=document.getElementById("gameFrame").getBoundingClientRect();return n.height===0&&f.top===0&&f.height===innerHeight})()'),true,'Fullscreen hides Studio risk UI and gives the game the full viewport');
 await evaluate('gameStudioShell.setPresentation(false)');
 await call('Emulation.setDeviceMetricsOverride',{width:900,height:700,deviceScaleFactor:1,mobile:false});
 assert.equal(await evaluate('(()=>{const n=document.getElementById("authoringRisk").getBoundingClientRect(),f=document.getElementById("gameFrame").getBoundingClientRect();return n.height>0&&n.right<=innerWidth&&n.bottom<=f.top+1&&f.height>100})()'),true,'Narrow host warning wraps above the game');
 const narrowShot=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(root,'artifacts/check/authoring-risk/host-warning-narrow.png'),Buffer.from(narrowShot.data,'base64'));
 await call('Emulation.clearDeviceMetricsOverride');
 await run('__persistenceProbe.storage.save("settings","risk-check",{mode:"studio"},{expectedRevision:null})');
 assert.equal(await run('__persistenceProbe.storage.getAuthoringStatus().then(s=>s.changesAtRisk)'),true,'An ordinary save cannot clear genuine risk');
 await run('(async()=>{const p=__persistenceProbe;if(!p.game.editMode)document.getElementById("saveEditBtn").click();await p.runEditCommand(()=>{const g=p.game;g.setEntityPosition({kind:"tree",group:"trees",index:0,item:g.trees[0]},g.trees[0].x+50,g.trees[0].y);});return p.layoutDocument.state.dirty})()');
 assert.equal(await run('__persistenceProbe.layoutDocument.state.dirty'),true);
 await evaluate(`(async()=>{const html=fixtureFiles.get('Willowmere:game.html'),bundle=JSON.parse(new DOMParser().parseFromString(html,'text/html').getElementById('gamestudio-bundle').textContent),e=bundle.entries.find(e=>e.path==='host/theme.css'),before=e.lines.join('\\n'),next=before+'\\n/* independent source update */\\n',frame=s=>s.endsWith('\\n')?s:s+'\\n',patch=e.path+'\\n<<<<<<< SEARCH\\n'+frame(before)+'=======\\n'+frame(next)+'>>>>>>> REPLACE\\n';await gameStudioShell.importDiff('diff-storage-fixture',patch,'Willowmere');return true})()`);
 reloaded=false;
 for(let i=0;i<150&&!reloaded;i++){
  for(const[key,c]of contexts)if(c.sessionId&&c.auxData?.isDefault&&!(c.id===gameContext&&c.sessionId===gameSession)){
   try{const r=await call('Runtime.evaluate',{expression:'!!window.__persistenceProbe',contextId:c.id,returnByValue:true},c.sessionId);if(r.result.value){gameContext=c.id;gameSession=c.sessionId;reloaded=true;break;}}catch{contexts.delete(key);}
  }
  if(!reloaded)await sleep(100);
 }
 if(!reloaded){console.log('FRAME DIAGNOSTIC',JSON.stringify([...contexts.values()]));console.log('FRAME TREE',JSON.stringify(await call('Page.getFrameTree')));console.log('SHELL DIAGNOSTIC',await evaluate('document.body.innerText.slice(-3000)'));}
 assert.ok(reloaded,'Source update hard-replaced the editing frame');
 assert.equal(await run('__persistenceProbe.game.trees[0].x'),position,'Uncommitted experiment was discarded');
 assert.equal(await run('__persistenceProbe.layoutDocument.state.dirty'),false);
 await evaluate('fixtureSetBusy(false);gameStudioShell.setBusy(false,false)');assert.equal(await evaluate('document.getElementById("authoringRisk").hidden'),true);
 // The native History UI owns kind badges; this frozen backend oracle verifies the authored journal.
 assert.equal(await evaluate(`Array.from(fixtureFiles.entries()).filter(([path])=>path.includes('diffs/history/diff-')&&path.endsWith('.json')).filter(([,text])=>JSON.parse(text).historyKind==='editor').length`),1);
 const screen=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(root,'artifacts/check/embedded-authoring/history.png'),Buffer.from(screen.data,'base64'));
 const standalone=path.join(profile,'standalone.html');fs.writeFileSync(standalone,await evaluate('fixtureFiles.get("Willowmere:game.html")'));
 await call('Page.navigate',{url:pathToFileURL(standalone).href});
 for(let i=0;i<150;i++){if(await evaluate('!!window.__persistenceProbe'))break;await sleep(100);}
 assert.equal(await evaluate('__persistenceProbe.game.trees[0].x'),position,'Standalone HTML applies embedded placements before gameplay');
 assert.equal(await evaluate('__persistenceProbe.layoutDocument.state.available'),false);
 console.log('PASS generic risk notifications, editing during risk, immediate source replacement, authored journal and standalone embedded startup.');
 console.log('PASS actual Willowmere host composition: clean load/no-op, acknowledged edit+save, one commit without reload, reopen and Cancel; late replies='+late+', failed History UI='+historyFault+', embedded record=true');
 }
} finally {if(socket?.readyState===WebSocket.OPEN){try{await call('Browser.close');}catch{}socket.close();}if(chrome.exitCode===null)chrome.kill();setTimeout(()=>process.exit(process.exitCode||0),1000);}
