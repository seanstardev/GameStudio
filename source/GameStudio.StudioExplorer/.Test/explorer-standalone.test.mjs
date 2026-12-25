import vm from 'node:vm';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import {test} from 'node:test';
import {execFileSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';

test('the repository HTML matches current Explorer and shared sources',()=>{
  execFileSync(process.execPath,[fileURLToPath(new URL('../build.mjs',import.meta.url)),'--check']);
});

test('the assembled viewer script parses with all sections sharing the same scope',()=>{
 const html=fs.readFileSync(new URL('../StudioExplorer.html',import.meta.url),'utf8');
 new vm.Script(html.slice(html.indexOf('<script>')+8,html.lastIndexOf('</script>')));
});

test('offline data matches the current template and the hosted reference set',()=>{
 const html=fs.readFileSync(new URL('../StudioExplorer.html',import.meta.url),'utf8');
 const data=new URL('../../GameStudio.Content/Data/',import.meta.url);
 const files=JSON.parse(html.match(/^const bundledFiles=(.*);\r?$/m)[1]);
 const catalog=fs.readFileSync(new URL('../../GameStudio.App/Project/Explorer/ExplorerCatalog.cs',import.meta.url),'utf8');
 const names=[...catalog.matchAll(/^\s+"((?:Patch\/|Prompt\/|agent-reference)[^"]*\.txt)"/gm)].map(m=>'Agent/'+m[1]);
 assert.ok(names.length>0);
 assert.deepEqual(Object.keys(files).sort(),['Template/game-template.html',...names].sort());
 for(const [name,encoded] of Object.entries(files)){
  const expected=fs.readFileSync(new URL(name,data),'utf8').replaceAll('\r\n','\n');
  assert.equal(Buffer.from(encoded,'base64').toString(),expected,name);
 }
 assert.ok(!html.includes('id="tour"'));
});

const good={getFileHandle:async()=>({getFile:async()=>({size:20})})};
function folders(launchFolders=null){
 const script=fs.readFileSync(new URL('../connections.js',import.meta.url),'utf8');
 const state={epoch:1},explorer={};
 const entries=name=>({async *entries(){yield [name,{kind:'directory'}];}});
 const workspace={resource:{},games:entries('Working copy'),demos:entries('Installed demo'),logs:{}};
 const data={Agent:good};
 const content={getDirectoryHandle:async()=>data,'Defaults/Demos':entries('Published demo')};
 const root={...good,'source/GameStudio.Content':content,'source/GameStudio.Engine':{},'source/GameStudio.App':{}};
 const api=vm.runInNewContext(script.slice(0,script.indexOf('async function granted'))+
  '\n;({scanProjects,workspaceFolder,readyToOpen,checkLiveFolder})',{state,explorer,studioVersion:'0.1.0',launchFolders,bundledFiles:{'Agent/agent-reference.txt':''},referenceDocument:async()=>{},directoryAt:async(dir,path)=>path?dir[path]:dir,checkFormatter:async dir=>dir.problem,optionalFolder:async(dir,path)=>dir[path]||null});
 return {state,explorer,root,workspace,...api};
}

test('only a workspace can supply games and demos, including with live rules',async()=>{
 const {state,explorer,root,workspace,scanProjects,workspaceFolder,checkLiveFolder}=folders();
 await checkLiveFolder(root);
 assert.equal(await workspaceFolder({Workspace:workspace}),workspace);
 assert.equal(await workspaceFolder(workspace),workspace);
 const empty={games:{},resource:{},logs:{}};
 assert.equal(await workspaceFolder(empty),empty);
 await assert.rejects(workspaceFolder(root),/games/);
 await assert.rejects(workspaceFolder({logs:{}}),/games/);
 await assert.rejects(workspaceFolder({games:{},getFileHandle:async()=>{throw {name:'NotFoundError'};}}),/agents.xml/);
 for(const live of [false,true]){
  state.root=live?root:null;
  state.workspace=null;
  await assert.rejects(scanProjects(state.epoch),/workspace/);
  state.workspace=workspace;
  await scanProjects(state.epoch);
  assert.deepEqual([...explorer.choices.keys()],['starter','games/Working copy','demos/Installed demo']);
  assert.equal(explorer.source.bundled,!live);
  assert.equal(!!explorer.source.data,live);
  for(const choice of explorer.choices.values())assert.ok(!('data' in choice||'bundled' in choice));
 }
});

test('startup blocks a missing workspace and never silently replaces a remembered source',()=>{
 const {readyToOpen}=folders();
 for(const workspace of [false,true])for(const source of [false,true]){
  assert.equal(readyToOpen(workspace,source,false,false),workspace);
  assert.equal(readyToOpen(workspace,source,false,true),workspace&&source);
  assert.equal(readyToOpen(workspace,source,true,false),workspace&&source);
 }
});

test('developer source needs a solution, readable inputs and compatible formatter',async()=>{
 const {root,checkLiveFolder}=folders();
 const missing=async()=>{throw {name:'NotFoundError'};};
 await assert.rejects(checkLiveFolder({}),/Game Studio folder/);
 root.getFileHandle=missing;
 await assert.rejects(checkLiveFolder(root),/GameStudio.sln/);
 Object.assign(root,good);
 (await root['source/GameStudio.Content'].getDirectoryHandle('Data')).Agent={getFileHandle:missing};
 await assert.rejects(checkLiveFolder(root),/agent-reference/);
 (await root['source/GameStudio.Content'].getDirectoryHandle('Data')).Agent=good;
 root.problem='Formatter differs';
 await assert.rejects(checkLiveFolder(root),/Formatter differs/);
 root.problem='';
 await checkLiveFolder(root);
});

test('installed Data requires a matching release and source wins when both exist',async()=>{
 const {root,checkLiveFolder}=folders();
 let text='{"version":"0.1.0"}';
 const Data={Agent:good,getFileHandle:async()=>({getFile:async()=>({size:20,text:async()=>text})})};
 const installed={Data,problem:'No source code installed'};
 assert.equal((await checkLiveFolder(installed)).checkout,false);
 await assert.rejects(folders({}).checkLiveFolder(installed),/parent folder/);
 text='{"version":"0.2.0"}';
 await assert.rejects(checkLiveFolder(installed,false),/0.2.0/);
 assert.equal((await checkLiveFolder({...root,Data})).checkout,true);
 text='broken';
 await assert.rejects(checkLiveFolder(installed),/Invalid Data/);
 Data.getFileHandle=async()=>{throw {name:'NotFoundError'};};
 await assert.rejects(checkLiveFolder(installed),/version.json/);
});

test('standalone has one unplug action and a passive live template indicator',()=>{
 const html=fs.readFileSync(new URL('../explorer.html',import.meta.url),'utf8');
 assert.match(html,/<span [^>]*id="live-source"[^>]*role="img"/);
 assert.match(html,/<button [^>]*id="connections"[^>]*aria-label="Disconnect and forget folders"/);
 assert.doesNotMatch(html,/<dialog id="folders"/);
});

test('unplug deletes the saved folders together and skips storage in temporary sessions',async()=>{
 const html=fs.readFileSync(new URL('../explorer.html',import.meta.url),'utf8');
 const script=html.slice(html.indexOf('async function preference('),html.indexOf('async function directoryAt('));
 for(const [launchFolders,temporary,expected] of [[null,false,['root','workspace']],[{},false,['root']],[null,true,[]]]){
  const removed=[];
  let writes=0;
  const db={transaction(name,mode){
   writes++;
   assert.equal(mode,'readwrite');
   const tx={objectStore:()=>({delete:key=>removed.push(key)})};
   queueMicrotask(()=>tx.oncomplete());
   return tx;
  },close(){}};
  await vm.runInNewContext(script+";preference('disconnect')",{launchFolders,launchProfile:{temporary},database:async()=>db});
  assert.deepEqual(removed,expected);
  assert.equal(writes,temporary?0:1);
 }
});

test('setup stays visible until the current connection has opened the template',async()=>{
 const source=fs.readFileSync(new URL('../connections.js',import.meta.url),'utf8');
 const script=source.slice(source.indexOf('async function loadConnections'),source.indexOf('async function validateConnections'));
 for(const outcome of ['ready','stale','failed']){
  const state={epoch:0},events=[];
  const document={body:{classList:{remove:name=>events.push(name)}}};
  const openRoute=async()=>{
   await Promise.resolve();
   events.push('opened');
   if(outcome==='stale')state.epoch++;
  };
  await vm.runInNewContext(script+';loadConnections()',{
   state,document,openRoute,canOpen:()=>true,resetFaults(){},clearProjects(){},async scanProjects(){},
   async refreshLibrary(){},openAvailableReader:()=>outcome==='ready',showConnections(){},$:()=>({textContent:'Read failed'}),
   returnToSetup:message=>events.push(message)
  });
  const expected={ready:['opened','needs-folder'],stale:['opened'],failed:['opened','Read failed']};
  assert.deepEqual(events,expected[outcome]);
 }
});

test('authoring revalidation preserves the Diagnostics scan handle only for the same workspace',async()=>{
 const source=fs.readFileSync(new URL('../connections.js',import.meta.url),'utf8');
 const script=source.slice(source.indexOf('async function validateConnections'),source.indexOf('async function lostAccess'));
 const state={workspace:null,root:{}},savedFolders={...state};
 let directory=1;
 const validate=vm.runInNewContext(script+';validateConnections',{
  state,savedFolders,explorer:{},launchFolders:{},granted:async()=>true,requiredSource:()=>true,
  async checkLiveFolder(){},
  async connectedWorkspace(){return {directory,async isSameEntry(other){return this.directory===other.directory;}};}
 });
 assert.equal(await validate(true),'');
 const scanRoot=state.workspace;
 assert.ok(scanRoot);
 for(let i=0;i<3;i++){
  assert.equal(await validate(false),'');
  assert.equal(state.workspace,scanRoot);
 }
 directory++;
 assert.match(await validate(false),/workspace changed/);
 assert.equal(state.workspace,null);
 assert.equal(state.root,null);
});

test('loss of either regular folder keeps the other and requires an explicit recovery',async()=>{
 const source=fs.readFileSync(new URL('../connections.js',import.meta.url),'utf8');
 const script=source.slice(source.indexOf('async function validateConnections'),source.indexOf('async function lostAccess'));
 for(const lost of ['workspace','root']){
  const state={workspace:{name:'Workspace'},root:{name:'Studio'}};
  const savedFolders={...state},other=lost==='root'?'workspace':'root';
  const issue=await vm.runInNewContext(script+';validateConnections(false)',{
   state,explorer:{},savedFolders,launchFolders:null,requiredSource:()=>false,
   granted:async handle=>handle!==savedFolders[lost],
   async workspaceFolder(){},async checkLiveFolder(){}
  });
  assert.match(issue,/Read permission expired/);
  assert.match(issue,/Reconnect/);
  assert.equal(state[lost],null);
  assert.ok(savedFolders[lost]);
  assert.equal(state[other],savedFolders[other]);
  assert.equal(folders().readyToOpen(state.workspace,state.root,false,savedFolders.root),false);
 }
});

test('clearing a standalone workspace releases the current draft and closes the mobile menu',()=>{
 const source=fs.readFileSync(new URL('../projects.js',import.meta.url),'utf8');
 const script=source.slice(source.indexOf('function clearProjects()'),source.indexOf('function leaveProject()'))+
  source.slice(source.indexOf('function resetDraft()'),source.indexOf('function includesProject()'));
 const task={value:'Previous task'},format={value:'v4a'},draft=[{}],snapshotSamples=new Map([[1,{}]]);
 const controls={'example-task':task,'source-format':format,'draft-strip':{replaceChildren(){}},
  'project-picker':{hidePopover(){}},'snap-list':{hidePopover(){}}};
 let menu=true;
 const projectSnaps=new Map([['games/Example',{}]]);
 vm.runInNewContext(script+';clearProjects()',{
  projectSnaps,
  explorer:{choices:new Map(),version:1},documentReader:()=>({}),state:{},promptDrafts:new Map(),draft,snapshotSamples,
  $:id=>controls[id],exportSettings:{defaultFormat:'aider'},toggleMenu:value=>{menu=value;},
  leaveProject(){},renderNav(){},renderDocument(){},updateAreas(){}
 });
 assert.equal(task.value,'');
 assert.equal(format.value,'aider');
 assert.equal(menu,false);
 assert.equal(draft.length,0);
 assert.equal(snapshotSamples.size,0);
 assert.equal(projectSnaps.size,0);
});
