import {DEFAULT_THEME,WrapperTheme} from './wrapper-theme.js';
import {LifecycleSession,LIFECYCLE_CHANNEL} from './lifecycle-session.js';
import {FrameSession} from './frame-session.js';
import {ModeSession} from './mode-session.js';
import {GameControls} from './game-controls.js';
import {userSavesDialog} from './user-saves.js';
import {HostServices} from './host-startup.js';
let loadLocal, publishing=false;

const $=id=>document.getElementById(id);
// Capture declaration once. A late bridge cannot change this document's owner.
const hosted='gameStudioDesktop' in window;
const transport=window.gameStudioDesktop;
const wrapperTheme=new WrapperTheme(document.documentElement);
wrapperTheme.apply(DEFAULT_THEME);
document.body.classList.toggle('native-host',hosted);
let services=null,configuration=null,opening=false,loadVersion=0;
let pendingFile=null;
const frame=$('gameFrame');
const session=new FrameSession(frame);
const initialTitle=$('emptyTitle').textContent,initialDescription=$('emptyDescription').textContent;
let selected='',previewBytes='',mutating=false,preferredMode='editor',startupVersion=0,lastStartupState='';
let changesAtRisk=false,saveNotice='',lastModeReport='',modeReportVersion=0,ending=false;
const mode=new ModeSession(frame,render);
const lifecycle=new LifecycleSession(frame,state=>{
 render();
 if(state.ready||state.reason)void report(state.ready?'ready':'failed',state.reason||'').catch(error=>log(error.message));
},()=>mode.snapshot);
const playback=new GameControls({frame,native:null,reload:()=>reloadGame(),report:notice});

const saves=hosted?null:userSavesDialog({
 frame,session,store:()=>services.store,name:()=>selected,notice,
 lock(){
  if(mutating||opening||publishing)return false;
  mutating=true;render();return true;
 },
 unlock(){mutating=false;render();},
 async reload(fresh){
  services.store=fresh;services.showStatus();
  end(true);previewBytes='';saveNotice='';await load();
 }
});

