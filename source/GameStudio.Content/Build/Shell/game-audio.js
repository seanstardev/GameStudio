// Injected only into Studio's temporary srcdoc. Never written into game.html.
// Host volume is separate from authored media volumes and game gain automation.
export function installGameAudio(initial,sessionId){
 let state={volume:initial.volume,muted:initial.muted};
 const buses=new Map(),mediaLevels=new WeakMap(),routedMedia=new WeakSet(),knownMedia=new WeakSet(),mediaRefs=new Set();
 const mediaFinalizer=new FinalizationRegistry(ref=>mediaRefs.delete(ref));
 const mediaType=globalThis.HTMLMediaElement;
 const volume=mediaType&&Object.getOwnPropertyDescriptor(mediaType.prototype,'volume');
 const applyMedia=media=>{if(!volume)return;if(!knownMedia.has(media)){knownMedia.add(media);const ref=new WeakRef(media);mediaRefs.add(ref);mediaFinalizer.register(media,ref);}const own=mediaLevels.has(media)?mediaLevels.get(media):volume.get.call(media);mediaLevels.set(media,own);volume.set.call(media,own*(routedMedia.has(media)?1:state.muted?0:state.volume));};
 const busFor=context=>{
  if(buses.has(context))return buses.get(context);
  const bus=context.createGain();bus.gain.value=state.muted?0:state.volume;
  connect.call(bus,context.destination);buses.set(context,bus);
  context.addEventListener('statechange',()=>{if(context.state==='closed')buses.delete(context);});
  return bus;
 };
 const node=globalThis.AudioNode,connect=node?.prototype.connect,disconnect=node?.prototype.disconnect;
 const live=context=>typeof globalThis.AudioContext==='function'&&context instanceof globalThis.AudioContext;
 if(node){
  node.prototype.connect=function(target,...ports){if(live(this.context)&&target===this.context.destination){connect.call(this,busFor(this.context),...ports);return target;}return connect.call(this,target,...ports);};
  node.prototype.disconnect=function(...args){if(args[0]===this.context.destination&&buses.has(this.context))args[0]=buses.get(this.context);return disconnect.apply(this,args);};
 }
 const contextType=globalThis.AudioContext;
 if(contextType){
  const createSource=contextType.prototype.createMediaElementSource;
  contextType.prototype.createMediaElementSource=function(media){const source=createSource.call(this,media);routedMedia.add(media);applyMedia(media);return source;};
 }
 if(volume?.configurable){
  Object.defineProperty(mediaType.prototype,'volume',{...volume,get(){return mediaLevels.has(this)?mediaLevels.get(this):volume.get.call(this);},set(value){const number=Number(value);if(!Number.isFinite(number)||number<0||number>1){volume.set.call(this,value);return;}mediaLevels.set(this,number);applyMedia(this);}});
  const play=mediaType.prototype.play;
  mediaType.prototype.play=function(...args){applyMedia(this);return play.apply(this,args);};
  const visit=node=>{if(node.nodeType!==1)return;if(node.matches('audio,video'))applyMedia(node);for(const media of node.querySelectorAll('audio,video'))applyMedia(media);};
  new MutationObserver(records=>{for(const record of records)for(const node of record.addedNodes)visit(node);}).observe(document,{subtree:true,childList:true});
 }
 addEventListener('message',event=>{
  if(event.source!==parent||typeof event.data!=='string'||event.data.length>512)return;
  let message;try{message=JSON.parse(event.data);}catch{return;}
  if(message?.channel!=='gamestudio.audio/v1'||message.sessionId!==sessionId||typeof message.muted!=='boolean'||!Number.isFinite(message.volume)||message.volume<0||message.volume>1)return;
  state={volume:message.volume,muted:message.muted};
  for(const [context,bus]of buses){if(context.state==='closed'){buses.delete(context);continue;}bus.gain.setTargetAtTime(state.muted?0:state.volume,context.currentTime,.01);}
  for(const ref of mediaRefs){const media=ref.deref();if(media)applyMedia(media);else mediaRefs.delete(ref);}
 });
}
