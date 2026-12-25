let exampleUpload=crypto.randomUUID().replaceAll('-','');
function projectPreview(project){
 const format=$('source-format').value;
 if(project.preview?.format!==format){
  const text=projectSource(project.docs,project.ref.text,format);
  project.preview={format,text,
   bytes:sizeOf(text),lines:text.split('\n').length-Number(text.endsWith('\n'))};
 }
 return project.preview;
}
function previewSource(project,uploadId){
 const {text,bytes,lines,format}=projectPreview(project);
 const offset=text.indexOf('\n\n')+2;
 const label='Upload ID: '+uploadId+'\n\n';
 return {format,filename:'project-'+uploadId+'.txt',text:text.slice(0,offset)+label+text.slice(offset),
  bytes:bytes+sizeOf(label),lines:lines+2};
}
// A selection is an immutable read of one HTML file. The UI never runs a selected game.
function documentReader(){
 return {pages:new Map(),tabs:[],pinned:new Set(),positions:new Map(),recent:[],last:null};
}
const explorer={...documentReader(),choices:new Map(),repo:false,active:null,version:0,section:'browse'};
const projectView=()=>!!explorer.active;
let referenceReader=documentReader(),diagnosticReader=documentReader();
let studioLibrary={files:[],error:''};
const referenceHome='@reference/overview';
function currentReader(){
 if(isCapturedPage())return diagnosticReader;
 return explorer.section==='reference'?referenceReader:explorer;
}
function readerOpen(){
 return projectView()||referenceReader.pages.size>0;
}
function openAvailableReader(){
 if(!readerOpen())return false;
 if(!projectView()&&explorer.section!=='reference'){
  document.body.classList.add('exploring');
  openReference();
 }
 return true;
}
// Studio owns the source templates. Only the Reference reader assembles composite pages.
async function refreshLibrary(){
 const reader=referenceReader,library=studioLibrary;
 let files;
 try{
  files=await readReferenceFiles();
  if(reader!==referenceReader)return;
  if(!sameReferences(library.files,files)&&!sameReferences(files,await readReferenceFiles()))
   throw new Error('Reference files changed while reading. Try again.');
  if(reader!==referenceReader)return;
 }catch(error){
  if(reader!==referenceReader)return;
  library.error='Could not read Reference. '+error.message;
  updateAreas();
  notice(library.error,true);
  return;
 }
 const recovered=!!library.error;
 library.error='';
 if(recovered){notice('');updateAreas();}
 if(sameReferences(library.files,files))return;
 const pages=new Map();
 pages.set(referenceHome,{path:referenceHome,title:'Reference guide',section:'reference',icon:'studio-explorer-icon',overview:true});
 for(const item of files){
  const path='@reference/'+item.path;
  pages.set(path,{...item,path,section:'reference'});
 }
 assembleAiderPages(pages);
 const first=!reader.pages.size;
 library.files=files;
 reader.pages=pages;
 if(first)reader.tabs=[referenceHome];
 pruneTabs(reader);
 if(first)restorePins(reader);
 for(const path of reader.positions.keys())if(!pages.has(path))reader.positions.delete(path);
 if(!pages.has(reader.last))reader.last=referenceHome;
 if(currentReader()===reader&&!isCapturedPage()){
  if(pages.has(state.selected)){
   renderProject(pages.get(state.selected),true);
   renderProjectNav();
  }else openPage(referenceHome,false,null,{replace:true,clearSearch:true});
  $('sync-time').textContent='Read '+new Date().toLocaleTimeString();
 }
 updateAreas();
}
const sizeOf=text=>new TextEncoder().encode(text).length;
const number=value=>value.toLocaleString('en-GB');
function element(tag,cls,text){
 const item=document.createElement(tag);
 if(cls)item.className=cls;
 if(text!==undefined)item.textContent=text;
 return item;
}
async function optionalFolder(root,path){
 try{return await directoryAt(root,path);}
 catch(error){if(error.name==='NotFoundError')return null;throw error;}
}
async function readHostedFile(key,name){
 const response=await fetch('item/'+key,{cache:'no-store'});
 if(!response.ok)throw new Error('The saved file is unavailable. Reopen Explorer to refresh the list.');
 return new File([await response.blob()],name);
}
async function openHosted(snapshot){
 explorer.source={};
 explorer.hostReferences=[];
 const logs=new Map();
 for(const {key,group,name,size,created,edited,snapKey,intentKey} of snapshot.entries){
  if(group==='AgentIcon'){
   agentIcons.set(name.toLowerCase(),key);
   continue;
  }
  if(group==='Reference'){
   explorer.hostReferences.push({key,path:name});
   continue;
  }
  if(group==='Diagnostics'){
   logs.set(name,{kind:'file',name,hostKey:key});
   continue;
  }
  const id=group==='Template'?'starter':key;
  explorer.choices.set(id,{key:id,name:group==='Template'?'Game template':name,label:group,size,created,edited,
   intent:intentKey?async()=>(await readHostedFile(intentKey,'intent.txt')).text():null,
   snap:snapKey?()=>readHostedFile(snapKey,'snap.png'):null,read:()=>readHostedFile(key,'game.html')});
 }
 explorer.hostLogs=logs;
 resetFaults();
 await refreshLibrary();
 const template=explorer.choices.get('starter');
 if(template&&explorer.choices.size===1&&!location.hash){
  await selectProject(template,false,{route:null,message:''});
 }else await openRoute();
 if(!openAvailableReader())throw new Error($('notice').textContent||'The game template could not be opened.');
}
function updateAreas(){
 const active=projectView(),section=explorer.section;
 const diagnostics=isCapturedPage();
 const area=diagnostics?'diagnostics':!active?'reference':section==='reference'?'reference':section==='request'?'request':'area-project';
 document.body.classList.toggle('diagnosing',diagnostics);
 document.body.classList.toggle('global-area',diagnostics||area==='reference');
 $('log-scope').textContent=diagnostics?'Diagnostics':'Reference';
 for(const id of ['area-project','request','reference','diagnostics']){
  $(id).setAttribute('aria-pressed',String(id===area));
  $(id).disabled=!active&&id!=='diagnostics'&&id!=='reference';
 }
 $('area-project').disabled=!active&&!explorer.choices.size;
 $('reference').disabled=!referenceReader.pages.size;
 $('diagnostics').disabled=!explorer.hostLogs&&!state.workspace;
 $('diagnostics').title=$('diagnostics').disabled?'Connect a workspace to inspect logs.':'';
 const issue=studioLibrary.error||(active?simulationProblem(explorer.active):'');
 $('request').disabled=!active||!!issue;
 $('request').title=issue;
 $('reference').title=$('reference').disabled?studioLibrary.error||'No reference documents available.':'';
 $('fault-scan-status').hidden=!diagnostics;
 $('copy').setAttribute('aria-label','Copy original document');
 $('open-tabs').hidden=$('page-history').hidden=!readerOpen();
 if(readerOpen())$('refresh').disabled=false;
 $('search').placeholder=area==='reference'?'Search reference…':area==='request'?'Search prompt…':'Search paths and contents…';
}
function openDiagnostics(rescan=false){
 if(!state.workspace&&!explorer.hostLogs)return;
 rememberPage();
 if(rescan||faults.root!==(explorer.hostLogs||state.workspace))startFaultScan();
 const file=diagnosticReader.pages.get(diagnosticReader.last);
 const first=file?.capturedFault?file:faults.order.find(faultMatches);
 faults.autoOpen=!first&&faults.scanning;
 openFaultPage(first||capturedHome(),{replace:rescan,automatic:faults.autoOpen});
}
$('diagnostics').onclick=()=>openDiagnostics();
$('area-project').onclick=async()=>{
 if(!projectView()){
  const epoch=state.epoch;
  try{
   if(!explorer.hostLogs)await scanProjects(epoch);
   if(epoch===state.epoch)projectPicker.showPopover();
  }catch(error){if(epoch===state.epoch)notice(error.message,true);}
  return;
 }
 if(currentReader()===referenceReader&&explorer.active.references!==studioLibrary.files)await reloadSelected();
 if(projectView())showSection('browse');
};
async function documentsOf(file,bytesIn){
 if(file.size>64*1024*1024)throw new Error('Game exceeds the 64 MiB reader limit.');
 const {entries,catalog,bytes}=await openProjectImage(bytesIn||new Uint8Array(await file.arrayBuffer()));
 const manifestFiles=JSON.parse(entries.get('project-manifest.json').text).files;
 const docs=[],wrapper=[],seen=new Set(['game.html']);
 for(const {path,text,mediaType,uid} of entries.values()){
  const key=path.toLowerCase();
  if(seen.has(key)||/[\x00-\x1f]/.test(path))throw new Error('Ambiguous document path.');
  seen.add(key);
  const internal=protectedPaths.has(key);
  const document={path,text,mediaType,uid,title:path.split('/').at(-1),size:sizeOf(text),
   section:'browse',studio:internal,icon:sourceIcon(path,mediaType,manifestFiles[path]?.mediaType)};
  if(internal)wrapper.push(document);
  else docs.push(document);
 }
 docs.sort((a,b)=>a.path<b.path?-1:a.path>b.path?1:0);
 // Keep the saved container and its protected entries out of the agent document list.
 wrapper.unshift({path:'game.html',title:'game.html',text:new TextDecoder().decode(bytes),
  size:bytes.length,section:'browse',container:true,icon:'game-attachment'});
 wrapper[0].bundle=bundleInfo(wrapper[0].text);
 return {docs,wrapper,uid:catalog.gameUid};
}
function clearProjects(){
 explorer.version++;
 projectSnaps.clear();
 explorer.choices.clear();
 referenceReader=documentReader();
 studioLibrary={files:[],error:''};
 explorer.source=null;
 promptDrafts.clear();
 resetDraft();
 $('example-task').value='';
 $('draft-strip').replaceChildren();
 $('source-format').value=exportSettings.defaultFormat;
 toggleMenu(false);
 explorer.repo=false;
 explorer.loading=false;
 $('project-picker').hidePopover();
 leaveProject();
 state.selected=null;state.lastError='';
 renderNav();renderDocument(null);updateAreas();
}
function leaveProject(){
 explorer.active?.measurement?.cancel();
 routeVersion++;
 explorer.version++;
 explorer.active=null;explorer.section='browse';
 resetNavigation();
 syntaxCache.clear();
 Object.assign(explorer,documentReader());
 $('open-tabs').replaceChildren();
 $('open-tabs').hidden=$('source-format').hidden=true;
 $('doc-layout').classList.remove('with-index');
 $('colour-key').hidden=false;
 scenarioVisibility(false);
 document.body.classList.remove('exploring');
 $('search').value='';$('search').placeholder='Find a document…';
 delete $('project').dataset.activeName;
 showCurrentProject(null);
 state.selected=null;state.raw=false;
 renderNav();renderDocument(null);updateAreas();
}
async function selectProject(choice,keep=false,link){
 if(!keep){
  rememberPage();
  savePins();
  if(!link)routeVersion++;
 }
 const current=keep?parsePageHash(currentVisit()):null;
 if(!keep)cancelPendingDocument();
 const version=++explorer.version;
 const previous=explorer.active?.key||'';
 explorer.loading=true;
 const finish=keep?null:startLoading('Opening '+choice.name+'…');
 try{
  const inputs=await readInputs(choice,studioLibrary.files);
  if(version!==explorer.version)return;
  const previousProject=explorer.active;
  if(keep&&previousProject&&!previousProject.stale&&sameInputs(inputs,previousProject))return;
  const {file,bytes,stamp,references,problem}=inputs;
  const {docs,wrapper,uid}=await documentsOf(file,bytes);
  if(link?.route&&link.route.uid!==uid)throw new Error('The linked game changed while opening.');
  if(keep&&previousProject?.uid!==uid)throw new Error('A different game now occupies this folder. Reopen it from the project list.');
  const ref=references.find(doc=>doc.path==='agent-reference.txt');
  // Project and Prompt consume a consistent snapshot of the Studio templates.
  const verified=studioLibrary.error?studioLibrary.files:await readReferenceFiles();
  if(!sameInputs(inputs,await readInputs(choice,verified)))throw new Error('Inputs changed while reading. Try again.');
  if(version!==explorer.version)return;
  const resumePrompt=!keep&&!link&&!isCapturedPage()&&explorer.section==='request';
  const area=keep?(isCapturedPage()?'diagnostics':explorer.section):resumePrompt?'request':'browse';
  const files=[...docs,...wrapper.filter(doc=>!doc.container)];
  files.sort((a,b)=>a.path<b.path?-1:a.path>b.path?1:0);
  const total=files.reduce((sum,file)=>sum+file.size,0);
  for(const file of files)file.sourceBytes=total;
  const overview={path:'@manifest',title:'Overview',section:'browse',icon:'studio-explorer-icon',overview:true};
  const indexed=[wrapper[0],...files];
  while(indexed.some(doc=>doc.path===overview.path))overview.path+='@';
  const bundle={path:'@project',title:'Project',section:'browse',icon:'project-bundle',projectSource:true,
   get text(){
    const packet=explorer.pages.get('@request/03-project.txt');
    if(packet)return packet.text;
    return projectPreview(explorer.active).text;
   }};
  while(indexed.some(doc=>doc.path===bundle.path))bundle.path+='@';
  const pathProblem=exportProblem(docs);
  const includeBundle=ref&&!problem&&!pathProblem;
  const pages=new Map([overview,...(includeBundle?[bundle]:[]),...indexed].map(doc=>[doc.path,doc]));
  previousProject?.measurement?.cancel();
  explorer.active={...choice,docs,uid,ref,file,references,stamp,problem,intent:inputs.intent,pathProblem};
  const returning=configurePrompt(previousProject,keep);
  syntaxCache.clear();
  explorer.pages=pages;
  if(!keep){
   resetNavigation();
   explorer.section='browse';
   state.selected=null;
   const saved=returning?.reader||documentReader();
   explorer.tabs=saved.tabs;explorer.pinned=saved.pinned;explorer.positions=saved.positions;
   explorer.recent=saved.recent;explorer.last=null;
   state.raw=false;$('search').value='';$('nav').scrollTop=0;
  }
  const next=keep&&pages.has(state.selected)?state.selected:overview.path;
  explorer.tabs=[overview.path,...explorer.tabs.filter(path=>path!==overview.path)];
  const issue=studioLibrary.error||simulationProblem(explorer.active);
  if(!issue){
   simulateRequest(true,!!returning?.ready);
   if(!keep&&!returning&&!explorer.tabs.includes('@request/01-chat.md'))explorer.tabs.push('@request/01-chat.md');
  }
  pruneTabs();
  if(!keep&&!returning)restorePins();
  
  showCurrentProject(choice);
  document.body.classList.add('exploring');
  $('project').dataset.activeName=choice.name;
  $('refresh').disabled=false;
  $('fault-scan-status').hidden=true;
  $('sync-time').textContent='Read '+new Date().toLocaleTimeString();
  $('search').placeholder='Search paths and contents…';
  notice(issue,!!issue);
  if(link){
   showRoute(link.route,link.message);
  }
  else if(area==='request'&&!issue)showSection('request',keep);
  else if(area==='reference'&&previous)updateAreas();
  else if(area==='diagnostics'&&previous)updateAreas();
  else if(current&&matchesProject(current)&&area==='browse'){
   const target=resolvePage(current);
   if(!target)showRoute(null,'This file is no longer available. Showing Overview.');
   else openPage(target.path,true,undefined,{replace:true,anchor:current});
  }
  else if(returning&&!keep)showSection('browse');
  else openPage(next,keep);
 }catch(error){
  if(version!==explorer.version)return;
  const message='Could not read '+choice.name+'. '+error.message;
  if(keep&&previous)invalidatePreview(message);
  else notice(message+(previous?' Previous project still displayed.':''),true);
 }finally{finish?.();if(version===explorer.version)explorer.loading=false;}
}
async function reloadSelected(){
 const selection=explorer.active;
 if(!selection||explorer.loading)return;
 if(!explorer.hostLogs){
  try{await scanProjects(state.epoch);}
  catch(error){if(explorer.active===selection&&!explorer.loading)invalidatePreview(error.message);return;}
 }
 if(explorer.active!==selection||explorer.loading)return;
 const choice=explorer.choices.get(selection.key);
 if(!choice){invalidatePreview('This project is no longer in the workspace.');return;}
 await selectProject(choice,true);
}
function samplePrototype(){
 return sampleFiles().map(item=>({...item,size:sizeOf(item.text)}));
}
const samples=[
 {label:'Game',game:true,icon:'game-attachment'},
 {label:'Movement notes',files:[{name:'movement.txt',text:sampleText['movement.txt']}]},
 {label:'Colour palette',files:[{name:'palette.json',text:sampleText['palette.json']}]},
 {label:'Island artwork',files:[sampleMedia['island.png']]},
 {label:'Jump sound',files:[sampleMedia['jump.wav']]},
 {label:'Walk cycle',files:[sampleMedia['walk.webm']]},
 {label:'3D model',files:[sampleMedia['ship.glb']]},
 {label:'Three in a row',prototype:true,files:sampleFiles()},
];
function sampleFiles(){
 return [{name:'Three.html',text:exampleGame.html,htmlAttachment:true}];
}
const draft=[];
let snapNumber=0;
const snapshotSamples=new Map();
const promptDrafts=new Map();
function snapUploadName(){return 'screenshot-'+crypto.randomUUID().replaceAll('-','').slice(0,12)+'.png';}
function renewRequest(){
 for(const item of draft)if(item.snap)item.files[0].name=snapUploadName();
 state.exampleId=newExampleRoutingId();
 exampleUpload=crypto.randomUUID().replaceAll('-','');
}
const promptState={mode:'project',intent:'change'};
function configurePrompt(previous,keep){
 const project=explorer.active,starter=project.key==='starter';
 let remembered;
 if(!keep){
  if(previous)promptDrafts.set(previous.key,{uid:previous.uid,task:$('example-task').value,
   format:$('source-format').value,intent:promptState.intent,items:[...draft],snapNumber,
   reader:{tabs:explorer.tabs,pinned:explorer.pinned,positions:explorer.positions,recent:explorer.recent},
   ready:previous.previewReady,mode:promptState.mode,upload:exampleUpload,routing:state.exampleId,
   stamp:previous.stamp,references:previous.references,problem:previous.problem,projectIntent:previous.intent});
  const saved=promptDrafts.get(project.key);
  remembered=saved?.uid===project.uid?saved:null;
  if(remembered){
   promptDrafts.delete(project.key);
   remembered.ready=remembered.ready&&sameInputs({...remembered,intent:remembered.projectIntent},project);
  }
  resetDraft();
  if(remembered){
   snapNumber=remembered.snapNumber;
   for(const item of remembered.items)if(item.snap)snapshotSamples.set(item.snap,item);
   draft.push(...remembered.items);
   exampleUpload=remembered.upload;state.exampleId=remembered.routing;
  }
  if(starter)promptState.intent=remembered?.intent||'create';
  const intent=starter?promptState.intent:project.intent;
  $('example-task').value=remembered?.task??exampleBriefs[intent]??$('example-task').defaultValue;
  if(remembered)$('source-format').value=remembered.format;
 }
 promptState.mode=remembered?.ready?remembered.mode:'project';
 if(!starter)promptState.intent=project.intent==='unknown'?'change':project.intent;
 $('scenario-kind').closest('label').hidden=!starter;
 $('prompt-game').textContent=project.name;
 return remembered;
}
function resetDraft(){
 draft.length=0;snapNumber=0;snapshotSamples.clear();$('snap-list').hidePopover();
}
function includesProject(){
 return promptState.mode==='project'||(promptState.mode==='prompt'&&draft.includes(samples[0]));
}
function addSample(sample){
 if(!draft.includes(sample)){draft.push(sample);renderDraft();}
}
function draftLabel(item){
 if(!item.snap)return item.label;
 return 'Snap '+(draft.filter(sample=>sample.snap).indexOf(item)+1);
}
function updateClearPrompt(){
 $('clear-prompt').disabled=!draft.length&&!$('example-task').value;
}
function renderDraft(){
 updateClearPrompt();
 const strip=$('draft-strip'),mode=promptState.mode;
 strip.replaceChildren();
 const composing=mode==='project'||mode==='prompt';
 $('examples').hidden=!composing;
 $('add-game').disabled=draft.includes(samples[0]);
 $('add-game').title=$('add-game').disabled?'Game already attached':'Attach game for reference';

 const active=composing?draft:[];
 $('clear-samples').hidden=!active.length;
 for(const item of active){
  const tile=element('div','sample-tile '+(item.game?'game-tile':item.snap?'snap-tile':'resource-tile'));
  const symbol=element('span');
  if(item.snap){
   symbol.className='sample-snap';
   showSnap(symbol,item.snap);
  }else symbol.innerHTML=icon(item.icon||'resource-icon');
  const label=draftLabel(item);
  tile.append(symbol,element('span','',label));
  tile.title=item.files?.map(file=>file.name).join('\n')||label;
  const remove=element('button');remove.innerHTML=icon('clear');
  remove.setAttribute('aria-label','Remove '+label);
  remove.onclick=()=>{draft.splice(draft.indexOf(item),1);renderDraft();};
  tile.append(remove);
  strip.append(tile);
 }
 strip.hidden=!active.length;
 strip.parentElement.hidden=!active.length;
 $('draft-slot').hidden=!active.length;
 strip.scrollLeft=strip.scrollWidth;
 for(const option of $('add-resource').options)if(option.value){
  const sample=samples[Number(option.value)];
  option.disabled=draft.includes(sample);
 }
}
$('add-game').onclick=()=>addSample(samples[0]);
function samplePng(snap){
 const canvas=document.createElement('canvas');
 canvas.width=640;canvas.height=360;
 const ctx=canvas.getContext('2d');
 const sprites=[
  ['00100000100','00011111000','00111111100','01100100110','11111111111','10101110101','00110001100','01100000110'],
  ['00001110000','01011111010','11111111111','10100100101','10111111101','01101110110','01010001010','10001010001'],
  ['10000000001','11001110011','01111111110','01101110110','00110001100','01111111110','11101010111','10010001001']
 ];
 const sky=ctx.createLinearGradient(0,0,0,360);
 sky.addColorStop(0,'#090e20');sky.addColorStop(1,'#282441');
 ctx.fillStyle=sky;ctx.fillRect(0,0,640,360);
 ctx.fillStyle='#aab3df';
 for(let i=0;i<55;i++){
  const x=(i*137+snap*31)%640;
  if(x<124||x>510)ctx.fillRect(x,(i*i*17+snap*19)%360,6,6);
 }
 ctx.fillStyle='hsl('+((152+(snap-1)*139)%360)+' 90% 72%)';
 sprites[(snap-1)%sprites.length].forEach((row,y)=>{
  for(let x=0;x<row.length;x++)if(row[x]==='1')ctx.fillRect(144+x*32,52+y*32,32,32);
 });
 const url=canvas.toDataURL('image/png');
 return {url,size:atob(url.split(',')[1]).length};
}
function showSnap(node,snap){
 node.style.backgroundImage='url('+snapshotSample(snap).url+')';
}
function snapshotSample(snap){
 if(!snapshotSamples.has(snap)){
  const name=snapUploadName();
  const {url,size}=samplePng(snap);
  snapshotSamples.set(snap,{label:'Snap '+snap,snap,url,icon:'camera',files:[{name,snap,size,url,media:'image'}]});
 }
 return snapshotSamples.get(snap);
}
$('add-snap').onclick=()=>addSample(snapshotSample(++snapNumber));
const snapList=$('snap-list');
snapList.addEventListener('beforetoggle',event=>{
 if(event.newState!=='open')return;
 snapList.replaceChildren(element('strong','','Sample snapshots'));
 for(let i=Math.max(3,snapNumber);i>0;i--){
  const item=snapshotSample(i),row=element('button'),thumb=element('span','sample-snap');
  showSnap(thumb,i);
  row.disabled=draft.includes(item);
  row.append(thumb,element('span','',row.disabled?draftLabel(item):'Sample '+i),element('small','',row.disabled?'Attached':'Add'));
  row.onclick=()=>{snapList.hidePopover();snapNumber=Math.max(snapNumber,i);addSample(item);$('snap-picker').focus();};
  snapList.append(row);
 }
 const rect=$('snap-picker').getBoundingClientRect();
 const above=rect.top>innerHeight-rect.bottom;
 snapList.style.left=Math.max(6,Math.min(rect.right-100,innerWidth-264))+'px';
 snapList.style.top=above?'auto':rect.bottom+6+'px';
 snapList.style.bottom=above?innerHeight-rect.top+6+'px':'auto';
 snapList.style.maxHeight=Math.max(rect.top,innerHeight-rect.bottom)-12+'px';
});
samples.slice(1).forEach((sample,i)=>{
 const types=sample.files.map(file=>file.name.split('.').pop().toUpperCase()).join(' + ');
 $('add-resource').append(new Option(sample.label+' · '+types,String(i+1)));
});
$('add-resource').onchange=event=>{
 const index=event.target.value;
 event.target.value='';
 if(index)addSample(samples[Number(index)]);
};
$('clear-samples').onclick=()=>{draft.length=0;renderDraft();};
$('clear-prompt').onclick=()=>{
 const task=$('example-task');
 task.value='';
 draft.length=0;
 renderDraft();
 task.focus();
};
for(const [id,symbol] of [['add-game','game-attachment'],['add-snap','camera']])$(id).insertAdjacentHTML('afterbegin',icon(symbol));
document.querySelector('.resource-choice span').insertAdjacentHTML('afterbegin',icon('resource-icon'));
function standaloneTheme(){
 const style=document.querySelector('style'),original=style.textContent;
 const hues={Default:220,Forest:155,Plum:280,Ocean:195,Copper:28,Rose:340};
 let theme='Default';
 try{
  const saved=launchProfile?.temporary?null:localStorage.getItem('explorer-theme');
  if(saved==='Default'||saved==='Midnight')theme='Midnight';
  else if(Object.hasOwn(hues,saved))theme=saved;
 }catch{}
 const hue=hues[theme];
 style.textContent=hue===undefined?original:original.replace(/#([\da-f]{6})([\da-f]{2})?\b/gi,(match,rgb,alpha)=>{
  const [r,g,b]=rgb.match(/../g).map(x=>parseInt(x,16));
  const high=Math.max(r,g,b),low=Math.min(r,g,b),range=high-low;
  if(!range)return match;
  const h=60*(high===b?4+(r-g)/range:high===g?2+(b-r)/range:(g-b)/range);
  const saturation=range/(255-Math.abs(high+low-255));
  if(h<185||h>250||saturation<0.08)return match;
  const s=saturation*(theme==='Default'?6:68);
  return 'hsl('+hue+' '+s+'% '+(high+low)/5.1+'% / '+(alpha?parseInt(alpha,16)/255:1)+')';
 });
 explorerLogo(theme==='Default');
}
function explorerLogo(graphite){
 const logo=document.querySelector('.brand svg');
 const favicon=document.createElement('link');
 favicon.rel='icon';
 document.head.append(favicon);
 if(!graphite){
  const palette=getComputedStyle(document.documentElement);
  for(const part of logo.querySelectorAll('[data-theme-fill]')){
   part.setAttribute('fill',palette.getPropertyValue('--se-'+part.id).trim());
  }
 }
 favicon.href='data:image/svg+xml,'+encodeURIComponent(new XMLSerializer().serializeToString(logo));

}
// Keep native selection and keyboard handling under the same arrow as the project picker.
function selectField(control){
 const field=element('span','select-field');
 if(control.parentNode)control.replaceWith(field);
 field.append(control);
 field.insertAdjacentHTML('beforeend',icon('chevron'));
 return field;
}
for(const select of document.querySelectorAll('select:not(#add-resource)'))selectField(select);
function promptStatus(){
 const change=promptState.mode==='project';
 const button=document.querySelector(change?'#post-modes [data-mode=change]':'#post-modes [data-mode=prompt]');
 const status=element('div','prompt-status '+(change?'change':'ask'));
 status.append(button.querySelector('svg').cloneNode(true),element('span','action-name',button.querySelector('span').textContent));
 if(change){
  const format=element('span','status-format');
  format.insertAdjacentHTML('afterbegin',icon('file-diff'));
  format.append(element('span','',$('source-format').selectedOptions[0].textContent));
  status.append(format);
 }
 return status;
}
function scenarioVisibility(request){
 cancelPromptMotion();
 const project=promptState.mode==='project';
 const intent=promptState.intent;
 const projectAction=intent==='port'?'Port game':intent==='create'?'Create game':'Request changes';
 $('scenario-kind').value=intent;
 const locked=request&&!!explorer.active.previewReady;
 const search=$('search');
 search.disabled=request&&!locked;
 if(search.disabled)search.value='';
 const summary=locked&&state.selected!=='@request/01-chat.md';
 $('sim-panel').classList.toggle('summary',summary);
 $('prompt-summary').hidden=!summary;
 $('prompt-overlay').hidden=!locked||summary;
 $('clear-prompt').hidden=locked;
 if(summary){
  const format=$('source-format').selectedOptions[0].textContent;
  $('prompt-action').textContent=project?projectAction:'Ask agent';
  if(project){
   const caption=element('span','prompt-format option-caption',format);
   caption.insertAdjacentHTML('afterbegin',icon('file-diff'));
   $('prompt-action').append(caption);
  }
 }
 $('composer').inert=locked;
 $('prompt-resize').inert=locked;
 $('sim-options').inert=locked&&!summary;
 if(locked)$('snap-list').hidePopover();
 for(const label of $('sim-options').querySelectorAll('label'))label.inert=locked;
 const action=document.querySelector('#post-modes [data-mode=change]');
 action.querySelector('span').textContent=projectAction;
 action.querySelector('use').setAttribute('href',intent==='change'?'#joystick':'#create-game');
 if(locked&&!summary)$('preview-action').replaceChildren(promptStatus());
 const starting=request&&intent==='port';
 $('starting-card').hidden=!starting;
 if(starting)$('starting-name').textContent=sampleFiles()[0].name;
 $('example-task').placeholder=!project?'Enter a prompt…':intent==='port'?'Describe any changes to the prototype…':intent==='create'?'Describe the game you want to create…':'Describe the change you want the AI to make…';
 const panel=$('sim-panel');
 panel.hidden=!request;
 for(const control of panel.querySelectorAll('[data-glass]')){
  control.removeAttribute('data-glass');
  control.disabled=false;
 }
 if(request)renderDraft();
 if(locked)for(const control of panel.querySelectorAll('#composer :is(button,textarea,select),#sim-options label :is(button,select),#clear-prompt')){
  if(!control.disabled){control.dataset.glass='';control.disabled=true;}
 }

}
for(const button of $('post-modes').children){
 const prompt=button.dataset.mode==='prompt';
 button.insertAdjacentHTML('afterbegin',icon(prompt?'chat-icon':'joystick'));
 button.onclick=()=>{
  if(explorer.active?.previewReady)return;
  renewRequest();
  promptState.mode=prompt?'prompt':'project';
  simulateRequest(false,true);
 };
}
$('edit-prompt').onclick=async()=>{
 const project=explorer.active;
 if(!await lowerPromptGlass()||project!==explorer.active||$('prompt-overlay').hidden)return;
 explorer.active.previewReady=false;
 promptState.mode='project';
 simulateRequest();
 $('example-task').focus();
};
$('scenario-kind').onchange=()=>{
 if(explorer.active?.key!=='starter')return;
 const task=$('example-task');
 task.value=changeBrief(task.value,promptState.intent,$('scenario-kind').value);
 promptState.intent=$('scenario-kind').value;
 scenarioVisibility(true);
};
function readableSize(bytes){
 const unit=bytes>=1e9?3:bytes>=1e6?2:bytes>=1000?1:0;
 return (bytes/1000**unit).toLocaleString('en-GB',{maximumFractionDigits:unit?2:0})+' '+['B','KB','MB','GB'][unit];
}
function lineFacts(lines,count){
 const over=[];
 let total=0,longest=0,row=0;
 for(let i=0;i<count;i++){
  const line=lines[i];
  let length=line.length-Number(line.endsWith('\r'));
  for(let j=0;j<line.length;j++){
   if(line.charCodeAt(j)>=0xd800&&line.codePointAt(j)>0xffff){length--;j++;}
  }
  total+=length;
  if(length>longest){longest=length;row=i+1;}
  if(length>160)over.push(i+1);
 }
 return {average:count?total/count:0,longest,row,over};
}
function sourceShare(file){
 const share=100*file.size/file.sourceBytes;
 return share>0&&share<0.1?'<0.1%':share.toFixed(1)+'%';
}
function sourceHint(file){
 return number(file.size)+' of '+number(file.sourceBytes)+' uncompressed bytes across all embedded files, including Studio files';
}
function anchorPanel(panel,button,width,alignLeft=false){
 panel.popover='auto';
 panel.onbeforetoggle=event=>{
  if(event.newState!=='open')return;
  const rect=button.getBoundingClientRect();
  panel.style.top=rect.bottom+6+'px';
  panel.style.right=Math.max(10,Math.min(innerWidth-width-10,innerWidth-(alignLeft?rect.left+width:rect.right)))+'px';
  panel.style.maxHeight=Math.max(80,innerHeight-rect.bottom-18)+'px';
 };
}
function renderFacts(file,lines,count){
 const box=$('metadata');
 box.replaceChildren();
 const fact=(label,value,hint,targets)=>{
  const item=element(targets?'a':'span','file-fact baseline-row');
  if(targets){
   const updateTarget=()=>{
    const line=targets[targets.length===1?0:file.nextLongLine??0];
    item.href=pageHash(file,{line});
    item.setAttribute('aria-label',label+' '+value+', go to line '+line);
    return line;
   };
   let line=updateTarget();
   item.onclick=event=>{
    if(event.ctrlKey||event.metaKey||event.shiftKey||event.altKey)return;
    event.preventDefault();
    if(targets.length>1)file.nextLongLine=((file.nextLongLine??0)+1)%targets.length;
    linkToPosition({line},true);
    line=updateTarget();
   };
  }
  item.append(element('span','',label),element('strong','',value));
  if(hint)item.title=hint;
  box.append(item);
 };
 const size=(label,bytes,hint='')=>fact(label,readableSize(bytes),number(bytes)+' bytes'+(hint?' · '+hint:''));
 size('Size',file.size??sizeOf(file.text));
 if(file.media)return;
 if(file.container)fact('Lines',number(count));
 else{
  if(file.sourceBytes)fact('File share',sourceShare(file),sourceHint(file));
  fact('Lines',number(count));
  if(file.section==='browse'&&count){
   const stats=file.stats??=lineFacts(lines,count);
   fact('Average line',stats.average.toLocaleString('en-GB',{maximumFractionDigits:1})+' chars','Includes blank lines and indentation, excludes line breaks');
   fact('Longest line',number(stats.longest)+' chars',undefined,stats.row?[stats.row]:null);
   const over=stats.over.length;
   if(over)fact('Over 160 chars',number(over)+(over===1?' line':' lines')+' · '+(100*over/count).toFixed(1)+'%',undefined,stats.over);
  }
 }
}
function fileStats(file){
 if(file.media)return readableSize(file.size);
 if(typeof file.text!=='string')return file.imagePlaceholder?(file.snap?file.indexLabel:file.placeholder||'Image resource'):file.prototypeFiles?'Sample archive':'';
 const count=file.lines??=file.text?file.text.split('\n').length-Number(file.text.endsWith('\n')):0;
 const bytes=file.size??sizeOf(file.text);
 if(file.container)return readableSize(bytes)+(file.bundle.gzip?' · Compressed':' · Uncompressed');
 return number(count)+(count===1?' line':' lines')+' · '+readableSize(bytes)+(file.sourceBytes?' · '+sourceShare(file):'');
}
function simulateRequest(refreshOnly=false,generate=false){
 const project=explorer.active;
 if(!project||studioLibrary.error||simulationProblem(project))return;
 const chat='@request/01-chat.md';
 if(!project.previewReady){
  for(const [key,item] of explorer.pages)if(item.section==='request'){
   explorer.pages.delete(key);
   if(!refreshOnly)explorer.positions.delete(key);
  }
  let problem='';
  if(generate){
   try{
    for(const item of packetPreviews(project))explorer.pages.set(item.path,{...item,section:'request'});
    project.previewReady=true;
   }catch(error){
    problem=error.message;
    promptState.mode='project';
   }
  }
  if(!project.previewReady)explorer.pages.set(chat,{path:chat,title:'Chat message',section:'request',
   icon:'chat-icon',emptyPrompt:true,message:problem});
  pruneTabs();
 }
 if(!refreshOnly)openPage(chat,false,generate&&project.previewReady?showPromptTransfer:null,{reader:explorer,clearSearch:true,raw:false});
}
$('return-chat').onclick=()=>openPage('@request/01-chat.md',false,null,{clearSearch:true,raw:false});
$('request').onclick=()=>openPrompt();
async function openPrompt(chat=false){
 if(explorer.entering||!explorer.active)return;
 const key=explorer.active.key,selected=state.selected;
 explorer.entering=true;
 try{await refresh();}
 finally{explorer.entering=false;}
 if(explorer.active?.key!==key||$('request').disabled||state.selected!==selected)return;
 if(!explorer.pages.has('@request/01-chat.md'))simulateRequest(true);
 if(chat)openPage('@request/01-chat.md',false,null,{reader:explorer,clearSearch:true});
 else showSection('request');
}
function documentScroller(){
 return document.querySelector('#scroll #content > pre.raw:not([hidden]),#content > .agent-prompt > .agent-scroll')||$('scroll');
}
function documentPosition(){
 const pane=documentScroller();
 return {top:pane.scrollTop,left:pane.scrollLeft};
}
function restorePosition(position){
 documentScroller().scrollTo({top:0,left:0,...position,behavior:'instant'});
}
function openPage(path,keep=false,after,options={}){
 const reader=options.reader||currentReader();
 const file=reader.pages.get(path);
 if(!file)return;
 pageMenu.hidePopover();
 showDocument(file,()=>{
  if(reader.pages.get(path)!==file||(reader!==explorer&&reader!==referenceReader))return;
  rememberPage();
  if(options.pin)reader.pinned.add(path);
  recordVisit(file,{...options,replace:keep||options.replace});
  displayPage(file,keep,options,reader);
  savePins(reader);
  after?.();
 });
}
function displayPage(file,keep,options,reader){
 const path=file.path;
 if(isCapturedPage()){state.raw=false;faults.selection=null;}
 const position=options.route?options.position:reader.positions.get(path);
 if(options.route||reader!==currentReader()||isCapturedPage()){
  $('search').value=position?.search??'';
 }
 state.raw=options.raw??position?.raw??false;
 if(file.emptyPrompt||file.media||file.overview)state.raw=false;
 if(options.clearSearch)$('search').value='';
 state.selected=path;
 explorer.section=file.section;
 activateTab(reader,file);
 if(file.aider)reader.aiderPath=path;
 scenarioVisibility(file.section==='request');
 updateAreas();
 renderProject(file,keep,true);
 renderProjectNav();
 restorePage(position);
 toggleMenu(false);
}
function sectionTabs(reader,section){
 return reader.tabs.filter(path=>reader.pages.get(path)?.section===section);
}
function sectionHome(file){
 return file.overview||file.capturedIndex||file.path==='@request/01-chat.md';
}
function keepOtherTabs(reader,file){
 reader.tabs=reader.tabs.filter(path=>{
  const other=reader.pages.get(path);
  return reader.pinned.has(path)||(other&&(other.section!==file.section||sectionHome(other)));
 });
}
function activateTab(reader,file){
 const path=file.path;
 if(!reader.tabs.includes(path)){
  if(!reader.pinned.has(path)&&!sectionHome(file))keepOtherTabs(reader,file);
  reader.tabs.push(path);
 }
 reader.recent=[path,...reader.recent.filter(key=>key!==path&&reader.tabs.includes(key))];
 reader.last=path;
}
function showSection(section,replace=false){
 const visible=sectionTabs(explorer,section);
 const last=explorer.recent.find(key=>visible.includes(key))||visible[0]||(section==='request'?'@request/01-chat.md':null);
 if(last)openPage(last,false,null,{reader:explorer,replace,clearSearch:true});
}
function openReference(){
 const reader=referenceReader;
 if(!reader.pages.size)return;
 if(explorer.loading){
  explorer.version++;
  explorer.loading=false;
 }
 openPage(reader.last||referenceHome,false,null,{reader});
}
$('reference').onclick=openReference;
function pruneTabs(reader=explorer){
 updateHistoryButtons();
 reader.tabs=reader.tabs.filter(path=>reader.pages.has(path));
 for(const path of reader.pinned)if(!reader.pages.has(path))reader.pinned.delete(path);
}
function selectTab(path,replace=false){
 const file=currentReader().pages.get(path);
 if(!file)return;
 if(file.section==='diagnostics')return openFaultPage(file,{replace});
 openPage(path,false,revealTreeSelection,{replace});
}
function togglePin(path){
 const reader=currentReader(),file=reader.pages.get(path);
 if(reader.pinned.delete(path)){
  keepOtherTabs(reader,file);
  reader.tabs.push(path);
  if(!reader.tabs.includes(state.selected))return selectTab(path,true);
 }else reader.pinned.add(path);
 savePins(reader);
 renderTabs();
}
function closeTab(reader,file){
 if(file.overview&&file.section==='browse')return;
 const path=file.path;
 forgetTabVisits(file);
 reader.pinned.delete(path);
 reader.tabs=reader.tabs.filter(key=>key!==path);
 reader.recent=reader.recent.filter(key=>key!==path);
 reader.positions.delete(path);
 savePins(reader);
 const visible=sectionTabs(reader,file.section);
 const next=reader.recent.find(key=>visible.includes(key))||visible[0];
 if(reader.last===path)reader.last=next;
 if(reader===currentReader()&&state.selected===path){
  if(next)selectTab(next,true);
  else if(projectView())openPage(explorer.tabs[0],false,null,{reader:explorer,replace:true});
  else if(referenceReader.pages.size)openPage(referenceHome,false,null,{reader:referenceReader,replace:true});
  reader.positions.delete(path);
 }else{renderTabs();updateHistoryButtons();}
}
function renderTabs(){
 const reader=currentReader();
 const tabs=$('open-tabs');
 tabs.hidden=false;tabs.replaceChildren();
 const section=reader.pages.get(state.selected)?.section;
 function heading(owner,path,symbol,open){
  const file=owner.pages.get(path);
  if(!file||!owner.tabs.includes(path))return;
  const active=reader===owner&&state.selected===path;
  const fixed=file.section==='browse';
  const tab=element('div','section-tab'+(active?' active':''));
  const button=element('button',fixed?'overview-tab'+(active?' active':''):'tab-title',file.capturedFault?'Diagnostics':file.title);
  button.setAttribute('aria-current',active?'page':'false');
  button.insertAdjacentHTML('afterbegin',icon(symbol));
  button.onclick=()=>{if(!active)open();};
  if(fixed){tabs.append(button);return;}
  tab.append(button,closeButton(owner,file));
  tabs.append(tab);
 }
 function closeButton(owner,file){
  const button=element('button','close-tab');
  button.innerHTML=icon('clear');
  button.setAttribute('aria-label','Close '+(file.capturedFault?'fault '+file.project+' '+recordedDate(file.recordedTime):file.title));
  button.onclick=()=>closeTab(owner,file);
  return button;
 }
 if(projectView())heading(explorer,explorer.tabs[0],'studio-explorer-icon',()=>openPage(explorer.tabs[0],false,null,{reader:explorer}));
 if(!$('request').disabled)heading(explorer,'@request/01-chat.md','chat-icon',()=>openPrompt(true));
 heading(referenceReader,referenceHome,'book',()=>openPage(referenceHome,false,null,{reader:referenceReader}));
 if(!$('diagnostics').disabled){
  const path=reader===diagnosticReader?CAPTURED_PATH:diagnosticReader.last||CAPTURED_PATH;
  heading(diagnosticReader,path,'diagnostics-icon',()=>openDiagnostics());
 }
 const visible=sectionTabs(reader,section);
 for(const path of visible){
  const file=reader.pages.get(path);
  if(sectionHome(file))continue;
  const active=path===state.selected,pinned=reader.pinned.has(path);
  const tab=element('div',(active?'active ':'')+(pinned?'pinned':'preview'));
  const select=element('button','tab-title',file.snap?file.indexLabel:file.title);
  select.title=file.projectSource||file.section==='request'?file.title:path;
  select.onclick=()=>{if(!active)selectTab(path);};
  if(file.capturedFault){
   select.textContent=file.project+' · '+recordedDate(file.recordedTime);
   select.title=file.title+' · '+recordedDate(file.recordedTime);
  }
  select.dataset.document=path;
  const pin=element('button','pin-tab');
  pin.title=pinned?'Unpin tab':'Pin tab';
  pin.setAttribute('aria-label',pin.title+' '+file.title);
  pin.setAttribute('aria-pressed',String(pinned));
  pin.innerHTML=icon('pin');
  pin.onclick=()=>togglePin(path);
  tab.append(select,pin);
  tab.append(closeButton(reader,file));
  tabs.append(tab);
 }
 revealActiveTab();
}
function revealActiveTab(){
 const tabs=$('open-tabs'),active=tabs.querySelector('.active');
 if(!active||!tabs.clientWidth)return;
 const bounds=tabs.getBoundingClientRect(),item=active.getBoundingClientRect();
 if(active.classList.contains('overview-tab')){tabs.scrollLeft=0;return;}
 const left=tabs.querySelector('.overview-tab')?.getBoundingClientRect().right??bounds.left;
 if(item.left<left)tabs.scrollLeft+=item.left-left;
 else if(item.right>bounds.right)tabs.scrollLeft+=item.right-bounds.right;
}
function renderProjectNav(){
 const nav=$('nav'),folders=new Map(),query=$('search').value.trim().toLowerCase();
 const section=explorer.section;
 const closed=new Set([...nav.querySelectorAll('details:not([open])')].map(el=>el.dataset.path));
 nav.replaceChildren();

 function heading(title,symbol){
  const row=element('h3','project-heading',title);
  row.insertAdjacentHTML('afterbegin',icon(symbol));
  nav.append(row);
  group=title;
 }
 let count=0,group;
 for(const file of currentReader().pages.values()){
  if(file.section!==section)continue;
  const grouped=file.aider&&!query;
  if(grouped&&file.path!==(referenceReader.aiderPath??aiderPaths[0]))continue;
  const current=file.path===state.selected;
  const path=file.overview||file.projectSource||section==='request'?file.title:file.path.replace(/^@reference\//,'');
  const category=section==='reference'&&file.groupIcon;
  const label=grouped?'Aider':category?file.title:file.path==='@request/02-instruction.txt'?'Instruction':
   file.path==='@request/03-project.txt'?'Project':
   file.prototypeFiles?'Starting point':file.indexLabel||(query?path:file.title);
  const index=query&&!(section==='browse'&&file.projectSource)&&file.text?file.text.toLowerCase().indexOf(query):-1;
  if(query&&!path.toLowerCase().includes(query)&&!label.toLowerCase().includes(query)&&index===-1)continue;
  if(!file.overview&&!(file.projectSource&&section==='browse'))count++;
  let parent=nav,key='';
  if(file.section==='browse'){
   const game=file.overview||file.projectSource||file.container;
   const demo=explorer.active.label==='Demos';
   const title=game?(demo?'Demo':'Game'):'Source files';
   if(group!==title)heading(title,game?(demo?'demo':'joystick'):'source-braces');
  }else if(section==='request'&&!group&&file.path!=='@request/01-chat.md'){
   heading('Attachments','paperclip');
  }
  if(category&&group!==file.group)heading(file.group,category);
  if(!query&&!category)for(const part of path.split('/').slice(0,-1)){
   key+='/'+part;
   if(!folders.has(key)){
    const folder=element('details');
    folder.dataset.path=key;
    folder.open=!closed.has(key);
    folder.append(element('summary','',part));
    parent.append(folder);folders.set(key,folder);
   }
   parent=folders.get(key);
   // An earlier sibling may have created this folder while it was closed.
   if(current)parent.open=true;
  }
  const item=element('button','nav-item'+(current?' active':''));
  item.dataset.document=file.path;
  item.title=path;
  item.setAttribute('aria-current',current?'page':'false');
  item.innerHTML=icon(file.icon);
  const info=element('div');
  info.append(element('div','nav-name',label));
  markStudioFile(item,file);
  if(file.container)item.classList.add('game-container');
  if(file.sourceBytes)item.title+=' · '+sourceHint(file);
  const stats=file.projectSource&&file.section==='browse'?'':fileStats(file);
  if(stats)info.append(element('div','file-stats',stats));
  const chat=file.path==='@request/01-chat.md';
  if(chat){
   item.classList.add('chat-item');
   if(file.emptyPrompt)info.append(element('em','file-stats','Drafting'));
  }
  let line;
  if(index>=0){
   line=file.text.slice(0,index).split('\n').length;
   const match='Line '+number(line)+' · '+file.text.slice(Math.max(0,index-18),index+44);
   if(chat)info.querySelector('.file-stats').textContent=match;
   else info.append(element('div','nav-path',match));
  }
  if(chat&&explorer.active.previewReady){
   const status=promptStatus();
   item.classList.add('prompt-status',status.classList.contains('change')?'change':'ask');
   item.title='Chat message';
   item.setAttribute('aria-label','Chat message · '+Array.from(status.children,node=>node.textContent).filter(Boolean).join(' · '));
   info.firstChild.textContent=status.querySelector('.action-name').textContent;
   item.replaceChildren(status.firstChild,info);
   if(status.querySelector('.status-format'))item.append(status.lastChild);
  }else item.append(info);
  item.onclick=()=>{
   if(chat){
    openPage(file.path,false,null,{clearSearch:true,raw:false});return;
   }
   if(state.selected===file.path&&!line){cancelPendingDocument();return;}
   openPage(file.path,false,()=>{
    if(!line)return;
    const pre=$('content').querySelector('pre');
    const range=document.createRange();
    range.setStart(pre.firstChild,index);
    range.setEnd(pre.firstChild,Math.min(index+query.length,file.text.length));
    getSelection().removeAllRanges();getSelection().addRange(range);
    const hit=range.getBoundingClientRect(),bounds=pre.getBoundingClientRect();
    pre.scrollTop+=hit.top-bounds.top-80;
    if(hit.left<bounds.left||hit.right>bounds.right)pre.scrollLeft+=hit.left-bounds.left-40;
   },line&&!numberedSource(file)?{raw:true}:{});
  };
  parent.append(item);
 }
 if(section==='request'&&!group&&!query){
  heading('Attachments','paperclip');
  nav.append(element('em','no-attachments','No attachments'));
 }
 if(!nav.childElementCount)nav.append(element('div','no-results','No matching documents.'));
 $('file-count').textContent=number(count)+(count===1?' file':' files');
}
// Display the saved HTML as inert text. Only the bundle payload folds in Read.
function bundleInfo(html){
 const marker='<script type="application/json" id="gamestudio-bundle">';
 const start=html.indexOf(marker)+marker.length,end=html.indexOf('<'+'/script>',start);
 const payload=html.slice(start,end);
 const envelope=JSON.parse(payload);
 const info={start,end,stored:sizeOf(payload)};
 // The shared game reader has already validated the envelope and decoded length.
 if(envelope.format!=='gamestudio.single-file/v1'&&envelope.encoding==='gzip-base64/v1'){
  const data=envelope.payload;
  info.base64=data.length;
  info.gzip=data.length/4*3-(data.endsWith('==')?2:data.endsWith('=')?1:0);
  info.decoded=envelope.decodedBytes;
 }
 return info;
}
let releaseBundle=()=>{};
function renderContainer(pre,file){
 const html=file.text,{start,end}=file.bundle;
 const fold=element('button','bundle-toggle');
 fold.setAttribute('aria-expanded','false');
 const caption='Show bundle';
 const label=element('span','',caption);
 fold.innerHTML=icon('chevron');fold.append(label);
 const body=element('span','bundle-payload');
 body.id='embedded-bundle';
 body.setAttribute('role','region');
 body.setAttribute('aria-label','Embedded bundle');
 fold.setAttribute('aria-controls',body.id);
 // Let the browser skip line wrapping for offscreen sections of large bundles.
 function populate(){
  const parts=document.createDocumentFragment();
  for(let offset=start;offset<end;){
   let next=Math.min(offset+8192,end);
   if(next<end&&/[\r\uD800-\uDBFF]/.test(html[next-1]))next++;
   parts.append(element('span','bundle-section',html.slice(offset,next)));
   offset=next;
  }
  body.append(parts);
 }
 body.hidden=true;
 function setExpanded(open){
  body.hidden=!open;
  fold.setAttribute('aria-expanded',String(open));
  label.textContent=open?'Hide bundle':caption;
  body.tabIndex=open?0:-1;
 }
 let pendingFrame;
 function outsideClick(event){
  if(body.hidden&&!fold.hasAttribute('aria-busy'))return;
  if(fold.contains(event.target)||body.contains(event.target))return;
  // An outside click can arrive before the queued expansion paints.
  cancelAnimationFrame(pendingFrame);
  fold.removeAttribute('aria-busy');
  if(!body.hidden)setExpanded(false);
 }
 document.addEventListener('click',outsideClick,true);
 releaseBundle=()=>{
  document.removeEventListener('click',outsideClick,true);
  releaseBundle=()=>{};
 };
 fold.onclick=()=>{
  if(fold.hasAttribute('aria-busy'))return;
  fold.setAttribute('aria-busy','true');
  // Paint the cursor before layout and ignore repeated clicks until painted.
  pendingFrame=requestAnimationFrame(()=>{pendingFrame=requestAnimationFrame(toggleBundle);});
 };
 function toggleBundle(){
   if(!fold.isConnected)return;
   try{
    const open=body.hidden;
    if(open&&!body.firstChild)populate();
    setExpanded(open);
   }finally{
    pendingFrame=requestAnimationFrame(()=>fold.removeAttribute('aria-busy'));
   }
 }
 pre.append(document.createTextNode(html.slice(0,start)),fold,body,document.createTextNode(html.slice(end)));
}
function markStudioFile(row,file){
 if(!file.studio)return;
 row.classList.add('studio-file');
 row.title=file.path+' · Managed by Game Studio';
}
function revealTreeSelection(){
 $('nav').querySelector('[aria-current="page"]')?.scrollIntoView({block:'nearest'});
}
function openProjectFile(path){
 openPage(path,false,revealTreeSelection,{clearSearch:true});
}
function sourceBreakdown(files,records,total){
 const details=element('details','source-breakdown');
 const summary=element('summary','','Source breakdown');
 const typeOf=file=>types.get(records[file.path].mediaType)??['Other','var(--muted)'];
 const types=new Map([
  ['text/javascript',['JavaScript','#81abce']],['application/json',['JSON','#79beae']],
  ['text/markdown',['Markdown','#c3a2da']],['text/html',['HTML','#dfa77e']],
  ['text/css',['CSS','#e1c578']],['image/svg+xml',['SVG','#db94ab']]
 ]);
 const groups=new Map();
 for(const file of files){
  const [name,color]=typeOf(file);
  const group=groups.get(name)??{name,color,size:0,mediaType:records[file.path].mediaType};
  group.size+=file.size;
  groups.set(name,group);
 }
 const bar=element('span','source-bar');
 const legend=element('div','source-legend');
 const largestFirst=(a,b)=>b.size-a.size;
 for(const {name,color,size,mediaType} of [...groups.values()].sort(largestFirst)){
  const segment=element('span');
  segment.style.width=100*size/total+'%';
  segment.style.background=color;
  const label=element('span','',name+' '+readableSize(size)+' ('+(100*size/total).toFixed(1)+'%)');
  const symbol=[...sourceIcons.values()].find(([type])=>type===mediaType)?.[1]??'source-braces';
  label.insertAdjacentHTML('afterbegin',icon(symbol));
  label.style.setProperty('--key',color);
  segment.title=label.textContent;
  legend.append(label);
  if(size>0)bar.append(segment);
 }
 summary.append(bar);
 const list=element('div','source-ranking');
 details.append(summary,legend,list);
 details.ontoggle=()=>{
  if(!details.open||list.childElementCount)return;
  for(const file of files.sort(largestFirst)){
   const row=element('button');
   const track=element('span','share-track');
   const fill=element('span');
   fill.style.background=typeOf(file)[1];
   fill.style.width=100*file.size/total+'%';
   track.append(fill);
   const name=element('span','source-path',file.path);
   name.insertAdjacentHTML('afterbegin',icon(file.icon));
   row.append(name,track,element('span','',readableSize(file.size)),element('span','',sourceShare(file)));
   row.title=file.path;
   markStudioFile(row,file);
   row.dataset.document=file.path;
   row.onclick=()=>openProjectFile(file.path);
   list.append(row);
  }
 };
 return details;
}
// Publish once per immutable project snapshot. Keep only the verified figures.
function measurePublication(bytes){
 let worker,timer,finish;
 const result=new Promise(resolve=>{
  finish=value=>{
   clearTimeout(timer);
   worker?.terminate();
   resolve(value);
  };
  try{
   const source=bundleInfo.toString()+'\n'+publisherWorkerSource;
   const url=URL.createObjectURL(new Blob([source],{type:'text/javascript'}));
   try{worker=new Worker(url);}
   finally{URL.revokeObjectURL(url);}
   worker.onmessage=event=>finish(event.data);
   worker.onerror=()=>finish({error:'worker'});
   timer=setTimeout(()=>finish({error:'timeout'}),60000);
   worker.postMessage(bytes,[bytes.buffer]);
  }catch{finish({error:'worker'});}
 });
 return {result,cancel:()=>finish({error:'cancelled'})};
}
function sizePanel(button,original,outer,{total,compressed,encoded},project){
 const title=project.label==='Demos'?'Demo size':'Game size';
 const panel=element('div','compression-details');
 panel.id='size-panel';
 panel.setAttribute('aria-label',title);
 button.querySelector('b').insertAdjacentHTML('beforeend',icon('chevron'));
 button.setAttribute('popovertarget',panel.id);
 anchorPanel(panel,button,536,true);
 const header=element('div','size-heading',title);
 header.append(element('strong','',readableSize(total)));
 const bar=element('div','size-bar');
 bar.setAttribute('aria-hidden','true');
 const table=element('table');
 const headings=table.createTHead().insertRow();
 for(const label of ['File contents','Uncompressed','gzip','Saving'])headings.append(element('th','',label));
 const body=table.createTBody();
 function row(label,before,after,colour){
  const line=(colour?body:table.createTFoot()).insertRow();
  const cell=line.insertCell();
  if(colour){
   const part=element('span');
   part.style.background=colour;
   part.style.flexGrow=after;
   bar.append(part);
   const dot=element('i');
   dot.style.background=colour;
   cell.append(dot);
  }
  cell.append(label);
  for(const value of [before,after]){
   const field=line.insertCell();
   field.textContent=readableSize(value);
   field.title=number(value)+' bytes';
  }
  line.insertCell().textContent=after>before?readableSize(after-before)+' more':((1-after/before)*100).toFixed(1)+'%';
 }
 row('Game data',original,encoded,'#85afd2');
 row('GS overhead',outer,total-encoded,'#c4a2d8');
 row('Total',original+outer,total);
 const note='Base64 adds '+readableSize(encoded-compressed)+' ('+((encoded/compressed-1)*100).toFixed(1)+'%) to the compressed game data.';
 panel.append(header,bar,table,element('div','size-note',note));
 return panel;
}
function renderManifest(){
 const pages=explorer.pages;
 const manifest=JSON.parse(pages.get('project-manifest.json').text);
 const contents=element('div','manifest-index');
 $('doc-layout').classList.remove('with-index');
 $('metadata').replaceChildren();
 $('content').replaceChildren(contents);
 const entries=Object.keys(manifest.files);
 const project=explorer.active;
 const intro=element('div','overview-intro');
 const thumb=projectThumb(project);
 const facts=element('div','overview-facts');
 const container=pages.get('game.html');
 const source=pages.get('project-manifest.json').sourceBytes;
 const edited=explorer.repo?project.file.lastModified:project.edited;
 function fact(label,value,hint,tag='span'){
  const item=element(tag,'',label);
  item.append(element('b','',value));
  if(hint)item.title=hint;
  facts.append(item);
  return item;
 }
 const starting=fact('Working',container.bundle.gzip?'…':readableSize(container.size),'Complete game before compression');
 const published=fact('Published','…','Calculating published size','button');
 published.disabled=true;
 published.id='size-button';
 const saving=fact('Compression','…','Percentage reduction from working size to published size');
 project.measurement??=measurePublication(new TextEncoder().encode(container.text));
 project.measurement.result.then(result=>{
  if(!contents.isConnected||explorer.active!==project)return;
  if(result.error){
   if(container.bundle.gzip)starting.querySelector('b').textContent='—';
   published.querySelector('b').textContent='Unavailable';
   published.title='Could not publish this saved version. Reload the project to retry.';
   saving.querySelector('b').textContent='—';
   return;
  }
  const original=container.bundle.gzip?result.original:container.bundle.stored;
  const outer=container.bundle.gzip?result.outer:container.size-container.bundle.stored;
  const before=original+outer;
  starting.querySelector('b').textContent=readableSize(before);
  published.disabled=false;
  published.title='View published size breakdown';
  published.querySelector('b').textContent=readableSize(result.total);
  if(result.total>before){
   saving.firstChild.data='Size increase';
   saving.title='Percentage increase from working size to published size';
  }
  saving.querySelector('b').textContent=(Math.abs(1-result.total/before)*100).toFixed(1)+'%';
  contents.append(sizePanel(published,original,outer,result,project));
 });
 fact('Files',number(entries.length));
 if(edited)fact('Edited',projectDate.format(edited));
 const summary=element('div','overview-summary');
 summary.append(element('h2','',project.name),facts);
 intro.append(thumb,summary);
 const links=element('div','overview-links');
 for(const [path,label] of [['agents_docs/README.md','README'],['project-manifest.json','Manifest']]){
  const file=pages.get(path);
  if(!file)continue;
  const link=element('button','',label);
  link.insertAdjacentHTML('afterbegin',icon(file.icon));
  link.title=path;
  link.dataset.document=path;
  link.onclick=()=>openProjectFile(path);
  links.append(link);
 }
 if(links.childElementCount)intro.append(links);
 contents.append(intro);
 if(project.snap)loadProjectSnap(project,thumb);
 if(source)contents.append(sourceBreakdown(entries.map(path=>pages.get(path)).filter(file=>!file.container),manifest.files,source));
 const heading=element('div','overview-heading baseline-row','Project manifest');
 heading.append(element('b','',manifest.format));
 contents.append(heading);
 const groups=new Map();
 for(const path of entries){
  const folder=path.slice(0,Math.max(0,path.lastIndexOf('/')));
  if(!groups.has(folder))groups.set(folder,[]);
  groups.get(folder).push(path);
 }
 const collapsed=project.collapsedFolders??=new Set();
 for(const [folder,paths] of groups){
  const group=element('details','manifest-group');
  group.open=!collapsed.has(folder);
  group.ontoggle=()=>{
   if(!group.isConnected)return;
   if(group.open)collapsed.delete(folder);
   else collapsed.add(folder);
  };
  const heading=element('summary','manifest-folder baseline-row',folder?folder+'/':'Project root');
  heading.insertAdjacentHTML('afterbegin',icon('folder'));
  heading.append(element('span','folder-count',number(paths.length)+(paths.length===1?' file':' files')));
  heading.insertAdjacentHTML('beforeend',icon('chevron'));
  group.append(heading);
  for(const path of paths){
   const record=manifest.files[path],doc=pages.get(path);
   const row=element('button','manifest-row');
   const name=element('span','manifest-name',path.split('/').at(-1));
   name.insertAdjacentHTML('afterbegin',icon(doc.icon));
   name.append(element('span','manifest-id',record.uid));
   row.title=path;
   markStudioFile(row,doc);
   row.setAttribute('aria-label','Open '+path);
   row.append(name,element('span','manifest-type',record.mediaType||(doc.container?'':record.storage)),element('span','manifest-size',readableSize(doc.size)));
   row.dataset.document=path;
   row.onclick=()=>openProjectFile(path);
   group.append(row);
  }
  contents.append(group);
 }
}
function numberedSource(file){
 return typeof file?.text==='string'&&['browse','reference','request'].includes(file.section)&&!file.container&&!file.projectSource&&
  !/\.(md|markdown)$/i.test(file.path)&&!(/\.txt$/i.test(file.path)&&file.text.length<250000);
}
// Keep native selection and Find on one uninterrupted text node. Only the
// gutter and colour ranges track the viewport, never the source itself.
let releaseGutter=()=>{};
function releaseSourceView(){
 releaseSampleView();
 if($('game-preview').open)$('game-preview').close();
 endPreview();
 releaseBundle();
 releaseGutter();
 stopColouring();
}
function decorateSource(pre,lines,language,patch){
 const text=pre.firstChild;
 if(!text)return;
 const count=patch?.count??(lines.length-Number(lines.at(-1)===''));
 const offsets=patch?null:new Uint32Array(count);
 if(offsets)for(let i=1;i<count;i++)offsets[i]=offsets[i-1]+lines[i-1].length+1;
 let runs;
 // Isolate gutter updates so changing numbers does not reflow the entire pre.
 const gutter=element('span','source-gutter');
 gutter.setAttribute('aria-hidden','true');
 pre.dataset.lines=count;
 if(!patch)gutter.title='Click a line number to link to it';
 else gutter.classList.add('patch-gutter');
 pre.append(gutter);
 pre.classList.add('numbered');
 pre.style.setProperty('--digits',Math.max(5,String(count).length)+'ch');
 const style=getComputedStyle(pre);
 const height=parseFloat(style.lineHeight),padding=parseFloat(style.paddingTop);
 // Compress the scroll track only beyond browser layout limits. Lines keep their real height.
 const track=patch?Math.min(count*height,16000000):count*height;
 if(patch)patch.extent.style.height=track+'px';
 function scale(){
  const viewport=Math.max(1,pre.clientHeight-2*padding);
  return track===count*height?1:(count*height-viewport)/(track-viewport);
 }
 if(patch?.target!=null){
  pre.classList.add('line-target');
  pre.scrollTop=Math.max(0,(patch.target*height-pre.clientHeight/3)/scale());
 }
 let start=-1,end=-1;
 if(!patch)gutter.onclick=event=>{
  const line=start+1+Math.floor((event.clientY-gutter.getBoundingClientRect().top)/height);
  if(line>=1&&line<=count)linkToPosition({line});
 };
 const margin=12;
 let colourTimer,runsPainted=false;
 function paintColours(){
  runsPainted=true;
  const groups=rangeGroups();
  for(let i=start;i<end;i++){
   if(lines[i].length<=maxColourLine)addRanges(groups,runs,text,offsets[i],offsets[i]+lines[i].length);
  }
  publishRanges(groups);
 }
 function paint(){
  const ratio=scale(),shift=pre.scrollTop*(ratio-1);
  const first=Math.min(count-1,Math.max(0,Math.floor((pre.scrollTop*ratio-padding)/height)));
  const last=Math.min(count,first+Math.ceil(pre.clientHeight/height)+2);
  if(ratio===1&&first>=start&&last<=end)return;
  start=Math.max(0,first-margin);
  end=Math.min(count,last+margin);
  const numbers=[];
  for(let i=start;i<end;i++)numbers.push(i+1);
  gutter.dataset.numbers=numbers.join('\n');
  gutter.style.height=numbers.length*height+'px';
  const top=start*height-shift;
  gutter.style.transform='translateY('+top+'px)';
  if(patch?.target!=null)pre.style.setProperty('--marked-line',(patch.target*height-shift)+'px');
  patch?.paint(start,end,top+padding);
  if(!runs)return;
  // On large documents a CSS highlight change can repaint the entire text node.
  clearTimeout(colourTimer);
  if(text.length>250000&&runsPainted)colourTimer=setTimeout(paintColours,80);
  else paintColours();
 }
 const observer=new ResizeObserver(paint);
 observer.observe(pre);
 pre.addEventListener('scroll',paint);
 paint();
 if(language)colourText({language,text:text.data},tokens=>{
  runs=tokens;
  start=-1;
  end=-1;
  paint();
 });
 const previousGutter=releaseGutter;
 releaseGutter=()=>{
  clearTimeout(colourTimer);
  if(patch&&CSS.highlights)for(const name of patch.names)CSS.highlights.delete('patch-'+name);
  observer.disconnect();
  pre.removeEventListener('scroll',paint);
  previousGutter();
  releaseGutter=()=>{};
 };
}
const aiderPaths=['@reference/Patch/aider.txt','@reference/Patch/aider-explicit.txt'];
function assembleAiderPages(pages){
 const common=pages.get('@reference/Patch/aider-common.txt');
 const formats=aiderPaths.map(path=>pages.get(path));
 if(![common,...formats].every(file=>file?.section==='reference'&&file.text))return;
 const parts=common.text.split('{{AIDER_ENCODING}}');
 if(parts.length!==2)return;
 // Prompt consumes the original fragments from the shared Studio library.
 pages.delete(common.path);
 for(const [index,file] of formats.entries()){
  const text=parts[0]+file.text+parts[1];
  const aider={start:parts[0].length,end:parts[0].length+file.text.length};
  pages.set(file.path,{...file,text,aider,size:sizeOf(text),title:index?'Aider Explicit':'Aider'});
 }
}
function renderAiderTabs(file){
 const tabs=element('div','aider-tabs');
 tabs.setAttribute('role','tablist');
 tabs.setAttribute('aria-label','Aider format');
 for(const path of aiderPaths){
  const selected=path===file.path;
  const tab=element('button','',referenceReader.pages.get(path).title);
  tab.setAttribute('role','tab');
  tab.setAttribute('aria-selected',String(selected));
  tab.setAttribute('aria-controls','content');
  tab.tabIndex=selected?0:-1;
  tab.onclick=()=>{
   if(selected)return;
   const position=documentPosition();
   openPage(path,false,()=>{
    restorePosition(position);
    $('metadata').querySelector('[aria-selected=true]').focus({preventScroll:true});
   });
  };
  tabs.append(tab);
 }
 tabs.onkeydown=event=>{
  let next;
  switch(event.key){
   case 'Home':next=tabs.firstChild;break;
   case 'End':next=tabs.lastChild;break;
   case 'ArrowLeft':case 'ArrowRight':next=event.target.nextSibling||event.target.previousSibling;break;
   default:return;
  }
  event.preventDefault();
  next.click();
 };
 $('metadata').replaceChildren(tabs);
}
const referenceHints={
 DIFF_ID:'Identifies the requested change in the returned patch.',
 UPLOAD_ID:'Identifies this upload of the project.',
 PROJECT_SOURCE_NAME:'The project attachment name or range of numbered parts.',
 USER_GAME_BRIEF:'The game description supplied by the user.',
 USER_REQUESTED_CHANGES_OR_PRESERVE_DEFAULT:'Requested changes or the default instruction to preserve the game.',
 TASK:'The task for this request.',
 PATCH_FORMAT:'The selected patch format.',
 PATCH_SYNTAX:'Studio inserts the rules for the selected patch format here.',
 AIDER_ENCODING:'Studio inserts either literal lines or JSON line array rules here.',
 INSTRUCTION_NAME:'The name of the instruction attachment.',
 STARTING_POINT_ATTACHMENTS:'The files supplied as a starting point.',
 RESOURCE_INVENTORY:'The resources available to the agent.',
 ATTACHMENT_LIST:'The attachments for this request.',
 MULTIPART_READING:'How to read a project split across attachments.',
 RESOURCE_ID:'Identifies the requested resource.',
 SCREENSHOT_NAME:'The attached snap filename.',
 '#SCREENSHOT':'Begin instructions included when a snap is attached.',
 '/SCREENSHOT':'End of the optional snap instructions.'
};
function renderReferenceOverview(){
 $('metadata').replaceChildren();
 $('doc-layout').classList.remove('with-index');
 $('copy').disabled=$('raw-mode').disabled=true;
 const page=element('div','reference-overview');
 $('content').replaceChildren(page);
 const descriptions=new Map([
  ['Patch/aider.txt','SEARCH/REPLACE blocks with literal source lines. Covers matching, indentation and file operations.'],
  ['Patch/aider-explicit.txt','The same SEARCH/REPLACE rules with source lines encoded as JSON string arrays. Includes escaping rules and a complete example.'],
  ['Patch/v4a.txt','Patch markers, file operations and line prefixes. Explains how context identifies where each edit applies.'],
  ['Prompt/create-game-prompt.txt','Task template for building a game from a brief and the Game Studio starter project.'],
  ['Prompt/port-game-prompt.txt','Task template for adapting an HTML prototype to Game Studio. Defines what to preserve and where to make changes.'],
  ['Prompt/project-prompt.txt','Shared template for the chat message and instruction attachment. Covers source files, editable paths, verification and patch delivery.'],
  ['agent-reference.txt','Agent guide to the Game API, startup, play and edit modes, authored data and player saves.']
 ]);
 const sections=new Map();
 const paths=new Set(descriptions.keys());
 for(const file of referenceReader.pages.values()){
  if(file.section==='reference'&&!file.overview)paths.add(file.path.slice('@reference/'.length));
 }
 for(const path of paths){
  const file=referenceReader.pages.get('@reference/'+path);
  if(file?.section!=='reference'||file.overview)continue;
  if(!sections.has(file.group)){
   const section=element('section');
   const heading=element('h3','project-heading',file.group);
   if(file.groupIcon)heading.insertAdjacentHTML('afterbegin',icon(file.groupIcon));
   section.append(heading);
   sections.set(file.group,section);
   page.append(section);
  }
  const row=element('button','reference-entry');
  const title=element('span','',file.title);
  title.insertAdjacentHTML('afterbegin',icon(file.icon));
  const description=descriptions.get(path)||path;
  row.append(title,element('span','',description));
  row.insertAdjacentHTML('beforeend',icon('chevron'));
  row.dataset.document=file.path;
  row.onclick=()=>openPage(file.path,false,revealTreeSelection,{raw:false,clearSearch:true});
  sections.get(file.group).append(row);
 }
}
function renderReference(content,file){
 const plan=highlightPlan(file);
 const rules=markdown(file.text,'',null,plan.mask);
 content.innerHTML=rules.html;
 for(const mark of content.querySelectorAll('.colour-run')){
  const key=mark.textContent.slice(2,-2);
  if(referenceHints[key])mark.title=referenceHints[key];
 }
 renderIndex(file,rules.headings);
 applyColourKey(file,plan);
}

function renderProject(file,keep=false,restoring=false){
 cancelPendingDocument();
 releaseSourceView();
 if(!file)return;
 const scroll=$('scroll'),position=keep?documentPosition():null;
 const simulation=file.section==='request';
 const referenceTemplate=file.section==='reference'&&/^@reference\/(Patch|Prompt)\//.test(file.path);
 if(!keep)closeDocumentPanels();
 $('source-format').hidden=!simulation;
 renderTabs();
 $('welcome').hidden=true;
 $('doc-layout').hidden=$('docbar').hidden=false;
 $('doc-layout').classList.remove('fault-layout');
 scroll.classList.remove('fault-scroll');
 $('toc').replaceChildren();$('toc').hidden=true;
 $('colour-key').hidden=!simulation&&!referenceTemplate;
 $('colour-key').disabled=true;
 $('colour-legend').hidden=true;
 $('copy').disabled=$('raw-mode').disabled=false;
 $('copy').title='Copy original text';
 $('breadcrumb').textContent=simulation?explorer.active.name+' › '+(file.name||file.title):
  file.aider?file.group+' › '+file.title:file.section==='reference'?file.path.replace(/^@reference\//,''):explorer.active.name+' › '+file.path;
 $('read-mode').textContent='Read';
 $('read-mode').setAttribute('aria-pressed',String(!state.raw));
 $('raw-mode').setAttribute('aria-pressed',String(state.raw));
 $('doc-title').textContent=file.title;
 $('doc-category').textContent='';
 if(file.section==='browse'&&file.projectSource)$('breadcrumb').textContent=explorer.active.name+' › Project';
 if(file.overview&&file.section==='reference'){
  $('breadcrumb').textContent='Reference › '+file.title;
  renderReferenceOverview();
  restorePosition(position);
  return;
 }
 if(file.overview){
  $('breadcrumb').textContent=explorer.active.name+' › '+file.title;
  renderManifest();
  return;
 }
 if(file.emptyPrompt){
  $('copy').disabled=$('raw-mode').disabled=true;
  $('metadata').replaceChildren();
  $('doc-layout').classList.remove('with-index');
  renderEmptyPrompt($('content'),file.message);
  return;
 }
 if(simulation&&(file.media||file.htmlAttachment)){
  $('doc-layout').classList.remove('with-index');
  renderSampleView(file);
  return;
 }
 if(simulation&&typeof file.text!=='string'){
  $('copy').disabled=$('raw-mode').disabled=true;
  $('metadata').replaceChildren();
  const detail=file.message||(file.prototypeFiles?
   'Sample archive · Uncompressed contents · '+file.prototypeFiles.map(f=>f.name+' ('+readableSize(f.size)+')').join(', '):
   'No preview available.');
  $('content').replaceChildren(element('p','note',detail));
  $('doc-layout').classList.remove('with-index');
  return;
 }
 const lines=file.text.split('\n');
 const count=file.text?lines.length-Number(file.text.endsWith('\n')):0;
 if(file.aider)renderAiderTabs(file);else renderFacts(file,lines,count);
 const content=$('content');
 content.replaceChildren();
 if(file.text===''&&!simulation){
  content.innerHTML=emptyFile(file.icon);
  $('copy').disabled=true;
  $('doc-layout').classList.remove('with-index');
  return;
 }
 const markdownDocument=/\.(md|markdown)$/i.test(file.path);
 const message=simulation&&/\/0[12]-/.test(file.path);
 const plan=message&&!state.raw?highlightPlan(file):null;
 const prose=!state.raw&&(message||file.projectSource||markdownDocument||
  (!simulation&&/\.txt$/i.test(file.path)&&file.text.length<250000));
 if(prose&&referenceTemplate){
  renderReference(content,file);
 }else if(prose){
  // Retain only this project's parsed document. A new packet or format changes the source.
  const text=file.text;
  const cached=file.projectSource&&file.rendered?.text===text?file.rendered:null;
  const rendered=cached||markdown(text,simulation?'sim-heading-':'',file.projectSource?explorer.active?.docs:null,plan?.mask);
  if(cached)content.append(...cached.nodes);
  else{
   content.innerHTML=rendered.html;
   if(file.projectSource)file.rendered={text,nodes:[...content.childNodes],headings:rendered.headings};
  }
  renderIndex(file,rendered.headings);
 }else{
  const pre=element('pre',state.raw?'raw raw-text':'raw');
  if(file.section==='browse'&&!file.container)pre.dataset.lines=count;
  if(!state.raw&&file.container)renderContainer(pre,file);
  else pre.textContent=file.text;
  content.append(pre);
  if(!state.raw&&file.container)colourContainer(pre);
  else if(!state.raw&&numberedSource(file))decorateSource(pre,lines,file.path.split('.').pop().toLowerCase());
 }
 if(plan)applyColourKey(file,plan);
 if(prose&&file.path==='@request/01-chat.md')renderAgentPrompt(content);
 if(prose)colourFences();
 $('doc-layout').classList.toggle('with-index',!$('toc').hidden);
 if(!restoring)restorePosition(position);
}

new ResizeObserver(revealActiveTab).observe($('open-tabs'));
const splitter=$('resize-nav');
splitter.onpointerdown=event=>splitter.setPointerCapture(event.pointerId);
splitter.onpointermove=event=>{
 if(splitter.hasPointerCapture(event.pointerId))document.documentElement.style.setProperty('--pane',Math.min(innerWidth/2,Math.max(244,event.clientX-splitter.parentElement.getBoundingClientRect().left))+'px');
};
