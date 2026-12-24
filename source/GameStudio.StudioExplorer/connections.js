// Standalone connections are read-only. The integrated viewer supplies its own catalogue.
const savedFolders={workspace:null,root:null};
function bundledFile(path){
 const bytes=Uint8Array.from(atob(bundledFiles[path]),c=>c.charCodeAt(0));
 return new File([bytes],path.split('/').pop(),{lastModified:0});
}
let packagedReferences;
function bundledReferences(){
 return packagedReferences??=Promise.all(Object.keys(bundledFiles).filter(path=>path.startsWith('Agent/'))
  .map(path=>referenceDocument(path.slice(6),bundledFile(path))));
}
const liveLocations=new WeakMap();
async function installedVersion(data){
 const file=await requiredFile(data,'version.json');
 let version;
 try{
  if(file.size<=1024)version=JSON.parse(await file.text())?.version;
 }catch(error){if(!(error instanceof SyntaxError))throw error;}
 if(typeof version!=='string'||!/^\d+\.\d+\.\d+$/.test(version))
  throw new Error('Invalid Data/version.json. Run Game Studio to refresh its files.');
 if(version!==studioVersion)
  throw new Error('Explorer '+studioVersion+' cannot use Game Studio '+version+' data. Open the matching StudioExplorer.html.');
}
async function locateData(root){
 const content=await optionalFolder(root,'source/GameStudio.Content');
 if(content){
  if(!await optionalFolder(root,'source/GameStudio.Engine')||!await optionalFolder(root,'source/GameStudio.App'))
   throw new Error('The Game Studio source folder is incomplete.');
  await requiredFile(root,'GameStudio.sln');
  return {data:await content.getDirectoryHandle('Data'),path:'source/GameStudio.Content/Data',checkout:true};
 }
 if(launchFolders)throw new Error('Select the parent folder containing GameStudio.sln.');
 const data=await optionalFolder(root,'Data');
 if(!data)throw new Error('Select the Game Studio folder containing StudioExplorer.html and its Data folder.');
 await installedVersion(data);
 return {data,path:'Data',checkout:false};
}
async function requiredFile(root,path){
 const split=path.lastIndexOf('/');
 try{
  const parent=split<0?root:await directoryAt(root,path.slice(0,split));
  const file=await (await parent.getFileHandle(path.slice(split+1))).getFile();
  if(!file.size)throw new Error('Empty file: '+path);
  return file;
 }catch(error){
  if(error.name==='NotFoundError'||error.name==='TypeMismatchError')throw new Error('Missing file: '+path);
  throw error;
 }
}
async function connectedWorkspace(root){
 const workspace=await optionalFolder(root,launchFolders.workspace);
 if(!workspace)throw new Error('Select the parent Game Studio folder containing '+launchFolders.workspace+'.');
 return workspaceFolder(workspace);
}
async function checkLiveFolder(root,full=true){
 const source=await locateData(root);
 const previous=liveLocations.get(root);
 if(previous&&previous.path!==source.path)throw new Error('Data location changed. Choose the Game Studio folder again.');
 for(const path of Object.keys(bundledFiles)){
  const file=await requiredFile(source.data,path);
  if(!full)continue;
  if(path.startsWith('Agent/'))await referenceDocument(path.slice(6),file);
  else{
   if(file.size>64*1024*1024)throw new Error('Game template exceeds the reader limit.');
   await openProjectImage(new Uint8Array(await file.arrayBuffer()));
  }
 }
 if(full&&source.checkout){
  const problem=await checkFormatter(root);
  if(problem)throw new Error(problem);
 }
 liveLocations.set(root,source);
 return source;
}
async function workspaceFolder(root){
 const folder=await optionalFolder(root,'Workspace')||root;
 if(!await optionalFolder(folder,'games'))throw new Error('Missing games folder. Select Workspace or the folder containing it.');
 const resource=await optionalFolder(folder,'resource');
 if(resource&&await optionalFolder(folder,'logs'))return folder;
 // A newly cloned authoring workspace may not have runtime logs yet.
 try{await folder.getFileHandle('agents.xml');}
 catch(error){
  if(!['NotFoundError','TypeMismatchError'].includes(error.name))throw error;
  throw new Error('Missing agents.xml or the resource and logs folders. Choose a workspace created by Game Studio.');
 }
 return folder;
}
function readyToOpen(workspace,root,required,pending){
 return !!workspace&&(!required&&!pending||!!root);
}
async function scanProjects(epoch){
 const {root,workspace}=state;
 if(!workspace)throw new Error('Connect a workspace first.');
 const live=root&&liveLocations.get(root);
 if(root&&!live)throw new Error('Reconnect the Game Studio folder.');
 const data=live?.data;
 const choices=new Map();
 const source={data,checkout:live?.checkout,bundled:!root};
 choices.set('starter',{...source,key:'starter',name:'Game template',label:'Template',
  read:async()=>data?(await (await data.getDirectoryHandle('Template')).getFileHandle('game-template.html')).getFile():
   bundledFile('Template/game-template.html')});
 for(const [folder,label] of [['games','Games'],['demos','Demos']]){
  const directory=await optionalFolder(workspace,folder);
  if(!directory)continue;
  const names=[];
  for await(const [name,handle] of directory.entries())if(handle.kind==='directory'&&!name.startsWith('.'))names.push(name);
  for(const name of names.sort((a,b)=>a.localeCompare(b))){
   const key=folder+'/'+name;
   const file=async path=>(await (await directory.getDirectoryHandle(name)).getFileHandle(path)).getFile();
   choices.set(key,{...source,key,name,label,
    intent:folder==='games'?async()=>savedIntent(await directory.getDirectoryHandle(name)):null,
    read:()=>file('game.html'),snap:()=>file('snap.png')});
  }
 }
 if(epoch!==state.epoch)return;
 explorer.repo=true;
 explorer.choices=choices;
}
async function granted(handle){
 try{return handle&&await handle.queryPermission({mode:'read'})==='granted';}
 catch{return false;}
}
const controls=$('folder-controls');
const requiredSource=()=>!!launchFolders;
const workspaceOpen=()=>!document.body.classList.contains('needs-folder')&&!!state.workspace;
const canOpen=()=>readyToOpen(state.workspace,state.root,requiredSource(),savedFolders.root);
function showConnections(){
 const picker='showDirectoryPicker' in window;
 for(const row of controls.querySelectorAll('[data-slot]')){
  const slot=launchFolders?'root':row.dataset.slot,active=state[slot],saved=savedFolders[slot];
  row.querySelector('.folder-row strong').textContent=active?active.name:saved?saved.name+' · reconnect':'';
  row.querySelector('[data-action=pick]').classList.toggle('primary',!workspaceOpen()&&!active&&!saved);
  row.querySelector('[data-action=resume]').classList.toggle('primary',!workspaceOpen()&&!!saved&&!active);
  row.querySelector('[data-action=resume]').hidden=!!active||!saved;
  row.querySelector('[data-action=remove]').hidden=!active&&!saved;
  row.querySelector('[data-action=pick]').disabled=!picker;
  row.classList.toggle('connected',!!active);
 }
 $('live-source').hidden=!state.root;
 $('live-source').title=state.root?'Live templates · '+state.root.name+'/'+liveLocations.get(state.root).path:'';
 $('open-explorer').disabled=!canOpen();
 $('open-explorer').textContent=workspaceOpen()?'Done':'Open Explorer';
 $('folder-hint').textContent=workspaceOpen()?'Changing folders resets preview drafts.':'Explorer only reads files in the selected folders.';
 $('refresh').disabled=!workspaceOpen();
 if(!picker)$('connection-message').textContent='Open this page in desktop Chrome or Edge to connect local folders.';
}
function returnToSetup(message=''){
 state.epoch++;
 cancelPendingDocument();
 if($('folders').open)$('folders').close();
 if($('game-preview').open)$('game-preview').close();
 resetFaults();
 clearProjects();
 document.body.classList.add('needs-folder');
 $('setup-host').append(controls);
 $('folder-heading').textContent=requiredSource()?'Open Game Studio':'Open workspace';
 $('connection-message').textContent=message;
 $('developer-options').open=!!savedFolders.root||requiredSource();
 notice('');
 showConnections();
}
async function loadConnections(){
 if(!canOpen())return returnToSetup();
 const epoch=++state.epoch;
 resetFaults();
 clearProjects();
 await scanProjects(epoch);
 if(epoch!==state.epoch)return;
 $('folders').append(controls);
 document.body.classList.remove('needs-folder');
 showConnections();
 await openRoute();
}
async function validateConnections(full){
 const problems=[];
 for(const slot of Object.keys(savedFolders)){
  const handle=state[slot];
  if(!handle||launchFolders&&slot==='workspace')continue;
  try{
   if(!await granted(handle))throw new Error('Read permission expired.');
   if(slot==='workspace')await workspaceFolder(handle);
   else{
    await checkLiveFolder(handle,full);
    if(launchFolders)state.workspace=await connectedWorkspace(handle);
   }
  }catch(error){
   if(state[slot]!==handle)continue;
   state[slot]=null;
   if(launchFolders)state.workspace=null;
   problems.push((slot==='root'?'Game Studio folder':'Workspace')+' · '+error.message);
  }
 }
 if(savedFolders.root&&!state.root)problems.push(requiredSource()?'Reconnect the Game Studio folder to continue.':
  'Reconnect the Game Studio folder or disconnect it to use the included templates.');
 if(savedFolders.workspace&&!state.workspace)problems.push('Reconnect or choose another workspace.');
 return problems.join(' ');
}
async function lostAccess(epoch){
 const issue=await validateConnections(false);
 if(epoch!==state.epoch)return true;
 if(!issue)return false;
 returnToSetup(issue);
 return true;
}
// The page location is a picker hint. Only a granted handle can verify a checkout.
function pageFolder(href){
 if(!href.startsWith('file:'))return '';
 const url=new URL('.',href);
 let path;
 try{path=decodeURIComponent(url.pathname);}catch{return '';}
 if(url.hostname)return ('//'+url.hostname+path).replaceAll('/','\\').replace(/\\$/,'');
 if(/^\/[A-Za-z]:\//.test(path))return path.slice(1).replaceAll('/','\\').replace(/([^:])\\$/,'$1');
 return path.replace(/\/$/,'')||'/';
}
async function startStandalone(){
 if(freshSession){
  // A refresh returns to the launcher, including after following document links.
  if(performance.getEntriesByType('navigation')[0]?.type==='reload'&&history.state?.launchDepth){
   history.go(-history.state.launchDepth);
   return;
  }
  history.replaceState({launchDepth:history.length>1?1:0},'');
 }
 const hint=$('page-folder');
 const path=launchFolders?pageFolder(new URL(launchFolders.repository+'/',location.href).href):pageFolder(location.href);
 if(path){
  $('folder-path').textContent=path;
  hint.hidden=false;
  $('copy-folder').onclick=()=>copy(path);
 }
 if(launchFolders){
  const section=controls.querySelector('[data-slot=workspace]');
  section.querySelector('h3').textContent='Game Studio folder';
  section.querySelector('p').textContent='Select the folder containing GameStudio.sln to open your authoring workspace and live templates.';
  hint.title='Game Studio folder';
  $('developer-options').hidden=true;
 }
 for(const slot of Object.keys(savedFolders)){
  if(launchFolders&&slot==='workspace')continue;
  const handle=await preference('get',slot).catch(()=>null);
  savedFolders[slot]=state[slot]=handle;
 }
 const issue=await validateConnections(true);
 if(issue||!canOpen())return returnToSetup(issue);
 try{await loadConnections();}
 catch(error){returnToSetup(error.message);}
}
function manageFolders(){
 $('connection-message').textContent='';
 $('developer-options').open=!!state.root||requiredSource();
 showConnections();
 $('folders').showModal();
}
$('connections').onclick=manageFolders;
$('live-source').onclick=manageFolders;
async function changeFolder(slot,action){
 if(launchFolders)slot='root';
 let handle=null;
 if(action==='pick')handle=await window.showDirectoryPicker({id:'studio-'+slot,mode:'read'});
 if(action==='resume'){
  handle=savedFolders[slot];
  if(await handle.requestPermission({mode:'read'})!=='granted')throw new Error('Read access was declined.');
 }
 if(handle&&slot==='root')await checkLiveFolder(handle);
 if(handle&&slot==='workspace')handle=await workspaceFolder(handle);
 const workspace=launchFolders&&handle?await connectedWorkspace(handle):null;
 if(checking)await checking;
 const opened=workspaceOpen();
 state[slot]=savedFolders[slot]=handle;
 if(launchFolders)state.workspace=workspace;
 const direct=!opened&&handle&&canOpen()&&(state.root||!$('developer-options').open);
 if(direct){
  const issue=await validateConnections(true);
  if(issue){returnToSetup(issue);return;}
 }
 if(opened||direct){
  if(!canOpen())returnToSetup();
  else{
   try{await loadConnections();}
   catch(error){returnToSetup(error.message);}
  }
 }
 showConnections();
 try{await preference(handle?'put':'delete',slot,handle);}
 catch{$('connection-message').textContent='The browser could not save this choice. It applies to this session only.';}
}
async function withFolderControls(work){
 $('connection-message').textContent='';
 controls.inert=true;
 try{await work();}
 catch(error){if(error.name!=='AbortError')$('connection-message').textContent=error.message;}
 finally{controls.inert=false;}
}
for(const button of controls.querySelectorAll('[data-action]'))button.onclick=()=>withFolderControls(()=>
 changeFolder(button.closest('[data-slot]').dataset.slot,button.dataset.action));
$('open-explorer').onclick=()=>withFolderControls(async()=>{
 if(workspaceOpen())return $('folders').close();
 const issue=await validateConnections(true);
 if(issue||!canOpen())return returnToSetup(issue);
 try{await loadConnections();}
 catch(error){returnToSetup(error.message);}
});
