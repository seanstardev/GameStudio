import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import {runInNewContext} from 'node:vm';

const read=path=>readFileSync(new URL(path,import.meta.url),'utf8');
const html=read('../explorer.html'),projects=read('../projects.js');
const helpers=projects.slice(projects.indexOf('const aiderPaths='),projects.indexOf('function renderAiderTabs'));
const colours=html.slice(html.indexOf('const COLOURS='),html.indexOf('function markedText'));
const {assembleAiderPages,highlightPlan,patchColours}=runInNewContext(helpers+colours+
 '\n({assembleAiderPages,highlightPlan,patchColours})',{state:{colourKey:true},sizeOf:Buffer.byteLength});

function referencePages(){
 return new Map(['aider-common','aider','aider-explicit','v4a'].map(name=>{
  const path='Patch/'+name+'.txt';
  return ['@reference/'+path,{path:'@reference/'+path,section:'reference',text:read('../../GameStudio.Content/Data/Agent/'+path)}];
 }));
}

test('Reference assembles two complete documents and independently highlights shared rules',()=>{
 const pages=referencePages();
 const [shared,literal,explicit,v4a]=pages.values();
 assembleAiderPages(pages);
 assert.equal(pages.size,3);
 assert.equal(pages.get(v4a.path),v4a);
 assert.ok(!pages.has(shared.path));
 for(const source of [literal,explicit]){
  const file=pages.get(source.path);
  assert.equal(file.text,shared.text.replace('{{AIDER_ENCODING}}',()=>source.text));
  assert.equal(file.size,Buffer.byteLength(file.text));
  const start=file.text.indexOf(source.text);
  const {mask,used}=highlightPlan(file);
  assert.ok(used.has('shared')&&used.has('task')&&used.has('format'));
  assert.equal(mask.slice(0,start),'6'.repeat(start));
  assert.ok(!mask.slice(start).includes('6'));
  assert.equal(mask[file.text.indexOf('{{DIFF_ID}}')],'5');
  patchColours.delete('shared');
  assert.equal(highlightPlan(file).mask.slice(0,start),'0'.repeat(start));
  patchColours.add('shared');
 }
});

test('Patch template highlighting starts off and leaves nested task markers independent',()=>{
 const pages=referencePages();
 assembleAiderPages(pages);
 for(const file of pages.values()){
  const start=file.aider?.start??0;
  assert.equal(highlightPlan(file).mask[start],'0');
  const id=file.text.indexOf('{{DIFF_ID}}');
  assert.ok(id>start);
  for(const format of [false,true])for(const task of [true,false]){
   patchColours[format?'add':'delete']('format');
   patchColours[task?'add':'delete']('task');
   const {mask,used}=highlightPlan(file);
   assert.ok(used.has('format')&&used.has('task'));
   assert.equal(mask.slice(0,start),'6'.repeat(start));
   assert.equal(mask[start],format?'2':'0');
   assert.equal(mask[id-1],format?'2':'0');
   assert.equal(mask.slice(id,id+11),(task?'5':'0').repeat(11));
   assert.equal(mask[id+11],format?'2':'0');
  }
  patchColours.delete('format');
  patchColours.add('task');
 }
});

test('Reference preserves individual files for incomplete or ambiguous Aider templates',()=>{
 for(const text of ['No insertion point','{{AIDER_ENCODING}}{{AIDER_ENCODING}}',null]){
  const pages=referencePages();
  if(text)pages.get('@reference/Patch/aider-common.txt').text=text;
  else pages.delete('@reference/Patch/aider.txt');
  const originals=Array.from(pages);
  assembleAiderPages(pages);
  assert.deepEqual(Array.from(pages),originals);
 }
});

test('Reference marks only the keys and leaves Prompt boilerplate off by default',()=>{
 const file={section:'reference',path:'@reference/Prompt/project-prompt.txt'};
 for(const [key,kind] of Object.entries({DIFF_ID:'task',USER_GAME_BRIEF:'task',PROJECT_SOURCE_NAME:'project',
  AIDER_ENCODING:'format',RESOURCE_INVENTORY:'resource','#SCREENSHOT':'screenshot'})){
  const {mask,used}=highlightPlan({...file,text:'a{{'+key+'}}b'});
  assert.deepEqual([...used],[kind]);
  assert.match(mask,/^0[1-5]+0$/);
 }
 assert.equal(highlightPlan({section:'request',base:'project',ranges:[],text:'abc'}).mask,'000');
});

