import {readGameHost} from '../game-startup.js';
import fs from 'node:fs';
import vm from 'node:vm';
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {ModeSession} from '../mode-session.js';
import {MODE_CHANNEL,isMode,readModeMessage} from '../mode-values.js';

const source=fs.readFileSync(new URL('../game-mode-sdk.js',import.meta.url),'utf8').replace(/^import [^\n]*\n/gm,'').replace('export const gameMode=','const gameMode=');
const flush=()=>new Promise(resolve=>setImmediate(resolve));
function game(hosted=true){
 const listeners={},sent=[],parent={postMessage:text=>sent.push(JSON.parse(text))};
 const window={addEventListener:(name,fn)=>listeners[name]=fn};window.parent=hosted?parent:window;
 const document={documentElement:{dataset:{}},getElementById:()=>hosted?{textContent:JSON.stringify({channel:'gamestudio.storage/v1',sessionId:'session',lifecycle:'gamestudio.lifecycle/v1',modes:{channel:MODE_CHANNEL,initialMode:'editor',requestId:'initial'}})}:null};
 vm.runInNewContext(source,{readGameHost,window,document,MODE_CHANNEL,isMode,readModeMessage,Map,Error,JSON,Object,Promise,String});
 const request=(mode,id='mode-one',extra={},from=parent)=>listeners.message({source:from,data:JSON.stringify({channel:MODE_CHANNEL,sessionId:'session',requestId:id,action:'request',mode,...extra})});
 return {window,document,listeners,sent,request};
}
function host(t){
 const sent=[],frame={contentWindow:{postMessage:text=>sent.push(JSON.parse(text))}},states=[];
 const session=new ModeSession(frame,state=>states.push(state));t.after(()=>session.end());session.begin('session');
 const reply=(fields,source=frame.contentWindow)=>session.accept({source,data:JSON.stringify({channel:MODE_CHANNEL,sessionId:'session',requestId:session.wait?.id,action:session.wait?.initial?'ready':'result',...fields})});
 return {session,frame,sent,states,reply};
}

test('standalone initializes Published without host traffic or a local mode-request API',async()=>{
 const f=game(false),seen=[];assert.equal(f.window.gameMode.current,'published');
 await f.window.gameMode.initialize((mode,context)=>{seen.push([mode,context.initial,context.current]);return {accepted:true};});
 assert.deepEqual(seen,[['published',true,'published']]);assert.equal(f.sent.length,0);assert.equal(f.document.documentElement.dataset.gameMode,'published');assert.equal(f.window.gameMode.request,undefined);assert.ok(Object.isFrozen(f.window.gameMode));
});

test('Studio startup awaits the game decision before confirming Editor',async()=>{
 const f=game();let release;const initialized=f.window.gameMode.initialize(mode=>new Promise(resolve=>release=()=>resolve({accepted:true})));
 assert.equal(f.window.gameMode.current,'published');assert.equal(f.sent.length,0);release();await initialized;
 assert.equal(f.window.gameMode.current,'editor');assert.equal(f.sent[0].action,'ready');assert.equal(f.sent[0].requestId,'initial');assert.equal(f.sent[0].accepted,true);
});

test('game may refuse initial Editor or Published transition with a clear reason',async()=>{
 const f=game();await f.window.gameMode.initialize(()=>({accepted:false,reason:'No editor is available.'}));
 assert.equal(f.window.gameMode.current,'published');assert.equal(f.sent[0].reason,'No editor is available.');
 const g=game();await g.window.gameMode.initialize((mode,context)=>context.initial?{accepted:true}:{accepted:false,reason:'Save or cancel your edits first.'});
 g.request('published');await flush();assert.equal(g.window.gameMode.current,'editor');assert.equal(g.sent.at(-1).mode,'editor');assert.equal(g.sent.at(-1).accepted,false);
});

test('forged, stale, oversized and invalid commands never invoke the game handler',async()=>{
 const f=game();let calls=0;await f.window.gameMode.initialize(()=>{calls++;return {accepted:true};});
 f.request('published','bad-source',{},{});f.request('published','old',{sessionId:'old'});f.request('wrong');f.request('published','extra',{payload:'unexpected'});
 f.listeners.message({source:f.window.parent,data:'x'.repeat(4097)});await flush();assert.equal(calls,1);assert.equal(f.window.gameMode.current,'editor');
});

test('duplicate commands replay confirmation without applying twice; pagehide cuts off late replies',async()=>{
 const f=game();let calls=0,release;await f.window.gameMode.initialize((mode,context)=>{calls++;return context.initial?{accepted:true}:new Promise(resolve=>release=()=>resolve({accepted:true}));});
 f.request('published');f.request('published');release();await flush();assert.equal(calls,2);
 const count=f.sent.length;f.request('published');await flush();assert.equal(calls,2);assert.equal(f.sent.length,count+1);
 const g=game();let finish;await g.window.gameMode.initialize((mode,context)=>context.initial?{accepted:true}:new Promise(resolve=>finish=resolve));
 g.request('published');g.listeners.pagehide();finish({accepted:true});await flush();assert.equal(g.sent.length,1);assert.equal(g.window.gameMode.current,'editor');
});

