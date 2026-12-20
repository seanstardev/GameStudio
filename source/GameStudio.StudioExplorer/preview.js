// The template needs the Published handshake. Only the built-in HTML sample
// runs without a host. Keep its frame alive while inspecting its source.
function openGamePreview(file){
 const dialog=$('game-preview'),view=$('preview-view'),source=$('preview-source');
 const modes=dialog.querySelectorAll('[data-display]');
 const title=file.container?'Game preview':'Starting point';
 $('preview-title').textContent=title;
 let mode;
 function display(next){
  if(mode===next)return;
  if(mode==='read'){releaseBundle();stopColouring();}
  mode=next;
  for(const button of modes)button.setAttribute('aria-pressed',String(button.dataset.display===mode));
  view.hidden=mode!=='view';
  source.hidden=mode==='view';
  source.replaceChildren();
  source.scrollTo(0,0);
  if(mode==='view')return;
  if(mode==='raw'){source.textContent=file.text;return;}
  if(file.container){
   renderContainer(source,file);
   colourContainer(source);
  }else{
   source.textContent=file.text;
   colourText({language:'html',text:file.text},runs=>{
    const groups=rangeGroups();
    addRanges(groups,runs,source.firstChild,0,file.text.length);
    publishRanges(groups);
   });
  }
 }
 for(const button of modes)button.onclick=()=>display(button.dataset.display);
 $('preview-close').onclick=()=>dialog.close();
 dialog.onclose=()=>{
  if(dialog.open)return;
  if(mode==='read'){releaseBundle();stopColouring();}
  endPreview();
  view.replaceChildren();
  source.replaceChildren();
  for(const button of modes)button.onclick=null;
  dialog.onclose=null;
 };
 display('view');
 dialog.showModal();
 if(file.container)launchPreview(view,file.text);
 else mountSampleGame(view,file,title);
}
function mountSampleGame(view,file,title){
 const frame=document.createElement('iframe');
 frame.title=title;
 frame.referrerPolicy='no-referrer';
 view.append(frame);
 presentGame(frame,file.text);
}
$('starting-card').onclick=()=>openGamePreview(sampleFiles()[0]);
