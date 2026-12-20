import assert from 'node:assert/strict';
import fs from 'node:fs';
import {test} from 'node:test';
import {execFileSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';

test('the repository HTML matches current Explorer and shared sources',()=>{
  execFileSync(process.execPath,[fileURLToPath(new URL('../build.mjs',import.meta.url)),'--check']);
});

test('standalone Explorer requires a folder and contains no starter or Agent snapshots',()=>{
  const html=fs.readFileSync(new URL('../../../StudioExplorer.html',import.meta.url),'utf8');
  const data=new URL('../../GameStudio.Content/Data/',import.meta.url);
  assert.match(html,/<body class="needs-folder">/);
  const starter=fs.readFileSync(new URL('Template/game-template.html',data));
  assert.ok(!html.includes(starter.toString('base64').slice(0,256)));
  const agent=new URL('Agent/',data);
  for(const name of fs.readdirSync(agent,{recursive:true}).filter(path=>path.endsWith('.txt'))){
    const text=fs.readFileSync(new URL(name.replaceAll('\\','/'),agent),'utf8').replace(/^\uFEFF/,'');
    for(const body of [text,text.replaceAll('\r\n','\n')]){
      const encoded=JSON.stringify(body).replaceAll('<','\\u003c');
      assert.ok(!html.includes(encoded),name);
    }
  }
});