test('missing decisions and unexplained refusals report failure without changing the confirmed mode',async()=>{
 for(const result of [undefined,{accepted:false},{accepted:false,reason:'x'.repeat(501)}]){
  const f=game();await f.window.gameMode.initialize((mode,context)=>context.initial?{accepted:true}:result);f.request('published');await flush();
  assert.equal(f.window.gameMode.current,'editor');assert.equal(f.sent.at(-1).accepted,false);assert.ok(f.sent.at(-1).reason.length>0);
 }
});

test('host selection changes only after exact frame/session/request confirmation',async t=>{
 const f=host(t);assert.equal(f.session.snapshot.mode,null);assert.equal(f.session.snapshot.pending,'editor');
 assert.equal(f.reply({mode:'editor',accepted:true},{}),false);assert.equal(f.reply({mode:'editor',accepted:true,sessionId:'old'}),false);assert.equal(f.reply({mode:'published',accepted:true}),false);
 f.reply({mode:'editor',accepted:true});assert.equal(f.session.snapshot.mode,'editor');
 const pending=f.session.request('published');assert.equal(f.session.snapshot.mode,'editor');assert.equal(f.session.snapshot.pending,'published');
 f.reply({mode:'editor',accepted:false,reason:'Save or cancel first.'});assert.equal((await pending).accepted,false);assert.equal(f.session.snapshot.mode,'editor');assert.equal(f.session.snapshot.reason,'Save or cancel first.');
 const accepted=f.session.request('published');f.reply({mode:'published',accepted:true});assert.equal((await accepted).accepted,true);assert.equal(f.session.snapshot.mode,'published');
});

test('hard source replacement ends a pending mode request and rejects its late acknowledgement',async t=>{
 const f=host(t);f.reply({mode:'editor',accepted:true});const pending=f.session.request('published');const old=f.sent.at(-1);
 f.session.begin('new-load');assert.equal((await pending).accepted,false);assert.equal(f.session.snapshot.pending,'editor');
 assert.equal(f.session.accept({source:f.frame.contentWindow,data:JSON.stringify({...old,action:'result',accepted:true})}),false);assert.equal(f.session.snapshot.mode,null);
});

test('a delayed confirmation produces a notice without inventing success, unlocking or reissuing',async t=>{
 const set=globalThis.setTimeout,clear=globalThis.clearTimeout;let notice;
 globalThis.setTimeout=fn=>{notice=fn;return 1;};globalThis.clearTimeout=()=>{};
 try{
  const f=host(t);f.reply({mode:'editor',accepted:true});const pending=f.session.request('published');notice();
  assert.equal(f.session.snapshot.mode,'editor');assert.equal(f.session.snapshot.pending,'published');assert.match(f.session.snapshot.reason,/not confirmed/);
  assert.equal((await f.session.request('editor')).accepted,false);assert.equal(f.sent.length,1);
  f.reply({mode:'published',accepted:true});assert.equal((await pending).accepted,true);assert.equal(f.session.snapshot.reason,'');
 }finally{globalThis.setTimeout=set;globalThis.clearTimeout=clear;}
});

test('message schema is narrow and bounds refusal text',()=>{
 const base={channel:MODE_CHANNEL,sessionId:'session',requestId:'one',action:'result',mode:'published',accepted:false,reason:'Busy'};
 assert.ok(readModeMessage(JSON.stringify(base),'session'));
 for(const change of [{accepted:true},{reason:''},{reason:'x'.repeat(501)},{mode:'other'},{action:'save'},{path:'data/editor/x.json'}])assert.equal(readModeMessage(JSON.stringify({...base,...change}),'session'),null);
});


test('independent retained game sessions keep their own confirmed mode and refusal',async t=>{
 const a=host(t),b=host(t);a.reply({mode:'editor',accepted:true});b.reply({mode:'editor',accepted:true});
 const pending=a.session.request('published');a.reply({mode:'published',accepted:true});await pending;
 assert.equal(a.session.snapshot.mode,'published');assert.equal(b.session.snapshot.mode,'editor');assert.equal(b.sent.length,0);
 const refused=b.session.request('published');b.reply({mode:'editor',accepted:false,reason:'Save changes first.'});await refused;
 assert.equal(a.session.snapshot.reason,'');assert.equal(b.session.snapshot.reason,'Save changes first.');
 await b.session.request('editor');assert.equal(b.session.snapshot.reason,'');assert.equal(b.sent.length,1);
});

test('reload can explicitly retain Published while fresh startup still defaults to Editor',t=>{
 const f=host(t);f.session.begin('session','published');
 assert.equal(f.session.bootstrap.initialMode,'published');assert.equal(f.session.snapshot.pending,'published');
 f.reply({mode:'published',accepted:true});assert.equal(f.session.snapshot.mode,'published');assert.equal(f.session.snapshot.ready,true);
 assert.throws(()=>f.session.begin('session','invalid'),/Editor or Play/);assert.equal(f.session.snapshot.mode,'published');
 f.session.begin('fresh');assert.equal(f.session.bootstrap.initialMode,'editor');assert.equal(f.session.snapshot.pending,'editor');
});