function log(message){if(services)void services.log(message).catch(()=>{});}
let noticeTimer;
const slowWrites=new Set();
function notice(message){
 const element=$('projectNotice');element.textContent=message;element.hidden=false;
 clearTimeout(noticeTimer);noticeTimer=setTimeout(()=>element.hidden=true,6500);
}
let openingName='';
function showLoading(){
 $('loadingCaption').textContent=openingName?'Opening '+openingName+'\u2026':'Loading\u2026';
 $('emptyWorkspace').hidden=true;$('gameSurface').hidden=false;$('workspaceLoading').hidden=false;
 $('gamePane').setAttribute('aria-busy','true');
}
function showGame(){
 $('emptyWorkspace').hidden=true;$('gameSurface').hidden=false;frame.hidden=false;
 $('workspaceLoading').hidden=true;
}
function render(){
 const state=mode.snapshot;
 if(!hosted){
  $('userSavesBtn').hidden=!selected||!services?.store?.base.user?.texts.length;
  $('userSavesBtn').disabled=opening||publishing||mutating||!lifecycle.state.ready||!!state.pending;
  $('publishHtmlBtn').hidden=!selected;
  $('publishHtmlBtn').disabled=!selected||opening||publishing||mutating;
  $('openGameBtn').hidden=!selected;
  $('localSaveStatus').hidden=!selected;
  $('openGameBtn').disabled=opening||publishing||mutating;
 }
 if(selected&&!ending){
  const loading=!lifecycle.state.ready&&!lifecycle.state.reason&&!state.reason;
  $('gamePane').setAttribute('aria-busy',String(loading));
 }
 if(state.ready&&state.mode)preferredMode=state.mode;
 $('gameModeControls').hidden=!selected;
 const locked=!selected||mutating||!state.ready||!!state.pending;
 for(const value of ['editor','published']){
  const button=$(value+'ModeBtn');button.hidden=!!configuration&&!configuration.modes.allowed.includes(value);button.disabled=locked;button.setAttribute('aria-checked',String(state.mode===value));
 }
 const status=$('gameModeStatus');
 status.hidden=!slowWrites.size&&!!lifecycle.state.ready&&!!state.ready&&!saveNotice&&!lifecycle.state.reason&&!state.reason&&!state.pending;
 status.textContent=saveNotice||lifecycle.state.reason||(slowWrites.size?'Still saving game data…':'')||(!lifecycle.state.ready&&state.ready?'Preparing game…':'')||state.reason||(state.pending?'Waiting for '+state.pending+' confirmation…':state.mode==='editor'?'Authoring tools enabled':state.mode==='published'?'Playing the game':'Waiting for game mode…');
 // Settled mode refusals (for example, no editor tools) are normal information.
 status.classList.toggle('mode-refused',!!saveNotice||!!lifecycle.state.reason||!!state.reason&&!!state.pending);
 $('gameModeControls').setAttribute('aria-busy',String(!!state.pending));
 playback.setEnabled(!!selected,mutating,lifecycle.state.ready);
 session.setStatus(!!selected&&!mutating&&configuration?.storage.access.data==='read-write'&&state.ready&&state.mode==='editor',changesAtRisk);
 if(!ending&&configuration?.ui.modeNotifications&&session.id){
  const confirmed=state.ready?state.mode:null,key=session.id+':'+confirmed;
  if(key!==lastModeReport){lastModeReport=key;void services.reportMode({sessionId:session.id,version:++modeReportVersion,mode:confirmed}).catch(error=>log(error.message));}
 }
}
async function report(phase,reason=''){
 if(!services)return;
 const state=session.id+':'+phase;if(state===lastStartupState)return;lastStartupState=state;
 await services.report({version:++startupVersion,sessionId:session.id||'',phase,...(reason?{reason:String(reason).slice(0,500)}:{})});
}
function end(replacing=false){slowWrites.clear();loadVersion++;showLoading();ending=true;try{lifecycle.end();mode.end();session.end(replacing);}finally{ending=false;}}
async function load(){
 showLoading();
 const owned=++loadVersion;
 const source=await services.source();
 if(owned!==loadVersion)return;
 selected=source.name||'';
 if(!selected){
  if(hosted)showEmpty('No game is open','Choose a game in the host application to get started.');
  else showEmpty(initialTitle,initialDescription);
  render();await report('idle');return;
 }
 const html=source.html;
 if(typeof html!=='string')throw new Error('The host did not supply a game document.');
 if(html===previewBytes&&session.id){showGame();render();return;}
 const sessionId=crypto.randomUUID();
 session.id=sessionId;await report('loading');
 if(owned!==loadVersion)return;
 previewBytes=html;
 mode.begin(sessionId,preferredMode);lifecycle.begin(sessionId);playback.launch(sessionId);
 session.launch(html,{userAccess:configuration.storage.access.user==='read-write'?'ready':configuration.storage.access.user==='read-only'?'read-only':'unavailable',...(!hosted?{retainEditsOnFailure:true,progressReset:true}:{}),sessionId,modes:mode.bootstrap,lifecycle:LIFECYCLE_CHANNEL,audio:playback.state});
 // The game owns its first paint and startup UI; readiness only gates host actions.
 showGame();render();
}
async function reloadGame(){
 if(!configuration?.controls.reload)throw new Error('Reload is unavailable in this workspace.');
 if(saves?.open||mutating||opening||publishing)throw new Error('Wait for the current game operation before reloading.');
 mutating=true;render();
 try{await services.reload();end(!hosted);previewBytes='';await load();}
 finally{mutating=false;render();}
}
for(const value of ['editor','published'])$(value+'ModeBtn').onclick=()=>{
 if(mutating||!selected||!configuration.modes.allowed.includes(value))return;
 playback.focusGame();
 void mode.request(value).then(result=>{if(result.accepted&&document.hasFocus()&&document.activeElement===frame)playback.focusGame();});
};
$('gameModeChoices').onkeydown=event=>{
 if(!['ArrowLeft','ArrowRight','Home','End'].includes(event.key))return;
 event.preventDefault();
 const values=['editor','published'].filter(value=>configuration?.modes.allowed.includes(value));
 const current=values.indexOf(event.target.id.replace('ModeBtn',''));
 const index=event.key==='Home'?0:event.key==='End'?values.length-1:(current+(event.key==='ArrowLeft'?-1:1)+values.length)%values.length;
 const button=$(values[index]+'ModeBtn');if(button&&!button.disabled){button.focus();button.click();}
};
window.gameStudioShell=Object.freeze({
 currentProject:()=>selected,
 setTheme:value=>!ending&&wrapperTheme.apply(value),
 beginEngineChange:async()=>{mutating=true;render();end();},
 finishEngineChange:async()=>{try{previewBytes='';await load();}finally{mutating=false;render();}},
 setBusy:(_value,risk)=>{changesAtRisk=!!risk;render();},
 canReload:()=>!!configuration?.controls.reload&&!mutating,
 setPresentation:value=>{
  document.body.classList.toggle('game-only',!!value);
  const hint=$('fullscreenHint');hint.hidden=!value;
  if(value){playback.focusGame();setTimeout(()=>hint.hidden=true,5000);}
 },
 reloadGame
});
window.addEventListener('message',event=>{
 if(lifecycle.accept(event)||mode.accept(event))return;
 const context=session.accept(event);if(!context)return;
 if(session.pending>=32&&context.request.action!=='ack'){
  session.reply(context,false,{code:'busy',message:'Too many storage requests are pending.'});return;
 }
 if(['save','delete'].includes(context.request.action)&&context.request.kind==='data'&&(!mode.snapshot.ready||mode.snapshot.mode!=='editor')){
  session.reply(context,false,{code:'read-only',message:'Data can only be saved in Editor mode.'});return;
 }
 session.pending++;
 if(!services){session.pending--;return;}
 if(!hosted && (context.request.action==='discard' || (mutating||opening) && ['save','delete'].includes(context.request.action))){
  session.pending--;
  session.reply(context,false,{code:'busy',message:'The editor is changing games.'});return;
 }
 const dataWrite=context.request.kind==='data'&&['save','delete'].includes(context.request.action);
 const slow=dataWrite?setTimeout(()=>{
  if(session.current(context)){slowWrites.add(context);render();}
 },30000):null;
 function finishWait(){
  clearTimeout(slow);
  if(slowWrites.delete(context))render();
 }
 const work=services.storage(context.request,session.status);
 void work.then(async reply=>{
  finishWait();
  if(!session.current(context))return;
  if(typeof reply==='string')context.source.postMessage(reply,'*');
  if(context.request.action==='discard'){saveNotice=context.request.reason;previewBytes='';await load();}
  if(['save','delete'].includes(context.request.action)&&context.request.kind==='data'){
   try{const source=await services.source();if(session.current(context))previewBytes=source.html;}
   catch(error){log('Could not refresh the saved preview: '+error.message);}
  }
 }).catch(error=>{
  finishWait();
  if(session.current(context))session.reply(context,false,{code:hosted&&dataWrite?'unconfirmed':error.code||'storage-error',message:error.message});
  log('Storage transport failed: '+error.message);
 }).finally(()=>{
  session.pending--;
  if(!hosted&&context.request.kind==='user'&&['save','delete'].includes(context.request.action)&&session.current(context))render();
 });
});
function showEmpty(title,description,retry=false,details=''){
 $('emptyWorkspace').classList.remove('file-rejected');
 $('emptyWorkspace').classList.toggle('startup-failed',retry);
 $('startupDetails').open=false;
 $('startupDetails').hidden=!details;
 $('startupReason').textContent=details;
 $('emptyOpenBtn').textContent='Open game';
 $('emptyTitle').textContent=title;$('emptyDescription').textContent=description;
 $('workspaceLoading').hidden=true;$('gamePane').setAttribute('aria-busy','false');
 $('emptyWorkspace').hidden=false;$('gameSurface').hidden=true;frame.hidden=true;
 $('emptyOpenBtn').hidden=hosted||retry;$('hostRetryBtn').hidden=!retry;
 $('emptyWorkspace').classList.toggle('opener',!hosted&&!retry);
 $('emptyFootnote').hidden=hosted||retry;
 if(!hosted&&retry&&configuration)$('openGameBtn').hidden=false;
}
async function startup(){
 showLoading();
 $('hostRetryBtn').disabled=true;
 try{
  if(!configuration){
   services=hosted?new HostServices(transport):new (await loadLocal()).LocalServices((kind,message,failed)=>{
    if(kind==='data')$('localSaveStatus').textContent=message;
    if(failed)notice(message);
   });
   configuration=await services.initialize();
   wrapperTheme.apply(configuration.theme||DEFAULT_THEME);
   preferredMode=configuration.modes.initial;
   playback.configure(hosted?transport:null,configuration);
  }
  $('localToolbar').hidden=hosted;
  await load();$('projectNotice').hidden=true;clearTimeout(noticeTimer);
  if(pendingFile){
   const file=pendingFile;
   pendingFile=null;
   await openFiles([file]);
  }
 }catch(error){
  if(hosted)showEmpty(configuration?'Unable to load the game':'Unable to connect to the host',error.message,true);
  else showEmpty('Could not start Game Studio','The editor could not load. Try starting it again.',true,error.message);
  void report('failed',error.message).catch(()=>{});
 }finally{$('hostRetryBtn').disabled=false;}
}
async function openFiles(files){
 if(hosted||saves?.open||opening||mutating||publishing)return;
 if(files.length!==1){notice('Drop one game HTML file at a time.');return;}
 // A drop can arrive while the local module or its IndexedDB connection is loading.
 if(!configuration){pendingFile??=files[0];return;}
 openingName=files[0].name.replace(/\.html?$/i,'')||files[0].name;
 if(!selected)showLoading();
 opening=true;render();$('openGameBtn').disabled=true;$('emptyOpenBtn').disabled=true;
 try{
  // Fully read/prepare before replacing the current game; invalid files leave it intact.
  await services.store?.tail;
  const prepared=await services.prepare(files[0]);
  $('projectNotice').hidden=true;clearTimeout(noticeTimer);
  end(true);services.commit(prepared);previewBytes='';preferredMode='editor';saveNotice='';
  await load();
 }catch(error){
  if(selected&&!$('gameSurface').hidden&&$('workspaceLoading').hidden)notice(error.message);
  else{
   showEmpty('Could not open this file',error.fileGuidance||'The file could not be read. Choose a game HTML file.',false,error.fileGuidance?'':error.message);
   $('emptyWorkspace').classList.add('file-rejected');
   $('emptyOpenBtn').textContent='Choose another file';
  }
 }
 finally{openingName='';opening=false;render();$('openGameBtn').disabled=false;$('emptyOpenBtn').disabled=false;}
}
$('hostRetryBtn').onclick=()=>void startup();
for(const id of ['emptyOpenBtn','openGameBtn'])$(id).onclick=()=>{$('gameFileInput').value='';$('gameFileInput').click();};
$('gameFileInput').onchange=event=>void openFiles([...event.target.files]);
const dropHint=document.createElement('div');dropHint.id='dropHint';dropHint.textContent='Drop a game HTML to open';dropHint.hidden=true;$('gamePane').append(dropHint);
let dragDepth=0;
function clearDrop(){dragDepth=0;document.body.classList.remove('drop-ready');dropHint.hidden=true;}
// Prevent browser navigation for file drops in either role. Hosts retain game ownership.
window.addEventListener('dragover',event=>{if(event.dataTransfer?.types.includes('Files')){event.preventDefault();event.dataTransfer.dropEffect=hosted||opening||pendingFile?'none':'copy';}});
window.addEventListener('dragenter',event=>{if(!hosted&&event.dataTransfer?.types.includes('Files')){event.preventDefault();dragDepth++;document.body.classList.add('drop-ready');dropHint.hidden=frame.hidden;}});
window.addEventListener('dragleave',event=>{if(!hosted&&--dragDepth<=0)clearDrop();});
window.addEventListener('drop',event=>{if(event.dataTransfer?.types.includes('Files')){event.preventDefault();clearDrop();void openFiles([...event.dataTransfer.files]);}});
window.addEventListener('blur',clearDrop);
window.addEventListener('pagehide',()=>{pendingFile=null;loadVersion++;end();});
$('publishHtmlBtn').onclick=async()=>{
 if(hosted||!selected||opening||mutating||publishing)return;
 const button=$('publishHtmlBtn');
 publishing=true;button.textContent='Publishing…';render();
 try{
  const {name,bytes}=await services.publish();
  const link=document.createElement('a');
  link.href=URL.createObjectURL(new Blob([bytes],{type:'text/html;charset=utf-8'}));
  link.download=name;
  try{link.click();}finally{setTimeout(()=>URL.revokeObjectURL(link.href),60000);}
  notice('Download requested. Only saved edits are included.');
 }catch(error){notice('Could not publish HTML. '+error.message);}
 finally{publishing=false;button.textContent='Publish HTML';render();}
};
export async function start(loadEditor){
 loadLocal=loadEditor;
 showLoading();
 await startup();
}
