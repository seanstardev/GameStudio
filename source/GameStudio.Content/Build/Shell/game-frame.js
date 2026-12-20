import {installGameAudio} from './game-audio.js';
// The opaque game receives only a per-load token for the bounded JSON storage protocol.
export function presentGame(frame,html,host=null) {
  frame.setAttribute('sandbox','allow-scripts allow-pointer-lock');
  frame.setAttribute('allow',"autoplay; camera 'none'; microphone 'none'; geolocation 'none'; fullscreen 'none'");
  const bootstrap=host?'<script type="application/json" id="gamestudio-host">'+JSON.stringify(host).replace(/</g,'\\u003c')+'</script>':'';
  const audio=host?.audio?'<script>('+installGameAudio.toString()+')('+JSON.stringify(host.audio)+','+JSON.stringify(host.sessionId).replace(/</g,'\\u003c')+');</script>':'';
  frame.srcdoc='<meta http-equiv="Content-Security-Policy" content="default-src &#39;none&#39;; script-src &#39;unsafe-inline&#39; blob:; style-src &#39;unsafe-inline&#39;; img-src data: blob:; font-src data:; media-src data: blob:; connect-src &#39;none&#39;; frame-src &#39;none&#39;; object-src &#39;none&#39;; base-uri &#39;none&#39;; form-action &#39;none&#39;">'+bootstrap+audio+html;
}
