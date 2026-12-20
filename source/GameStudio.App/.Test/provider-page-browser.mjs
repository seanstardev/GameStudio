// Offline semantic regressions. Only trusted Studio scripts execute in this private browser.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import {spawn, spawnSync} from 'node:child_process';
import {createHash} from 'node:crypto';
import {fileURLToPath} from 'node:url';

const directory=path.dirname(fileURLToPath(import.meta.url));
if(typeof WebSocket==='undefined')throw Error('Node 20 requires --experimental-websocket; use check-provider-pages.mjs.');
const root=path.resolve(directory,'../../..');
const manifestFile=path.join(directory,'fixture/provider-pages/captures.json');
const useEvidence=process.argv.includes('--captures')||process.argv.includes('--action-samples');
if(useEvidence&&!fs.existsSync(manifestFile))throw Error('Private capture evidence unavailable. Run check-provider-pages.mjs without capture options.');
const manifest=useEvidence?JSON.parse(fs.readFileSync(manifestFile,'utf8')):null;
const output=path.join(root,'artifacts/check/provider-pages',Date.now()+'-'+process.pid);
const profile=path.join(output,'profile');
fs.mkdirSync(profile,{recursive:true});
const chrome=spawn(process.env.CHROME_BIN||'C:/Program Files/Google/Chrome/Application/chrome.exe',[
  '--headless=new','--disable-gpu','--disable-extensions','--disable-background-networking','--no-first-run',
  '--remote-debugging-address=127.0.0.1','--remote-debugging-port=0','--user-data-dir='+profile,'about:blank'
],{windowsHide:true,stdio:'ignore'});
let socket,sequence=0,passed=0;
const pending=new Map();
const sleep=milliseconds=>new Promise(resolve=>setTimeout(resolve,milliseconds));
const quote=JSON.stringify;
const call=(method,params={})=>new Promise((resolve,reject)=>{
  const id=++sequence;
  const timer=setTimeout(()=>{pending.delete(id);reject(Error('Private browser timeout: '+method));},15000);
  pending.set(id,{resolve:value=>{clearTimeout(timer);resolve(value);},reject:error=>{clearTimeout(timer);reject(error);}});
  socket.send(JSON.stringify({id,method,params}));
});
const evaluate=async expression=>{
  const value=await call('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
  if(value.exceptionDetails)throw Error(value.exceptionDetails.exception?.description||value.exceptionDetails.text);
  return value.result.value;
};
const source=(name,field)=>{
  const text=fs.readFileSync(path.join(directory,'..',name+'.cs'),'utf8');
  const match=text.match(new RegExp(field+' = """\\r?\\n([\\s\\S]*?)\\r?\\n\\s*""";'));
  assert.ok(match,'Current production script: '+name);
  return match[1];
};
const composer=source('Browser/ComposerFocusScript','FocusComposer');
const reader=source('Diff/DiffResponseReader','Script');
const pageAction=source('Browser/ResponsePageActionScript','Script');
const uid='diff-provider-regression';
const patch='example.js\n<<<<<<< SEARCH\n  before\n\n=======\n  after\n\n>>>>>>> REPLACE\n';
const marked=body=>'GAMESTUDIO_DIFF_BEGIN:'+uid+'\n'+body+'GAMESTUDIO_DIFF_END:'+uid;
const style='body{margin:0}[contenteditable]{min-height:32px;min-width:240px;border:1px solid}aside{position:absolute;left:20px;top:20px}main{margin:100px 250px}pre{max-height:220px;overflow:auto}textarea[data-prompt],[data-prompt][contenteditable]{position:absolute;left:300px;top:650px;width:450px;height:70px}';
const csp='<meta http-equiv="Content-Security-Policy" content="default-src \'none\'; style-src \'unsafe-inline\'; frame-src \'none\'">';
async function mount(html){
  const {frameTree}=await call('Page.getFrameTree');
  await call('Page.setDocumentContent',{frameId:frameTree.frame.id,html:'<!doctype html><head>'+csp+'<style>'+style+'</style></head><body>'+html+'</body>'});
  await evaluate(`window.locate=(${composer});window.read=(${reader});window.pageAction=(${pageAction});`);
}
async function scan(mode='poll',options={}){
  let result;
  for(let i=0;i<250;i++){
    result=await evaluate(`read(${quote({mode:i===0?mode:'poll',id:uid,...options})})`);
    if(!['scanning','snapshotting'].includes(result.status))return result;
  }
  throw Error('Reader did not complete bounded slices');
}
function pass(name){passed++;console.log('PASS '+name);}
async function immutableRead(options={}){
  const before=await evaluate('document.body.innerHTML');
  const value=await scan('poll',options);
  assert.equal(await evaluate('document.body.innerHTML'),before,'Discovery must not mutate, expand or click');
  return value;
}
try{
  const portFile=path.join(profile,'DevToolsActivePort');
  for(let i=0;i<200&&!fs.existsSync(portFile);i++){
    if(chrome.exitCode!==null)throw Error('Private browser exited: '+chrome.exitCode);
    await sleep(50);
  }
  assert.ok(fs.existsSync(portFile),'Private browser starts');
  const port=fs.readFileSync(portFile,'utf8').split('\n')[0];
  const pages=await(await fetch('http://127.0.0.1:'+port+'/json/list')).json();
  socket=new WebSocket(pages.find(page=>page.type==='page').webSocketDebuggerUrl);
  socket.onmessage=event=>{
    const value=JSON.parse(event.data),entry=pending.get(value.id);
    if(!entry)return;
    pending.delete(value.id);
    value.error?entry.reject(Error(value.error.message)):entry.resolve(value.result);
  };
  await new Promise((resolve,reject)=>{socket.onopen=resolve;socket.onerror=reject;});
  await call('Network.enable');
  await call('Network.setBlockedURLs',{urls:['http://*','https://*']});
  await call('Emulation.setDeviceMetricsOverride',{width:1000,height:900,deviceScaleFactor:1,mobile:false});

  for(const file of ['qwen-literal.html','qwen-virtual.html']){
    const html=fs.readFileSync(path.join(directory,'fixture/provider-pages',file),'utf8');
    await mount(html);
    const result=await evaluate(`locate({mode:'locate',requireUsableCandidates:true})`);
    assert.equal(result.found,true);assert.equal(result.diagnostic.selection,'unique-multiline');
    assert.equal(result.diagnostic.candidates,2);
    assert.equal(await evaluate('document.activeElement===document.querySelector("[data-prompt]")'),true);
    assert.deepEqual(await evaluate('Array.from(document.querySelectorAll("[data-search],[data-prompt]"),e=>e.value)'),['search draft','prompt draft']);
    pass(file+': real hit-testing selects the composer and preserves both drafts');
    await evaluate('document.activeElement.blur()');
    await scan('begin');
    await evaluate(`document.querySelector('[data-response]').textContent=${quote(file==='qwen-literal.html'?marked(patch):'  virtual tail\nGAMESTUDIO_DIFF_END:'+uid)};`);
    const observed=await immutableRead();
    if(file==='qwen-literal.html')assert.deepEqual(observed.patches,[patch]);
    else assert.notEqual(observed.status,'candidate','An END-only virtual fragment is not a complete response');
    pass(file+': literal complete body versus virtual fragment');
    if(file==='qwen-virtual.html'){
      await evaluate(`document.querySelector('[data-readonly]').value=${quote(marked(patch))};`);
      assert.deepEqual((await immutableRead()).patches,[patch]);
      pass('Readonly live value control: complete bytes are read without fabricating missing virtual lines');
    }
  }

  await mount('<pre><code></code></pre>');
  await evaluate(`document.querySelector('code').textContent=${quote(marked(patch))}`);
  await scan('begin');
  await evaluate(`document.body.innerHTML='<pre><code></code></pre>';document.querySelector('code').textContent=${quote(marked(patch))}`);
  let remounted=await scan('poll');
  assert.deepEqual(remounted.patches,[patch]);assert.deepEqual(remounted.newCandidates,[]);
  pass('Remounted baseline body remains available for validation without claiming a fresh response');
  const correction=patch.replace('after','corrected');
  await evaluate(`document.querySelector('code').textContent=${quote(marked(correction))}`);
  remounted=await scan('poll');assert.deepEqual(remounted.patches,[correction]);assert.deepEqual(remounted.newCandidates,[0]);
  await evaluate(`document.body.innerHTML='<pre><code></code></pre>';document.querySelector('code').textContent=${quote(marked(correction))}`);
  remounted=await scan('poll');assert.deepEqual(remounted.patches,[correction]);assert.deepEqual(remounted.newCandidates,[]);
  pass('Exact body history distinguishes a correction from identical content in a recreated code element');

  for(const tag of ['textarea','<div contenteditable="true" role="textbox" aria-multiline="true"></div>']){
    const editor=tag==='textarea'?'<textarea></textarea>':tag;
    await mount('<input type="search">'+editor);
    const result=await evaluate(`locate({mode:'locate',requireUsableCandidates:true})`);
    assert.equal(result.found,true);assert.equal(result.diagnostic.selection,'unique-multiline');
    pass('Generic exposed '+(tag==='textarea'?'textarea':'ARIA multiline rich editor')+' with search input');
  }
  for(const html of ['<input><input>','<textarea></textarea><textarea></textarea>','<input><div contenteditable="true"></div>']){
    await mount(html);
    const result=await evaluate(`locate({mode:'locate',requireUsableCandidates:true})`);
    assert.equal(result.found,false);assert.equal(result.diagnostic.reason,'ambiguous-editors');
    pass('No guessing among ambiguous single-line, multiline or undeclared rich editors');
  }
  await mount('<input data-search><textarea></textarea>');
  await evaluate('document.querySelector("input").focus()');
  assert.equal((await evaluate(`locate({mode:'locate',requireUsableCandidates:true})`)).diagnostic.selection,'focused');
  assert.equal(await evaluate('document.activeElement.tagName'),'INPUT');
  pass('Deliberate focus wins over multiline preference');

  await mount('<input type="search"><div data-host></div>');
  await evaluate(`document.querySelector('[data-host]').attachShadow({mode:'open'}).innerHTML='<textarea>shadow draft</textarea>';`);
  assert.equal((await evaluate(`locate({mode:'locate',requireUsableCandidates:true})`)).diagnostic.selection,'unique-multiline');
  assert.equal(await evaluate(`document.querySelector('[data-host]').shadowRoot.activeElement?.tagName`),'TEXTAREA');
  pass('Open shadow DOM composer uses the same multiline and hit-testing rules');

  for(const attribute of ['disabled','readonly','hidden']){
    await mount('<input type="search"><textarea '+attribute+'>protected</textarea>');
    const result=await evaluate(`locate({mode:'locate',requireUsableCandidates:true})`);
    assert.equal(result.found,true);assert.equal(result.diagnostic.selection,'unique');
    assert.equal(await evaluate('document.activeElement.tagName'),'INPUT');
    pass('Ineligible '+attribute+' textarea never displaces a usable field');
  }

  const bodies=[
    patch,
    '*** Begin Patch\n*** Update File: example.js\n@@\n-  before\n+  after\n*** End Patch\n',
    'GAMESTUDIO_PATCH_FORMAT:aider-explicit\nexample.js\n<<<<<<< SEARCH\n["  before", ""]\n=======\n["  after", ""]\n>>>>>>> REPLACE\n'
  ];
  for(const body of bodies){
    await mount('<pre><figcaption>text<button>Copy</button></figcaption><div><code data-response></code></div></pre>');
    await scan('begin');
    await evaluate(`document.querySelector('code').textContent=${quote(marked(body))};`);
    assert.deepEqual((await immutableRead()).patches,[body]);
    pass('Fenced semantic code preserves exact '+(body===patch?'Aider':body.startsWith('***')?'V4A':'Aider Explicit')+' whitespace');
  }
  await mount('<pre><code data-response></code><code data-second></code></pre>');
  await scan('begin');
  await evaluate(`document.querySelector('[data-response]').textContent=${quote(marked(patch))};document.querySelector('[data-second]').textContent=${quote(marked(patch.replace('  after','  alternative')))};`);
  assert.deepEqual((await immutableRead()).patches,[patch,patch.replace('  after','  alternative')]);
  pass('Two alternatives remain distinct candidates');

  await mount('<pre><code data-response></code></pre>');
  await evaluate(`document.querySelector('code').textContent=${quote(marked(patch))};`);
  await scan('begin');
  assert.notEqual((await immutableRead()).status,'candidate');
  await evaluate(`document.querySelector('code').textContent=${quote(marked(patch.replace('  after','  correction')))};`);
  assert.deepEqual((await immutableRead()).patches,[patch.replace('  after','  correction')]);
  pass('Baseline is excluded; a later correction remains detectable');

  for(const wrapper of ['<div contenteditable="true"><pre><code data-response></code></pre></div>','<section hidden><pre><code data-response></code></pre></section>']){
    await mount(wrapper);await scan('begin');
    await evaluate(`document.querySelector('code').textContent=${quote(marked(patch))};`);
    assert.notEqual((await immutableRead()).status,'candidate');
    pass('Composer/hidden conversation content remains excluded');
  }
  for(const replaceViewer of [false,true]){
    await mount('<pre><div role="code" data-response></div></pre>');
    await evaluate(`document.querySelector('[data-response]').textContent=${quote('  virtual tail\nGAMESTUDIO_DIFF_END:'+uid)};`);
    await scan('begin');
    await evaluate(replaceViewer
      ? `document.querySelector('pre').innerHTML='<div><code data-response></code></div>';document.querySelector('[data-response]').textContent=${quote(marked(patch))};`
      : `document.querySelector('[data-response]').textContent=${quote(marked(patch))};`);
    assert.deepEqual((await immutableRead()).patches,[patch]);
    pass('Incomplete virtual baseline becomes complete '+(replaceViewer?'through viewer replacement':'in the same code element'));
  }
  await mount('<pre><div role="code" data-response></div></pre>');
  await scan('begin');
  await evaluate(`document.querySelector('[data-response]').textContent=${quote(marked(patch).split('GAMESTUDIO_DIFF_END:')[0])};`);
  assert.equal((await immutableRead()).status,'partial');
  pass('New BEGIN-only virtual response stays partial without borrowing an END from elsewhere');
  async function action(mode,extra={}){
    return evaluate(`pageAction({id:${quote(uid)},mode:${quote(mode)},url:location.href,expires:Date.now()+2000,...${quote(extra)}})`);
  }
  const actionMarkup='<pre><button aria-label="Expand Code" aria-expanded="false" aria-controls="fixture-code"></button><button aria-label="Copy"></button><div id="fixture-code" role="code" data-response></div></pre>';
  await mount(actionMarkup);
  await scan('begin');
  await evaluate(`document.querySelector('[data-response]').textContent=${quote(marked(patch).split('GAMESTUDIO_DIFF_END:')[0])};window.clicks={expand:0,copy:0};document.querySelector('[aria-label="Expand Code"]').addEventListener('click',e=>{clicks.expand++;e.currentTarget.setAttribute('aria-expanded','true')});document.querySelector('[aria-label="Copy"]').addEventListener('click',()=>clicks.copy++);`);
  assert.equal((await action('probe')).status,'no-incomplete-viewer','A pre-existing viewer is excluded even if text changes');
  pass('Manual action excludes viewers present before the request');
  await mount('');await scan('begin');
  await evaluate(`document.body.innerHTML=${quote(actionMarkup)};document.querySelector('[data-response]').textContent=${quote(marked(patch).split('GAMESTUDIO_DIFF_END:')[0])};window.clicks={expand:0,copy:0};document.querySelector('[aria-label="Expand Code"]').addEventListener('click',e=>{clicks.expand++;e.currentTarget.setAttribute('aria-expanded','true')});document.querySelector('[aria-label="Copy"]').addEventListener('click',()=>clicks.copy++);`);
  assert.deepEqual(await evaluate('clicks'),{expand:0,copy:0});
  await scan('poll');assert.deepEqual(await evaluate('clicks'),{expand:0,copy:0});
  assert.equal((await action('probe')).status,'available');assert.deepEqual(await evaluate('clicks'),{expand:0,copy:0});
  assert.equal((await action('expand')).status,'expanded');assert.deepEqual(await evaluate('clicks'),{expand:1,copy:0});
  assert.equal((await action('expand')).status,'not-collapsed');assert.deepEqual(await evaluate('clicks'),{expand:1,copy:0});
  assert.equal((await action('copy')).status,'copy-requested');assert.deepEqual(await evaluate('clicks'),{expand:1,copy:1});
  pass('Explicit expansion and Copy operate once; normal scans and probes never click');
  assert.equal((await action('copy',{url:'https://changed.invalid'})).status,'page-changed');
  assert.equal((await action('copy',{expires:1})).status,'page-changed');
  assert.equal((await action('copy',{epoch:'different-request'})).status,'watch-unavailable');
  assert.deepEqual(await evaluate('clicks'),{expand:1,copy:1});
  pass('Navigation, expiry and request-epoch guards refuse stale manual actions');
  await evaluate(`document.body.insertAdjacentHTML('beforeend',${quote(actionMarkup.replace('fixture-code','second-code'))});document.querySelector('pre:last-child [data-response]').textContent=${quote(marked(patch).split('GAMESTUDIO_DIFF_END:')[0])};`);
  assert.equal((await action('copy')).status,'ambiguous-viewers');assert.deepEqual(await evaluate('clicks'),{expand:1,copy:1});
  pass('Multiple incomplete request viewers refuse Copy instead of choosing one');
  await mount('');await scan('begin');
  await evaluate(`document.body.innerHTML='<article><div><pre><code data-response></code></pre></div><button aria-label="Copy response"></button></article>';document.querySelector('code').textContent=${quote(marked(patch).split('GAMESTUDIO_DIFF_END:')[0])};window.copied=0;document.querySelector('button').addEventListener('click',()=>copied++);`);
  assert.equal((await action('copy')).status,'copy-requested');assert.equal(await evaluate('copied'),1);
  pass('Response-level Copy in a semantic article works without provider classes');
  await mount('');await scan('begin');
  await evaluate(`document.body.innerHTML='<article><div><button data-inner aria-label="Copy response"></button><div><pre><code data-response></code></pre></div></div><button data-outer aria-label="Copy response"></button></article>';document.querySelector('code').textContent=${quote(marked(patch).split('GAMESTUDIO_DIFF_END:')[0])};window.innerCopies=0;window.outerCopies=0;document.querySelector('[data-inner]').addEventListener('click',()=>innerCopies++);document.querySelector('[data-outer]').addEventListener('click',()=>outerCopies++);`);
  assert.equal((await action('copy')).status,'copy-requested');
  assert.equal(await evaluate('innerCopies'),1);assert.equal(await evaluate('outerCopies'),0);
  pass('Nearest code-block Copy wins over a separate whole-response Copy in the same article');
  await evaluate(`window.copyWasActive=false;window.copiedBody='';document.querySelector('button').addEventListener('click',()=>{copyWasActive=navigator.userActivation.isActive;copiedBody=${quote(marked(patch))}});`);
  const nativeClick=await call('Runtime.evaluate',{expression:`pageAction({id:${quote(uid)},mode:'copy',url:location.href,expires:Date.now()+2000})`,userGesture:true,returnByValue:true});
  assert.equal(nativeClick.result.value.status,'copy-requested');
  assert.equal(await evaluate('copyWasActive'),true);assert.equal(await evaluate('copiedBody'),marked(patch));
  pass('Explicit native gesture reaches the fixture Copy handler and full internal text without touching the system clipboard');
  if(process.argv.includes('--captures')){
    const sha=value=>createHash('sha256').update(value).digest('hex');
    for(const capture of manifest.captures){
      const bytes=fs.readFileSync(path.join(root,capture.path));
      assert.equal(bytes.length,capture.bytes);assert.equal(sha(bytes),capture.sha256);
      pass('Retained exact original: '+capture.name);
      if(!capture.replay)continue;
      const replay=fs.readFileSync(path.join(root,capture.replay));
      assert.equal(sha(replay),capture.replaySha256,'Inert replay provenance');
      // Only the pre-sanitized, hash-pinned replay is mounted. CSP and blocked network remain enforced.
      const {frameTree}=await call('Page.getFrameTree');
      const html=replay.toString('utf8').replace(/<head([^>]*)>/i,match=>match+csp);
      await call('Page.setDocumentContent',{frameId:frameTree.frame.id,html});
      await evaluate(`window.locate=(${composer});window.read=(${reader});window.pageAction=(${pageAction});`);
      // Captures without original layout can explicitly exercise acquisition only.
      if(capture.verifyComposer!==false){
        const target=await evaluate(`locate({mode:'locate',requireUsableCandidates:true})`);
        assert.equal(target.found,true);assert.equal(target.diagnostic.selection,'unique-multiline');
      }
      const before=await evaluate('document.body.innerHTML');
      const result=await scan('poll',{id:capture.uid,recover:true});
      for(const body of result.patches)fs.writeFileSync(path.join(output,'captured-body-'+sha(body)+'.txt'),body);
      assert.deepEqual(result.patches.map(sha).sort(),capture.patchSha256.slice().sort());
      assert.equal(await evaluate('document.body.innerHTML'),before);
      pass('Full retained provider replay: '+capture.name);
    }
  }
  if(process.argv.includes('--action-samples')){
    const probes=[];
    for(const capture of manifest.captures){
      const raw=fs.readFileSync(path.join(root,capture.path),'utf8');
      // DOMParser is inert. Remove executable content before mounting; never invoke sample handlers.
      const html=await evaluate(`(()=>{const doc=new DOMParser().parseFromString(${quote(raw)},'text/html');doc.querySelectorAll('script,iframe,object,embed,link,base,meta[http-equiv]').forEach(e=>e.remove());doc.querySelectorAll('*').forEach(e=>{for(const a of Array.from(e.attributes))if(/^on/i.test(a.name))e.removeAttribute(a.name)});return doc.body.innerHTML})()`);
      await mount(html);
      const binding=capture.uid||capture.probeUid;
      assert.ok(binding,'Private action samples must supply a request or probe ID');
      await scan('poll',{id:binding,recover:true});
      const before=await evaluate('document.body.innerHTML');
      const probe=await evaluate(`pageAction({id:${quote(binding)},mode:'probe',url:location.href,expires:Date.now()+2000})`);
      assert.equal(await evaluate('document.body.innerHTML'),before);
      if(capture.actionProbe){
        assert.equal(probe.status,capture.actionProbe.status,capture.name+' control eligibility');
        if(capture.actionProbe.copyLabel)assert.equal(probe.copyLabel,capture.actionProbe.copyLabel,capture.name+' Copy association');
      }
      probes.push({capture:capture.name,...probe,scope:'Structural inert replay; original external CSS and handlers absent'});
      pass('Read-only control probe on retained sample: '+capture.name+' -> '+probe.status);
    }
    fs.writeFileSync(path.join(output,'action-samples.json'),JSON.stringify(probes,null,2));
  }
  fs.writeFileSync(path.join(output,'result.json'),JSON.stringify({passed,networkBlocked:true,providerScriptsExecuted:false},null,2));
  console.log('PASS '+passed+' offline provider-page browser cases; '+output);
}finally{
  if(socket?.readyState===1){try{await call('Browser.close');}catch{}socket.close();}
  if(chrome.exitCode===null){
    if(process.platform==='win32')spawnSync('taskkill',['/PID',String(chrome.pid),'/T','/F'],{windowsHide:true,stdio:'ignore'});
    else chrome.kill();
  }
}
