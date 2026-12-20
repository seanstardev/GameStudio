import {DEFAULT_THEME,readTheme} from './wrapper-theme.js';
import {ReadOnlyStorage,readEmbeddedDefaults} from './read-only-storage.js';
// Outer-host contract; the inner game has a separate per-load SDK token.
export const HOST_PROTOCOL='gamestudio.wrapper-host/v1';
const object=value=>value!==null&&typeof value==='object'&&!Array.isArray(value);
const text=value=>typeof value==='string'&&value.length>0&&value.length<=200;
export function readStartup(value){
 const fail=()=>{throw new Error('The host supplied an invalid or unsupported startup configuration.');};
 if(!object(value)||value.protocol!==HOST_PROTOCOL||!text(value.hostSessionId)||!object(value.host)||!text(value.host.name)||!text(value.host.kind))fail();
 if(value.game!==null&&(!object(value.game)||!text(value.game.id)||!text(value.game.title)))fail();
 if(!object(value.modes)||!Array.isArray(value.modes.allowed)||!value.modes.allowed.length||value.modes.allowed.length>2||new Set(value.modes.allowed).size!==value.modes.allowed.length||value.modes.allowed.some(mode=>!['editor','published'].includes(mode))||!value.modes.allowed.includes(value.modes.initial))fail();
 if(!object(value.storage)||!['host','none'].includes(value.storage.owner)||!object(value.storage.access))fail();
 for(const kind of ['data','user'])if(!['read-write','read-only','none'].includes(value.storage.access[kind])||(value.storage.owner==='none'&&value.storage.access[kind]==='read-write'))fail();
 if(!object(value.controls)||typeof value.controls.reload!=='boolean'||typeof value.controls.audio!=='boolean'||!['host','browser','disabled'].includes(value.controls.fullscreen))fail();
 if(!object(value.audio)||typeof value.audio.muted!=='boolean'||!Number.isFinite(value.audio.volume)||value.audio.volume<0||value.audio.volume>1)fail();
 if(object(value.ui)&&value.ui.modeNotifications!==undefined&&typeof value.ui.modeNotifications!=='boolean')fail();
 if(!object(value.ui)||!['host','wrapper'].includes(value.ui.studioWarnings))fail();
 // Copy only implemented fields; unknown properties never enable capabilities.
 return Object.freeze({
  protocol:HOST_PROTOCOL,hostSessionId:value.hostSessionId,
  host:Object.freeze({name:value.host.name,kind:value.host.kind}),
  game:value.game===null?null:Object.freeze({id:value.game.id,title:value.game.title}),
  modes:Object.freeze({allowed:Object.freeze([...value.modes.allowed]),initial:value.modes.initial}),
  storage:Object.freeze({owner:value.storage.owner,access:Object.freeze(Object.fromEntries(['data','user'].map(kind=>[kind,value.storage.access[kind]])))}),
  controls:Object.freeze({reload:value.controls.reload,audio:value.controls.audio,fullscreen:value.controls.fullscreen}),
  audio:Object.freeze({muted:value.audio.muted,volume:value.audio.volume}),
  theme:value.theme===undefined?DEFAULT_THEME:readTheme(value.theme),
  ui:Object.freeze({studioWarnings:value.ui.studioWarnings,modeNotifications:value.ui.modeNotifications===true})
 });
}
export class HostServices {
 constructor(transport){
  if(!transport||typeof transport.request!=='function')throw new TypeError('A host request transport is required.');
  this.transport=transport;this.configuration=null;this.readOnly=new ReadOnlyStorage();
 }
 async request(action,options={},dataWrite=false){
  if(dataWrite){
   const reply=await this.transport.request(action,options);
   if(!reply?.ok)throw new Error(reply?.error?.message||'Data save confirmation was lost.');
   return reply.value;
  }
  let timer;
  const expired=new Promise((_,reject)=>{timer=setTimeout(()=>reject(new Error('The host did not respond. Retry the connection; standalone mode was not enabled.')),30000);});
  let reply;try{reply=await Promise.race([this.transport.request(action,options),expired]);}finally{clearTimeout(timer);}
  if(!reply?.ok)throw new Error(reply?.error?.message||'The host operation failed.');
  return reply.value;
 }
 async initialize(){
  if(this.transport.protocol!==HOST_PROTOCOL)throw new Error('The declared host does not support this wrapper protocol. Update the host and reload.');
  this.configuration=readStartup(await this.request('host-startup'));
  return this.configuration;
 }
 async source(){
  const config=this.configuration;
  if(!config)throw new Error('Configure the host before loading a game.');
  const source=await this.request('game-source',{hostSessionId:config.hostSessionId});
  if(!object(source)||source.hostSessionId!==config.hostSessionId||source.gameId!==(config.game?.id??null)||!text(source.loadId)||typeof source.html!=='string'||typeof source.name!=='string'||(!config.game&&(source.html!==''||source.name!==''))||(config.game&&(!source.html||!source.name)))throw new Error('The game source does not match this host startup session.');
  if(config.storage.owner==='none')this.readOnly.records=source.html?await readEmbeddedDefaults(source.html):[];
  this.activeName=source.name;
  return source;
 }
 reload(){return this.request('game-reload-ready');}
 async storage(request){
  const config=this.configuration;
  const envelope=result=>JSON.stringify({channel:request.channel,sessionId:request.sessionId,requestId:request.requestId,ok:true,result});
  if(['read','list','save','delete'].includes(request.action)&&!['data','user'].includes(request.kind))return JSON.stringify({channel:request.channel,sessionId:request.sessionId,requestId:request.requestId,ok:false,error:{code:'invalid-kind',message:'Use data or user.'}});
  if(['read','list'].includes(request.action)&&config.storage.access[request.kind]==='none')return envelope(request.action==='read'?null:[]);
  if(['save','delete'].includes(request.action)&&config.storage.access[request.kind]!=='read-write')return JSON.stringify({channel:request.channel,sessionId:request.sessionId,requestId:request.requestId,ok:false,error:{code:'read-only',message:'Saving this record is unavailable in the current host.'}});
  const dataWrite=request.kind==='data'&&['save','delete'].includes(request.action);
  const text=config.storage.owner==='none'?await this.readOnly.storage(request):await this.request('engine',{command:'storage',projectName:this.activeName||config.game?.title||'',json:JSON.stringify(request),ack:request.action==='ack'},dataWrite);
  if(typeof text!=='string')throw new Error('The host returned an invalid storage reply.');
  const reply=JSON.parse(text);
  if(dataWrite&&(reply?.channel!==request.channel||reply.sessionId!==request.sessionId||reply.requestId!==request.requestId||typeof reply.ok!=='boolean'))
   throw new Error('Invalid Data save confirmation.');
  if(reply.ok&&request.action==='ready'){
   reply.result.records=reply.result.records.filter(record=>config.storage.access[record.kind]&&config.storage.access[record.kind]!=='none');
   reply.result.deferred=(reply.result.deferred||[]).filter(record=>config.storage.access[record.kind]&&config.storage.access[record.kind]!=='none');
   if(reply.result.capabilities){
    reply.result.capabilities.kinds=(reply.result.capabilities.kinds||[]).filter(kind=>config.storage.access[kind]&&config.storage.access[kind]!=='none');
    reply.result.capabilities.historyKinds=(reply.result.capabilities.historyKinds||[]).filter(kind=>config.storage.access[kind]==='read-write');
   }
   reply.result.status.canSave=reply.result.status.canSave&&config.storage.access.data==='read-write';
  }
  if(reply.ok&&request.action==='authoring-status')reply.result.canSave=reply.result.canSave&&config.storage.access.data==='read-write';
  return JSON.stringify(reply);
 }
 reportMode(options){return this.request('game-mode-state',{...options,hostSessionId:this.configuration.hostSessionId});}
 report(options){return this.request('game-startup-state',options);}
 log(message){return this.request('log',{message,projectName:this.configuration?.game?.title||''});}
}
