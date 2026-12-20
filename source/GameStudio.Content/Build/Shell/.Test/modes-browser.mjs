// Frozen pre-retirement backend oracle; current hosted behavior is covered by NativeUi and thin-wrapper-browser.
// Isolated Chromium integration test. Uses an in-memory project bridge; never opens provider pages or writes real games.
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath,pathToFileURL} from 'node:url';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
let game=fs.readFileSync(process.env.GAMESTUDIO_GAME_HTML||root+'/source/GameStudio.Engine/.Test/Fixtures/Games/willowmere.html','utf8'),template=fs.readFileSync(root+'/source/GameStudio.Engine/.Test/Fixtures/Games/template.html','utf8');
const late=process.argv.includes('--late-replies'),historyFault=process.argv.includes('--history-fault');
const corrupt=process.argv.includes('--corrupt-record');
// Only the archived host checks the former UID key. Keep both names in its in-memory test input.
const legacyInput=bundle=>JSON.stringify({...bundle,containerUid:bundle.gameUid});
const catalog=JSON.parse(game.match(/<script type="application\/json" id="gamestudio-bundle">([\s\S]*?)<\/script>/)[1]);
if(corrupt)catalog.entries.find(e=>e.path==='data/editor/scene-layout.json').lines=['{broken'];
const mainEntry=catalog.entries.find(e=>e.path==='host/main.js');
mainEntry.lines=mainEntry.lines.join('\n').replace('await gameMode.initialize(mode=>{', 'await gameMode.initialize(async mode=>{if(window.__holdMode&&mode===\"published\")await new Promise(resolve=>window.__releaseMode=resolve);').replace('let last=0,lastScene=game.scene,firstBootFrame=true;', 'const originalRender=game.render;game.render=function(){window.__firstMode??=gameMode.current;return originalRender.call(this);};let last=0,lastScene=game.scene,firstBootFrame=true;').split('\n');
catalog.entries.find(e=>e.path==='host/main.js').lines.push('const riskStates=[];storage.subscribeAuthoringStatus(s=>riskStates.push(s));window.__persistenceProbe={game,storage,riskStates,layoutDocument,saveEdit,cancelEdit,runEditCommand,get blocked(){return layoutBlocked;}};');
if(late){const sdk=catalog.entries.find(e=>e.path==='host/storage.js');sdk.lines=sdk.lines.join('\n').replace('},30000);','},fields.receipt?50:30000);').split('\n');}
game=game.replace(/(<script type="application\/json" id="gamestudio-bundle">)[\s\S]*?(<\/script>)/,(_,a,b)=>a+legacyInput(catalog).replace(/</g,'\\u003c')+b);
const setup=`(()=>{if(window!==top)return;
 const files=new Map([['Willowmere:game.html',${JSON.stringify(game)}]]),dirs=new Set(['Willowmere:','Willowmere:diffs','Willowmere:diffs/history']);let selected='Willowmere',busy=sessionStorage.getItem('fixture-busy')==='true',storageBusy=false;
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
 else if(action==='write'){if(window.fixtureGateSave&&o.path==='game.html'){window.fixtureSaveBlocked=true;await new Promise(resolve=>window.fixtureReleaseSave=resolve);}if(${late}&&o.path==='game.html')await new Promise(r=>setTimeout(r,140));files.set(key,typeof o.content==='string'?o.content:new TextDecoder().decode(Uint8Array.from(o.content)));}
 else if(action==='storage-commit'){if(${late})await new Promise(r=>setTimeout(r,140));
  if(action==='storage-commit'&&(files.has(key)?JSON.parse(files.get(key)).revision:null)!==o.expectedRevision)throw new Error('STORAGE_CONFLICT');
  if(o.content===null)files.delete(key);else{files.set(key,o.content);dirs.add(selected+':storage');dirs.add(selected+':'+o.path.split('/').slice(0,-1).join('/'));}
 }
 else if(action==='remove')files.delete(key);
 else if(action==='entries'){value=[];const prefix=o.path?o.path+'/':'';for(const file of files.keys()){if(file.startsWith(selected+':'+prefix)){const p=file.slice(selected.length+1);if(!p.slice(prefix.length).includes('/'))value.push(metadata(p,'file'));}}for(const dir of dirs){if(dir.startsWith(selected+':'+prefix)){const p=dir.slice(selected.length+1);if(p!==o.path&&p&&!p.slice(prefix.length).includes('/'))value.push(metadata(p,'directory'));}}}
 }return {ok:true,value};}catch(e){return {ok:false,error:{message:e.message}};}}};})();`;
