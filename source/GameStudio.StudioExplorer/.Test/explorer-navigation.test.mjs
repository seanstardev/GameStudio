import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import vm from 'node:vm';

const source=readFileSync(new URL('../navigation.js',import.meta.url),'utf8');
function fixture(hosted=true){
 const diagnosticReader={pages:new Map()};
 const referenceReader={pages:new Map(),tabs:[],pinned:new Set(),positions:new Map()};
 const document={addEventListener(){}};
 const buttons={'page-back':{},'page-forward':{},'page-menu':{hidePopover(){}},nav:document};
 const home={path:'@manifest',overview:true,title:'Overview'};
 const file={path:'game/a #%.js',title:'a #%.js',uid:'uid_file',section:'browse'};
 const explorer={hostLogs:hosted?new Map():null,active:{uid:'uid_game',label:'Games'},tabs:[home.path],pinned:new Set(),
  pages:new Map([[home.path,home],[file.path,file]])};
 const base='file:///StudioExplorer.html';
 const location={href:base,hash:''};
 const entries=[];
 const navigation={entries:()=>entries,get currentEntry(){return entries[cursor];}};
 let cursor=-1;
 const history={
  replaceState(state,_,hash=''){
   if(cursor<0)cursor=0;
   this.state=state;
   entries[cursor]={index:cursor,key:String(cursor),url:base+hash};
   location.hash=hash;
  },
  pushState(...args){entries.splice(++cursor);this.replaceState(...args);},
  go(step){cursor+=step;location.hash=entries[cursor].url.slice(base.length);}
 };
 const sessionStorage=new Map();
 sessionStorage.getItem=sessionStorage.get;
 sessionStorage.setItem=sessionStorage.set;
 const api=vm.runInNewContext(source+
  ';({forgetTabVisits,currentVisit,resetStandaloneVisits,recordVisit,travel,parsePageHash,resolvePage,updateHistoryButtons,savePins,restorePins,matchesProject})',{
   diagnosticReader,CAPTURED_PATH:'@captured-faults',document,explorer,history,location,sessionStorage,URL,URLSearchParams,window:{navigation,addEventListener(){}},
   $:key=>buttons[key],referenceReader,currentReader:()=>explorer,readerOpen:()=>true,isCapturedPage:()=>false
  });
 return {...api,diagnosticReader,explorer,referenceReader,location,entries,sessionStorage,home,file,back:buttons['page-back'],forward:buttons['page-forward']};
}

test('browser entries own tab visits, repeats, traversal and branching',()=>{
 const ui=fixture();
 ui.recordVisit(ui.home);
 assert.ok(ui.back.disabled);
 ui.recordVisit(ui.file);
 ui.recordVisit(ui.home);
 ui.recordVisit(ui.home);
 assert.equal(ui.entries.length,3);
 assert.equal(ui.back.title,'Back to a #%.js');
 ui.travel(-1);
 assert.equal(ui.location.hash,ui.entries[1].url.split('html')[1]);
 ui.updateHistoryButtons();
 assert.equal(ui.forward.title,'Forward to Overview');
 ui.travel(1);
 ui.travel(-1);
 ui.recordVisit(ui.file,{anchor:{line:45}});
 assert.ok(ui.forward.disabled);
 assert.equal(ui.entries.length,3);
 assert.equal(ui.parsePageHash(ui.location.hash).line,'45');
});

test('links survive renames and reject a replacement at the original path',()=>{
 const ui=fixture();
 ui.recordVisit(ui.file,{anchor:{heading:'one & two'}});
 const route=ui.parsePageHash(ui.location.hash);
 assert.equal(route.path,ui.file.path);
 assert.equal(route.heading,'one & two');
 assert.ok(ui.matchesProject(route));
 assert.ok(!ui.matchesProject({...route,uid:'uid_other'}));
 assert.ok(!ui.matchesProject({...route,scope:'demos'}));
 ui.explorer.pages.set(route.path,{...ui.file,uid:'uid_new'});
 assert.equal(ui.resolvePage(route),undefined);
 ui.explorer.pages.set('moved.js',{...ui.file,path:'moved.js'});
 assert.equal(ui.resolvePage(route).path,'moved.js');
 assert.equal(ui.parsePageHash('#games/uid_game/source/%zz'),null);
});

