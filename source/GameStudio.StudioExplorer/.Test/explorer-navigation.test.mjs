import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import vm from 'node:vm';

const source=readFileSync(new URL('../navigation.js',import.meta.url),'utf8');
function fixture(){
 const document={addEventListener(){}};
 const buttons={'page-back':{},'page-forward':{},'page-menu':{hidePopover(){}},nav:document};
 const home={path:'@manifest',overview:true,title:'Overview'};
 const file={path:'game/a #%.js',title:'a #%.js',uid:'uid_file',section:'browse'};
 const explorer={active:{uid:'uid_game',label:'Games'},tabs:[home.path],pinned:new Set(),
  pages:new Map([[home.path,home],[file.path,file]])};
 const base='file:///StudioExplorer.html';
 const location={href:base,hash:''};
 const entries=[];
 const navigation={entries:()=>entries,get currentEntry(){return entries[cursor];}};
 let cursor=-1;
 const history={
  replaceState(state,_,hash){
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
  ';({recordVisit,travel,parsePageHash,resolvePage,updateHistoryButtons,savePins,restorePins,matchesProject})',{
   freshSession:false,launchFolders:null,document,explorer,history,location,sessionStorage,URL,URLSearchParams,window:{navigation,addEventListener(){}},
   $:key=>buttons[key],projectView:()=>true,isCapturedPage:()=>false
  });
 return {...api,explorer,location,entries,home,file,back:buttons['page-back'],forward:buttons['page-forward']};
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
