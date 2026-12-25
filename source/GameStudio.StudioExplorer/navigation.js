// Browser entries own traversal. Explorer never maintains a second cursor.
const pageMenu=$('page-menu');
const readings=new Map();
let readingKey,routeVersion=0;
// Standalone routes and pins live only for this connection. Browser entries supply traversal keys.
const visits=new Map(),pins=new Map(),closedVisits=new Set();
function currentVisit(){
 if(explorer.hostLogs)return location.hash;
 return visits.get(window.navigation?.currentEntry?.key)||'';
}
function clearStandaloneFragment(){
 if(location.href.includes('#'))history.replaceState(history.state,'',location.href.split('#')[0]);
}
function resetStandaloneVisits(){
 visits.clear();closedVisits.clear();
 pins.clear();
 readings.clear();
 readingKey=null;
 routeVersion++;
 clearStandaloneFragment();
}
history.scrollRestoration='manual';
function resetNavigation(){
 readingKey=null;
 pageMenu.hidePopover();
 updateHistoryButtons();
}
function projectScope(choice){
 return choice.key==='starter'?'starter':choice.label==='Demos'?'demos':'games';
}
function pageHash(file,anchor){
 const params=new URLSearchParams();
 let path;
 if(file.capturedIndex)return '#diagnostics';
 if(file.capturedFault)return '#diagnostics/'+encodeURIComponent(file.name);
 if(file.section==='reference'){
  path='#reference/'+file.path.slice('@reference/'.length).split('/').map(encodeURIComponent).join('/');
 }else{
  const base='#'+projectScope(explorer.active)+'/'+explorer.active.uid+'/';
  path=base+(file.overview?'overview':file.container?'game.html':'source/'+file.path.split('/').map(encodeURIComponent).join('/'));
  if(file.uid)params.set('id',file.uid);
 }
 if(anchor?.line)params.set('line',anchor.line);
 if(anchor?.heading)params.set('heading',anchor.heading);
 return path+(params.size?'?'+params:'');
}
function parsePageHash(hash){
 if(hash==='#diagnostics')return {scope:'diagnostics',path:CAPTURED_PATH};
 const fault=/^#diagnostics\/(log-rejected-[\w-]+\.txt)$/i.exec(hash);
 if(fault)return {scope:'diagnostics',path:'@captured/'+fault[1]};
 const reference=/^#reference\/([^?]+)(?:\?(.*))?$/.exec(hash);
 if(reference){
  const options=new URLSearchParams(reference[2]);
  try{
   return {scope:'reference',path:'@reference/'+decodeURIComponent(reference[1]),heading:options.get('heading')};
  }catch{return null;}
 }
 const match=/^#(games|demos|starter)\/(uid_[\w-]+)\/(overview|game\.html|source\/[^?]+)(?:\?(.*))?$/.exec(hash);
 if(!match)return null;
 const [,scope,uid,route,query]=match;
 const options=new URLSearchParams(query);
 try{
  return {scope,uid,overview:route==='overview',path:decodeURIComponent(route.replace(/^source\//,'')),
   id:options.get('id'),line:options.get('line'),heading:options.get('heading')};
 }catch{return null;}
}
function matchesProject(route){
 return !!explorer.active&&explorer.active.uid===route.uid&&projectScope(explorer.active)===route.scope;
}
function resolvePage(route){
 if(route.scope==='diagnostics')return diagnosticReader.pages.get(route.path);
 if(route.scope==='reference')return referenceReader.pages.get(route.path);
 if(route.overview)return explorer.pages.get(explorer.tabs[0]);
 if(route.id!==null)return [...explorer.pages.values()].find(file=>file.uid===route.id);
 return explorer.pages.get(route.path);
}
function sessionValue(key,value){
 if(!explorer.hostLogs)return;
 try{
  if(value===undefined)return JSON.parse(sessionStorage.getItem('se:'+key));
  sessionStorage.setItem('se:'+key,JSON.stringify(value));
 }catch{/* Reading and navigation also work with storage disabled. */}
}
function pinKey(reader){
 if(reader===referenceReader)return 'pins:reference';
 if(reader!==explorer)return;
 if(explorer.active)return 'pins:'+projectScope(explorer.active)+':'+explorer.active.uid;
}
function savePins(reader=currentReader()){
 const key=pinKey(reader);
 if(!key)return;
 const files=reader.tabs.filter(path=>reader.pinned.has(path)).map(path=>reader.pages.get(path));
 const saved=files.filter(file=>file&&file.section!=='request').map(file=>pageHash(file));
 if(explorer.hostLogs)sessionValue(key,saved);
 else pins.set(key,saved);
}
function restorePins(reader=explorer){
 const key=pinKey(reader);
 if(!key)return;
 const saved=explorer.hostLogs?sessionValue(key):pins.get(key);
 if(!Array.isArray(saved))return;
 for(const hash of saved){
  const route=parsePageHash(hash);
  if(!route||(reader===explorer?!matchesProject(route):route.scope!=='reference'))continue;
  const file=resolvePage(route);
  if(file&&!file.overview&&!reader.tabs.includes(file.path)){
   reader.pinned.add(file.path);
   reader.tabs.push(file.path);
  }
 }
}
function recordVisit(file,options={}){
 const hash=pageHash(file,options.anchor);
 const current=currentVisit();
 const replace=options.replace||options.route||!parsePageHash(current);
 if(current!==hash||!history.state?.se){
  const entry={se:true};
  const method=replace?'replaceState':'pushState';
  if(explorer.hostLogs)history[method](entry,'',hash);
  else{
   history[method](entry,'');
   const entryKey=window.navigation?.currentEntry?.key;
   if(entryKey)visits.set(entryKey,hash);
  }
 }
 readingKey=window.navigation?.currentEntry?.key;
 closedVisits.delete(readingKey);
 updateHistoryButtons();
}
function entryHash(entry){
 if(!entry?.url||entry.url.split('#')[0]!==location.href.split('#')[0])return '';
 return explorer.hostLogs?new URL(entry.url).hash:visits.get(entry.key);
}
function forgetTabVisits(file){
 const target=parsePageHash(pageHash(file));
 for(const entry of window.navigation?.entries()||[]){
  const route=parsePageHash(entryHash(entry));
  if(!route||route.scope!==target.scope||route.uid!==target.uid)continue;
  if(file.uid?route.id!==file.uid:route.path!==target.path)continue;
  closedVisits.add(entry.key);
  readings.delete(entry.key);
 }
}
function adjacentEntry(step){
 const nav=window.navigation;
 if(!nav?.currentEntry)return null;
 const entries=nav.entries(),index=nav.currentEntry.index;
 for(let delta=step;entries[index+delta];delta+=step){
  const entry=entries[index+delta],hash=entryHash(entry),route=parsePageHash(hash);
  if(!route)return null;
  if(closedVisits.has(entry.key)||hash===currentVisit())continue;
  if(route.scope==='diagnostics'&&!resolvePage(route))continue;
  if(matchesProject(route)&&!resolvePage(route))continue;
  return {route,delta};
 }
 return null;
}
function updateHistoryButtons(){
 for(const [id,label,step] of [['page-back','Back',-1],['page-forward','Forward',1]]){
  const button=$(id),route=adjacentEntry(step)?.route;
  button.disabled=!route;
  const target=route&&(route.scope==='reference'||route.scope==='diagnostics'||matchesProject(route))&&resolvePage(route);
  button.title=target?label+' to '+target.title:label;
 }
}
function travel(step){
 const next=adjacentEntry(step);
 if(readerOpen()&&next)history.go(next.delta);
}
let lineFlash;
function restoreTarget(route,keepScroll=false,brief=false){
 revealTreeSelection();
 if(route.line!=null){
  if(sampleDisplay)sampleDisplay('read');
  const pre=$('content').querySelector('pre.raw[data-lines]'),line=Number(route.line);
  if(!pre||!Number.isSafeInteger(line)||line<1||line>Number(pre.dataset.lines)){
   toast('This line is unavailable. Showing the file.');
   return;
  }
  const height=parseFloat(getComputedStyle(pre).lineHeight);
  if(!keepScroll)pre.scrollTo({top:Math.max(0,(line-4)*height),left:0,behavior:'instant'});
  pre.style.setProperty('--marked-line',(line-1)*height+'px');
  clearTimeout(lineFlash);
  pre.classList.add('line-target');
  if(brief)lineFlash=setTimeout(()=>pre.classList.remove('line-target'),1500);
 }else if(route.heading){
  const heading=$('content').querySelector('#'+CSS.escape(route.heading));
  if(heading&&$('content').contains(heading)){
   if(!keepScroll)heading.scrollIntoView({block:'start'});
  }
  else toast('This heading is unavailable. Showing the document.');
 }
}
function showRoute(route,message){
 if(route?.path==='@starter/preview'&&explorer.active?.key==='starter'){
  openPage(explorer.tabs[0],true,()=>openGamePreview(explorer.pages.get('game.html')),{reader:explorer});
  return;
 }
 const file=route&&resolvePage(route);
 const reader=route?.scope==='reference'||!explorer.active?referenceReader:explorer;
 const target=file||reader.pages.get(reader===referenceReader?referenceHome:reader.tabs[0]);
 if(!target)return;
 const key=window.navigation?.currentEntry?.key;
 const position=file&&key&&(readings.get(key)||sessionValue('reading:'+key));
 openPage(target.path,false,()=>{
  if(message||route&&!file)toast(message||'This file is no longer available. Showing '+target.title+'.');
  else if(route)restoreTarget(route,!!position);
  else revealTreeSelection();
 },{reader,route:true,position,anchor:file?route:null,raw:file&&route.line&&!numberedSource(file)?true:undefined});
}
async function openRoute(){
 const version=++routeVersion;
 const hash=currentVisit(),route=parsePageHash(hash);
 const fallback=explorer.choices.get('starter')||explorer.choices.values().next().value;
 if(!fallback&&route?.scope!=='reference'&&route?.scope!=='diagnostics')return;
 if(explorer.loading){
  explorer.version++;
  explorer.loading=false;
 }
 cancelPendingDocument();
 rememberPage();
 if(route?.scope==='diagnostics'){
  const position=readings.get(window.navigation?.currentEntry?.key);
  return openFaultPage(resolvePage(route)||capturedHome(),{route:true,position});
 }
 if(route?.scope==='reference'&&referenceReader.pages.size){
  document.body.classList.add('exploring');
  return showRoute(route);
 }
 if(route&&matchesProject(route))return showRoute(route);
 let choice;
 const finish=startLoading('Finding game…');
 try{
  if(route){
   for(const candidate of explorer.choices.values()){
    if(projectScope(candidate)!==route.scope)continue;
    try{
     const file=await candidate.read();
     if(file.size>64*1024*1024)continue;
     const {catalog}=await openProjectImage(new Uint8Array(await file.arrayBuffer()));
     if(catalog.gameUid===route.uid){choice=candidate;break;}
    }catch{/* An unrelated unreadable game must not block the requested one. */}
    if(version!==routeVersion)return;
   }
  }
  if(version!==routeVersion||hash!==currentVisit())return;
  const message=hash&&!choice?'This link is unavailable in the connected workspace. Showing Overview.':'';
  if(!choice&&explorer.active)return showRoute(null,message);
  await selectProject(choice||fallback,false,{route:choice?route:null,message});
 }finally{finish();}
}
window.addEventListener('popstate',()=>{
 const nav=window.navigation,entry=nav?.currentEntry;
 if(entry&&closedVisits.has(entry.key)){
  const previous=nav.entries().find(item=>item.key===readingKey);
  const step=previous&&previous.index>entry.index?-1:1;
  const next=adjacentEntry(step);
  if(next)history.go(next.delta);
  else if(previous)history.go(previous.index-entry.index);
  return;
 }
 if(!explorer.hostLogs){
  clearStandaloneFragment();
  if(!currentVisit())return updateHistoryButtons();
 }
 if(explorer.choices.size||referenceReader.pages.size)void openRoute();
});
window.addEventListener('pagehide',()=>{
 rememberPage();
 if(explorer.hostLogs&&readingKey&&readings.has(readingKey)){
  const {search,...position}=readings.get(readingKey);
  sessionValue('reading:'+readingKey,position);
 }
});
function rememberPage(){
 const path=state.selected;
 const reader=currentReader();
 if(!reader.pages.has(path))return;
 const breakdown=$('content').querySelector('.source-breakdown');
 const bundle=$('embedded-bundle');
 const position=isCapturedPage()?faultPosition():{...documentPosition(),raw:state.raw,search:$('search').value,
  breakdown:breakdown?.open?breakdown.querySelector('.source-ranking').scrollTop:null,
  bundle:bundle?.tabIndex===0?bundle.scrollTop:null};
 reader.positions.set(path,position);
 if(readingKey)readings.set(readingKey,position);
 if(readings.size>200)readings.delete(readings.keys().next().value);
}
function restorePage(position){
 const breakdown=$('content').querySelector('.source-breakdown');
 if(breakdown&&position?.breakdown!=null){
  breakdown.open=true;
  breakdown.ontoggle();
  breakdown.querySelector('.source-ranking').scrollTop=position.breakdown;
 }
 if(position?.bundle!=null&&$('embedded-bundle')){
  $('content').querySelector('.bundle-toggle').click();
  $('embedded-bundle').scrollTop=position.bundle;
 }
 restorePosition(position);
}
$('page-back').onclick=()=>travel(-1);
$('page-forward').onclick=()=>travel(1);
document.addEventListener('keydown',event=>{
 if(!readerOpen()||!event.altKey||event.ctrlKey||event.metaKey||event.shiftKey)return;
 if(event.key!=='ArrowLeft'&&event.key!=='ArrowRight')return;
 event.preventDefault();
 travel(event.key==='ArrowLeft'?-1:1);
});
for(const type of ['mousedown','mouseup','auxclick']){
 document.addEventListener(type,event=>{
  if(!readerOpen()||![3,4].includes(event.button))return;
  event.preventDefault();
  if(type==='mouseup')travel(event.button===3?-1:1);
 });
}

function localLinkPath(link){
 const base=link.closest('[data-markdown-path]')?.dataset.markdownPath||link.closest('[data-template-document]')?.dataset.templateDocument||state.selected;
 const parts=base.split('/');
 parts.pop();
 for(const part of link.dataset.docLink.split('#')[0].split('/')){
  if(part==='..')parts.pop();
  else if(part&&part!=='.')parts.push(part);
 }
 return parts.join('/');
}
function linkToPosition(anchor,brief=false){
 const file=currentReader().pages.get(state.selected);
 if(!file)return;
 rememberPage();
 recordVisit(file,{anchor});
 if(anchor.line&&!$('content').querySelector('pre.raw[data-lines]')){
  // Rendered prose has no one-to-one mapping to the source lines.
  state.raw=true;
  renderProject(file);
 }
 restoreTarget({line:null,...anchor},false,brief);
}
function followHeading(href){
 if(href?.includes('#'))restoreTarget({heading:href.split('#')[1]});
}
function pageTarget(event){
 if(!readerOpen())return;
 const node=event.target.closest('[data-document],a[data-doc-link]');
 if(!node)return;
 const href=node.dataset.docLink;
 if(href?.startsWith('#'))return;
 const file=currentReader().pages.get(node.dataset.document??localLinkPath(node));
 if(file&&!sectionHome(file))return {file,href,node};
}
function openInTab({file,href}){
 pageMenu.hidePopover();
 if(currentReader().pages.get(file.path)!==file)return;
 if(state.selected===file.path&&!href){
  if(!currentReader().pinned.has(file.path))togglePin(file.path);
  return;
 }
 if(file.capturedFault)return openFaultPage(file,{pin:true});
 openPage(file.path,false,()=>{revealTreeSelection();followHeading(href);},{pin:true,anchor:{heading:href?.split('#')[1]}});
}
document.addEventListener('contextmenu',event=>{
 const target=pageTarget(event);
 if(!target||currentReader().pinned.has(target.file.path))return;
 event.preventDefault();
 const rect=target.node.getBoundingClientRect();
 const button=$('open-new-tab');
 button.onclick=()=>openInTab(target);
 pageMenu.showPopover();
 const x=event.clientX||rect.left,y=event.clientY||rect.bottom;
 pageMenu.style.left=Math.max(0,Math.min(x,innerWidth-pageMenu.offsetWidth-6))+'px';
 pageMenu.style.top=Math.max(0,Math.min(y,innerHeight-pageMenu.offsetHeight-6))+'px';
 button.focus({preventScroll:true});
});
function interceptTabOpen(event){
 const target=pageTarget(event);
 if(!target)return;
 event.preventDefault();
 event.stopPropagation();
 openInTab(target);
}
document.addEventListener('click',event=>{
 if(event.ctrlKey||event.metaKey)interceptTabOpen(event);
},true);
document.addEventListener('mousedown',event=>{
 if(event.button===1&&pageTarget(event))event.preventDefault();
});
document.addEventListener('auxclick',event=>{
 if(event.button===1)interceptTabOpen(event);
},true);
document.addEventListener('dblclick',event=>{
 if(event.target.closest('#nav,#fault-browser,#open-tabs'))interceptTabOpen(event);
});
