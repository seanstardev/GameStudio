import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import {fileURLToPath} from 'node:url';

test('persistence fixture directory setup stays inside root artifacts/check',()=>{
 const source=fs.readFileSync(new URL('./persistence-browser.mjs',import.meta.url),'utf8');
 const setup=source.split('\n').find(line=>line.startsWith('for(const dir of ')&&line.includes('fs.mkdirSync'));
 assert.ok(setup,'The actual directory initializer must be exercised.');
 const root=path.resolve('fixture-root'),created=[];
 vm.runInNewContext(setup,{root,path,fs:{mkdirSync:(name,options)=>{assert.equal(options.recursive,true);created.push(name);}}});
 assert.equal(created.length,3);
 for(const name of created){
  const relative=path.relative(path.join(root,'artifacts/check'),name);
  assert.ok(!relative.startsWith('..')&&!path.isAbsolute(relative),name);
 }
 assert.ok(created.includes(path.join(root,'artifacts/check/authoring-risk')));
 assert.ok(created.includes(path.join(root,'artifacts/check/embedded-authoring')));
 assert.doesNotMatch(source,/avalonia\/artifacts|artifacts\/App\//);
});

test('volume screenshot producer and raster reader share the canonical root output',()=>{
 const producer=fs.readFileSync(new URL('./volume-bars-browser.mjs',import.meta.url),'utf8');
 const reader=fs.readFileSync(new URL('./volume-bars-raster.py',import.meta.url),'utf8');
 const producerPath=producer.match(/const output=path.join\(root,'([^']+)'\)/)[1];
 const readerMatch=reader.match(/folder = Path\(__file__\).resolve\(\).parents\[(\d+)\] \/ "([^"]+)"/);
 assert.ok(readerMatch);assert.equal(readerMatch[2],producerPath);
 let parent=fileURLToPath(new URL('./volume-bars-raster.py',import.meta.url));
 for(let i=0;i<=Number(readerMatch[1]);i++)parent=path.dirname(parent);
 const root=fileURLToPath(new URL('../../../../../',import.meta.url));
 assert.equal(path.resolve(parent,readerMatch[2]),path.resolve(root,'artifacts/check/volume-bars'));
 assert.doesNotMatch(producer+reader,/avalonia\/artifacts/);
});
