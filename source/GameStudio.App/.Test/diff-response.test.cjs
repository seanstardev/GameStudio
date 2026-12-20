const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const vm=require('node:vm');
const source=fs.readFileSync(require('node:path').join(__dirname,'../Diff/DiffResponseReader.cs'),'utf8');
const script=source.match(/Script = """\r?\n([\s\S]*?)\r?\n\s*""";/)[1];
function fixture(initial=[],now=()=>0){
 const nodes=[...initial];
 const context=vm.createContext({window:{},document:{body:{},createTreeWalker(root){let i=0;const values=root.nodes||nodes;return {nextNode:()=>values[i++]||null};}},NodeFilter:{SHOW_TEXT:4,SHOW_ELEMENT:1},performance:{now},URL});
 const read=vm.runInContext('('+script+')',context);
 return {nodes,read,window:context.window};
}
const node=(data,excluded=false)=>({data,parentElement:{closest:()=>excluded?{}:null}});

const id='diff-native-reader';
const patch='x.js\n<<<<<<< SEARCH\nbefore\nold\nafter\n=======\nbefore\nnew\nafter\n>>>>>>> REPLACE\n';
const marked=(value=patch,which=id)=>'GAMESTUDIO_DIFF_BEGIN:'+which+'\n'+value+'GAMESTUDIO_DIFF_END:'+which;
test('browser discovery preserves optional history metadata for canonical processing',()=>{
 const f=fixture();f.read({mode:'begin',id});
 const body=patch+'GAMESTUDIO_DIFF_SUMMARY: Move scene props.\n';
 f.nodes.push(node(marked(body)));assert.equal(poll(f).patch,body);
});
function poll(f){let result;for(let i=0;i<30;i++){result=f.read({mode:'poll',id,recover:true});if(result.status!=='scanning')return result;}throw Error('Reader did not finish bounded pass');}
test('baseline and editable prompt are excluded, new split response preserves patch bytes',()=>{
 const f=fixture([node(marked())]);f.read({mode:'begin',id});assert.equal(poll(f).status,'waiting');
 f.nodes.push(node(marked(),true));assert.equal(poll(f).status,'waiting');
 const value=marked();f.nodes.push(node(value.slice(0,17)),node(value.slice(17)));assert.equal(poll(f).patch,patch);
});
test('streaming waits for exact closing marker',()=>{
 const f=fixture();f.read({mode:'begin',id});f.nodes.push(node(marked().replace('GAMESTUDIO_DIFF_END:'+id,'')));assert.equal(poll(f).status,'partial');
 f.nodes.push(node('GAMESTUDIO_DIFF_END:wrong'));assert.equal(poll(f).status,'partial');f.nodes.pop();f.nodes.push(node('GAMESTUDIO_DIFF_END:'+id));assert.equal(poll(f).patch,patch);
});
test('outgoing prompt copy is excluded after it moves out of composer',()=>{
 const f=fixture();f.read({mode:'begin',id,prompt:marked()});f.nodes.push(node(marked()));assert.equal(poll(f).status,'waiting');
});
test('complete malformed edit blocks go to canonical validation without repair',()=>{
 const f=fixture();f.read({mode:'begin',id});const broken=patch.replace('>>>>>>> REPLACE','>>>>>>> INVALID');f.nodes.push(node(marked(broken)));assert.equal(poll(f).patch,broken);
});
test('patch context whitespace is not trimmed',()=>{
 const f=fixture();f.read({mode:'begin',id});const value='x.js\n<<<<<<< SEARCH\nold\n \n=======\nnew\n \n>>>>>>> REPLACE\n';f.nodes.push(node(marked(value)));assert.equal(poll(f).patch,value);
});
test('wrong identifiers and quoted marker instructions are not candidates',()=>{
 const f=fixture();f.read({mode:'begin',id});f.nodes.push(node(marked(patch,id.toUpperCase())));assert.equal(poll(f).status,'waiting');
 f.nodes.push(node(marked('Please supply a patch.\n')));assert.equal(poll(f).status,'candidate');
});
test('large unrelated documents use bounded scanning',()=>{
 const f=fixture(Array.from({length:11000},()=>node('unrelated')));
 f.nodes.push(node(marked()));let initial=f.read({mode:'begin',id});assert.equal(initial.status,'scanning');
 while(initial.status==='scanning')initial=f.read({mode:'poll',id});
 assert.equal(initial.baselineComplete,true);assert.equal(initial.scan.snapshotNodes,11001);assert.ok(initial.scan.snapshotSlices>=5);
 assert.equal(poll(f).status,'waiting','Old response beyond the first chunk is part of the complete snapshot');
 f.nodes.push(node(marked(patch.replace('\nnew\n','\ncorrection\n'))));assert.equal(poll(f).patch,patch.replace('\nnew\n','\ncorrection\n'));
});

