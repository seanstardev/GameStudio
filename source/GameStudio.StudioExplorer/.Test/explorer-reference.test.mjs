import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import {runInNewContext} from 'node:vm';

const read=path=>readFileSync(new URL(path,import.meta.url),'utf8');
const html=read('../explorer.html'),projects=read('../projects.js');
const helpers=projects.slice(projects.indexOf('const encodingKey='),projects.indexOf('let compareAider'));
const colours=html.slice(html.indexOf('const COLOURS='),html.indexOf('function markedText'));
const {aiderFamily,aiderExample,highlightPlan}=runInNewContext(helpers+colours+
 '\n({aiderFamily,aiderExample,highlightPlan})',{state:{colourKey:true}});

test('Reference groups only a complete Aider family with an insertion point',()=>{
 const pages=new Map(['aider-common','aider','aider-explicit','v4a'].map(name=>{
  const path='Patch/'+name+'.txt';
  return ['@reference/'+path,{section:'reference',text:read('../../GameStudio.Content/Data/Agent/'+path)}];
 }));
 const [shared,literal,explicit]=aiderFamily(pages);
 assert.match(aiderExample(literal),/<<<<<<< SEARCH\s+export function/);
 assert.match(aiderExample(explicit),/<<<<<<< SEARCH\s+\[/);
 shared.text='No insertion point';
 assert.equal(aiderFamily(pages),null);
 shared.text='{{AIDER_ENCODING}}';
 pages.delete('@reference/Patch/aider.txt');
 assert.equal(aiderFamily(pages),null);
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
