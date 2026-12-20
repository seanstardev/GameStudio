const exampleBriefs={
 create:'Create a game where I steer a tiny spaceship through an asteroid field and collect stars.',
 port:'Show X wins, O wins and draws above the grid. Keep the scores when I click New round.'
};
function changeBrief(current,previous,next){
 return current===exampleBriefs[previous]?exampleBriefs[next]:current;
}
function renderEmptyPrompt(content,problem){
 const box=element('section','agent-prompt');
 const header=element('div','agent-title','Agent prompt');
 header.insertAdjacentHTML('afterbegin',icon('chat-icon'));
 const hint=element('div','agent-hint',problem||'Use the prompt below to see what the agent will receive.');
 if(problem)hint.setAttribute('role','alert');
 box.append(header,hint,sendPreview());
 content.replaceChildren(box);
}
function sendPreview(){
 const footer=element('div','agent-send','Preview only');
 const send=element('button');
 send.disabled=true;send.setAttribute('aria-label','Send unavailable in preview');
 send.innerHTML=icon('nav-arrow');
 footer.append(send);
 return footer;
}
function automaticStartingPoint(){
 return promptState.mode==='project'&&promptState.intent==='port';
}
// Keep explicit selections for Ask agent when a project request supplies the same item.
function optionalSamples(){
 const project=promptState.mode==='project';
 const port=automaticStartingPoint();
 return draft.filter(item=>!(project&&item.game||port&&item.prototype));
}
// Only decorate Read after the colour key has matched the original message.
function renderAgentPrompt(content){
 const box=element('section','agent-prompt');
 const header=element('div','agent-title','Agent prompt');
 header.insertAdjacentHTML('afterbegin',icon('chat-icon'));
 const files=element('div','agent-files');
 for(const file of explorer.pages.values()){
  if(file.section!=='request'||file.path===state.selected)continue;
  const button=element('button','agent-file');
  button.dataset.document=file.path;
  button.onclick=()=>openPage(file.path);
  if(file.media==='image'){
   const thumb=element('span','sample-snap');
   thumb.style.backgroundImage='url('+file.url+')';
   button.append(thumb);
  }else button.innerHTML=icon(file.icon);
  const label=element('span','',file.name);
  const kind=file.projectSource?'Project':file.prototypeFiles?'Starting point':file.snap?'Snap':
   file.path==='@request/02-instruction.txt'?'Instructions':'Resource';
  label.append(element('small','',kind+(file.size==null?'':' · '+readableSize(file.size))));
  button.append(label);
  files.append(button);
 }
 const body=element('div','agent-message');
 body.append(...content.childNodes);
 const scroll=element('div','agent-scroll');
 if(files.childElementCount)scroll.append(files);
 else{
  const empty=element('em','no-attachments','No attachments');
  empty.insertAdjacentHTML('afterbegin',icon('paperclip'));
  header.append(empty);
 }
 if(body.textContent.trim())scroll.append(body);
 box.append(header,scroll,sendPreview());
 content.append(box);
}

function installPromptResize(){
 const grip=$('prompt-resize'),panel=$('sim-panel'),input=$('prompt-input');
 let origin;
 function size(height){
  const minimum=parseFloat(getComputedStyle(input).minHeight);
  const limit=Math.max(minimum,Math.floor(innerHeight*.48-(panel.scrollHeight-input.offsetHeight)-2));
  const value=Math.max(minimum,Math.min(limit,Math.round(height)));
  grip.setAttribute('aria-valuemin',minimum);
  grip.setAttribute('aria-valuemax',limit);
  grip.setAttribute('aria-valuenow',value);
  input.style.height=value+'px';
 }
 grip.onpointerdown=event=>{
  if(event.button!==0||!event.isPrimary)return;
  origin=input.offsetHeight+event.clientY;
  grip.setPointerCapture(event.pointerId);
 };
 grip.onpointermove=event=>{
  if(grip.hasPointerCapture(event.pointerId))size(origin-event.clientY);
 };
 grip.onkeydown=event=>{
  if(!['ArrowUp','ArrowDown','Home','End'].includes(event.key))return;
  event.preventDefault();
  size(event.key==='Home'?0:event.key==='End'?Infinity:input.offsetHeight+(event.key==='ArrowUp'?16:-16));
 };
 grip.ondblclick=()=>input.style.removeProperty('height');
 new ResizeObserver(()=>{
  if(grip.offsetWidth&&input.offsetHeight)size(input.offsetHeight);
 }).observe(panel);
}