test('the time allowance yields and resumes the initial snapshot without restarting it',()=>{
 let ticks=0;const f=fixture(Array.from({length:30},()=>node('unrelated')),()=>ticks+=2);
 f.nodes.push(node(marked()));let result=f.read({mode:'begin',id});assert.equal(result.status,'scanning');
 let slices=1;while(result.status==='scanning'){assert.ok(slices++<30);result=f.read({mode:'poll',id});}
 assert.equal(result.scan.snapshotNodes,31);assert.ok(result.scan.snapshotSlices>1);assert.equal(result.baselineComplete,true);assert.equal(poll(f).status,'waiting');
});
test('oversized marked payload is not transferred',()=>{
 const f=fixture();f.read({mode:'begin',id});f.nodes.push(node(marked('x.js\n<<<<<<< SEARCH\n'+'x'.repeat(2097152))));assert.equal(poll(f).status,'oversize');
});
test('all candidate copies are preserved and identical copies deduplicate',()=>{
 const f=fixture();f.read({mode:'begin',id});f.nodes.push(node(marked()),node(marked()),node(marked(patch.replace('\nnew\n','\nother\n'))));assert.equal(poll(f).patches.length,2);
});
test('independent game-agent bindings retain their own baselines on one page',()=>{
 const f=fixture();const other='pair-other-game';
 f.read({mode:'begin',id:'diff-other'});f.read({mode:'begin',id});f.read({mode:'begin',id:other});
 f.nodes.push(node(marked()),node(marked(patch.replace('\nnew\n','\nother\n'),other)));
 assert.equal(poll(f).patch,patch);
 assert.equal(f.read({mode:'poll',id:other,recover:true}).patch,patch.replace('\nnew\n','\nother\n'));
 f.read({mode:'stop',id:other});assert.equal(poll(f).patch,patch);
});
test('stop only clears its own request and recovery can read a reloaded page',()=>{
 const f=fixture();f.read({mode:'begin',id});f.read({mode:'stop',id:'other'});f.nodes.push(node(marked()));assert.equal(poll(f).patch,patch);
 f.read({mode:'stop',id});assert.equal(f.read({mode:'poll',id}).status,'lost');assert.equal(poll(f).patch,patch);
});
test('reader remains provider-neutral and has no recurring timers or full page serialization',()=>{
 assert.doesNotMatch(script,/chatgpt|gemini|claude|grok|copilot|MutationObserver|setInterval|setTimeout|outerHTML|innerHTML|innerText/);
});


test('a longer routing UID sharing the requested prefix is never a response',()=>{
 const f=fixture();f.read({mode:'begin',id});f.nodes.push(node(marked(patch,id+'-other')));assert.notEqual(poll(f).status,'candidate');
});


test('partial bytes survive only resumable chunks of the same traversal',()=>{
 const f=fixture();f.read({mode:'begin',id});
 const body='x'.repeat(4000)+'\n';
 f.nodes.push(...Array.from(marked(body),character=>node(character)));
 assert.equal(f.read({mode:'poll',id}).status,'scanning');
 assert.equal(poll(f).patch,body);
});

