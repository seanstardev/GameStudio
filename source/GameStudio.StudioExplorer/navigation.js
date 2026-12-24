// Browser entries own traversal. Keep only reading positions, never a second cursor.
const pageMenu=$('page-menu');
const readings=new Map();
let readingKey,routeVersion=0;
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
 const base='#'+projectScope(explorer.active)+'/'+explorer.active.uid+'/';
 const params=new URLSearchParams();
 let path='overview';
 if(!file.overview){
  path=file.container?'game.html':'source/'+file.path.split('/').map(encodeURIComponent).join('/');
  if(file.uid)params.set('id',file.uid);
 }
 if(anchor?.line)params.set('line',anchor.line);
 if(anchor?.heading)params.set('heading',anchor.heading);
 return base+path+(params.size?'?'+params:'');
}
function parsePageHash(hash){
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
 return explorer.active?.uid===route.uid&&projectScope(explorer.active)===route.scope;
}
function resolvePage(route){
 if(route.overview)return explorer.pages.get(explorer.tabs[0]);
 if(route.id!==null)return [...explorer.pages.values()].find(file=>file.uid===route.id);
 return explorer.pages.get(route.path);
}
function sessionValue(key,value){
 if(freshSession)return;
 if(launchFolders)key='authoring:'+key;
 try{
  if(value===undefined)return JSON.parse(sessionStorage.getItem('se:'+key));
  sessionStorage.setItem('se:'+key,JSON.stringify(value));
 }catch{/* Reading and navigation also work with storage disabled. */}
}
function savePins(){
 if(!projectView())return;
 const files=explorer.tabs.filter(path=>explorer.pinned.has(path)).map(path=>explorer.pages.get(path));
 sessionValue('pins:'+projectScope(explorer.active)+':'+explorer.active.uid,
  files.filter(file=>file&&file.section!=='request').map(file=>pageHash(file)));
}
function restorePins(){
 const saved=sessionValue('pins:'+projectScope(explorer.active)+':'+explorer.active.uid);
 if(!Array.isArray(saved))return;
 for(const hash of saved){
  const route=parsePageHash(hash);
  if(!route||!matchesProject(route))continue;
  const file=resolvePage(route);
  if(file&&!file.overview&&!explorer.tabs.includes(file.path)){
   explorer.pinned.add(file.path);
   explorer.tabs.push(file.path);
  }
 }
}
function recordVisit(file,options={}){
 const hash=pageHash(file,options.anchor);
 const replace=options.replace||options.route||!parsePageHash(location.hash);
 if(location.hash!==hash||!history.state?.se){
  const entry={se:true};
  if(freshSession)entry.launchDepth=history.state.launchDepth+(replace?0:1);
  history[replace?'replaceState':'pushState'](entry,'',hash);
 }
 readingKey=window.navigation?.currentEntry?.key;
 updateHistoryButtons();
}
function adjacentEntry(step){
 const nav=window.navigation;
 if(!nav?.currentEntry)return null;
 const entry=nav.entries()[nav.currentEntry.index+step];
 if(!entry?.url||entry.url.split('#')[0]!==location.href.split('#')[0])return null;
 return parsePageHash(new URL(entry.url).hash);
}
function updateHistoryButtons(){
 for(const [id,label,step] of [['page-back','Back',-1],['page-forward','Forward',1]]){
  const button=$(id),route=adjacentEntry(step);
  button.disabled=!route;
  const target=route&&matchesProject(route)&&resolvePage(route);
  button.title=target?label+' to '+target.title:label;
 }
}
function travel(step){
 if(projectView()&&!isCapturedPage()&&adjacentEntry(step))history.go(step);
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
 if(route?.path==='@starter/preview'&&explorer.active.key==='starter'){
  openPage(explorer.tabs[0],true,()=>openGamePreview(explorer.pages.get('game.html')));
  return;
 }
 const file=route&&resolvePage(route);
 const target=file||explorer.pages.get(explorer.tabs[0]);
 const key=window.navigation?.currentEntry?.key;
 const position=file&&key&&(readings.get(key)||sessionValue('reading:'+key));
 openPage(target.path,false,()=>{
  if(message||route&&!file)toast(message||'This file is no longer available. Showing Overview.');
  else if(route)restoreTarget(route,!!position);
  else revealTreeSelection();
 },{route:true,position,anchor:file?route:null,raw:file&&route.line&&!numberedSource(file)?true:undefined});
}
async function openRoute(){
 const version=++routeVersion;
 const hash=location.hash,route=parsePageHash(hash);
 const fallback=explorer.choices.get('starter')||explorer.choices.values().next().value;
 if(!fallback)return;
 if(explorer.loading){
  explorer.version++;
  explorer.loading=false;
 }
 cancelPendingDocument();
 rememberPage();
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
  if(version!==routeVersion||hash!==location.hash)return;
  const message=hash&&!choice?'This link is unavailable in the connected workspace. Showing Overview.':'';
  if(!choice&&projectView())return showRoute(null,message);
  await selectProject(choice||fallback,false,{route:choice?route:null,message});
 }finally{finish();}
}
window.addEventListener('popstate',()=>{
 if(explorer.choices.size)void openRoute();
});
window.addEventListener('pagehide',()=>{
 rememberPage();
 if(readingKey&&readings.has(readingKey)){
  const {search,...position}=readings.get(readingKey);
  sessionValue('reading:'+readingKey,position);
 }
});
function rememberPage(){
 const path=state.selected;
 if(!explorer.pages.has(path))return;
 const breakdown=$('content').querySelector('.source-breakdown');
 const bundle=$('embedded-bundle');
 const position={...documentPosition(),raw:state.raw,search:$('search').value,
  breakdown:breakdown?.open?breakdown.querySelector('.source-ranking').scrollTop:null,
  bundle:bundle?.tabIndex===0?bundle.scrollTop:null};
 explorer.positions.set(path,position);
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
 if(!projectView()||isCapturedPage()||!event.altKey||event.ctrlKey||event.metaKey||event.shiftKey)return;
 if(event.key!=='ArrowLeft'&&event.key!=='ArrowRight')return;
 event.preventDefault();
 travel(event.key==='ArrowLeft'?-1:1);
});
for(const type of ['mousedown','mouseup','auxclick']){
 document.addEventListener(type,event=>{
  if(!projectView()||isCapturedPage()||![3,4].includes(event.button))return;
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
 const file=explorer.pages.get(state.selected);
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
 if(!projectView()||isCapturedPage())return;
 const node=event.target.closest('[data-document],a[data-doc-link]');
 if(!node)return;
 const href=node.dataset.docLink;
 if(href?.startsWith('#'))return;
 const file=explorer.pages.get(node.dataset.document??localLinkPath(node));
 if(file&&!file.overview)return {file,href,node};
}
function openInTab({file,href}){
 pageMenu.hidePopover();
 if(explorer.pages.get(file.path)!==file)return;
 openPage(file.path,false,()=>{revealTreeSelection();followHeading(href);},{pin:true,anchor:{heading:href?.split('#')[1]}});
}
document.addEventListener('contextmenu',event=>{
 const target=pageTarget(event);
 if(!target||explorer.pinned.has(target.file.path))return;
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
$('nav').addEventListener('dblclick',interceptTabOpen);
