import vm from 'node:vm';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import {test} from 'node:test';
import {execFileSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';

test('the repository HTML matches current Explorer and shared sources',()=>{
  execFileSync(process.execPath,[fileURLToPath(new URL('../build.mjs',import.meta.url)),'--check']);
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
  for(const choice of explorer.choices.values()){
   assert.equal(choice.bundled,!live);
   assert.equal(!!choice.data,live);
  }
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