test('session pins use game and file identity, independently of the URL',()=>{
 const ui=fixture();
 ui.explorer.tabs.push(ui.file.path);
 ui.explorer.pinned.add(ui.file.path);
 ui.savePins();
 ui.explorer.tabs.pop();
 ui.explorer.pinned.clear();
 ui.explorer.active.uid='uid_elsewhere';
 ui.restorePins();
 assert.equal(ui.explorer.tabs.length,1);
 ui.explorer.active.uid='uid_game';
 ui.restorePins();
 assert.ok(ui.explorer.pinned.has(ui.file.path));
 assert.equal(ui.entries.length,0);
});

test('standalone keeps the launch URL clean and forgets visits and pins on reset',()=>{
 const ui=fixture(false);
 ui.recordVisit(ui.home);
 ui.recordVisit(ui.file,{anchor:{line:20}});
 assert.equal(ui.entries.length,2);
 assert.ok(ui.entries.every(entry=>entry.url===ui.location.href));
 assert.equal(ui.parsePageHash(ui.currentVisit()).line,'20');
 assert.equal(ui.back.title,'Back to Overview');
 ui.travel(-1);
 assert.ok(ui.parsePageHash(ui.currentVisit()).overview);
 ui.travel(1);
 ui.explorer.tabs.push(ui.file.path);
 ui.explorer.pinned.add(ui.file.path);
 ui.savePins();
 ui.explorer.pinned.clear();
 ui.explorer.tabs.pop();
 ui.restorePins();
 assert.ok(ui.explorer.pinned.has(ui.file.path));
 assert.equal(ui.sessionStorage.size,0);
 ui.resetStandaloneVisits();
 ui.explorer.pinned.clear();
 ui.explorer.tabs.pop();
 ui.restorePins();
 assert.equal(ui.explorer.pinned.size,0);
 assert.equal(ui.currentVisit(),'');
 ui.recordVisit(ui.home);
 assert.ok(ui.back.disabled);
});

test('Reference guide and Project Overview have distinct browser visits',()=>{
 for(const hosted of [true,false]){
  const ui=fixture(hosted);
  const reference={path:'@reference/overview',title:'Reference guide',section:'reference',overview:true};
  ui.referenceReader.pages.set(reference.path,reference);
  ui.recordVisit(ui.home);
  ui.recordVisit(reference);
  ui.recordVisit(ui.file);
  ui.travel(-1);
  assert.equal(ui.resolvePage(ui.parsePageHash(ui.currentVisit())),reference);
  ui.travel(-1);
  assert.equal(ui.resolvePage(ui.parsePageHash(ui.currentVisit())),ui.home);
 }
});

test('Reference visits and pins resolve without a game, including after switching games',()=>{
 for(const hosted of [true,false]){
  const ui=fixture(hosted),reader=ui.referenceReader;
  const doc={path:'@reference/Patch/v4a.txt',title:'V4A',section:'reference'};
  reader.pages.set(doc.path,doc);
  reader.tabs.push(doc.path);
  reader.pinned.add(doc.path);
  ui.savePins(reader);
  ui.recordVisit(doc,{anchor:{heading:'Complete example'}});
  const visit=ui.currentVisit();
  assert.equal(visit,'#reference/Patch/v4a.txt?heading=Complete+example');
  assert.equal(ui.location.hash,hosted?visit:'');
  for(const game of [{uid:'uid_other',label:'Demos'},null]){
   ui.explorer.active=game;
   reader.tabs.length=0;reader.pinned.clear();
   ui.restorePins(reader);
   assert.deepEqual(reader.tabs,[doc.path]);
   assert.ok(reader.pinned.has(doc.path));
   const route=ui.parsePageHash(visit);
   assert.equal(route.heading,'Complete example');
   assert.equal(ui.resolvePage(route),doc);
   assert.equal(ui.matchesProject(route),false);
   ui.recordVisit(doc);
   assert.equal(ui.currentVisit(),'#reference/Patch/v4a.txt');
  }
  assert.equal(ui.parsePageHash('#reference/%zz'),null);
  assert.equal(ui.explorer.pinned.size,0);
 }
});

