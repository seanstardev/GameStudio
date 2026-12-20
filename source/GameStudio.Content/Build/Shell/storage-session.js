import {presentGame} from './workspace.js';
import {StorageError,MAX_RECORD_BYTES} from './storage-store.js';
export const STORAGE_CHANNEL='gamestudio.storage/v1';
export class StorageSession {
 constructor(frame){if(!frame)throw new TypeError('A game iframe is required.');this.frame=frame;this.id=null;this.pending=0;this.receipts=new Map();this.status={version:0,canSave:false,changesAtRisk:false};}
 launch(html,{sessionId=crypto.randomUUID(),modes=null,lifecycle=null,audio=null}={}){if(typeof sessionId!=='string'||!sessionId)throw new TypeError('A frame session ID is required.');this.id=sessionId;this.receipts.clear();presentGame(this.frame,html,{sessionId:this.id,channel:STORAGE_CHANNEL,receipts:true,...(modes?{modes}:{}),...(lifecycle?{lifecycle}:{}),...(audio?{audio}:{})});}
 end(){this.id=null;this.receipts.clear();this.frame.srcdoc='';}
 setStatus(canSave,changesAtRisk){
  if(this.status.canSave===canSave&&this.status.changesAtRisk===changesAtRisk)return;
  this.status={version:this.status.version+1,canSave,changesAtRisk};
  if(this.id)this.frame.contentWindow.postMessage(JSON.stringify({channel:STORAGE_CHANNEL,sessionId:this.id,action:'status',status:this.status}),'*');
 }
 accept(event){
  if(!this.id||event.source!==this.frame.contentWindow||typeof event.data!=='string'||event.data.length>MAX_RECORD_BYTES+4096)return null;
  let request;try{request=JSON.parse(event.data);}catch{return null;}
  if(request?.channel!==STORAGE_CHANNEL||request.sessionId!==this.id||typeof request.requestId!=='string'||!/^[a-zA-Z0-9_-]{1,80}$/.test(request.requestId))return null;
  return {request,source:event.source,sessionId:this.id};
 }
 current(context){return context.sessionId===this.id&&context.source===this.frame.contentWindow;}
 begin(context){
  if(!context.request.receipt||!['save','delete'].includes(context.request.action))return true;
  const id=context.request.requestId,existing=this.receipts.get(id);
  if(existing){if(existing.reply)context.source.postMessage(existing.reply,'*');return false;}
  // Acknowledged clients release receipts; never evict an uncertain mutation.
  if(this.receipts.size>=32)throw new StorageError('busy','Acknowledge outstanding storage outcomes before starting another mutation.');
  this.receipts.set(id,{reply:null});return true;
 }
 acknowledge(context){
  const item=this.receipts.get(context.request.targetRequestId);
  if(item?.reply)this.receipts.delete(context.request.targetRequestId);
  this.reply(context,true,{acknowledged:!!item?.reply});
 }
 reply(context,ok,result){
  if(!this.current(context))return;
  const text=JSON.stringify({channel:STORAGE_CHANNEL,sessionId:this.id,requestId:context.request.requestId,ok,...(ok?{result}:{error:result})});
  const receipt=this.receipts.get(context.request.requestId);if(receipt)receipt.reply=text;
  context.source.postMessage(text,'*');
 }
 validate(request){
  const common=['channel','sessionId','requestId','action'];
  const fields={discard:['reason'],ready:['userKey'],read:['kind','key'],list:['kind'],save:['kind','key','payload','expectedRevision','historyKind','receipt'],delete:['kind','key','expectedRevision','historyKind','receipt'],'authoring-status':[],ack:['targetRequestId']};
  if(!Object.hasOwn(fields,request.action)||Object.keys(request).some(key=>!common.includes(key)&&!fields[request.action].includes(key)))throw new StorageError('invalid-request','Unsupported storage request fields or action.');
  if(new TextEncoder().encode(JSON.stringify(request)).length>MAX_RECORD_BYTES+2048)throw new StorageError('quota','Storage request exceeds its size limit.');
  if(request.action==='discard'&&(typeof request.reason!=='string'||!request.reason||request.reason.length>700))throw new StorageError('invalid-request','A bounded failure reason is required.');
  if(Object.hasOwn(request,'receipt')&&request.receipt!==true)throw new StorageError('invalid-request','Receipt must be true when supplied.');
  if(request.action==='ack'&& (typeof request.targetRequestId!=='string'||!/^[a-zA-Z0-9_-]{1,80}$/.test(request.targetRequestId)))throw new StorageError('invalid-request','A valid original request ID is required.');
 }
}
