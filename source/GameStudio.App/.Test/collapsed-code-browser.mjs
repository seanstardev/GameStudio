import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {spawn,spawnSync} from 'node:child_process';
import assert from 'node:assert/strict';

if(typeof WebSocket==='undefined')throw Error('Node 20 requires --experimental-websocket; use check-provider-pages.mjs.');

let supplied=null;
if(process.argv.includes('--stdin-response')){let text='';for await(const chunk of process.stdin)text+=chunk;supplied=JSON.parse(text);}
const decoratedArg=process.argv.indexOf('--decorated-response');
const decorated=decoratedArg<0?null:JSON.parse(fs.readFileSync(process.argv[decoratedArg+1],'utf8'));
const captureArg=process.argv.indexOf('--capture-fixture');
const capture=captureArg<0?null:JSON.parse(fs.readFileSync(process.argv[captureArg+1],'utf8'));
const root=fileURLToPath(new URL('../../../',import.meta.url));
const source=fs.readFileSync(path.join(root,'source/GameStudio.App/Diff/DiffResponseReader.cs'),'utf8').match(/Script = """\r?\n([\s\S]*?)\r?\n\s*""";/)[1];
const profile=path.join(root,'artifacts/check/collapsed-browser/profile-'+Date.now());
fs.mkdirSync(profile,{recursive:true});
const chrome=spawn(process.env.CHROME_BIN||'C:/Program Files/Google/Chrome/Application/chrome.exe',[
 '--headless=new','--disable-gpu','--disable-extensions','--no-first-run','--remote-debugging-address=127.0.0.1','--remote-debugging-port=0','--user-data-dir='+profile,'about:blank'
],{windowsHide:true,stdio:'ignore'});
const sleep=ms=>new Promise(resolve=>setTimeout(resolve,ms));
let socket,id=0;const pending=new Map();
const call=(method,params={})=>new Promise((resolve,reject)=>{
 const number=++id,timer=setTimeout(()=>{pending.delete(number);reject(Error('Private fixture timeout: '+method));},15000);
 pending.set(number,{resolve:value=>{clearTimeout(timer);resolve(value);},reject:error=>{clearTimeout(timer);reject(error);}});
 socket.send(JSON.stringify({id:number,method,params}));
});
const evaluate=async expression=>{
 const result=await call('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
 if(result.exceptionDetails)throw Error(result.exceptionDetails.exception?.description||result.exceptionDetails.text);
 return result.result.value;
};
const uid='diff-collapsed-fixture',patch='example.js\n<<<<<<< SEARCH\nold\n=======\nnew\n>>>>>>> REPLACE\n';
const marked='GAMESTUDIO_DIFF_BEGIN:'+uid+'\n'+patch+'GAMESTUDIO_DIFF_END:'+uid;
const quote=JSON.stringify;
async function scan(markup,{body=marked,baseline=false,prompt='',change='',requestId=uid}={}){
 await evaluate(`document.body.replaceChildren();document.body.innerHTML=${quote(markup)};window.read=(${source});window.fill=()=>{const node=document.querySelector('[data-content]');if(node.tagName==='TEXTAREA')node.value=${quote(body)};else node.textContent=${quote(body)}};${baseline?'fill();':''}window.initial=read({mode:'begin',id:${quote(requestId)},prompt:${quote(prompt)}});for(let pass=0;initial.status==='scanning'&&pass<100;pass++)initial=read({mode:'poll',id:${quote(requestId)}});if(initial.status==='scanning')throw Error('Initial snapshot did not finish');${baseline?'':'fill();'}${change};window.before=document.body.innerHTML;`);
 let result;
 for(let i=0;i<100;i++){result=await evaluate(`read({mode:'poll',id:${quote(requestId)}})`);if(result.status!=='scanning')break;}
 assert.notEqual(result.status,'scanning','A bounded pass eventually completes');
 assert.equal(await evaluate('document.body.innerHTML===before'),true,'Reader must not expand, click or mutate fixture markup');
 return result;
}
function accepted(result,name){assert.equal(result.status,'candidate',name);assert.ok(result.patches.includes(patch),name);assert.ok(result.scan.collapsedCodeTextNodes>0,name);console.log('PASS '+name);}
function rejected(result,name){assert.notEqual(result.status,'candidate',name);console.log('PASS '+name);}
try{
 const portFile=path.join(profile,'DevToolsActivePort');
 for(let i=0;i<150&&!fs.existsSync(portFile);i++)await sleep(100);
 assert.ok(fs.existsSync(portFile),'Private Chromium started');
 const port=fs.readFileSync(portFile,'utf8').split('\n')[0];
 const pages=await(await fetch('http://127.0.0.1:'+port+'/json/list')).json();
 socket=new WebSocket(pages.find(page=>page.type==='page').webSocketDebuggerUrl);
 socket.addEventListener('message',event=>{const value=JSON.parse(event.data);if(value.id&&pending.has(value.id)){const item=pending.get(value.id);pending.delete(value.id);value.error?item.reject(Error(value.error.message)):item.resolve(value.result);}});
 await new Promise((resolve,reject)=>{socket.addEventListener('open',resolve,{once:true});socket.addEventListener('error',reject,{once:true});});
 const decoratedMarkup='<pre><figure><figcaption><span>text</span><button>Copy code</button></figcaption><div><span><code data-content></code></span></div><span>Viewer footer</span></figure></pre>';
 const decoratedResult=await scan(decoratedMarkup);
 assert.equal(decoratedResult.status,'candidate');assert.deepEqual(decoratedResult.patches,[patch]);assert.equal(decoratedResult.scan.artifactIncomplete,0);
 console.log('PASS Nested code excludes language labels, copy controls and viewer footers');
 const numericPatch='example.txt\n<<<<<<< SEARCH\n123\n=======\n456\n>>>>>>> REPLACE\n';
 const numeric=await scan(decoratedMarkup,{body:marked.replace(patch,numericPatch)});assert.deepEqual(numeric.patches,[numericPatch]);console.log('PASS Numeric source lines inside the code body remain unchanged');
 const nestedPlain=await scan('<div role="code"><pre data-content></pre><code>Unrelated sibling</code></div>');assert.deepEqual(nestedPlain.patches,[patch]);console.log('PASS A plain inner preformatted body keeps its own boundary inside an outer code role');
 const resourceId='resource-code-body-fixture',resourceBody='NAME: Private fixture\nPAYLOAD: TEXT\nCONTENT: Example\n';
 const resourceMarked='GAMESTUDIO_RESOURCE_BEGIN:'+resourceId+'\n'+resourceBody+'GAMESTUDIO_RESOURCE_END:'+resourceId;
 const resource=await scan(decoratedMarkup,{requestId:resourceId,body:resourceMarked});assert.deepEqual(resource.patches,[resourceBody]);console.log('PASS Decorated resource responses use the same exact-body extraction');
 const plain=await scan('<pre data-content></pre>');assert.deepEqual(plain.patches,[patch]);console.log('PASS Plain preformatted responses remain supported');
 const roleCode=await scan('<pre><figcaption>text</figcaption><div role="code" data-content></div></pre>');assert.deepEqual(roleCode.patches,[patch]);console.log('PASS Explicit code roles isolate the body inside a preformatted viewer');
 const readonly=await scan('<pre><figcaption>text</figcaption><textarea readonly data-content></textarea></pre>');assert.deepEqual(readonly.patches,[patch]);console.log('PASS Readonly textarea values stay separate from surrounding viewer chrome');
 rejected(await scan(decoratedMarkup,{body:'text'+marked}),'Genuine code prefixes are not stripped to repair routing markers');
 rejected(await scan(decoratedMarkup,{body:marked+'footer'}),'Routing end markers must still occupy a complete line');
 rejected(await scan(decoratedMarkup,{prompt:marked}),'Decorated prompt quotations stay excluded');
 rejected(await scan(decoratedMarkup,{baseline:true,change:"document.querySelector('figcaption span').textContent='diff'"}),'Toolbar-only changes do not manufacture a new code response');
 rejected(await scan('<pre><figcaption>text</figcaption><code data-content></code><code data-second></code></pre>',{body:marked.slice(0,marked.indexOf('=======')),change:`document.querySelector('[data-second]').textContent=${quote(marked.slice(marked.indexOf('=======')))}` }),'Separate code bodies inside one viewer cannot be joined into a response');
 const siblingPatch=patch.replace('\nnew\n','\nsibling\n');
 const siblings=await scan('<pre><figcaption>text</figcaption><code data-content></code><code data-second></code></pre>',{change:`document.querySelector('[data-second]').textContent=${quote(marked.replace(patch,siblingPatch))}`});assert.deepEqual(siblings.patches,[patch,siblingPatch]);console.log('PASS Complete sibling code bodies are detected independently');
 accepted(await scan('<pre hidden><figure><figcaption>text</figcaption><div><code data-content></code></div></figure></pre>'),'Collapsed decorated viewers preserve existing hidden-code eligibility');
 rejected(await scan('<section hidden>'+decoratedMarkup+'</section>'),'Decorated code in an unrelated hidden section stays excluded');
 rejected(await scan('<div contenteditable="true">'+decoratedMarkup+'</div>'),'Decorated code in an editor stays excluded');
 const opaque=await scan('<button aria-label="'+uid+'.patch">'+uid+'.patch</button>'+decoratedMarkup);assert.deepEqual(opaque.patches,[patch]);assert.equal(opaque.links.length,0);console.log('PASS Opaque file buttons remain unclicked and are not invented download links');
 accepted(await scan('<pre><button>Expand</button><div hidden><code data-content></code></div></pre>'),'Qwen-style collapsed code body inside a visible viewer');
 accepted(await scan('<pre hidden><code data-content></code></pre>'),'Hidden code viewer itself');
 accepted(await scan('<div hidden><pre><code data-content></code></pre></div>'),'Single-purpose immediate collapsed wrapper');
 accepted(await scan('<textarea readonly hidden data-content></textarea>'),'Hidden read-only textarea current value');
 accepted(await scan('<div role="textbox" aria-readonly="true" hidden data-content></div>'),'Hidden explicitly read-only code textbox');
 rejected(await scan('<div hidden><p data-content></p></div>'),'Unrelated hidden text stays excluded');
 rejected(await scan('<section hidden><pre><code data-content></code></pre></section>'),'Hidden document section stays excluded');
 rejected(await scan('<div hidden><pre><code data-content></code></pre><p>Old conversation</p></div>'),'Hidden mixed-content ancestor stays excluded');
 rejected(await scan('<div contenteditable="true"><pre hidden><code data-content></code></pre></div>'),'Editable ancestor excludes collapsed code');
 rejected(await scan('<div role="textbox"><pre hidden><code data-content></code></pre></div>'),'Composer textbox excludes collapsed code');
 rejected(await scan('<button><pre hidden><code data-content></code></pre></button>'),'Button/composer content stays excluded');
 rejected(await scan('<pre hidden><code data-content></code></pre>',{prompt:marked}),'Outgoing prompt quotation stays excluded');
 rejected(await scan('<pre hidden><code data-content></code></pre>',{body:marked.replaceAll(uid,'diff-wrong')}),'Wrong routing UID stays excluded');
 rejected(await scan('<pre hidden><code data-content></code></pre>',{body:marked.replaceAll(uid,uid+'-other')}),'Longer routing UID sharing the prefix stays excluded');
 rejected(await scan('<pre><code data-content></code></pre>',{body:marked.replaceAll(uid,uid+'-other')}),'Visible code also requires the exact routing UID');
 rejected(await scan('<pre hidden><code data-content></code></pre>',{body:marked.replace('GAMESTUDIO_DIFF_END:'+uid,'')}),'Incomplete hidden response remains pending');
 rejected(await scan('<pre hidden><code data-content></code></pre>',{baseline:true}),'Existing hidden response is captured in the initial baseline');
 rejected(await scan('<pre hidden><code data-content></code></pre>',{baseline:true,change:"document.querySelector('pre').hidden=false"}),'Expanding unchanged baseline code does not manufacture a response');
 const corrected=patch.replace('\nnew\n','\ncorrected\n');
 const correction=await scan('<pre hidden><code data-content></code></pre>',{baseline:true,change:`document.querySelector('code').textContent=${quote(marked.replace(patch,corrected))}` });
 assert.ok(correction.patches.includes(corrected));console.log('PASS Changed hidden response remains eligible');
 const remounted=await scan('<pre hidden><code data-content></code></pre>',{baseline:true,change:"document.querySelector('pre').replaceWith(document.querySelector('pre').cloneNode(true))"});accepted(remounted,'An identical body in a later container is reported rather than blanket-suppressed');assert.equal(remounted.scan.artifactNewResponses,0);assert.deepEqual(remounted.newCandidates,[]);
 const grouped=await scan('<pre><code data-content></code></pre>',{change:`const code=document.querySelector('code');code.replaceChildren();for(const line of ${quote(marked.split('\n'))}){const group=document.createElement('div'),span=document.createElement('span');span.textContent=line+'\\n';group.append(span);code.append(group);}`});
 assert.deepEqual(grouped.patches,[patch]);console.log('PASS Nested grouping elements preserve literal newlines without inventing blank source lines');
 const sameContainer=await evaluate(`read({mode:'poll',id:${quote(uid)}})`);assert.deepEqual(sameContainer.patches,[patch]);assert.equal(sameContainer.scan.artifactUnchangedResponses,1);assert.equal(sameContainer.scan.artifactNewResponses,0);console.log('PASS Unchanged response remains available for current-source revalidation with an explicit unchanged-container observation');
 rejected(await scan('<pre hidden><code data-content></code></pre><pre hidden><code data-second></code></pre>',{change:`document.querySelector('[data-content]').textContent=${quote(marked.slice(0,marked.indexOf('=======')))};document.querySelector('[data-second]').textContent=${quote(marked.slice(marked.indexOf('=======')))}` }),'Separate hidden fragments are never joined into a response');
 const oversized=await scan('<pre hidden><code data-content></code></pre>',{body:'GAMESTUDIO_DIFF_BEGIN:'+uid+'\n'+'x'.repeat(2097153)+'\nGAMESTUDIO_DIFF_END:'+uid});
 rejected(oversized,'Oversized collapsed content stays within candidate limits');assert.ok(oversized.scan.artifactOversize>0);
 if(supplied){
  assert.match(supplied.uid,/^diff-[A-Za-z0-9_-]+$/);
  await evaluate(`document.body.replaceChildren();window.read=(${source});read({mode:'begin',id:${quote(supplied.uid)}});const pre=document.createElement('pre'),wrapper=document.createElement('div'),code=document.createElement('code');wrapper.hidden=true;code.textContent=${quote(supplied.response)};wrapper.append(code);pre.append(wrapper);document.body.append(pre);window.before=document.body.innerHTML;`);
  let actual;
  for(let i=0;i<100;i++){actual=await evaluate(`read({mode:'poll',id:${quote(supplied.uid)}})`);if(actual.status!=='scanning')break;}
  assert.equal(actual.status,'candidate');assert.ok(actual.patches.includes(supplied.patch));
  assert.equal(await evaluate('document.body.innerHTML===before'),true);
  console.log('PASS Supplied response payload recovered unchanged from collapsed viewer; '+supplied.patch.length+' characters.');
 }
 if(decorated){
  assert.match(decorated.uid,/^diff-[A-Za-z0-9_-]+$/);
  await evaluate(`(()=>{document.body.replaceChildren();window.read=(${source});read({mode:'begin',id:${quote(decorated.uid)}});const pre=document.createElement('pre'),figure=document.createElement('figure'),caption=document.createElement('figcaption'),code=document.createElement('code');caption.textContent='text';code.textContent=${quote(decorated.response)};figure.append(caption,code);pre.append(figure);document.body.append(pre);window.before=document.body.innerHTML;})();`);
  let result;
  for(let i=0;i<100;i++){result=await evaluate(`read({mode:'poll',id:${quote(decorated.uid)}})`);if(result.status!=='scanning')break;}
  assert.equal(result.status,'candidate');assert.deepEqual(result.patches,[decorated.patch]);assert.equal(result.scan.artifactIncomplete,0);
  assert.equal(await evaluate('document.body.innerHTML===before'),true);
  console.log('PASS Captured decorated response recovered unchanged; '+decorated.patch.length+' characters.');
 }
 if(capture){
  // Build only an allowlisted inert code tree; never load the retained provider HTML.
  await evaluate(`document.body.replaceChildren();window.read=(${source});window.mount=tree=>{if(typeof tree==='string')return document.createTextNode(tree);if(!['pre','code','div','span','br','p','li'].includes(tree.tag))throw Error('Unsafe fixture tag');const element=document.createElement(tree.tag);for(const child of tree.children)element.append(mount(child));return element;};read({mode:'begin',id:${quote(capture.uid)}});`);
  for(const block of capture.blocks){
   await evaluate(`document.body.replaceChildren(mount(${quote(block.tree)}));window.before=document.body.innerHTML;`);
   let result;
   for(let i=0;i<100;i++){result=await evaluate(`read({mode:'poll',id:${quote(capture.uid)}})`);if(result.status!=='scanning')break;}
   assert.equal(result.status,'candidate');assert.ok(result.patches.length===1&&result.patches[0]===block.body,'Captured grouped code is recovered byte-for-byte');
   assert.equal(await evaluate('document.body.innerHTML===before'),true);
  }
  await evaluate(`document.body.replaceChildren(mount(${quote(capture.blocks[0].tree)}));read({mode:'begin',id:${quote(capture.uid)}});document.body.firstChild.replaceWith(document.body.firstChild.cloneNode(true));`);
  let result;
  for(let i=0;i<100;i++){result=await evaluate(`read({mode:'poll',id:${quote(capture.uid)}})`);if(result.status!=='scanning')break;}
  assert.ok(result.patches.length===1&&result.patches[0]===capture.blocks[0].body,'A later container with identical edits is observable for duplicate feedback');
  await evaluate(`document.body.append(mount(${quote(capture.blocks[1].tree)}));`);
  for(let i=0;i<100;i++){result=await evaluate(`read({mode:'poll',id:${quote(capture.uid)}})`);if(result.status!=='scanning')break;}
  assert.ok(result.patches.includes(capture.blocks[1].body),'A new correction remains detectable alongside unchanged old code');assert.equal(result.scan.artifactNewResponses,1);assert.equal(result.scan.artifactUnchangedResponses,1);
  console.log('PASS Both retained Meta code trees preserve exact bytes; later identical container is reported and the new correction is detected.');
 }
 console.log('PASS Collapsed-code browser fixtures; DOM unchanged during reads.');
}finally{
 if(socket?.readyState===1){try{await call('Browser.close');}catch{}socket.close();}
 if(chrome.exitCode===null){
  if(process.platform==='win32')spawnSync('taskkill',['/PID',String(chrome.pid),'/T','/F'],{windowsHide:true,stdio:'ignore'});
  else chrome.kill();
 }
}