test('fault steps replace one visit and closed faults are skipped in either direction',()=>{
 const ui=fixture(false);
 const fault=name=>({capturedFault:true,name,path:'@captured/'+name,title:name});
 const a=fault('log-rejected-a.txt'),b=fault('log-rejected-b.txt');
 for(const item of [a,b])ui.diagnosticReader.pages.set(item.path,item);
 ui.recordVisit(ui.home);
 ui.recordVisit(a);
 ui.recordVisit(b,{replace:true});
 assert.equal(ui.entries.length,2);
 assert.equal(ui.resolvePage(ui.parsePageHash(ui.currentVisit())),b);
 ui.recordVisit(ui.file);
 ui.forgetTabVisits(b);
 ui.travel(-1);
 assert.equal(ui.currentVisit(),'#games/uid_game/overview');
 ui.travel(1);
 assert.equal(ui.parsePageHash(ui.currentVisit()).id,ui.file.uid);
 ui.recordVisit(b);
 ui.travel(-1);
 ui.updateHistoryButtons();
 assert.equal(ui.forward.title,'Forward to '+b.title);
});

test('Project and Prompt each retain a preview, home tab and recent selection',()=>{
 const code=readFileSync(new URL('../projects.js',import.meta.url),'utf8');
 const explorer={tabs:[],pages:new Map(),pinned:new Set(),recent:[]};
 const api=vm.runInNewContext(code.slice(code.indexOf('function sectionTabs('),code.indexOf('function openReference('))+
  ';({activateTab,showSection})',{explorer,openPage:path=>{explorer.selected=path;}});
 function visit(path,section='browse'){
  const page={path,section,overview:path==='overview'};
  explorer.pages.set(path,page);
  api.activateTab(explorer,page);
 }
 visit('overview');
 visit('a');
 visit('@request/01-chat.md','request');
 visit('instruction','request');
 visit('b');
 explorer.pinned.add('c');
 visit('c');
 visit('b');
 assert.deepEqual([...explorer.tabs],['overview','@request/01-chat.md','instruction','b','c']);
 api.showSection('request');
 assert.equal(explorer.selected,'instruction');
 api.showSection('browse');
 assert.equal(explorer.selected,'b');
});

test('only Project Overview resists close and the final section tab returns there',()=>{
 const code=readFileSync(new URL('../projects.js',import.meta.url),'utf8');
 const home={path:'@manifest',section:'browse',overview:true};
 const explorer={tabs:[home.path]};
 const state={selected:home.path};
 let reader=explorer;
 const close=vm.runInNewContext(code.slice(code.indexOf('function closeTab('),code.indexOf('function renderTabs('))+
  ';closeTab',{explorer,state,currentReader:()=>reader,projectView:()=>true,savePins(){},forgetTabVisits(){},
   sectionTabs:r=>r.tabs,openPage(path,keep,after,options){assert.equal(options.replace,true);state.selected=path;}});
 close(explorer,home);
 assert.deepEqual(explorer.tabs,[home.path]);
 for(const file of [{path:'@reference/overview',section:'reference',overview:true},
  {path:'@request/01-chat.md',section:'request'},{path:'@captured-faults',section:'diagnostics',capturedIndex:true}]){
  state.selected=file.path;
  reader={tabs:[file.path],recent:[file.path],last:file.path,pinned:new Set(),positions:new Map()};
  close(reader,file);
  assert.equal(reader.tabs.length,0);
  assert.equal(state.selected,home.path);
 }
});