fs.mkdirSync(path.join(root,'artifacts/App/check'),{recursive:true});
import {spawn} from 'node:child_process';
import assert from 'node:assert/strict';

const profile=path.join(root,'artifacts/App/browser-fixture','profile-'+Date.now());fs.mkdirSync(profile,{recursive:true});
const chrome=spawn(process.env.CHROME_BIN||path.join(process.env.ProgramFiles||'C:/Program Files','Google/Chrome/Application/chrome.exe'),[
 '--headless=new','--disable-extensions','--no-first-run','--remote-debugging-address=127.0.0.1','--remote-debugging-port=0',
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
  shell=shell.replace(m[0],m[1]+JSON.stringify(modules).replace(/</g,'\\u003c')+m[3]);shellFile=path.join(profile,'fault-shell.html');fs.writeFileSync(shellFile,shell);
 }

 await call('Page.navigate',{url:pathToFileURL(shellFile).href});
 for(let i=0;i<100;i++){if(await evaluate('!!window.gameStudioShell && gameStudioShell.currentProject()==="Willowmere"'))break;await sleep(100);}
 assert.equal(await evaluate('gameStudioShell.currentProject()'),'Willowmere');
 let gameContext,gameSession;for(let i=0;i<100;i++){for(const [key,c] of contexts)if(c.sessionId&&c.auxData?.isDefault){let r;try{r=await call('Runtime.evaluate',{expression:'!!document.getElementById("game") && !!window.gameStudioProject',contextId:c.id,returnByValue:true},c.sessionId);}catch{contexts.delete(key);continue;}if(r.result.value){gameContext=c.id;gameSession=c.sessionId;break;}}if(gameContext)break;await sleep(100);}
 if(!gameContext){console.log('CONTEXTS',JSON.stringify([...contexts]));console.log('FRAMES',JSON.stringify(await call('Page.getFrameTree')));const shot=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(root,'artifacts/App/check/split-debug.png'),Buffer.from(shot.data,'base64'));}
 assert.ok(gameContext,'Game runtime initialized in its isolated frame');await sleep(750);

 const run=async expression=>{const reply=await call('Runtime.evaluate',{expression,contextId:gameContext,returnByValue:true,awaitPromise:true},gameSession);if(reply.exceptionDetails)throw new Error(JSON.stringify(reply.exceptionDetails));return reply.result.value;};
 const wait=async predicate=>{for(let i=0;i<100;i++){if(await run(predicate))return;await sleep(50);}throw new Error('Timed out '+predicate);};
 await wait('!!window.__persistenceProbe');
 const waitHost=async predicate=>{for(let i=0;i<200;i++){if(await evaluate(predicate))return;await sleep(50);}throw new Error('Timed out host '+predicate);};
 await wait('window.__firstMode==="editor"');await waitHost('document.getElementById("editorModeBtn").getAttribute("aria-checked")==="true"');
 assert.equal(await run('__persistenceProbe.game.editMode'),false);assert.equal(await run('window.gameMode.current'),'editor');
 const shot=async name=>{const value=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(root,'artifacts/App/check',name+'.png'),Buffer.from(value.data,'base64'));};
 await wait('!document.getElementById("bootLoader")||getComputedStyle(document.getElementById("bootLoader")).display==="none"||getComputedStyle(document.getElementById("bootLoader")).opacity==="0"');await shot('mode-editor');
 const choose=async mode=>{await evaluate('document.getElementById('+JSON.stringify(mode+'ModeBtn')+').click()');await waitHost('document.getElementById('+JSON.stringify(mode+'ModeBtn')+').getAttribute("aria-checked")==="true"');};
 await choose('published');assert.equal(await run('__persistenceProbe.game.editMode'),false);assert.equal(await run('getComputedStyle(document.getElementById("studioBar")).display'),'none');
 assert.equal(await run('["modeStudioBtn","modeGameBtn","editModeBtn","studioShowBtn"].some(id=>document.getElementById(id))'),false);
 await run('window.dispatchEvent(new KeyboardEvent("keydown",{code:"Backquote"}));window.dispatchEvent(new KeyboardEvent("keydown",{code:"Digit3"}))');assert.equal(await run('window.gameMode.current'),'published');assert.equal(await run('__persistenceProbe.game.scene'),'village');
 await shot('mode-published');await choose('editor');
 await run('document.getElementById("saveEditBtn").click()');await wait('__persistenceProbe.game.editMode===true');
 const before=await run('__persistenceProbe.game.trees[0].x');
 const edit=async amount=>run('(async()=>{const p=__persistenceProbe;if(!p.game.editMode)document.getElementById("saveEditBtn").click();await p.runEditCommand(()=>{const g=p.game;g.setEntityPosition({kind:"tree",group:"trees",index:0,item:g.trees[0]},g.trees[0].x+'+amount+',g.trees[0].y);});return p.layoutDocument.state.dirty})()');
 assert.equal(await edit(15),true);const moved=await run('__persistenceProbe.game.trees[0].x');assert.notEqual(moved,before);await evaluate('document.getElementById("publishedModeBtn").click()');await waitHost('/Save or cancel/.test(document.getElementById("gameModeStatus").textContent)');assert.equal(await run('window.gameMode.current'),'editor');assert.equal(await run('__persistenceProbe.game.editMode'),true);assert.equal(await run('__persistenceProbe.game.trees[0].x'),moved);
 await run('document.getElementById("cancelEditBtn").click()');await wait('!__persistenceProbe.layoutDocument.state.dirty');assert.equal(await run('__persistenceProbe.game.trees[0].x'),before);assert.equal(await run('window.gameMode.current'),'editor');
 assert.equal(await edit(20),true);const savedPosition=await run('__persistenceProbe.game.trees[0].x');await evaluate('window.fixtureGateSave=true');await run('void __persistenceProbe.saveEdit()');await waitHost('window.fixtureSaveBlocked===true');
 await evaluate('document.getElementById("publishedModeBtn").click()');await waitHost('/save is still running/.test(document.getElementById("gameModeStatus").textContent)');assert.equal(await run('window.gameMode.current'),'editor');
 await evaluate('fixtureGateSave=false;fixtureReleaseSave()');await wait('!__persistenceProbe.layoutDocument.state.saving&&!__persistenceProbe.layoutDocument.state.dirty');assert.equal(await run('window.gameMode.current'),'editor');await choose('published');await choose('editor');
 await run('document.getElementById("worldMapBtn").click()');await evaluate('document.getElementById("publishedModeBtn").click()');await waitHost('/Close the editor dialog/.test(document.getElementById("gameModeStatus").textContent)');await run('document.getElementById("worldMapDialog").close()');
 console.log('PASS Hosted first gameplay frame is Editor; runtime mode confirmation, no local entry shortcuts, dirty/open-dialog/in-flight-save refusals and Save/Cancel remaining Editor.');
 await run('window.__holdMode=true');await evaluate('document.getElementById("publishedModeBtn").click()');await wait('!!window.__releaseMode');assert.equal(await evaluate('document.getElementById("editorModeBtn").getAttribute("aria-checked")'),'true');
 const priorContext=gameContext,priorSession=gameSession;
 await evaluate(`(async()=>{const html=fixtureFiles.get('Willowmere:game.html'),bundle=JSON.parse(new DOMParser().parseFromString(html,'text/html').getElementById('gamestudio-bundle').textContent),e=bundle.entries.find(e=>e.path==='host/utilities.css'),before=e.lines.join('\\n'),next=before+'\\n/* independent source update */\\n',frame=s=>s.endsWith('\\n')?s:s+'\\n',patch=e.path+'\\n<<<<<<< SEARCH\\n'+frame(before)+'=======\\n'+frame(next)+'>>>>>>> REPLACE\\n';await gameStudioShell.importDiff('diff-mode-fixture',patch,'Willowmere');return true})()`);
 const findGame=async predicate=>{for(let i=0;i<300;i++){for(const[key,c]of contexts)if(c.sessionId&&c.auxData?.isDefault){try{const reply=await call('Runtime.evaluate',{expression:predicate,contextId:c.id,returnByValue:true},c.sessionId);if(reply.result?.value){gameContext=c.id;gameSession=c.sessionId;return;}}catch{contexts.delete(key);}}await sleep(50);}throw new Error('New game did not initialize');};
 await findGame('!!window.__persistenceProbe');assert.ok(gameContext!==priorContext||gameSession!==priorSession);await wait('window.__firstMode==="editor"');await waitHost('document.getElementById("editorModeBtn").getAttribute("aria-checked")==="true"');assert.equal(await run('__persistenceProbe.game.trees[0].x'),savedPosition);
 console.log('PASS Source commit hard-replaces a game with an unanswered mode request, reloads embedded authored data and negotiates fresh Editor without waiting for game permission.');
 const standaloneHtml=await evaluate('fixtureFiles.get("Willowmere:game.html")');
 const villagePath=path.join(root,'source/GameStudio.Engine/.Test/Fixtures/Games/virtual-village.html');let village=fs.readFileSync(villagePath,'utf8');const vc=JSON.parse(village.match(/<script type="application\/json" id="gamestudio-bundle">([\s\S]*?)<\/script>/)[1]);const vm=vc.entries.find(e=>e.path==='host/main.js');vm.lines=vm.lines.join('\n').replace('function frame(now){','function frame(now){window.__firstMode??=gameMode.current;').replace('last=now;time+=dt;','last=now;time+=dt;window.__simulationTime=time;').split('\n');village=village.replace(/(<script type="application\/json" id="gamestudio-bundle">)[\s\S]*?(<\/script>)/,(_,a,b)=>a+legacyInput(vc).replace(/</g,'\\u003c')+b);
 await evaluate('fixtureFiles.set("Willowmere:game.html",'+JSON.stringify(village)+');gameStudioShell.reloadGame()');await findGame('window.gameMode?.current==="editor"&&!!window.__firstMode');await waitHost('document.getElementById("editorModeBtn").getAttribute("aria-checked")==="true"');
 assert.equal(await run('document.getElementById("editor").dataset.editing'),'false');assert.equal(await run('window.__firstMode'),'editor');const clockBefore=await run('window.__simulationTime');await sleep(180);assert.ok(await run('window.__simulationTime>'+clockBefore));
 await run('document.querySelector("[data-action=edit]").click()');assert.equal(await run('document.getElementById("editor").dataset.editing'),'true');const editingClock=await run('window.__simulationTime');await sleep(180);assert.ok(await run('window.__simulationTime>'+editingClock),'Editor tools retain live simulation');
 await run('document.querySelector("[data-action=cancel]").click()');assert.equal(await run('document.getElementById("editor").dataset.editing'),'false');
 console.log('PASS Actual 3D Editor reveals tools over live gameplay; object manipulation requires Edit layout, and persistence remains session-only.');
 const tc=JSON.parse(template.match(/<script type="application\/json" id="gamestudio-bundle">([\s\S]*?)<\/script>/)[1]);
 const tm=tc.entries.find(e=>e.path==='host/main.js');tm.lines=tm.lines.join('\n').replace('ctx.fillText(', 'window.__firstMode=gameMode.current;ctx.fillText(').split('\n');
 const templateHtml=template.replace(/(<script type="application\/json" id="gamestudio-bundle">)[\s\S]*?(<\/script>)/,(_,a,b)=>a+legacyInput(tc).replace(/</g,'\\u003c')+b);
 await evaluate('fixtureFiles.set("Willowmere:game.html",'+JSON.stringify(templateHtml)+');gameStudioShell.reloadGame()');await findGame('window.__firstMode==="editor"');await waitHost('document.getElementById("editorModeBtn").getAttribute("aria-checked")==="true"');assert.notEqual(await run('getComputedStyle(document.querySelector("[data-authoring]")).display'),'none');
 console.log('PASS Starter template receives Editor before its first canvas render and shows its creation workspace.');
 assert.equal(await evaluate('document.getElementById("collapseStudio")'),null,'Retired HTML sidebar has no collapse control');await call('Emulation.setDeviceMetricsOverride',{width:440,height:800,deviceScaleFactor:1,mobile:false});
 assert.equal(await evaluate('(()=>{const r=document.getElementById("gameModeControls").getBoundingClientRect(),c=document.getElementById("gameModeChoices").getBoundingClientRect();return c.width>0&&c.height>0&&r.height>0&&c.left>=r.left&&c.right<=r.right&&c.bottom<=r.bottom;})()'),true);await shot('mode-narrow');await call('Emulation.clearDeviceMetricsOverride');
 const standalone=path.join(profile,'standalone.html');fs.writeFileSync(standalone,standaloneHtml);await call('Page.navigate',{url:pathToFileURL(standalone).href});
 for(let i=0;i<300;i++){if(await evaluate('!!window.__persistenceProbe&&!!window.__firstMode'))break;await sleep(50);}
 assert.equal(await evaluate('window.gameMode.current'),'published');assert.equal(await evaluate('window.__firstMode'),'published');assert.equal(await evaluate('__persistenceProbe.game.editMode'),false);assert.equal(await evaluate('__persistenceProbe.game.trees[0].x'),savedPosition);assert.equal(await evaluate('getComputedStyle(document.getElementById("studioBar")).display'),'none');assert.equal(await evaluate('__persistenceProbe.layoutDocument.state.available'),false);
 console.log('PASS Standalone Willowmere starts Published before its first gameplay frame, loads authored data, exposes no local editor entry and does not claim host saving.');
 for(let i=0;i<150;i++){if(await evaluate('!document.getElementById("bootLoader")||getComputedStyle(document.getElementById("bootLoader")).display==="none"||Number(getComputedStyle(document.getElementById("bootLoader")).opacity)===0'))break;await sleep(50);}
 await shot('mode-standalone');
 const standaloneTemplate=path.join(profile,'template.html');fs.writeFileSync(standaloneTemplate,templateHtml);await call('Page.navigate',{url:pathToFileURL(standaloneTemplate).href});
 for(let i=0;i<300;i++){if(await evaluate('window.__firstMode==="published"'))break;await sleep(50);}
 assert.equal(await evaluate('window.gameMode.current'),'published');assert.equal(await evaluate('window.__firstMode'),'published');assert.equal(await evaluate('getComputedStyle(document.querySelector("[data-authoring]")).display'),'none');
 console.log('PASS Standalone starter template renders Published immediately and hides creation controls.');
} finally {if(socket?.readyState===WebSocket.OPEN){try{await call('Browser.close');}catch{}socket.close();}if(chrome.exitCode===null)chrome.kill();setTimeout(()=>process.exit(process.exitCode||0),1000);}
