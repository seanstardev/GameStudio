// Frozen pre-retirement backend oracle; current hosted behavior is covered by NativeUi and thin-wrapper-browser.
// Legacy backend oracle. Current wrapper: thin-wrapper-browser.mjs + native fixtures.
import {parseBundle,serializeBundle} from '../bundle.js';
// Isolated Chromium integration test. Uses an in-memory project bridge; never opens provider pages or writes real games.
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath,pathToFileURL} from 'node:url';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
const game=fs.readFileSync(process.env.GAMESTUDIO_GAME_HTML||root+'/source/GameStudio.Content/Workspace/games/Willowmere/game.html','utf8'),template=fs.readFileSync(root+'/source/GameStudio.Content/Data/Template/game-template.html','utf8');
const setup=`(()=>{if(window!==top)return;
 const files=new Map([['Willowmere:game.html',${JSON.stringify(game)}]]),dirs=new Set(['Willowmere:','Willowmere:diffs','Willowmere:diffs/history']);let selected='Willowmere',busy=sessionStorage.getItem('fixture-busy')==='true';
 window.fixtureLog=[];window.fixtureFiles=files;window.fixtureSetBusy=v=>busy=v;
 window.gameStudioDesktop={async request(action,o={}){try{let value=null;
 if(action==='workspace-state'||action==='workspace-list')value={name:selected,names:[...dirs].filter(k=>k.endsWith(':')).map(k=>k.slice(0,-1)),busy};
 else if(action==='workspace-create'){if(busy)throw new Error('busy');files.set(o.name+':game.html',${JSON.stringify(template)});for(const p of ['', 'diffs','diffs/history'])dirs.add(o.name+':'+p);value={name:o.name};}
 else if(action==='workspace-rename'){if(busy)throw new Error('busy');const old=selected,previous=old+':',next=o.name+':';if([...dirs].some(key=>key.toLowerCase()===next.toLowerCase()&&key.toLowerCase()!==previous.toLowerCase()))throw new Error('exists');for(const [key,content]of [...files])if(key.startsWith(previous)){files.delete(key);files.set(next+key.slice(previous.length),content);}for(const key of [...dirs])if(key.startsWith(previous)){dirs.delete(key);dirs.add(next+key.slice(previous.length));}selected=o.name;value={name:selected};}
 else if(action==='workspace-select'){if(busy)throw new Error('busy');selected=o.name;value={name:selected};}
 else if(action==='log'){window.fixtureLog.push(o.message);return {ok:true};}
 else if(action==='project-publish'){window.fixturePublishOptions=o;if(window.fixturePublishFail)return {ok:false,error:{message:'Fixture export failed'}};value=window.fixturePublishResult||{published:true,path:'Desktop/Fixture.html'};}
 else if(action==='storage-busy'){window.fixtureStorageBusy=!!o.busy;if(!o.busy&&window.fixtureHoldHistoryAfterRelease)window.fixtureBlockHistory=true;return {ok:true};}
 else if(action==='choose'||action==='restore')value={path:'',name:selected,kind:'directory',projectName:selected};
 else{if(o.projectName&&o.projectName!==selected)throw new Error('stale project');const key=selected+':'+o.path;
 const metadata=(p,kind)=>({path:p,name:p.split('/').pop(),kind,projectName:selected});
 if(action==='stat'){if(o.create){if(o.kind==='directory')dirs.add(key);else if(!files.has(key))files.set(key,'');}if(!files.has(key)&&!dirs.has(key))return {ok:false,error:{name:'NotFoundError',message:'not found'}};value=metadata(o.path,o.kind);}
 else if(action==='read'){if(window.fixtureBlockHistory&&o.path.startsWith('diffs/history/'))await new Promise(resolve=>(window.fixtureBlockedHistory||(window.fixtureBlockedHistory=[])).push(resolve));if(!files.has(key))return {ok:false,error:{name:'NotFoundError',message:'not found'}};value=new TextEncoder().encode(files.get(key));}
 else if(action==='write')files.set(key,typeof o.content==='string'?o.content:new TextDecoder().decode(Uint8Array.from(o.content)));
 else if(action==='storage-commit'){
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
const evaluate=async expression=>{const reply=await call('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true,userGesture:true});if(reply.exceptionDetails)throw new Error(reply.exceptionDetails.exception?.description||reply.exceptionDetails.text);return reply.result.value;};
try {
 const portFile=profile+'/DevToolsActivePort';
 for(let i=0;i<150&&!fs.existsSync(portFile);i++)await sleep(100);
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
 const shellFile=process.env.GAMESTUDIO_SHELL_HTML||path.join(root,'source/GameStudio.Content/Build/Shell/.Test/LegacyShell/index.html');
 await call('Page.navigate',{url:pathToFileURL(shellFile).href});
 for(let i=0;i<100;i++){if(await evaluate('!!window.gameStudioShell && gameStudioShell.currentProject()==="Willowmere"'))break;await sleep(100);}
 assert.equal(await evaluate('gameStudioShell.currentProject()'),'Willowmere');

 let gameContext,gameSession;for(let i=0;i<100;i++){for(const [key,c] of contexts)if(c.sessionId&&c.auxData?.isDefault){let r;try{r=await call('Runtime.evaluate',{expression:'!!document.getElementById("game") && !!window.gameStudioProject',contextId:c.id,returnByValue:true},c.sessionId);}catch{contexts.delete(key);continue;}if(r.result.value){gameContext=c.id;gameSession=c.sessionId;break;}}if(gameContext)break;await sleep(100);}
 if(!gameContext){console.log('CONTEXTS',JSON.stringify([...contexts]));console.log('FRAMES',JSON.stringify(await call('Page.getFrameTree')));const shot=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(root,'artifacts/App/check/split-debug.png'),Buffer.from(shot.data,'base64'));}
 assert.ok(gameContext,'Game runtime initialized in its isolated frame');await sleep(750);
 for(let i=0;i<150&&await evaluate('document.getElementById("editorModeBtn").disabled');i++)await sleep(100);assert.equal(await evaluate('document.getElementById("editorModeBtn").disabled'),false,'Initial mode negotiation completes before idle-polling stability is measured');
 await evaluate('window.idleTransitions=[];window.idleObserver=new MutationObserver(records=>{for(const r of records)if((r.oldValue!==null)!==r.target.disabled)idleTransitions.push(r.target.id)});for(const e of document.querySelectorAll("button,select"))idleObserver.observe(e,{attributes:true,attributeFilter:["disabled"],attributeOldValue:true})');await sleep(4300);await evaluate('idleObserver.disconnect()');assert.deepEqual(await evaluate('idleTransitions'),[]);console.log('PASS idle polling does not disable/re-enable controls across two polls.');
 const child=async expression=>{const reply=await call('Runtime.evaluate',{expression,contextId:gameContext,returnByValue:true,userGesture:true,awaitPromise:true},gameSession);if(reply.exceptionDetails)throw new Error(reply.exceptionDetails.exception?.description||reply.exceptionDetails.text);return reply.result.value;};
 assert.equal(await child('(()=>{try{return !!parent.document}catch(e){return false}})()'),false);
 assert.equal(await child('typeof window.gameStudioDesktop'),'undefined');
 assert.equal(await child('document.getElementById("game").width'),800);
 assert.equal(await evaluate('!!JSON.parse(document.getElementById("gamestudio-shell").textContent)["project-tabs.js"]'),false,'Retired tab/menu modules are no longer shipped');
 const playback=await evaluate('(()=>{const mode=document.getElementById("gameModeControls").getBoundingClientRect(),f=document.getElementById("gameFullscreenBtn").getBoundingClientRect(),r=document.getElementById("gameReloadBtn").getBoundingClientRect(),m=document.getElementById("gameMuteBtn").getBoundingClientRect(),v=document.getElementById("gameVolume").getBoundingClientRect();return {ordered:v.right<=m.left&&m.right<=r.left&&r.right<=f.left,right:Math.abs(mode.right-11-f.right)<2}})()');
 assert.deepEqual(playback,{ordered:true,right:true},'Game controls are anchored right in fullscreen/reload/mute/volume order');
 const iconCentres=async()=>await evaluate('(()=>{return ["gameFullscreenBtn","gameReloadBtn","gameMuteBtn"].flatMap(id=>{const button=document.getElementById(id),svg=button.querySelector("svg"),path=svg.querySelector("path"),b=button.getBoundingClientRect(),s=svg.getBoundingClientRect(),ink=path.getBBox(),p=new DOMPoint(ink.x+ink.width/2,ink.y+ink.height/2).matrixTransform(path.getScreenCTM());return [s.x+s.width/2-b.x-b.width/2,s.y+s.height/2-b.y-b.height/2,p.x-b.x-b.width/2,p.y-b.y-b.height/2]})})()');
 assert.ok((await iconCentres()).every(value=>Math.abs(value)<.1),'Round control SVG boxes and visible ink are centred horizontally and vertically');
 assert.equal(await evaluate('new Set(Array.from(document.querySelectorAll("#gameVolume line"),line=>line.getAttribute("y2")-line.getAttribute("y1"))).size'),1,'Volume steps have a uniform height');

 await child('(async()=>{window.fixtureMedia=new Audio();fixtureMedia.id="fixture-media";fixtureMedia.volume=.8;document.body.append(fixtureMedia);window.fixtureContext=new AudioContext();const create=fixtureContext.createGain.bind(fixtureContext);fixtureContext.createGain=()=>{const gain=create();window.fixtureMaster=gain;return gain};window.fixtureOsc=fixtureContext.createOscillator();window.fixtureDestination=fixtureOsc.connect(fixtureContext.destination)===fixtureContext.destination;await fixtureContext.resume();return true})()');
 const mediaFrame=(await call('Page.getFrameTree',{},gameSession)).frameTree.frame.id;
 const mediaProbe=await call('Page.createIsolatedWorld',{frameId:mediaFrame,worldName:'native-media-probe'},gameSession);
 const nativeMediaVolume=async()=>(await call('Runtime.evaluate',{expression:'document.getElementById("fixture-media").volume',contextId:mediaProbe.executionContextId,returnByValue:true},gameSession)).result.value;
 const volumeBox=await evaluate('(()=>{const r=document.getElementById("gameVolume").getBoundingClientRect();return {x:r.x,y:r.y,w:r.width,h:r.height}})()');
 await call('Input.dispatchMouseEvent',{type:'mousePressed',x:volumeBox.x+volumeBox.w*.25,y:volumeBox.y+volumeBox.h/2,button:'left',clickCount:1});
 await call('Input.dispatchMouseEvent',{type:'mouseMoved',x:volumeBox.x+volumeBox.w*.5,y:volumeBox.y+volumeBox.h/2,button:'left',buttons:1});
 await call('Input.dispatchMouseEvent',{type:'mouseReleased',x:volumeBox.x+volumeBox.w*.5,y:volumeBox.y+volumeBox.h/2,button:'left',clickCount:1});
 await sleep(120);
 assert.equal(await evaluate('document.getElementById("gameVolume").getAttribute("aria-valuenow")'),'50','Click/drag volume jumps and follows the pointer');
 assert.ok(Math.abs(await nativeMediaVolume()-.4)<.01,'Host gain scales actual media volume');
 assert.equal(await child('fixtureMedia.volume'),.8,'Game-authored media volume remains unchanged');
 assert.ok(Math.abs(await child('fixtureMaster.gain.value')-.5)<.02,'Web Audio output uses an independent master gain');
 assert.equal(await child('fixtureDestination'),true,'AudioNode.connect retains its destination return value');
 assert.equal(await child('(async()=>{const context=new OfflineAudioContext(1,8,8000);const source=context.createConstantSource();source.connect(context.destination);source.start();return (await context.startRendering()).getChannelData(0)[0]})()'),1,'Offline asset rendering is not attenuated by the Studio output volume');
 await evaluate('document.getElementById("gameMuteBtn").click()');await sleep(120);
 assert.equal(await nativeMediaVolume(),0,'Mute silences HTML media');
 assert.ok((await iconCentres()).every(value=>Math.abs(value)<.1),'The mute variant is ink-centred too');
 assert.ok(await child('fixtureMaster.gain.value')<.01,'Mute silences Web Audio');
 await evaluate('document.getElementById("gameMuteBtn").click()');await sleep(120);
 assert.ok(Math.abs(await nativeMediaVolume()-.4)<.01,'Unmute restores the selected volume without changing the authored value');
 await child('window.fixtureMediaSource=fixtureContext.createMediaElementSource(fixtureMedia);fixtureMediaSource.connect(fixtureContext.destination)');
 assert.ok(Math.abs(await nativeMediaVolume()-.8)<.01,'Media routed through Web Audio is attenuated once, at the master bus');
 const toolbarImage=await call('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(root,'artifacts/App/check/lean-game-toolbar-20261130/toolbar.png'),Buffer.from(toolbarImage.data,'base64'));
 assert.equal(await child('(()=>{fixtureOsc.disconnect(fixtureContext.destination);fixtureContext.close();fixtureMedia.remove();return true})()'),true,'Destination disconnect and context cleanup remain valid');
 console.log('PASS Game-only media/Web Audio gain, mute, authored values, pointer volume and lean controls.');
 assert.equal(await evaluate('!!document.querySelector("#studioPane,#studioRail,#workspaceDivider,#historyPane,#logsPane")'),false,'Both full and collapsed HTML sidebars and their splitter are removed');
 assert.equal(await evaluate('(()=>{const r=document.getElementById("gamePane").getBoundingClientRect(),w=document.getElementById("workspace").getBoundingClientRect();return w.right-r.right<13})()'),true,'The game uses the full wrapper width');
 await evaluate('document.getElementById("publishedModeBtn").click()');for(let i=0;i<100;i++){if(await child('window.gameMode?.current==="published"'))break;await sleep(50);}
 await call('Page.bringToFront');await child('window.__focusKey=null;window.addEventListener("keydown",e=>window.__focusKey=e.code,{once:true})');await evaluate('gameStudioShell.setPresentation(true)');assert.equal(await child('document.hasFocus()'),true);await call('Input.dispatchKeyEvent',{type:'keyDown',key:'ArrowRight',code:'ArrowRight',windowsVirtualKeyCode:39});await sleep(80);await call('Input.dispatchKeyEvent',{type:'keyUp',key:'ArrowRight',code:'ArrowRight',windowsVirtualKeyCode:39});assert.equal(await child('window.__focusKey'),'ArrowRight');await evaluate('gameStudioShell.setPresentation(false)');console.log('PASS fullscreen focuses the isolated game and routes movement keys immediately.');
 const canvasPixels=await child('(()=>{const c=document.getElementById("game"),d=c.getContext("2d").getImageData(400,200,1,1).data;return [...d]})()');assert.ok(canvasPixels.some(v=>v>0));
 await evaluate('document.getElementById("editorModeBtn").click()');for(let i=0;i<100;i++){if(await child('window.gameMode?.current==="editor"'))break;await sleep(50);}
 const gameChecks=await child('(()=>{document.getElementById("runTestsBtn").click();return document.getElementById("gameTestStatus").textContent})()');const count=gameChecks.match(/(\d+)\/(\d+)/);assert.ok(count&&count[1]===count[2],gameChecks);console.log('PASS embedded game/browser checks: '+gameChecks);
 const network=await call('Runtime.evaluate',{expression:'fetch("https://example.com/").then(()=>"allowed",()=>"blocked")',contextId:gameContext,returnByValue:true,awaitPromise:true},gameSession);assert.equal(network.result.value,'blocked');
 assert.equal(await evaluate('!!document.querySelector("#projectTabs,#newGameBtn,#loadProjectBtn,#projectMenu,#newGameDialog")'),false,'HTML workspace navigation is removed');
 await evaluate('fixtureSetBusy(false);gameStudioShell.setBusy(false)');
 await evaluate('(async()=>{await gameStudioDesktop.request("workspace-create",{name:"Second Game"});await gameStudioShell.openProject("Second Game");})()');
 for(let i=0;i<60;i++){if(await evaluate('gameStudioShell.currentProject()==="Second Game"'))break;await sleep(100);}
 assert.equal(await evaluate('gameStudioShell.currentProject()'),'Second Game');
 const concurrentBase=await evaluate('fixtureFiles.get("Second Game:game.html")');
 const starterCatalog=JSON.parse(concurrentBase.match(/<script type="application\/json" id="gamestudio-bundle">([\s\S]*?)<\/script>/)[1]);
 const bundle=await evaluate("JSON.parse(fixtureFiles.get('Second Game:game.html').match(/<script type=\"application\\/json\" id=\"gamestudio-bundle\">([\\s\\S]*?)<\\/script>/)[1])");
 const text=e=>e.lines.join('\n');
 const makePatch=(p,after)=>{
  const before=text(bundle.entries.find(e=>e.path===p));
  const framed=s=>s.endsWith('\n')?s:s+'\n';
  return p+'\n<<<<<<< SEARCH\n'+(before?framed(before):'')+'=======\n'+(after?framed(after):'')+'>>>>>>> REPLACE\n';
 };
 const styles=text(bundle.entries.find(e=>e.path==='host/theme.css'));
 const prefixed=(value,prefix)=>value.replace(/\n$/,'').split('\n').map(line=>prefix+line).join('\n')+'\n';
 const a='*** Begin Patch\n*** Update File: host/theme.css\n@@\n'+prefixed(styles,'-')+prefixed(styles.replace(/^([^\n]*)/,'$1 /* graphics fixture */'),'+')+'*** End Patch\nGAMESTUDIO_DIFF_SUMMARY: Improve scene graphics.\n';
 const b=makePatch('host/utilities.css',text(bundle.entries.find(e=>e.path==='host/utilities.css'))+'\n/* utility fixture */\n');
 const results=await evaluate('Promise.all([gameStudioShell.importDiff("diff-graphics",'+JSON.stringify(a)+',"Second Game"),gameStudioShell.importDiff("diff-utility",'+JSON.stringify(b)+',"Second Game")])');
 assert.equal(results.length,2);
 const historySummaries=await evaluate('(async()=>{const rows=await gameStudioShell.history();return rows.map(row=>row.record.summary)})()');
 assert.ok(historySummaries.length>=2);assert.ok(historySummaries.includes('Improve scene graphics.'));assert.ok(historySummaries.includes('Source update'));
 const after=await evaluate("fixtureFiles.get('Second Game:game.html')");
 assert.ok(after.includes('graphics fixture'));assert.ok(after.includes('utility fixture'));
 const rejection=await evaluate('gameStudioShell.importDiff("diff-conflict",'+JSON.stringify(a)+',"Second Game").then(()=>"unexpected",e=>e.message)');
 assert.match(rejection,/Hunk context does not match current source/);
 assert.match(rejection,/Validation stopped at this error; additional issues may remain/);
 const malformed='*** Begin Patch\n*** Add File: docs/rescue.txt\nbare\n*** End Patch\n';
 const syntax=await evaluate('gameStudioShell.validate("diff-syntax",'+JSON.stringify(malformed)+').then(()=>"unexpected",e=>({message:e.message,diagnostic:e.diffDiagnostic}))');
 assert.match(syntax.message,/Received: "bare"/);assert.equal(syntax.diagnostic.responseLine,3);
 const backward='*** Begin Patch\n*** Add File: docs/rescue.txt\n+a\n+b\n+c\n*** Update File: docs/rescue.txt\n@@\n-c\n+C\n@@\n-a\n+A\n*** End Patch\n';
 const order=await evaluate('gameStudioShell.validate("diff-order",'+JSON.stringify(backward)+').then(()=>"unexpected",e=>({message:e.message,diagnostic:e.diffDiagnostic}))');
 assert.match(order.message,/File operation 2, hunk 2/);
 assert.match(order.message,/occurs at working-file line 1/);
 assert.match(order.message,/search position \(working-file line 4\)/);
 assert.match(order.message,/not patch-response line numbers/);
 assert.equal(order.diagnostic.responseLine,10);

 assert.equal(await evaluate("fixtureFiles.get('Second Game:game.html')"),after);
 await evaluate('(async()=>{const rows=await gameStudioShell.history();await gameStudioShell.changeHistory("undo",[rows[0].name]);})()');
 assert.equal(await evaluate("fixtureFiles.get('Second Game:game.html').includes('utility fixture')"),false);
 await evaluate('(async()=>{const rows=await gameStudioShell.history();await gameStudioShell.changeHistory("redo",[rows.find(row=>row.record.undo.state==="undone").name]);})()');
 assert.equal(await evaluate("fixtureFiles.get('Second Game:game.html')"),after);
 assert.equal(await evaluate('document.getElementById("applicationBusy").hidden'),true);
 const source=fs.readFileSync(path.join(root,'source/GameStudio.App/Diff/DiffResponseReader.cs'),'utf8').match(/Script = """\r?\n([\s\S]*?)\r?\n\s*""";/)[1];
 await call('Page.navigate',{url:'about:blank'});await sleep(100);
 const id='diff-reader-fixture',marked='GAMESTUDIO_DIFF_BEGIN:'+id+'\n'+a+'GAMESTUDIO_DIFF_END:'+id;
 await evaluate('document.body.replaceChildren();window.read=('+source+');read({mode:"begin",id:'+JSON.stringify(id)+'})');
 await evaluate('var pre=document.createElement("pre");pre.textContent='+JSON.stringify(marked)+';document.body.append(pre)');
 const response=await evaluate('read({mode:"poll",id:'+JSON.stringify(id)+'})');
 assert.equal(response.status,'candidate');assert.ok(response.patches.includes(a));
 await evaluate('document.body.replaceChildren();var pre=document.createElement("pre");for(const [index,line] of '+JSON.stringify(marked.split('\n'))+'.entries()){const row=document.createElement("div");row.textContent=line+(index<'+(marked.split('\n').length-1)+'?"\\n":"");pre.append(row)}document.body.append(pre)');
 const rows=await evaluate('read({mode:"poll",id:'+JSON.stringify(id)+'})');assert.equal(rows.status,'candidate');
 assert.ok(rows.patches.includes(a),'Code viewer block lines preserve patch whitespace');
 await evaluate('document.body.replaceChildren();const input=document.createElement("textarea");input.value='+JSON.stringify(marked)+';document.body.append(input)');
 assert.equal((await evaluate('read({mode:"poll",id:'+JSON.stringify(id)+'})')).status,'waiting');
 console.log('PASS Frozen legacy Chromium backend oracle: optional history label/fallback, concurrent V4A and Aider responses, conflict rejection, Undo/Redo, overlay release, marked DOM response, code-line boundaries and composer exclusion.');

 const moduleBundle=parseBundle(template);
 const moduleMain=moduleBundle.entries.find(e=>e.path==='host/main.js');
 moduleMain.lines=[`import {
 getB
} from './cycle-a.js';
import './effect.js';
export {b} from './cycle-b.js';
const loaded=await import('./cycle-b.js');
const chosen='./cycle-b.js';const dynamic=await import(chosen);
window.moduleResult={cycle:getB(),effect:window.effectCount,literal:loaded.b,expression:dynamic.b};
window.cspBlocked=false;window.addEventListener('securitypolicyviolation',()=>window.cspBlocked=true);
fetch(['https:', '//example.invalid/blocked'].join('')).catch(()=>{});`];
 for(const [path,code]of [['host/cycle-a.js',"import {b} from './cycle-b.js';export function getB(){return b;}"],['host/cycle-b.js',"import {getB} from './cycle-a.js';export const b=7;export const again=()=>getB();"],['host/effect.js','window.effectCount=(window.effectCount||0)+1;']])moduleBundle.entries.push({uid:'uid_module_'+moduleBundle.entries.length,path,mediaType:'text/javascript',lines:[code]});
 const offline=path.join(profile,'module-offline.html');fs.writeFileSync(offline,serializeBundle(moduleBundle));
 await call('Network.enable');await call('Network.emulateNetworkConditions',{offline:true,latency:0,downloadThroughput:0,uploadThroughput:0});await call('Page.navigate',{url:pathToFileURL(offline).href});
 for(let i=0;i<120;i++){if(await evaluate('!!window.moduleResult&&window.cspBlocked'))break;await sleep(50);}
 assert.deepEqual(await evaluate('window.moduleResult'),{cycle:7,effect:1,literal:7,expression:7});assert.equal(await evaluate('window.cspBlocked'),true);
 console.log('PASS Offline standalone: real cyclic/multiline/side-effect/re-export/dynamic modules and CSP denial of external requests.');
} finally {if(socket?.readyState===WebSocket.OPEN){try{await call('Browser.close');}catch{}socket.close();}if(chrome.exitCode===null)chrome.kill();setTimeout(()=>process.exit(process.exitCode||0),1000);}
