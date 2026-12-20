import {readGameHost} from './game-startup.js';
// Game Studio SDK — framework-owned implementation; game code uses its public interfaces.
import {MODE_CHANNEL,isMode,readModeMessage} from './mode-values.js';

// Embedded as host/mode.js. Games apply their own UI/state and may refuse with a reason.
const bootstrap=readGameHost(window,document);
const hosted=bootstrap!==null;
const config=bootstrap?.modes;
let mode='published',handler=null,initialization=null,ended=false,busy=null;
const replies=new Map();
document.documentElement.dataset.gameMode='published';
const reasonOf=error=>String(error?.message||error||'The game could not change mode.').trim().slice(0,500)||'The game could not change mode.';
function post(reply){if(hosted&&!ended)window.parent.postMessage(JSON.stringify({channel:MODE_CHANNEL,sessionId:bootstrap.sessionId,...reply}),'*');}
async function apply(target,requestId,initial){
 const owned={requestId,target};busy=owned;let answer;
 try{
  const result=await handler(target,Object.freeze({initial,current:mode}));
  if(!result||typeof result.accepted!=='boolean')throw new Error('The game did not return an explicit mode decision.');
  if(result.accepted){
   if(ended)throw new Error('The game session ended.');
   mode=target;document.documentElement.dataset.gameMode=mode;answer={accepted:true,mode};
  }else{
   if(typeof result.reason!=='string'||!result.reason.trim()||result.reason.length>500)throw new Error('The game must explain why the mode change was refused.');
   answer={accepted:false,mode,reason:result.reason};
  }
 }catch(error){answer={accepted:false,mode,reason:reasonOf(error)};}
 finally{if(busy===owned)busy=null;}
 if(ended)return answer;
 const reply={requestId,action:initial?'ready':'result',...answer};
 if(hosted){replies.set(requestId,{target,reply});if(replies.size>16)replies.delete(replies.keys().next().value);post(reply);}
 return answer;
}
window.addEventListener('message',event=>{
 if(!hosted||ended||event.source!==window.parent)return;
 const message=readModeMessage(event.data,bootstrap.sessionId);
 if(!message||message.action!=='request')return;
 const old=replies.get(message.requestId);
 if(old){if(old.target===message.mode)post(old.reply);return;}
 if(busy?.requestId===message.requestId)return;
 if(!handler||busy){post({requestId:message.requestId,action:'result',accepted:false,mode,reason:'The game is finishing an earlier mode change. Try again afterwards.'});return;}
 void apply(message.mode,message.requestId,false);
});
window.addEventListener('pagehide',()=>{ended=true;replies.clear();});
export const gameMode=Object.freeze({
 hosted,
 get current(){return mode;},
 initialize(applyMode){
  if(ended)throw new Error('The game session ended.');
  if(typeof applyMode!=='function')throw new TypeError('A mode handler is required.');
  if(handler&&handler!==applyMode)throw new Error('Register one mode handler per game load.');
  if(!initialization){handler=applyMode;initialization=apply(hosted?config.initialMode:'published',hosted?config.requestId:'standalone',true).then(result=>{if(!hosted&&!result.accepted)throw new Error(result.reason);return result;});}
  return initialization;
 }
});
Object.defineProperty(window,'gameMode',{value:gameMode,configurable:true});
