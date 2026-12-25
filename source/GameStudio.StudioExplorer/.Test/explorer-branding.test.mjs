import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import {runInNewContext} from 'node:vm';

const read=path=>readFileSync(new URL(path,import.meta.url),'utf8').replaceAll('\r\n','\n');
test('Icon artwork stays centred at the same scale regardless of source padding',()=>{
 const html=read('../explorer.html');
 const fit=runInNewContext(html.slice(html.indexOf('function fitIcon('),html.indexOf('function fitInlineIcon('))+'\nfitIcon');
 for(const [x,y,width,height] of [[3,3,18,18],[0.94,1.22,19.56,21.34],[6,9,12,6],[2,4,20,16]]){
  const path={style:{},getAttribute:()=>null};
  const svg={localName:'symbol',firstElementChild:path,setAttribute(key,value){this[key]=value;}};
  fit(svg,{x,y,width,height});
  const [left,top,w,h]=svg.viewBox.split(' ').map(Number);
  assert.equal(w,h);
  assert.ok(Math.abs((x+width/2-left)/w-.5)<1e-6);
  assert.ok(Math.abs((y+height/2-top)/h-.5)<1e-6);
  assert.ok(Math.abs(Math.max(width,height)/w-.75)<1e-6);
 }
});

test('Explorer embeds its own monogram with the Studio disc and theme colours',()=>{
 const page=read('../../../StudioExplorer.html');
 const logo=read('../../GameStudio.App/Assets/studio-explorer.svg').trim();
 const studio=read('../../GameStudio.App/Assets/game-studio.svg');
 assert.ok(page.includes(logo));
 assert.ok(page.includes('<title>GS - Studio Explorer</title>'));
 assert.deepEqual([...page.match(/<nav class="area-rail"[^>]*>([\s\S]*?)<\/nav>/)[1].matchAll(/<button id="([^"]+)"/g)].map(m=>m[1]),
  ['area-project','request','reference','diagnostics']);
 for(const letter of ['s','e'])assert.ok(logo.includes('id="letter-'+letter+'"'));
 for(const id of ['disc','monogram']){
  const tag=studio.match(new RegExp('<[^>]+id="'+id+'"[^>]*>'))[0];
  assert.ok(logo.includes(tag));
  const tint=tag.match(/data-theme-fill="([^"]+)"/)[1];
  assert.ok(page.includes('--se-'+id+':'+tint));
 }
});

test('patch formats use the shared File Diff artwork with its notice',()=>{
 const page=read('../../../StudioExplorer.html');
 const artwork=JSON.parse(read('../../GameStudio.Content/Build/artwork.json'));
 const notice=read('../../GameStudio.Content/Build/Lucide-LICENSE.txt');
 assert.ok(page.includes(notice));
 assert.ok(page.includes('<symbol id="file-diff" viewBox="0 0 24 24"><path d="'+artwork.icons.FileDiff+'"/></symbol>'));
 assert.match(page,/id="sim-format".*href="#file-diff"/);
 assert.ok(!page.includes('</svg>Patch format</span>'));
 assert.ok(page.includes('id="source-format" aria-label="Patch format"'));
 assert.ok(page.includes("kind:'Format guide',icon:'file-diff'"));
});

test('scenario uses the shared runner and keeps an accessible name',()=>{
 const page=read('../../../StudioExplorer.html');
 const artwork=JSON.parse(read('../../GameStudio.Content/Build/artwork.json'));
 assert.ok(page.includes('<symbol id="runner" viewBox="0 0 24 24"><path d="'+artwork.icons.Runner+'"/></symbol>'));
 assert.match(page,/<label title="Scenario">.*href="#runner".*id="scenario-kind" aria-label="Scenario"/);
});
