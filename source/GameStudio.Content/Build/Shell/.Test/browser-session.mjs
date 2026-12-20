// Private Chromium/CDP fixture. Owns only its newly created browser/profile.
import fs from 'node:fs';
import path from 'node:path';
import {spawn} from 'node:child_process';
export const sleep=ms=>new Promise(resolve=>setTimeout(resolve,ms));
export async function openBrowser(profile){
 fs.mkdirSync(profile,{recursive:true});
 const chrome=spawn(process.env.CHROME_BIN||path.join(process.env.ProgramFiles||'C:/Program Files','Google/Chrome/Application/chrome.exe'),['--headless=new','--disable-extensions','--no-first-run','--remote-debugging-address=127.0.0.1','--remote-debugging-port=0','--user-data-dir='+profile,'--window-size=1440,900','about:blank'],{windowsHide:true,stdio:'ignore'});
 let socket,sequence=0;const pending=new Map(),contexts=new Map(),diagnostics=[];
 const call=(method,params={},sessionId)=>new Promise((resolve,reject)=>{
  const id=++sequence,timer=setTimeout(()=>{pending.delete(id);reject(new Error('CDP timeout: '+method));},15000);
  pending.set(id,{resolve:value=>{clearTimeout(timer);resolve(value);},reject:error=>{clearTimeout(timer);reject(error);}});
  socket.send(JSON.stringify({id,method,params,sessionId}));
 });
 async function evaluate(expression,context){
  const result=await call('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true,userGesture:true,...(context?{contextId:context.id}:{})},context?.sessionId);
  if(result.exceptionDetails)throw new Error(result.exceptionDetails.exception?.description||result.exceptionDetails.text);
  return result.result.value;
 }
 async function close(){
  if(socket?.readyState===WebSocket.OPEN){try{await call('Browser.close');}catch{}socket.close();}
  if(chrome.exitCode===null)chrome.kill();
 }
 try{
  const portFile=path.join(profile,'DevToolsActivePort');let port;
  for(let i=0;i<150&&!port;i++){
   try{const value=fs.readFileSync(portFile,'utf8').split('\n')[0].trim();if(/^\d+$/.test(value))port=value;}catch(error){if(!['ENOENT','EBUSY'].includes(error.code))throw error;}
   if(!port)await sleep(100);
  }
  if(!port)throw new Error('Private Chromium did not publish its debugging port.');
  const targets=await(await fetch('http://127.0.0.1:'+port+'/json/list')).json();
  socket=new WebSocket(targets.find(target=>target.type==='page').webSocketDebuggerUrl);
  socket.addEventListener('message',event=>{
   const message=JSON.parse(event.data);
   if(['Runtime.exceptionThrown','Log.entryAdded','Page.frameNavigated'].includes(message.method)){diagnostics.push(message);if(diagnostics.length>64)diagnostics.shift();}
   if(message.id&&pending.has(message.id)){const request=pending.get(message.id);pending.delete(message.id);message.error?request.reject(new Error(message.error.message)):request.resolve(message.result);}
   if(message.method==='Runtime.executionContextCreated'){const context=message.params.context;contexts.set((message.sessionId||'')+':'+context.id,{...context,sessionId:message.sessionId});}
   if(message.method==='Runtime.executionContextDestroyed')contexts.delete((message.sessionId||'')+':'+message.params.executionContextId);
   if(message.method==='Runtime.executionContextsCleared')for(const [key,context]of contexts)if(context.sessionId===message.sessionId)contexts.delete(key);
   if(message.method==='Target.attachedToTarget'&&message.params.targetInfo.type==='iframe')call('Runtime.enable',{},message.params.sessionId).catch(()=>{});
  });
  socket.addEventListener('close',()=>{for(const request of pending.values())request.reject(new Error('Browser closed.'));pending.clear();});
  await new Promise((resolve,reject)=>{socket.addEventListener('open',resolve,{once:true});socket.addEventListener('error',reject,{once:true});});
  await call('Page.enable');await call('Runtime.enable');await call('Target.setAutoAttach',{autoAttach:true,waitForDebuggerOnStart:false,flatten:true});
  return {call,evaluate,contexts,diagnostics,close};
 }catch(error){await close();throw error;}
}
