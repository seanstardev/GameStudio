import {readGameHost} from '../game-startup.js';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';
import {test} from 'node:test';
import {LifecycleSession,LIFECYCLE_CHANNEL} from '../lifecycle-session.js';
const source=fs.readFileSync(new URL('../game-lifecycle-sdk.js',import.meta.url),'utf8').replace(/^import [^\n]*\n/gm,'').replace('export const gameHost=','const gameHost=');
function fixture(hosted){const listeners={},sent=[],timers=new Map();let n=0;const parent={postMessage:text=>sent.push(JSON.parse(text))},window={addEventListener:(name,fn)=>listeners[name]=fn};window.parent=hosted?parent:window;vm.runInNewContext(source,{readGameHost,window,document:{getElementById:()=>hosted?{textContent:JSON.stringify({channel:'gamestudio.storage/v1',sessionId:'s',modes:{channel:'gamestudio.mode/v1',initialMode:'editor',requestId:'initial'},lifecycle:LIFECYCLE_CHANNEL})}:null},setTimeout:fn=>{timers.set(++n,fn);return n;},clearTimeout:id=>timers.delete(id),console});return{window,parent,listeners,sent,timers};}
test('final readiness is explicit, acknowledged, idempotent and session-bound',async()=>{
 const f=fixture(true);assert.equal(f.sent.length,0);const ready=f.window.gameHost.ready();assert.equal(ready,f.window.gameHost.ready());const message=f.sent[0];
 f.listeners.message({source:{},data:JSON.stringify({...message,action:'ack',ok:true})});assert.equal(f.timers.size,1);
 f.listeners.message({source:f.parent,data:JSON.stringify({...message,sessionId:'old',action:'ack',ok:true})});assert.equal(f.timers.size,1);
 f.listeners.message({source:f.parent,data:JSON.stringify({...message,action:'ack',ok:true})});await ready;assert.equal(f.timers.size,0);assert.equal(f.sent.length,1);
});
test('standalone ready needs no host, while hosted timeout/failure and teardown remain explicit',async()=>{
 const alone=fixture(false);await alone.window.gameHost.ready();assert.equal(alone.sent.length,0);
 const f=fixture(true),pending=f.window.gameHost.ready(),rejected=assert.rejects(pending,/10 seconds/);f.timers.values().next().value();await rejected;
 f.window.gameHost.fail(new Error('startup failed'));assert.equal(f.sent.at(-1).action,'failed');
 const closing=fixture(true),wait=closing.window.gameHost.ready();closing.listeners.pagehide();await assert.rejects(wait,/session ended/);
});
test('host refuses final readiness before mode decision and rejects forged, extra-field and stale messages',()=>{
 const sent=[],states=[],frame={contentWindow:{postMessage:text=>sent.push(JSON.parse(text))}};let modeReady=false;
 const session=new LifecycleSession(frame,s=>states.push(s),()=>({ready:modeReady}));session.begin('s');
 const message={channel:LIFECYCLE_CHANNEL,sessionId:'s',action:'ready',requestId:'r'};const event={source:frame.contentWindow,data:JSON.stringify(message)};
 assert.equal(session.accept({...event,source:{}}),false);assert.equal(session.accept({...event,data:JSON.stringify({...message,extra:true})}),false);session.accept(event);assert.equal(sent.at(-1).ok,false);
 modeReady=true;session.accept(event);assert.equal(sent.at(-1).ok,true);assert.equal(states.at(-1).ready,true);session.end();assert.equal(session.accept(event),false);
});

test('reported startup failure retains frame/session guards and clears readiness with a bounded reason',()=>{
 const states=[],frame={contentWindow:{postMessage(){}}};
 const session=new LifecycleSession(frame,state=>states.push(state),()=>({ready:true}));session.begin('current');
 session.accept({source:frame.contentWindow,data:JSON.stringify({channel:LIFECYCLE_CHANNEL,sessionId:'current',action:'ready',requestId:'ready'})});
 assert.equal(states.at(-1).ready,true);
 const failed={channel:LIFECYCLE_CHANNEL,sessionId:'current',action:'failed',reason:'Required service failed'};
 const accept=(message=failed,source=frame.contentWindow)=>session.accept({source,data:JSON.stringify(message)});
 assert.equal(accept(failed,{}),false);assert.equal(accept({...failed,sessionId:'old'}),false);
 assert.equal(accept({...failed,reason:''}),false);assert.equal(accept({...failed,reason:'x'.repeat(501)}),false);assert.equal(accept({...failed,extra:true}),false);
 assert.equal(states.at(-1).ready,true);
 assert.equal(accept(),true);assert.deepEqual(states.at(-1),{ready:false,reason:'Required service failed'});
 session.end();assert.equal(accept(),false);
});
