import {readGameHost} from './game-startup.js';
// Game Studio SDK — framework-owned implementation; game code uses its public interfaces.
import {authoredRecord,authoredRecords} from './authored-data.js';
import {createDataManager} from './data-document.js';
import {openPlayerStore} from './player-store.js';
import {validateKey,validateJson} from './storage-values.js';
// Embedded in each game's catalog as host/storage.js. No native or filesystem API.
const CHANNEL='gamestudio.storage/v1';
const bootstrap=readGameHost(window,document);
const hosted=bootstrap!==null;
const pending=new Map();let sequence=0,initial=[],ended=false;
const clone=value=>structuredClone(value);
let authoringStatus={version:0,canSave:false,changesAtRisk:false};
const statusListeners=new Set();
function acceptStatus(value){if(!value||!Number.isSafeInteger(value.version)||value.version<authoringStatus.version||typeof value.canSave!=='boolean'||typeof value.changesAtRisk!=='boolean')return;authoringStatus={...value};for(const listener of statusListeners){try{listener({...authoringStatus});}catch{}}}
function embeddedEntries(){const text=(document.getElementById('gamestudio-bundle')?.textContent||'').trim();return text?JSON.parse(text).entries:[];}
const failure=(code,message,extra={})=>Object.assign(new Error(message),{code,...extra});
window.addEventListener('message',event=>{
 if(!hosted||event.source!==window.parent||typeof event.data!=='string'||event.data.length>16*1024*1024)return;
 let reply;try{reply=JSON.parse(event.data);}catch{return;}
 if(reply?.channel!==CHANNEL||reply.sessionId!==bootstrap.sessionId)return;
 if(bootstrap.progressReset && reply.action==='hold-data' && event.ports[0]){
  event.ports[0].postMessage(documents.holdForReset());
  return;
 }
 if(bootstrap.progressReset && reply.action==='release-data'){documents.releaseReset();return;}
 if(reply.action==='status'){acceptStatus(reply.status);return;}
 const item=pending.get(reply.requestId);if(!item)return;
 pending.delete(reply.requestId);clearTimeout(item.timeout);
 if(item.receipt)acknowledge(reply.requestId);
 if(reply.ok===true)item.resolve(reply.result);
 else item.reject(failure(reply.error?.code||'storage-error',reply.error?.message||'Storage operation failed.',{currentRevision:reply.error?.currentRevision}));
});
window.addEventListener('pagehide',event=>{if(event?.persisted)return;ended=true;player?.close();for(const item of pending.values()){clearTimeout(item.timeout);item.reject(failure('session-ended','The game session ended.'));}pending.clear();});
function request(action,fields={}){
 if(ended)return Promise.reject(failure('session-ended','The game session ended.'));
 if(!hosted)return Promise.reject(failure('unavailable','Persistent storage is available only inside Game Studio.'));
 if(pending.size>=32)return Promise.reject(failure('busy','Too many storage requests are pending.'));
 const requestId='request-'+(++sequence);
 let text;try{text=JSON.stringify({channel:CHANNEL,sessionId:bootstrap.sessionId,requestId,action,...fields},(_,value)=>{
  if(typeof value==='function'||typeof value==='symbol'||typeof value==='bigint'||value===undefined||(typeof value==='number'&&!Number.isFinite(value)))throw failure('invalid-payload','Use finite JSON values only.');return value;
 });}catch(error){return Promise.reject(error);}
 if(new TextEncoder().encode(text).length>2*1024*1024+2048)return Promise.reject(failure('quota','Storage request exceeds 2 MiB.'));
 return new Promise((resolve,reject)=>{
  const dataWrite=fields.kind==='data'&&(action==='save'||action==='delete');
  const timeout=dataWrite?null:setTimeout(()=>{pending.delete(requestId);reject(failure('timeout','Storage acknowledgement did not arrive.',{requestId}));},30000);
  pending.set(requestId,{resolve,reject,timeout,receipt:fields.receipt===true});window.parent.postMessage(text,'*');
 });
}
// Only a definitive rejection can trigger Studio's discard policy.
let discarded=false;
function discardChanges(error){
 if(bootstrap?.retainEditsOnFailure || discarded)return;
 discarded=true;
 const reason='Save failed. Unsaved edits were discarded. '+String(error?.message||error||'Storage error.').slice(0,350);
 if(hosted&&!ended)window.parent.postMessage(JSON.stringify({channel:CHANNEL,sessionId:bootstrap.sessionId,requestId:'discard-'+(++sequence),action:'discard',reason}),'*');
}
async function mutation(action,fields){
 if(discarded)throw failure('discarded','Unsaved edits were discarded; wait for the committed game to reload.');
 return request(action,{...fields,receipt:true});
}
function acknowledge(targetRequestId){
 if(!hosted)return;
 const requestId='request-'+(++sequence);
 window.parent.postMessage(JSON.stringify({channel:CHANNEL,sessionId:bootstrap.sessionId,requestId,action:'ack',targetRequestId}),'*');
}
function revision(options){if(!options||!Object.hasOwn(options,'expectedRevision'))throw failure('revision-required','Supply the read revision, or null to create a missing record.');return options.expectedRevision;}
function userWrite(kind,key){
 validateKey(kind,key);
 if(kind!=='user')throw failure('invalid-request','Use openDataDocument() for authored Data changes.');
}
// User progress is independent of authored edits. A slot that failed to
// load or lost a race must be deliberately reloaded before any further save.
let player=null, userAccess='unavailable';
const pauses=new Map(), activeSlots=new Set();
function userStatus(key=readyKey){
 validateKey('user',key);
 const reason=pauses.get(key) ?? (userAccess==='ready'?null:userAccess);
 return {canSave:!reason,reason};
}
function userError(error){
 const code=error.name==='QuotaExceededError'?'quota':
  typeof error.code==='string'?error.code:'storage-error';
 return failure(code,error.message||'Could not access progress.',{currentRevision:error.currentRevision});
}
async function readUser(key){
 validateKey('user',key);
 if(ended)throw failure('session-ended','The game session ended.');
 try{
  if(hosted)return await request('read',{kind:'user',key});
  if(!player)throw failure('unavailable','Player storage is unavailable.');
  return await player.read(key);
 }catch(error){
  const problem=userError(error);
  pauses.set(key,problem.code);
  throw problem;
 }
}
async function loadUser(key,decode){
 validateKey('user',key);
 if(typeof decode!=='function')throw new TypeError('A progress decoder is required.');
 if(activeSlots.has(key))throw failure('busy','A progress operation is pending.');
 activeSlots.add(key);
 try{
  const record=await readUser(key);
  if(record!==null){
   try{
    const payload=decode(clone(record.payload));
    validateJson(payload);
    record.payload=clone(payload);
   }catch{
    pauses.set(key,'incompatible');
    throw failure('incompatible','This game could not load the saved progress.');
   }
  }
  pauses.delete(key);
  return record;
 }finally{activeSlots.delete(key);}
}
async function changeUser(action,kind,key,payload,options){
 userWrite(kind,key);
 if(ended)throw failure('session-ended','The game session ended.');
 if(activeSlots.has(key))throw failure('busy','A progress operation is pending.');
 const {reason}=userStatus(key);
 if(reason)throw failure(reason,'Saving is unavailable for this slot.');
 const expectedRevision=revision(options);
 activeSlots.add(key);
 try{
  if(hosted)return await request(action,{kind,key,expectedRevision,receipt:true,...(action==='save'?{payload}:{})});
  return await player.write(key,action==='save'?'put':'delete',payload,expectedRevision);
 }catch(error){
  const problem=userError(error);
  if(!['invalid-payload','invalid-revision','busy'].includes(problem.code))pauses.set(key,problem.code);
  throw problem;
 }finally{activeSlots.delete(key);}
}
async function startPlayer(key){
 const text=document.getElementById('gamestudio-bundle')?.textContent;
 const catalog=text?JSON.parse(text):{entries:[]};
 initial=await authoredRecords(catalog.entries);
 try{
  player=await openPlayerStore(catalog);
  if(ended){player.close();return;}
  userAccess='ready';
 }catch{return;}
 try{
  const record=await readUser(key);
  if(record)initial.push(record);
 }catch{
  // The slot is paused. Other slots and embedded Data remain usable.
 }
}
const client=Object.freeze({
 get available(){return hosted || userAccess==='ready';},
 userStatus,loadUser,
 discardChanges,
 openDataDocument:(key,options)=>documents.open(key,options),
 get records(){return clone(initial);},
 getInitial(kind,key){return clone(initial.find(record=>record.kind===kind&&record.key===key)||null);},
 getAuthoringStatus:async()=>{if(hosted)acceptStatus(await request('authoring-status'));return {...authoringStatus};},
 subscribeAuthoringStatus:listener=>{if(typeof listener!=='function')throw new TypeError('Status listener is required.');statusListeners.add(listener);try{listener({...authoringStatus});}catch{/* Presentation cannot change storage availability. */}return()=>statusListeners.delete(listener);},
 read:async(kind,key)=>{
  validateKey(kind,key);
  if(kind==='user')return readUser(key);
  return hosted?request('read',{kind,key}):authoredRecord(embeddedEntries(),key);
 },
 list:async kind=>{
  validateKey(kind,'record');
  if(hosted)return request('list',{kind});
  if(kind==='user'){
   if(!player)throw failure('unavailable','Player storage is unavailable.');
   return player.list();
  }
  return (await authoredRecords(embeddedEntries())).map(({kind,key,revision,updatedAt})=>({kind,key,revision,updatedAt}));
 },
 save:(kind,key,payload,options)=>changeUser('save',kind,key,payload,options),
 delete:(kind,key,options)=>changeUser('delete',kind,key,undefined,options)

});
const documents=createDataManager(Object.freeze({available:hosted,retainEditsOnFailure:bootstrap?.retainEditsOnFailure===true,read:(kind,key)=>client.read(kind,key),discardChanges,
 save:(_kind,key,payload,options)=>mutation('save',{kind:'data',key,payload,expectedRevision:revision(options)})}));
let readyPromise,readyKey;
export const gameStorage=Object.freeze({
 ready(options={}){
  const key=options.userKey??'slot-1';
  if(readyPromise&&key!==readyKey)return Promise.reject(failure('already-initialized','Storage was initialized with a different user slot. Configure it before first use.'));
  readyKey=key;
  if(!readyPromise)readyPromise=(async()=>{
   validateKey('user',key);
   if(hosted){const result=await request('ready',{userKey:options.userKey??'slot-1'});acceptStatus(result.status);
    userAccess=bootstrap.userAccess ?? (result.available===false?'read-only':'ready');
    initial=result.records;for(const item of result.deferred||[])initial.push(await request('read',{kind:item.kind,key:item.key}));}
   else await startPlayer(key);
   return client;
  })().catch(error=>{readyPromise=null;readyKey=null;throw error;});
  return readyPromise;
 }
});
Object.defineProperty(window,'gameStorage',{value:gameStorage,configurable:true});
