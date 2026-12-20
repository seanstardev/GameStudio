const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');

const origin='https://studio.invalid';
const source=fs.readFileSync(path.join(__dirname,'../Engine/WrapperBridgeScript.cs'),'utf8');
const literal=source.match(/Script = """([\s\S]*?)""";/);
assert.ok(literal,'Production studio bridge script must be available');
const script=literal[1].replace('EXPECTED_ORIGIN',JSON.stringify(origin));
function browserContext(actualOrigin=origin,frame=false,pathname='/index.html'){
 const messages=[],events=[],listeners=new Map(),timers=new Map();let listener,sequence=0;
 const window={};window.top=frame?{}:window;
 const context={window,location:{origin:actualOrigin,pathname},
  addEventListener:(name,handler)=>listeners.set(name,handler),
  setTimeout:handler=>{timers.set(++sequence,handler);return sequence;},clearTimeout:id=>timers.delete(id),
  chrome:{webview:{addEventListener:(name,handler)=>{assert.equal(name,'message');listener=handler;},
   postMessage:message=>messages.push(JSON.parse(message))}}};
 window.dispatchEvent=event=>events.push(event);
 vm.runInNewContext(script,context);
 return {window,messages,events,timers,close:()=>listeners.get('pagehide')(),reply:data=>listener({data})};
}
test('only Data mutations wait for the actual desktop reply or teardown',async()=>{
 const page=browserContext();
 const send=(kind,action)=>page.window.gameStudioDesktop.request('engine',{command:'storage',json:JSON.stringify({kind,action})});
 const save=send('data','save'),remove=send('data','delete');
 assert.equal(page.timers.size,0);
 const read=assert.rejects(send('data','read'),/did not respond/);
 const user=assert.rejects(send('user','save'),/did not respond/);
 assert.equal(page.timers.size,2);
 for(const timer of page.timers.values())timer();
 await Promise.all([read,user]);
 page.reply({channel:'gamestudio-project',id:page.messages[0].id,result:{ok:true,value:'saved'}});
 assert.equal((await save).value,'saved');
 page.close();
 await assert.rejects(remove,/closed/);
 assert.equal(page.messages.length,4);
});
test('retired activity pushes are ignored by the transport; native board owns activity presentation',()=>{
 const page=browserContext();page.reply({channel:'gamestudio-activity',activities:[{phase:'waiting'}]});
 assert.equal(page.messages.length,0);assert.equal(page.events.length,0);
});
test('host source replies preserve Unicode without a retired base64 filesystem adapter',async()=>{
 const page=browserContext(),html='A tree: ü 🌲';
 const pending=page.window.gameStudioDesktop.request('game-source',{gameId:'fixture'});
 const request=page.messages[0];assert.equal(request.action,'game-source');assert.equal(request.options.gameId,'fixture');
 page.reply({channel:'gamestudio-project',id:request.id,result:{ok:true,value:{html}}});
 assert.equal((await pending).value.html,html);assert.equal(page.timers.size,0);
});
test('provider origins, non-wrapper paths and child frames receive no native interface',()=>{
 for(const page of [browserContext('https://chatgpt.com'),browserContext(origin,true),browserContext(origin,false,'/game.html')])
  assert.equal(page.window.gameStudioDesktop,undefined);
});
test('only matching replies resolve a request and native errors are preserved',async()=>{
 const page=browserContext();let resolved=false;
 const pending=page.window.gameStudioDesktop.request('host-startup').then(value=>{resolved=true;return value;});
 const request=page.messages[0];page.reply({channel:'other',id:request.id,result:{ok:true}});
 page.reply({channel:'gamestudio-project',id:'unknown',result:{ok:true}});await Promise.resolve();assert.equal(resolved,false);
 page.reply({channel:'gamestudio-project',id:request.id,result:{ok:false,error:{name:'NotFoundError',message:'Missing'}}});
 const result=await pending;assert.equal(result.ok,false);assert.equal(result.error.name,'NotFoundError');
});
test('source requests remain independent and fresh, including concurrent game identities',async()=>{
 const page=browserContext(),pending=[];
 for(const gameId of ['One','Two','One'])pending.push(page.window.gameStudioDesktop.request('game-source',{gameId}));
 assert.equal(page.messages.length,3);assert.equal(new Set(page.messages.map(message=>message.id)).size,3);
 for(const [index,request] of page.messages.entries())page.reply({channel:'gamestudio-project',id:request.id,result:{ok:true,value:{html:String(index)}}});
 assert.deepEqual((await Promise.all(pending)).map(result=>result.value.html),['0','1','2']);
});
test('page teardown rejects and drains every pending request without selecting standalone mode',async()=>{
 const page=browserContext(),one=page.window.gameStudioDesktop.request('host-startup'),two=page.window.gameStudioDesktop.request('game-source');
 const checks=Promise.all([assert.rejects(one,/wrapper document closed/),assert.rejects(two,/wrapper document closed/)]);
 page.close();await checks;assert.equal(page.timers.size,0);assert.equal(page.window.gameStudioDesktop.protocol,'gamestudio.wrapper-host/v1');
});
test('host timeout rejects explicitly without a standalone fallback',async()=>{
 const page=browserContext(),pending=page.window.gameStudioDesktop.request('host-startup');
 const check=assert.rejects(pending,/standalone mode was not enabled/);[...page.timers.values()][0]();await check;
 assert.equal(page.window.gameStudioDesktop.protocol,'gamestudio.wrapper-host/v1');
});


test('a retiring document cannot report its rejected startup request into a replacement navigation',async()=>{
 const oldPage=browserContext(),nextPage=browserContext();
 const source=oldPage.window.gameStudioDesktop.request('game-source');
 const failure=source.catch(error=>oldPage.window.gameStudioDesktop.request('game-startup-state',{
  version:1,sessionId:'',phase:'failed',reason:error.message
 }));
 const rejected=assert.rejects(failure,/wrapper document closed/);
 oldPage.close();await Promise.resolve();
 assert.equal(oldPage.messages.length,1,'teardown catch must not post a new startup fault');
 await rejected;
 assert.equal(oldPage.timers.size,0);
 const startup=nextPage.window.gameStudioDesktop.request('host-startup');
 nextPage.reply({channel:'gamestudio-project',id:nextPage.messages[0].id,result:{ok:true}});
 assert.equal((await startup).ok,true);
 for(const action of ['engine','game-startup-state','game-mode-state','host-startup','log'])
  await assert.rejects(oldPage.window.gameStudioDesktop.request(action),/wrapper document closed/);
 assert.equal(oldPage.messages.length,1);assert.equal(oldPage.timers.size,0);
});
