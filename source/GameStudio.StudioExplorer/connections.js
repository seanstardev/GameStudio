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
 if(!data)throw new Error('Select the Game Studio folder containing StudioExplorer.html and Data. Run Game Studio once to prepare Data.');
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
  if(!full&&!path.startsWith('Agent/')&&explorer.section==='reference')continue;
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
 if(!await optionalFolder(folder,'games'))throw new Error('Missing games folder. Select Workspace or its parent. Run Game Studio once to create a workspace.');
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

 choices.set('starter',{key:'starter',name:'Game template',label:'Template',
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
   choices.set(key,{key,name,label,
    intent:folder==='games'?async()=>savedIntent(await directory.getDirectoryHandle(name)):null,
    read:()=>file('game.html'),snap:()=>file('snap.png')});
  }
 }
 if(epoch!==state.epoch)return;
 explorer.source={data,checkout:live?.checkout,bundled:!root};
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
 const picker=typeof window.showDirectoryPicker==='function';
 for(const row of controls.querySelectorAll('[data-slot]')){
  const slot=launchFolders?'root':row.dataset.slot,active=state[slot],saved=savedFolders[slot];
  row.querySelector('.folder-row strong').textContent=active?.name??saved?.name??'';
  row.querySelector('[data-action=pick]').classList.toggle('primary',!workspaceOpen()&&!active&&!saved);
  row.querySelector('[data-action=resume]').classList.toggle('primary',!workspaceOpen()&&!!saved&&!active);
  row.querySelector('[data-action=resume]').hidden=!!active||!saved;
  row.querySelector('[data-action=remove]').hidden=!active&&!saved||!!launchFolders&&launchProfile.showSetup&&!active;
  row.querySelector('[data-action=pick]').disabled=!picker;
  row.classList.toggle('connected',!!active);
 }
 $('live-source').hidden=!state.root;
 $('live-source').title=state.root?'Live templates · '+state.root.name+'/'+liveLocations.get(state.root).path:'';
 $('open-explorer').disabled=!canOpen();
 $('refresh').disabled=!workspaceOpen();
 if(!picker)$('connection-message').textContent='Open this page in desktop Chrome or Edge to connect local folders.';
}
function returnToSetup(message=''){
 resetStandaloneVisits();
 state.epoch++;
 cancelPendingDocument();
 if($('game-preview').open)$('game-preview').close();
 resetFaults();
 clearProjects();
 document.body.classList.add('needs-folder');
 $('setup-host').hidden=false;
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
 await refreshLibrary();
 if(epoch!==state.epoch)return;
 await openRoute();
 if(epoch!==state.epoch)return;
 if(!openAvailableReader())return returnToSetup($('notice').textContent||'The game template could not be opened.');
 document.body.classList.remove('needs-folder');
 showConnections();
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
    const source=await checkLiveFolder(handle,full);
    if(launchFolders){
     const workspace=await connectedWorkspace(handle);
     // Diagnostics holds the session handle. Resolving the same directory can return a new object.
     if(!full&&!await workspace.isSameEntry(state.workspace))throw new Error('The authoring workspace changed. Reconnect to continue.');
     if(state.root!==handle)continue;
     if(full)state.workspace=workspace;
    }
    if(state[slot]===handle&&explorer.source)explorer.source=source;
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
function showFolderPath(hint,relative,title){
 const path=pageFolder(new URL(relative+'/',location.href).href);
 if(!path)return;
 hint.title=title;
 hint.querySelector('bdi').textContent=path;
 const button=hint.querySelector('button');
 button.setAttribute('aria-label','Copy path · '+title);
 button.onclick=()=>copy(path);
 hint.hidden=false;
}
async function startStandalone(){
 resetStandaloneVisits();
 const hints=launchProfile?.hints;
 const hint=controls.querySelector('.path-hint');
 if(hints){
  const developer=hint.cloneNode(true);
  controls.querySelector('[data-slot=root] .folder-row').before(developer);
  showFolderPath(developer,hints.repository,'Game Studio folder');
  showFolderPath(hint,hints.workspace,'Workspace folder');
 }else if(launchFolders)showFolderPath(hint,launchFolders.repository,'Game Studio folder');
 else showFolderPath(hint,'.','Location of this Explorer page');
 if(launchProfile?.exit){
  $('connections').title='Disconnect and return to authoring setup';
  $('connections').setAttribute('aria-label',$('connections').title);
 }
 if(launchFolders){
  const section=controls.querySelector('[data-slot=workspace]');
  section.querySelector('p').innerHTML='Select the Game Studio folder containing <strong>GameStudio.sln</strong>.';
  $('developer-options').hidden=true;
 }
 for(const slot of Object.keys(savedFolders)){
  if(launchFolders&&slot==='workspace')continue;
  const handle=await preference('get',slot).catch(()=>null);
  savedFolders[slot]=handle;
  state[slot]=launchProfile?.showSetup?null:handle;
 }
 if(launchProfile?.showSetup)return returnToSetup();
 const issue=await validateConnections(true);
 if(issue||!canOpen())return returnToSetup(issue);
 try{await loadConnections();}
 catch(error){returnToSetup(error.message);}
}
async function disconnectFolders(){
 if(launchProfile?.exit)return launchProfile.exit();
 if(checking)await checking;
 launchProfile?.disconnected?.(state.root);
 state.workspace=savedFolders.workspace=null;
 state.root=savedFolders.root=null;
 returnToSetup();
 try{await preference('disconnect');}
 catch{$('connection-message').textContent='The browser could not forget these folders. They may reopen on reload.';}
}
$('connections').onclick=async()=>{
 const button=$('connections');
 button.disabled=true;
 try{await withFolderControls(disconnectFolders);}
 finally{
  button.disabled=false;
  if(!workspaceOpen())controls.querySelector('button.primary:not([hidden])')?.focus();
 }
};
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
 state[slot]=savedFolders[slot]=handle;
 if(launchFolders){
  state.workspace=workspace;
  launchProfile.connected();
 }
 try{await preference(handle?'put':'delete',slot,handle);}
 catch{toast(handle?'The browser could not save this choice. It applies to this session only.':
  'The browser could not forget this folder. It may reopen on reload.');}
 if(handle&&canOpen()&&(state.root||!$('developer-options').open))return openConnections();
 showConnections();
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
$('open-explorer').onclick=()=>withFolderControls(openConnections);
async function openConnections(){
 const issue=await validateConnections(true);
 if(issue||!canOpen())return returnToSetup(issue);
 try{await loadConnections();}
 catch(error){returnToSetup(error.message);}
}