test('a completed partial pass cannot lend bytes to a later different snapshot',()=>{
 const f=fixture();f.read({mode:'begin',id});
 f.nodes.push(node('GAMESTUDIO_DIFF_BEGIN:'+id+'\nold incomplete content\n'));
 assert.equal(poll(f).status,'partial');
 f.nodes.length=0;
 f.nodes.push(node('new unrelated tail\nGAMESTUDIO_DIFF_END:'+id));
 assert.equal(poll(f).status,'waiting');
 f.nodes.push(node(marked()));
 assert.equal(poll(f).patch,patch);
});

function unfinishedSlice(){
 const f=fixture();f.read({mode:'begin',id});
 f.nodes.push(...Array.from('GAMESTUDIO_DIFF_BEGIN:'+id+'\n'+'x'.repeat(4000),character=>node(character)));
 assert.equal(f.read({mode:'poll',id}).status,'scanning');
 return f;
}
test('retry abandons an unfinished traversal rather than joining its prefix to a new tail',()=>{
 const f=unfinishedSlice();
 f.nodes.splice(0,f.nodes.length,node('unrelated tail\nGAMESTUDIO_DIFF_END:'+id));
 assert.equal(f.read({mode:'retry',id}).status,'waiting');
 assert.equal(poll(f).status,'waiting');
 f.nodes.push(node(marked()));assert.equal(poll(f).patch,patch);
});
test('stop and recovered watch do not reuse unfinished bytes from the old watch',()=>{
 const f=unfinishedSlice();assert.equal(f.read({mode:'stop',id}).status,'stopped');
 f.nodes.splice(0,f.nodes.length,node('unrelated tail\nGAMESTUDIO_DIFF_END:'+id));
 assert.equal(poll(f).status,'waiting');
});
test('a native navigation epoch change cannot complete an old partial traversal',()=>{
 const f=unfinishedSlice();f.nodes.splice(0,f.nodes.length,node('unrelated tail\nGAMESTUDIO_DIFF_END:'+id));
 assert.equal(f.read({mode:'poll',id,nativeEpoch:2,recover:true}).status,'waiting');
});
test('independent windows cannot share partial bytes even with the same binding',()=>{
 unfinishedSlice();
 const other=fixture([node('unrelated tail\nGAMESTUDIO_DIFF_END:'+id)]);
 assert.equal(other.read({mode:'poll',id,recover:true}).status,'waiting');
 other.nodes.push(node(marked()));assert.equal(poll(other).patch,patch);
});
test('native frame and top-level readers keep separate partial state in the same window',()=>{
 const f=unfinishedSlice();f.nodes.splice(0,f.nodes.length,node('unrelated tail\nGAMESTUDIO_DIFF_END:'+id));
 assert.equal(f.read({mode:'poll',id,nativeFrame:true,recover:true}).status,'waiting');
});
test('a fresh begin discards unfinished bytes rather than continuing the old traversal',()=>{
 const f=unfinishedSlice();f.nodes.splice(0,f.nodes.length,node('unrelated tail\nGAMESTUDIO_DIFF_END:'+id));
 assert.equal(f.read({mode:'begin',id}).status,'waiting');
 assert.equal(poll(f).status,'waiting');
});


test('complete body observation history stays bounded without discarding current candidates',()=>{
 const f=fixture();f.read({mode:'begin',id});
 for(let i=0;i<132;i++){
  const body=patch.replace('new','new-'+i);f.nodes.splice(0,f.nodes.length,node(marked(body)));
  assert.equal(poll(f).patch,body);
 }
 const state=f.window['__gameStudioPendingDiff:'+id];
 assert.equal(state.observedBodies.size,128);assert.ok(state.observedBodyCharacters<=4194304);
});
