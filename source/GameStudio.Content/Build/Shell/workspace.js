import {installGameAudio} from './game-audio.js';
export function validateProjectName(name) {
  if(typeof name!=='string'||!name.length||name.length>80||name!==name.trim()
    ||/[<>:"/\\|?*\x00-\x1f]/.test(name)||/[. ]$/.test(name)||name==='.'||name==='..'
    ||/^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³])(?:\.|$)/i.test(name))throw new Error('Use a filename-safe game name (1–80 characters), without reserved names or trailing spaces/dots.');
  return name;
}

// The opaque game receives only a per-load token for the bounded JSON storage protocol.
export function presentGame(frame,html,host=null) {
  frame.setAttribute('sandbox','allow-scripts allow-pointer-lock');
  frame.setAttribute('allow',"autoplay; camera 'none'; microphone 'none'; geolocation 'none'; fullscreen 'none'");
  const bootstrap=host?'<script type="application/json" id="gamestudio-host">'+JSON.stringify(host).replace(/</g,'\\u003c')+'</script>':'';
  const audio=host?.audio?'<script>('+installGameAudio.toString()+')('+JSON.stringify(host.audio)+','+JSON.stringify(host.sessionId).replace(/</g,'\\u003c')+');</script>':'';
  frame.srcdoc='<meta http-equiv="Content-Security-Policy" content="default-src &#39;none&#39;; script-src &#39;unsafe-inline&#39; blob:; style-src &#39;unsafe-inline&#39;; img-src data: blob:; font-src data:; media-src data: blob:; connect-src &#39;none&#39;; frame-src &#39;none&#39;; object-src &#39;none&#39;; base-uri &#39;none&#39;; form-action &#39;none&#39;">'+bootstrap+audio+html;
}
