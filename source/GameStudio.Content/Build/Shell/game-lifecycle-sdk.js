import {readGameHost} from './game-startup.js';
// Game Studio SDK — framework-owned implementation; game code uses its public interfaces.
// Final game readiness is distinct from storage readiness and mode confirmation.
const CHANNEL='gamestudio.lifecycle/v1';
const bootstrap=readGameHost(window,document);
const hosted=bootstrap!==null;
let completion=null,ended=false,pending=null;
function message(action,fields={}){if(hosted&&!ended)window.parent.postMessage(JSON.stringify({channel:CHANNEL,sessionId:bootstrap.sessionId,action,...fields}),'*');}
window.addEventListener('message',event=>{
 if(!pending||event.source!==window.parent||typeof event.data!=='string'||event.data.length>2048)return;
 let reply;try{reply=JSON.parse(event.data);}catch{return;}
 if(reply?.channel!==CHANNEL||reply.sessionId!==bootstrap.sessionId||reply.action!=='ack'||reply.requestId!==pending.id)return;
 const owned=pending;pending=null;clearTimeout(owned.timer);if(reply.ok===true)owned.resolve();else owned.reject(new Error(reply.reason||'Studio did not accept game readiness.'));
});
window.addEventListener('pagehide',()=>{ended=true;if(pending){clearTimeout(pending.timer);pending.reject(new Error('The game session ended.'));pending=null;}});
export const gameHost=Object.freeze({
 hosted,
 ready(){
  if(ended)return Promise.reject(new Error('The game session ended.'));
  if(!completion)completion=hosted?new Promise((resolve,reject)=>{const id='game-ready';pending={id,resolve,reject,timer:setTimeout(()=>{pending=null;reject(new Error('Studio did not acknowledge game readiness within 10 seconds.'));},10000)};message('ready',{requestId:id});}):Promise.resolve();
  return completion;
 },
 fail(error){message('failed',{reason:String(error?.message||error||'Game startup failed.').slice(0,500)});}
});
Object.defineProperty(window,'gameHost',{value:gameHost,configurable:true});
