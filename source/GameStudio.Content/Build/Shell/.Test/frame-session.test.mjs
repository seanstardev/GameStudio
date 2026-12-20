import test from 'node:test';
import assert from 'node:assert/strict';
import {FrameSession,STORAGE_CHANNEL} from '../frame-session.js';
function fixture(){
 const navigations=[];
 const frame={contentWindow:{postMessage(){}},setAttribute(){},set srcdoc(value){navigations.push(value);}};
 return {session:new FrameSession(frame),navigations,frame};
}
test('ending an unused frame cannot queue a blank navigation ahead of its first game',()=>{
 const {session,navigations}=fixture();
 session.end();session.end();
 assert.deepEqual(navigations,[]);
 session.launch('<p>First game</p>',{sessionId:'first'});
 assert.equal(navigations.length,1);assert.ok(navigations[0].endsWith('<p>First game</p>'));
});
test('ending an active frame revokes storage identity and unloads it exactly once',()=>{
 const {session,navigations,frame}=fixture();session.launch('<p>Game</p>',{sessionId:'old'});
 const event={source:frame.contentWindow,data:JSON.stringify({channel:STORAGE_CHANNEL,sessionId:'old',requestId:'r1',action:'ready'})};
 const context=session.accept(event);assert.ok(context);
 session.end();session.end();
 assert.equal(session.current(context),false);assert.equal(session.accept(event),null);
 assert.equal(navigations.length,2);assert.equal(navigations[1],'');
});
