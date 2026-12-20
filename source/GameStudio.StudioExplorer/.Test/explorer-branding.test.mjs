import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';

const read=path=>readFileSync(new URL(path,import.meta.url),'utf8').replaceAll('\r\n','\n');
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
