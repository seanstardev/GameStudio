export const LIFECYCLE_CHANNEL='gamestudio.lifecycle/v1';
export class LifecycleSession{
 constructor(frame,onChange,modeState){if(!frame?.contentWindow||typeof onChange!=='function'||typeof modeState!=='function')throw new TypeError('A frame and lifecycle callbacks are required.');this.frame=frame;this.onChange=onChange;this.modeState=modeState;this.id=null;this.state={ready:false,reason:''};}
 begin(id){this.id=id;this.state={ready:false,reason:''};this.onChange(this.state);}
 end(){this.id=null;this.state={ready:false,reason:''};}
 accept(event){
  if(!this.id||event.source!==this.frame.contentWindow||typeof event.data!=='string'||event.data.length>2048)return false;
  let request;try{request=JSON.parse(event.data);}catch{return false;}
  if(request?.channel!==LIFECYCLE_CHANNEL||request.sessionId!==this.id)return false;
  const common=['channel','sessionId','action'];
  if(request.action==='failed'){
   if(Object.keys(request).some(k=>![...common,'reason'].includes(k))||typeof request.reason!=='string'||!request.reason||request.reason.length>500)return false;
   this.state={ready:false,reason:request.reason};this.onChange(this.state);return true;
  }
  if(request.action!=='ready'||Object.keys(request).some(k=>![...common,'requestId'].includes(k))||typeof request.requestId!=='string'||!/^[a-zA-Z0-9_-]{1,80}$/.test(request.requestId))return false;
  const ok=this.modeState().ready;
  if(ok){this.state={ready:true,reason:''};this.onChange(this.state);}
  this.frame.contentWindow.postMessage(JSON.stringify({channel:LIFECYCLE_CHANNEL,sessionId:this.id,action:'ack',requestId:request.requestId,ok,...(!ok?{reason:'Confirm the initial game mode before reporting game ready.'}:{})}),'*');return true;
 }
}