test('Read preserves literal V4A delimiters alongside Markdown emphasis',()=>{
 const inline=runInNewContext(html.slice(html.indexOf('function inline('),html.indexOf('function emptyFile('))+
  ';inline',{markedText:text=>text});
 const document=referencePages().get('@reference/Patch/v4a.txt');
 for(const line of document.text.split('\n').filter(line=>line.includes('***')))assert.equal(inline(line),line);
 assert.equal(inline('**Header** *** Begin Patch *literal* *** End Patch'),
  '<strong>Header</strong> *** Begin Patch <em>literal</em> *** End Patch');
});

test('Returning to a later sibling reopens its ancestors and leaves unrelated folders closed',()=>{
 const details=[],headings=[];
 const element=(tag,style,title)=>{
  const node={dataset:{},append(){},setAttribute(){},insertAdjacentHTML(){}};
  if(tag==='details')details.push(node);
  if(tag==='h3')headings.push(title);
  return node;
 };
 const closed=['/Extra','/Extra/examples','/Other'].map(path=>({dataset:{path}}));
 const nav={...element(),querySelectorAll:()=>closed,replaceChildren(){},childElementCount:2};
 const classify=runInNewContext(html.slice(html.indexOf('function classification('),html.indexOf('function titleFromPath('))+';classification',{titleFromPath:path=>path});
 const pages=['Extra/examples/a.txt','Extra/examples/b.txt','Prompt/task.txt','Patch/v4a.txt','agent-reference.txt','Other/file.txt'].map(path=>({
  section:'reference',path:'@reference/'+path,...classify(path)
 }));
 const source=projects.slice(projects.indexOf('function renderProjectNav()'),projects.indexOf('// Display the saved HTML'));
 runInNewContext(source+';renderProjectNav()',{
   $:id=>id==='nav'?nav:{value:''},explorer:{section:'reference'},currentReader:()=>({pages}),state:{selected:pages[1].path},
   element,icon:()=>'',markStudioFile(){},fileStats:()=>'',number:String
  });
 const folders=new Map(details.map(node=>[node.dataset.path,node]));
 assert.equal(folders.get('/Extra').open,true);
 assert.equal(folders.get('/Extra/examples').open,true);
 assert.deepEqual(headings,['Request templates','Patch templates','Documentation']);
 assert.equal(folders.has('/Patch'),false);
 assert.equal(folders.has('/Prompt'),false);
 assert.equal(folders.get('/Other').open,false);
});

test('Reference refresh and teardown use independent documents, pins and positions',async()=>{
 const model=projects.slice(projects.indexOf('function documentReader()'),projects.indexOf('const sizeOf='));
 const checks=read('../checks.js');
 let text='original',reads=0;
 const api=runInNewContext(model+helpers+
  checks.slice(checks.indexOf('function sameReferences('),checks.indexOf('async function readInputs('))+
  ';({refreshLibrary,referenceReader,explorer,studioLibrary,documentReader})',{
   async readReferenceFiles(){reads++;return [{path:'agent-reference.txt',text}];},
   pruneTabs(){},restorePins(){},updateAreas(){},notice(){},isCapturedPage:()=>false
  });
 const {referenceReader:reader,explorer}=api;
 const path='@reference/agent-reference.txt';
 await api.refreshLibrary();
 assert.equal(explorer.active,null);
 assert.equal(reader.pages.get(path).text,'original');
 assert.ok(!explorer.pages.has(path));
 reader.pinned.add(path);
 reader.positions.set(path,{top:80});
 explorer.active={read(){throw Error('Reference must never read a game')}};
 text='replaced';
 await api.refreshLibrary();
 assert.equal(reader.pages.get(path).text,text);
 assert.equal(api.studioLibrary.files[0].text,text);
 assert.equal(reader.positions.get(path).top,80);
 assert.ok(reader.pinned.has(path));
 assert.equal(explorer.pinned.size,0);
 assert.equal(api.documentReader().positions.size,0);
 assert.equal(reads,4);
});
