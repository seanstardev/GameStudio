import {presentGame} from './game-frame.js';
export const STORAGE_CHANNEL='gamestudio.storage/v1';
export class FrameSession {
 constructor(frame){if(!frame)throw new TypeError('A game iframe is required.');this.frame=frame;this.id=null;this.pending=0;this.status={version:0,canSave:false,changesAtRisk:false};}
 launch(html,host){this.id=host.sessionId;presentGame(this.frame,html,{...host,channel:STORAGE_CHANNEL,receipts:true});}
 end(replacing=false){
  // Do not navigate an unused iframe to empty srcdoc before its first real load.
  // Chromium can commit that pending empty document instead of the first game.
  const active=this.id!==null;this.id=null;
  // A replacement navigates directly. An intermediate blank document can win the race.
  if(active&&!replacing)this.frame.srcdoc='';
 }
 setStatus(canSave,changesAtRisk){
  if(this.status.canSave===canSave&&this.status.changesAtRisk===changesAtRisk)return;
  this.status={version:this.status.version+1,canSave,changesAtRisk};
  if(this.id)this.frame.contentWindow.postMessage(JSON.stringify({channel:STORAGE_CHANNEL,sessionId:this.id,action:'status',status:this.status}),'*');
 }
 accept(event){
  if(!this.id||event.source!==this.frame.contentWindow||typeof event.data!=='string'||event.data.length>2*1024*1024+4096)return null;
  let request;try{request=JSON.parse(event.data);}catch{return null;}
  if(request?.channel!==STORAGE_CHANNEL||request.sessionId!==this.id||typeof request.requestId!=='string'||!/^[a-zA-Z0-9_-]{1,80}$/.test(request.requestId))return null;
  return {request,source:event.source,sessionId:this.id};
 }
 current(context){return context.sessionId===this.id&&context.source===this.frame.contentWindow;}
 reply(context,ok,result){
  if(this.current(context))context.source.postMessage(JSON.stringify({channel:STORAGE_CHANNEL,sessionId:this.id,requestId:context.request.requestId,ok,...(ok?{result}:{error:result})}),'*');
 }
}
