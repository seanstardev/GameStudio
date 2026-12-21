import test from 'node:test';
import assert from 'node:assert/strict';
import {mkdtempSync,readFileSync,rmSync,writeFileSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {pathToFileURL} from 'node:url';

// Load the modules Studio actually ships. The shared catalog decoder is inserted
// during packaging and has no second source file in the Shell directory.
const page=readFileSync(new URL('../../../Data/index.html',import.meta.url),'utf8');
const modules=JSON.parse(page.match(/<script type="application\/json" id="gamestudio-shell">([\s\S]*?)<\/script>/)[1]);
const directory=mkdtempSync(join(tmpdir(),'gs-host-test-'));
test.after(()=>rmSync(directory,{recursive:true,force:true}));
writeFileSync(join(directory,'package.json'),'{"type":"module"}');
for(const file of ['host-startup.js','wrapper-theme.js','read-only-storage.js','authored-data.js','storage-values.js','catalog-codec.js']){
 writeFileSync(join(directory,file),modules[file]);
}
const {HOST_PROTOCOL,HostServices,readStartup}=await import(pathToFileURL(join(directory,'host-startup.js')));
const {ReadOnlyStorage}=await import(pathToFileURL(join(directory,'read-only-storage.js')));
const packet=()=>({protocol:HOST_PROTOCOL,hostSessionId:'host-1',host:{name:'Fixture',kind:'player'},game:{id:'game-1',title:'Fixture'},modes:{allowed:['published'],initial:'published'},storage:{owner:'host',access:{data:'read-only',user:'read-write',settings:'none'}},controls:{reload:true,fullscreen:'browser',audio:true},audio:{muted:false,volume:.8},ui:{studioWarnings:'host'}});
test('Data writes stay pending past 30 seconds while other requests remain bounded',async t=>{
 const config=packet();config.storage.access.data='read-write';
 const request={channel:'c',sessionId:'s',requestId:'r',action:'save',kind:'data'};
 let finish;
 const host=new HostServices({protocol:HOST_PROTOCOL,request:action=>action==='host-startup'?{ok:true,value:config}:new Promise(resolve=>{finish=resolve;})});
 await host.initialize();
 t.mock.timers.enable({apis:['setTimeout']});
 const pending=host.storage(request);
 t.mock.timers.tick(35000);
 finish({ok:true,value:JSON.stringify({...request,ok:true,result:{revision:'new'}})});
 assert.equal(JSON.parse(await pending).result.revision,'new');
 const read=host.storage({...request,action:'read'});
 t.mock.timers.tick(31000);
 await assert.rejects(read,/did not respond/);
 const broken=host.storage(request);
 finish({ok:true,value:JSON.stringify({...request,requestId:'wrong',ok:true})});
 await assert.rejects(broken,/Invalid Data/);
});
test('startup copies validated capabilities, ignoring future properties',()=>{
 const input=packet();input.controls.futureWrite=true;
 const config=readStartup(input);input.modes.allowed.push('editor');input.storage.access.data='read-write';
 assert.deepEqual(config.modes.allowed,['published']);assert.equal(config.storage.access.data,'read-only');assert.equal(config.controls.futureWrite,undefined);assert.equal(Object.isFrozen(config.storage.access),true);
});
test('invalid required values fail rather than selecting standalone defaults',()=>{
 for(const alter of [p=>p.protocol='v999',p=>p.hostSessionId='',p=>p.game={},p=>p.modes.initial='editor',p=>p.modes.allowed=['published','published'],p=>p.storage.access.data='write',p=>p.storage.owner='none',p=>p.audio.volume=NaN,p=>p.controls.audio=undefined,p=>p.controls.fullscreen='yes',p=>p.ui.studioWarnings='unknown']){
  const input=packet();alter(input);assert.throws(()=>readStartup(input),/invalid or unsupported/);
 }
 assert.throws(()=>readStartup(null));
});
test('host presence with incompatible transport is an error without source reads',async()=>{
 let calls=0;const host=new HostServices({request:async()=>{calls++;}});
 await assert.rejects(host.initialize(),/does not support/);assert.equal(calls,0);
});
test('a rejected startup does not load a source or create local services',async()=>{
 const calls=[];const host=new HostServices({protocol:HOST_PROTOCOL,request:async action=>{calls.push(action);return {ok:false,error:{message:'offline'}};}});
 await assert.rejects(host.initialize(),/offline/);await assert.rejects(host.source(),/Configure/);assert.deepEqual(calls,['host-startup']);
});
test('source replies must match the configured host and game',async()=>{
 let source={hostSessionId:'host-1',gameId:'game-1',loadId:'load-1',name:'Fixture',html:'<!doctype html>'};
 const host=new HostServices({protocol:HOST_PROTOCOL,request:async action=>({ok:true,value:action==='host-startup'?packet():source})});
 await host.initialize();assert.equal((await host.source()).loadId,'load-1');
 for(const change of [{hostSessionId:'old-host'},{gameId:'old-game'},{loadId:''},{html:23},{name:''}]){
  const saved=source;source={...source,...change};await assert.rejects(host.source(),/does not match/);source=saved;
 }
});
test('empty hosted workspace is explicit and cannot return an unrelated game',async()=>{
 const config=packet();config.game=null;
 let html='';const host=new HostServices({protocol:HOST_PROTOCOL,request:async action=>({ok:true,value:action==='host-startup'?config:{hostSessionId:'host-1',gameId:null,loadId:'empty',name:'',html}})});
 await host.initialize();assert.equal((await host.source()).html,'');html='unexpected';await assert.rejects(host.source());
});
test('local adapter answers readiness, reads defaults and refuses every mutation',async()=>{
 const local=new ReadOnlyStorage();local.records=[{kind:'data',key:'scene-layout',revision:'r1',payload:{x:5}}];
 const invoke=async(action,fields={})=>JSON.parse(await local.storage({channel:'gamestudio.storage/v1',sessionId:'s',requestId:'r',action,...fields}));
 const ready=await invoke('ready');assert.equal(ready.ok,true);assert.equal(ready.result.available,false);assert.equal(ready.result.status.canSave,false);assert.equal(ready.result.records[0].payload.x,5);
 assert.equal((await invoke('read',{kind:'data',key:'scene-layout'})).result.revision,'r1');assert.equal((await invoke('read',{kind:'user',key:'slot-1'})).result,null);
 for(const action of ['save','delete'])for(const kind of ['data','user']){const reply=await invoke(action,{kind,key:'slot-1'});assert.equal(reply.ok,false);assert.equal(reply.error.code,'read-only');}
 assert.equal(local.records[0].payload.x,5);await assert.rejects(local.storage({action:'read',kind:'data',key:'../secret'}));
});

test('host access restrictions filter private reads and authored save status',async()=>{
 const config=packet();let reads=0;
 const host=new HostServices({protocol:HOST_PROTOCOL,request:async action=>{
  if(action==='host-startup')return {ok:true,value:config};
  reads++;return {ok:true,value:JSON.stringify({ok:true,result:{records:[{kind:'data'},{kind:'settings'},{kind:'user'}],deferred:[{kind:'settings'}],status:{canSave:true}}})};
 }});
 await host.initialize();
 assert.equal(JSON.parse(await host.storage({action:'read',kind:'settings'})).error.code,'invalid-kind');assert.equal(reads,0);
 const ready=JSON.parse(await host.storage({action:'ready'}));assert.deepEqual(ready.result.records,[{kind:'data'},{kind:'user'}]);assert.deepEqual(ready.result.deferred,[]);assert.equal(ready.result.status.canSave,false);
});

test('large standalone defaults use bounded initialization and deferred reads',async()=>{
 const local=new ReadOnlyStorage();local.records=[{kind:'data',key:'large',revision:'r1',payload:{text:'x'.repeat(300000)}}];
 const reply=JSON.parse(await local.storage({channel:'c',sessionId:'s',requestId:'r',action:'ready'}));
 assert.deepEqual(reply.result.records,[]);assert.deepEqual(reply.result.deferred,[{kind:'data',key:'large'}]);
 const read=JSON.parse(await local.storage({channel:'c',sessionId:'s',requestId:'r2',action:'read',kind:'data',key:'large'}));
 assert.equal(read.result.payload.text.length,300000);assert.equal(reply.result.status.canSave,false);
});


test('confirmed-mode notifications require an explicit boolean host capability',()=>{
 const input=packet();assert.equal(readStartup(input).ui.modeNotifications,false);
 input.ui.modeNotifications=true;assert.equal(readStartup(input).ui.modeNotifications,true);
 input.ui.modeNotifications='yes';assert.throws(()=>readStartup(input),/invalid or unsupported/);
});


test('checkpoint Editor and Published presentation cannot elevate read-only storage',async()=>{
 const config=packet();config.host.kind='checkpoint-preview';
 config.modes={allowed:['editor','published'],initial:'published'};
 config.storage.access={data:'read-only',user:'read-only',settings:'read-only'};
 let engineCalls=0;
 const host=new HostServices({protocol:HOST_PROTOCOL,request:async action=>{
  if(action==='host-startup')return {ok:true,value:config};
  engineCalls++;return {ok:true,value:JSON.stringify({ok:true,result:{records:[],deferred:[],status:{canSave:true}}})};
 }});
 await host.initialize();assert.deepEqual(host.configuration.modes.allowed,['editor','published']);
 for(const kind of ['data','user'])for(const action of ['save','delete']){
  const reply=JSON.parse(await host.storage({channel:'c',sessionId:'s',requestId:kind+action,action,kind,key:'probe'}));
  assert.equal(reply.ok,false);assert.equal(reply.error.code,'read-only');
 }
 assert.equal(engineCalls,0);
 const ready=JSON.parse(await host.storage({action:'ready'}));assert.equal(ready.result.status.canSave,false);
});


test('startup theme is copied and invalid themes fail without a silent fallback',()=>{
 const input=packet();input.theme={name:'Plum',version:4,colours:{'#020617':'#123456'}};
 const config=readStartup(input);input.theme.colours['#020617']='#ffffff';
 assert.equal(config.theme.name,'Plum');assert.equal(config.theme.colours['#020617'],'#123456');
 assert.ok(Object.isFrozen(config.theme.colours));assert.equal(readStartup(packet()).theme.name,'Default');
 input.theme.version=-1;assert.throws(()=>readStartup(input),/invalid wrapper theme/);
});
