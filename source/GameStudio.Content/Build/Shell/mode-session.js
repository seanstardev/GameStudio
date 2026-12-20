import {MODE_CHANNEL,isMode,readModeMessage} from './mode-values.js';

// Owns confirmation state for exactly one opaque iframe load. A notice is not a cancellation.
export class ModeSession {
 constructor(frame,onChange){
  if(!frame?.contentWindow)throw new TypeError('A game iframe is required.');
  if(typeof onChange!=='function')throw new TypeError('A mode-state callback is required.');
  this.frame=frame;this.onChange=onChange;this.id=null;this.wait=null;this.timer=null;this.locked=false;
  this.state=Object.freeze({mode:null,pending:null,ready:false,reason:''});
 }
 get snapshot(){return this.state;}
 get bootstrap(){return {channel:MODE_CHANNEL,initialMode:this.initialMode||'editor',requestId:'initial'};}
 publish(change){this.state=Object.freeze({...this.state,...change});this.onChange(this.state);}
 begin(sessionId,initialMode='editor'){
  if(typeof sessionId!=='string'||!sessionId)throw new TypeError('A frame session ID is required.');
  if(!isMode(initialMode))throw new TypeError('Choose Editor or Play.');
  this.end();this.id=sessionId;this.initialMode=initialMode;this.wait={id:'initial',mode:initialMode,initial:true,resolve:null};
  this.publish({mode:null,pending:initialMode,ready:false,reason:''});this.startNotice();
 }
 setLocked(value){this.locked=!!value;}
 startNotice(){
  clearTimeout(this.timer);const owned=this.wait;
  this.timer=setTimeout(()=>{if(this.wait===owned)this.publish({reason:'The game has not confirmed the mode yet. Reload the game if it does not respond.'});},10000);
 }
 request(mode){
  if(!isMode(mode))throw new TypeError('Choose Editor or Play.');
  if(!this.id||!this.state.ready||this.wait||this.locked)return Promise.resolve({accepted:false,mode:this.state.mode,reason:'The game is not ready for a mode request.'});
  if(mode===this.state.mode){this.publish({reason:''});return Promise.resolve({accepted:true,mode});}
  return new Promise(resolve=>{
   this.wait={id:'mode-'+crypto.randomUUID(),mode,initial:false,resolve};
   this.publish({pending:mode,reason:''});this.startNotice();
   this.frame.contentWindow.postMessage(JSON.stringify({channel:MODE_CHANNEL,sessionId:this.id,requestId:this.wait.id,action:'request',mode}),'*');
  });
 }
 accept(event){
  if(!this.id||event.source!==this.frame.contentWindow)return false;
  const reply=readModeMessage(event.data,this.id),owned=this.wait;
  if(!reply||!owned||reply.requestId!==owned.id||reply.action!==(owned.initial?'ready':'result'))return false;
  const current=owned.initial?'published':this.state.mode;
  if(reply.mode!==(reply.accepted?owned.mode:current))return false;
  clearTimeout(this.timer);this.timer=null;this.wait=null;
  this.publish({mode:reply.mode,pending:null,ready:true,reason:reply.accepted?'':reply.reason});
  owned.resolve?.({accepted:reply.accepted,mode:reply.mode,...(!reply.accepted?{reason:reply.reason}:{})});
  return true;
 }
 end(){
  clearTimeout(this.timer);this.timer=null;this.id=null;
  const owned=this.wait;this.wait=null;
  owned?.resolve?.({accepted:false,mode:this.state.mode,reason:'The game reloaded before confirming its mode.'});
  this.publish({mode:null,pending:null,ready:false,reason:''});
 }
}
