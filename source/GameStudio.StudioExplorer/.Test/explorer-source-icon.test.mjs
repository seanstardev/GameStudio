import assert from 'node:assert/strict';
import {test} from 'node:test';
import {faultPathIcon,fenceFormat,sourceIcon} from '../source-icon.mjs';

test('fault paths use known extensions without consulting a project',()=>{
 assert.equal(faultPathIcon('host/sector-zero.JS'),'javascript-icon');
 assert.equal(faultPathIcon('game.mjs'),'javascript-icon');
 assert.equal(faultPathIcon('data/world.json'),'json-icon');
 assert.equal(faultPathIcon('agents_docs/README.md'),'book');
 assert.equal(faultPathIcon('scripts.js/unknown'),'text-file');
});

test('source icons require the extension and both type declarations to agree',()=>{
 for(const [suffix,type,icon] of [
  ['js','text/javascript','javascript-icon'],['mjs','text/javascript','javascript-icon'],
  ['css','text/css','stylesheet-icon'],['html','text/html','code'],
  ['json','application/json','json-icon'],['md','text/markdown','book'],['svg','image/svg+xml','landscape']
 ]){
  const path='game/nested/main.'+suffix.toUpperCase();
  assert.equal(sourceIcon(path,type,type),icon);
  assert.equal(sourceIcon(path,type,'text/plain'),'source-braces');
  assert.equal(sourceIcon(path,undefined,type),'source-braces');
  assert.equal(sourceIcon(path,type,undefined),'source-braces');
  assert.equal(sourceIcon(path+'.txt',type,type),'source-braces');
 }
 assert.equal(sourceIcon('Notes.TXT','text/plain','text/plain'),'text-file');
 assert.equal(sourceIcon('Notes.txt','text/plain','text/markdown'),'source-braces');
 assert.equal(sourceIcon('project-manifest.json','application/json','application/json'),'json-icon');
 assert.equal(sourceIcon('project-manifest.json','text/javascript','application/json'),'source-braces');
 assert.equal(sourceIcon('data/project-manifest.json','application/json','application/json'),'json-icon');
 assert.equal(sourceIcon('game.js/file','text/javascript','text/javascript'),'source-braces');
});

test('prompt blocks distinguish the source file from its encoded representation',()=>{
 for(const [path,type,label,language] of [
  ['app.mjs','text/javascript','JavaScript','mjs'],['main.js','text/javascript','JavaScript','js'],
  ['game.css','text/css','CSS','css'],['menu.html','text/html','HTML','html'],
  ['project-manifest.json','application/json','JSON','json'],
  ['data.json','application/json','JSON','json'],['art.svg','image/svg+xml','SVG','svg'],
  ['README.md','text/markdown','Markdown','text'],['Notes.txt','text/plain','Text','text']
 ]){
  const icon=sourceIcon(path,type,type),doc={path,mediaType:type,icon};
  assert.deepEqual(fenceFormat('text',doc),{icon,label,language,markdown:type==='text/markdown'});
  assert.deepEqual(fenceFormat('json',doc),{icon,label:label+' · JSON array',language:'json',markdown:false});
 }
 assert.equal(fenceFormat('text',{path:'README.md',mediaType:'text/markdown',icon:'different-artwork'}).markdown,true);
 assert.equal(fenceFormat('text',{path:'Notes.txt',mediaType:'text/plain',icon:'book'}).markdown,false);
 assert.equal(fenceFormat('text',{path:'test.js',mediaType:'text/plain',icon:'source-braces'}).language,'text');
 assert.equal(fenceFormat('python').language,'python');
});
