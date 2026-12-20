import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import vm from 'node:vm';
import {workerSource} from '../../GameStudio.Content/Build/Highlighting/worker-source.mjs';

function highlights(language,text){
 let runs;
 const self={postMessage:batch=>{[runs]=batch;}};
 vm.runInNewContext(workerSource,{self});
 self.onmessage({data:[{language,text}]});
 const colours=['','key','string','number','comment','property'];
 let previous=0;
 const tokens=[];
 for(let i=0;i<runs.length;i+=3){
  const [start,end,style]=runs.subarray(i,i+3);
  assert.ok(start>=previous&&end>start&&end<=text.length);
  tokens.push([text.slice(start,end),colours[style]]);
  previous=end;
 }
 return tokens;
}
function expect(tokens,word,style){
 assert.ok(tokens.some(([text,kind])=>text===word&&kind===style),'Expected '+word+' as '+style);
}

test('mixed resource HTML keeps script, CSS, SVG and attributes distinct',()=>{
 const tokens=highlights('html','<!doctype html><style>#game {width:32px;color:#fff}</style>'+
  '<svg viewBox="0 0 32 32"><path d="M1 1"/></svg><script type="module">'+
  'const status = "ready"; throw new Error("never executed");</script>');
 for(const [text,kind] of [['#game','key'],['width','property'],['32','number'],['#fff','number'],
  ['svg','key'],['viewBox','property'],['path','key'],['const','key'],['"ready"','string']])expect(tokens,text,kind);
});
test('modules retain multiline context, emoji offsets and templates',()=>{
 const code='/* \u{1f3dd}\r\nconst */\nexport const rx=/x+/g; let value=\u0060a\\n$\u007b33}\u0060;';
 const tokens=highlights('mjs',code);
 expect(tokens,'/* \u{1f3dd}\r\nconst */','comment');
 expect(tokens,'export','key');
 expect(tokens,'33','number');
 assert.equal(tokens.filter(([word])=>word==='const').length,1);
});
test('JSON keys, standalone SVG, empty input and unknown languages',()=>{
 expect(highlights('json','{"version":42}'),'"version"','property');
 expect(highlights('svg','<svg><circle r="12"/></svg>'),'circle','key');
 assert.deepEqual(highlights('css',''),[]);
 assert.deepEqual(highlights('constructor','const key = 2'),[]);
});
test('the generated offline viewer includes the pinned worker and notice',()=>{
 const html=readFileSync(new URL('../../../StudioExplorer.html',import.meta.url),'utf8');
 const encoded=html.match(/const syntaxWorkerSource=(.*);/)[1];
 assert.equal(JSON.parse(encoded),workerSource);
 assert.match(workerSource,/Copyright \(c\) 2012 Lea Verou/);
});

// Only explicitly supplied local files are inspected. No workspace content is committed.
for(const [i,path] of process.argv.slice(2).entries()){
 test('local mixed HTML resource '+(i+1),()=>{
  const source=readFileSync(path,'utf8');
  const tokens=highlights('html',source);
  expect(tokens,'script','key');
  expect(tokens,'style','key');
  assert.ok(tokens.some(([word,style])=>/^(const|let|function|var)$/.test(word)&&style==='key'));
  assert.ok(tokens.some(([word,style])=>/^(color|margin|display|position|background|width)$/.test(word)&&style==='property'));
 });
}
