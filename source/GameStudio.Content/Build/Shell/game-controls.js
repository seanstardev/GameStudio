import {installVolumeBars} from './volume-bars.js';
// Presentation/audio controls for the one hosted game; no project navigation.
export class GameControls {
 constructor({frame,native,reload,report}){
  this.frame=frame;this.native=native;this.controls={reload:false,audio:false,fullscreen:'disabled'};this.reload=reload;this.report=report;this.state={volume:1,muted:false};this.sending=false;this.revision=0;
  this.group=document.getElementById('gamePlaybackControls');this.mute=document.getElementById('gameMuteBtn');this.slider=document.getElementById('gameVolume');
  installVolumeBars(this.slider);
  this.mute.onclick=()=>{if(this.locked||!this.controls.audio)return;this.change({...this.state,muted:!this.state.muted});this.focusGame();};
  frame.addEventListener('load',()=>{if(document.hasFocus()&&document.activeElement===frame)this.focusGame();});
  const setPoint=event=>{const box=this.slider.querySelector('svg').getBoundingClientRect();this.change({...this.state,muted:false,volume:Math.max(0,Math.min(1,(event.clientX-box.left)/box.width))});};
  this.slider.onpointerdown=event=>{if(event.button!==0||this.locked||!this.controls.audio)return;this.slider.setPointerCapture(event.pointerId);this.slider.focus();setPoint(event);event.preventDefault();};
  this.slider.onpointermove=event=>{if(this.slider.hasPointerCapture(event.pointerId))setPoint(event);};
  this.slider.onpointerup=event=>{if(this.slider.hasPointerCapture(event.pointerId)){setPoint(event);this.slider.releasePointerCapture(event.pointerId);this.focusGame();}};
  this.slider.onkeydown=event=>{if(this.locked||!this.controls.audio)return;if(event.key==='Enter'||event.key==='Escape'){event.preventDefault();this.focusGame();return;}const steps={ArrowLeft:-.05,ArrowDown:-.05,ArrowRight:.05,ArrowUp:.05,PageDown:-.1,PageUp:.1};if(event.key==='Home'||event.key==='End'||Object.hasOwn(steps,event.key)){event.preventDefault();this.change({...this.state,volume:event.key==='Home'?0:event.key==='End'?1:Math.max(0,Math.min(1,this.state.volume+steps[event.key]))});}};
  document.getElementById('gameReloadBtn').onclick=()=>{this.focusGame();void this.reload().catch(error=>this.report(error.message));};
  document.getElementById('gameFullscreenBtn').onclick=()=>{if(this.controls.fullscreen==='disabled')return;this.focusGame();const action=this.controls.fullscreen==='host'?this.native.request('game-fullscreen').then(reply=>{if(!reply?.ok)throw new Error(reply?.error?.message||'Fullscreen unavailable.');}):document.fullscreenElement?document.exitFullscreen():document.getElementById('gameSurface').requestFullscreen();void action.catch(error=>this.report('Game fullscreen: '+error.message));};
  window.chrome?.webview?.addEventListener('message',event=>{if(this.native&&event.data?.channel==='gamestudio.audio/v1'&&typeof event.data.muted==='boolean'&&Number.isFinite(event.data.volume)){this.state={muted:event.data.muted,volume:event.data.volume};this.paint();this.deliver();}});
  this.paint();
 }
 focusGame(){if(this.frame.hidden||!this.frame.isConnected)return;this.frame.focus({preventScroll:true});this.frame.contentWindow?.focus();}
 configure(native,configuration){this.native=native;this.controls=configuration.controls;this.state={...configuration.audio};this.paint();}
 change(state){if(this.locked||!this.controls.audio)return;this.state=state;this.revision++;this.paint();this.deliver();void this.flush();}
 async flush(){if(!this.native||this.sending)return;this.sending=true;try{let sent;do{sent=this.revision;const state={...this.state};const reply=await this.native.request('game-audio',state);if(!reply?.ok)throw new Error(reply?.error?.message||'Game audio could not be changed.');}while(sent!==this.revision);}catch(error){this.report(error.message);}finally{this.sending=false;}}
 deliver(){if(this.sessionId)this.frame.contentWindow.postMessage(JSON.stringify({channel:'gamestudio.audio/v1',sessionId:this.sessionId,...this.state}),'*');}
 launch(sessionId){this.sessionId=sessionId;}
 setEnabled(ready,locked,playable){this.locked=locked;this.group.hidden=!ready;document.getElementById('gameReloadBtn').disabled=locked||!this.controls.reload;document.getElementById('gameFullscreenBtn').disabled=locked||!playable||this.controls.fullscreen==='disabled';this.mute.disabled=locked||!this.controls.audio;this.slider.setAttribute('aria-disabled',String(locked||!this.controls.audio));this.slider.tabIndex=locked||!this.controls.audio?-1:0;}
 paint(){this.slider.classList.toggle('muted',this.state.muted);const percent=Math.round(this.state.volume*100);this.slider.setAttribute('aria-valuenow',String(percent));this.slider.setAttribute('aria-valuetext',percent+' percent');this.slider.title='Game volume: '+percent+'%';for(const line of this.slider.querySelectorAll('[data-level]'))line.classList.toggle('filled',Number(line.dataset.level)<=percent);this.mute.title=this.state.muted?'Unmute game':'Mute game';this.mute.setAttribute('aria-label',this.mute.title);this.mute.setAttribute('aria-pressed',String(this.state.muted));this.mute.querySelector('path').setAttribute('transform',this.state.muted?'translate(-.5 0)':'translate(1.25 0)');this.mute.querySelector('path').setAttribute('d',this.state.muted?this.mute.dataset.muted:this.mute.dataset.sound);}
}
