// Frozen JS diagnostic oracle; production V4A validation/feedback is native Engine.
// Private browser replay of the built shell modules; no provider or live game access.
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {fileURLToPath} from 'node:url';
import {openBrowser} from './browser-session.mjs';
const root=fileURLToPath(new URL('../../../../../',import.meta.url));
const owner=path.join(root,'artifacts/App/check/v4a-whitespace-20261129');
const html=fs.readFileSync(path.join(root,'source/GameStudio.Content/Build/Shell/.Test/LegacyShell/index.html'),'utf8');
const modules=JSON.parse(html.match(/<script type="application\/json" id="gamestudio-shell">([\s\S]*?)<\/script>/)[1]);
assert.ok(modules['v4a-context-feedback.js']);
const browser=await openBrowser(fs.mkdtempSync(path.join(owner,'browser-profile-')));
try{
 const results=await browser.evaluate(`(async()=>{
  const sources=${JSON.stringify(modules)},urls=new Map();
  async function moduleUrl(name){
   if(urls.has(name))return urls.get(name);
   let source=sources[name];
   for(const link of [...source.matchAll(/^(?:[ \\t]*(?:import|export)\\s+[^\\n;]*?\\s+from\\s*)(['"])([^'"]+)\\1/gm)]){
    const target=new URL(link[2],'https://shell.invalid/'+name).pathname.slice(1);
    source=source.replace(link[0],link[0].replace(link[1]+link[2]+link[1],JSON.stringify(await moduleUrl(target))));
   }
   const url=URL.createObjectURL(new Blob([source],{type:'text/javascript'}));urls.set(name,url);return url;
  }
  const {parseV4a,applyV4aText}=await import(await moduleUrl('v4a.js'));
  return [['  old\\n','@@\\n-old\\n+new\\n'],['a\\nb\\n','@@\\n a\\n \\n-b\\n+B\\n']].map(([source,body])=>{
   try{applyV4aText(source,parseV4a('*** Begin Patch\\n*** Update File: x.txt\\n'+body+'*** End Patch\\n')[0]);return {applied:true};}
   catch(error){return {reason:error.message.slice(0,600),details:error.diffDiagnostic};}
  });
 })()`);
 assert.equal(results.length,2);
 for(const result of results){assert.equal(result.applied,undefined);assert.equal(result.details.hunk,1);assert.equal(result.details.matches,0);assert.match(result.reason,/Copy that source context exactly\.$/);}
 assert.match(results[0].reason,/response body line 4: none; working-file line 1: 2 spaces/);
 assert.match(results[1].reason,/patch has 1 blank line; working file has 0/);
 fs.writeFileSync(path.join(owner,'browser-reports.json'),JSON.stringify(results,null,2));
 console.log('PASS built-shell dependency loading, browser V4A rejection, exact hunk/response references and complete reasons within the native 600-character boundary.');
}finally{await browser.close();}
