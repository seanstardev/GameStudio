// Discovery retains short labels and issue codes. Only the selected record loads patch text.
const agentIcons=new Map(),agentImages=new Map();
const faultDateFormat=new Intl.DateTimeFormat('en-GB',{day:'numeric',month:'short',year:'numeric',hour:'2-digit',minute:'2-digit',second:'2-digit',hourCycle:'h23'});
function recordedDate(value){
 const stamp=Date.parse(value);
 return Number.isFinite(stamp)?faultDateFormat.format(stamp):'Time unavailable';
}
function issueDetail(issue){
 const value=issue?.Details??issue?.details;
 if(typeof value!=='string')return value;
 try{return JSON.parse(value);}catch{return null;}
}
function issueTypes(header){
 const codes=new Set(),issues=header.decision?.issues;
 if(Array.isArray(issues))for(const issue of issues){
  const detail=issueDetail(issue);
  if(typeof detail?.code==='string'&&/^[\w-]{1,64}$/.test(detail.code))codes.add(detail.code);
 }
 if(!codes.size)codes.add(String(header.decision?.decision||'uncategorised').slice(0,64));
 return [...codes];
}
function typeLabel(code){
 const words=code.replace(/[-_]/g,' ');
 return words.charAt(0).toUpperCase()+words.slice(1);
}
function patchLabel(value){
 return new Map([['aider','Aider'],['aider-explicit','Aider Explicit'],['v4a','V4A']]).get(value);
}
function detectedFormat(text){
 if(typeof text!=='string')return '';
 if(/^GAMESTUDIO_PATCH_FORMAT:aider-explicit\s*$/m.test(text))return 'Aider Explicit';
 if(/^\*\*\* Begin Patch\s*$/m.test(text))return 'V4A';
 if(/^<{5,9} SEARCH\s*$/m.test(text))return 'Aider';
 return '';
}
function indexFault(item,header){
 const short=value=>typeof value==='string'?value.trim().slice(0,120):'';
 item.project=short(header.project)||'Unknown project';
 item.provider=short(header.provider)||'Unknown agent';
 item.title=item.project+' · '+item.provider;
 item.types=issueTypes(header);
 item.format=patchLabel(header.outgoingFormat);
 item.recordedTime=short(header.utc);
 item.searchText=[item.name,item.title,...item.types.map(typeLabel),item.format,recordedDate(item.recordedTime),
  ...Object.values(header).filter(value=>typeof value==='string').map(value=>value.slice(0,300))].join(' ').toLowerCase();
}
function agentMark(name){
 const mark=element('span','agent-mark',Array.from(name)[0]?.toUpperCase());
 mark.setAttribute('aria-hidden','true');
 const key=agentIcons.get(name.toLowerCase());
 if(key){
  if(!agentImages.has(key))agentImages.set(key,readHostedFile(key,'icon.png').then(file=>
   URL.createObjectURL(new Blob([file],{type:'image/png'}))).catch(()=>null));
  agentImages.get(key).then(src=>{
   if(!src||!mark.isConnected)return;
   const img=new Image();img.alt='';img.onload=()=>mark.replaceChildren(img);img.src=src;
  });
 }
 return mark;
}
function faultButton(text,action){
 const button=element('button','',text);button.type='button';button.onclick=action;
 return button;
}
function selectFault(file){
 faults.selection=null;state.selected=file.path;state.raw=false;
 renderDocument(file);
}
function faultMatches(file){
 return (!faults.type||file.types.includes(faults.type))&&(!faults.query||file.searchText.includes(faults.query));
}
function faultGroups(){
 const counts=new Map();
 for(const file of faults.order)for(const code of file.types)counts.set(code,(counts.get(code)||0)+1);
 return [...counts];
}
function renderFaultIndex(background=false){
 if(!isCapturedPage())return;
 const toc=$('fault-browser');
 if(!$('fault-index-items')){
  toc.replaceChildren();toc.classList.add('fault-index');
  const title=faultButton('Captured faults',()=>{state.selected=CAPTURED_PATH;renderDocument(capturedHome());});
  title.className='toc-title';title.title='View fault summary';
  const search=element('input');search.id='fault-index-filter';search.type='search';
  search.placeholder='Search faults…';search.setAttribute('aria-label','Search faults');search.value=faults.query;
  const types=element('select');types.id='fault-type';types.setAttribute('aria-label','Fault type');
  const reset=faultButton('Reset',()=>{search.value='';types.value='';filter();});
  reset.id='reset-filters';
  const controls=element('div','fault-filters');controls.append(types,reset);
  const list=element('div');list.id='fault-index-items';
  function filter(){
   faults.query=search.value.trim().toLowerCase();faults.type=types.value;
   faults.limit=50;list.scrollTop=0;renderFaultIndex();
  }
  search.oninput=types.onchange=filter;
  const count=element('div','fault-count');count.id='fault-count';
  toc.append(title,search,controls,count,list);
 }
 const list=$('fault-index-items'),types=$('fault-type');
 if(background&&list.contains(document.activeElement))return;
 const options=faultGroups().sort(([a],[b])=>a.localeCompare(b));
 if(types!==document.activeElement||!background){
  types.replaceChildren(new Option('All fault types',''),...options.map(([code,n])=>new Option(typeLabel(code)+' ('+n+')',code)));
  types.value=faults.type;
 }
 $('reset-filters').disabled=!faults.type&&!faults.query;
 const scroll=list.scrollTop;list.replaceChildren();
 const matches=faults.order.filter(faultMatches);
 $('fault-count').textContent=matches.length+' of '+faults.order.length+' faults'+(faults.scanning?' · Scanning…':'');
 for(const file of matches.slice(0,faults.limit)){
  const link=element('a','doc');link.href='#'+file.name;link.dataset.fault=file.path;
  link.setAttribute('aria-current',state.selected===file.path?'page':'false');
  const text=element('div','fault-caption');
  const label=element('b','',file.project);label.title=file.project;
  const provider=element('span','',file.provider);provider.title=file.provider;
  const time=element('time','',recordedDate(file.recordedTime));time.title=file.recordedTime;
  text.append(label,provider,time);
  const kind=element('span','fault-tag',file.types.map(typeLabel).join(' · '));kind.title=file.types.join(', ');
  link.append(agentMark(file.provider),text,kind);
  link.onclick=event=>{event.preventDefault();selectFault(file);};list.append(link);
 }
 if(!matches.length)list.append(element('div','fault-index-empty',faults.type||faults.query?'No matches. Try resetting the filters.':faults.scanning?'Looking for captured faults…':'No captured faults loaded.'));
 if(matches.length>faults.limit)list.append(faultButton('Show 50 more',()=>{faults.limit+=50;renderFaultIndex();}));
 list.scrollTop=scroll;
}
function updateFaultPrompt(){
 const prompt=$('fault-prompt');
 if(!prompt)return;
 prompt.textContent=faults.items.size?'Select a fault or open the latest example of a type.':
  faults.scanning?'Looking for captured faults…':'No captured faults in this workspace.';
 const summary=$('fault-summary');
 if(summary.dataset.count===String(faults.items.size))return;
 summary.dataset.count=String(faults.items.size);
 summary.replaceChildren();
 for(const [code,count] of faultGroups().sort((a,b)=>b[1]-a[1])){
  const button=faultButton(typeLabel(code),()=>{
   $('fault-index-filter').value='';$('fault-type').value=code;$('fault-type').onchange();
   selectFault(faults.order.find(file=>file.types.includes(code)));
  });
  button.append(element('b','',count));button.title='Open the latest fault of this type';
  summary.append(button);
 }
}
function renderFaultHome(){
 state.raw=false;
 $('welcome').hidden=true;$('doc-layout').hidden=false;$('docbar').hidden=true;$('colour-legend').hidden=true;
 $('breadcrumb').textContent='';$('doc-category').textContent='';$('doc-title').textContent=capturedHome().title;
 $('metadata').replaceChildren();
 const prompt=element('p');prompt.id='fault-prompt';
 const summary=element('div');summary.id='fault-summary';
 const progress=faultLoadingMessage('');progress.querySelector('.fault-spinner').id='fault-home-spinner';
 progress.querySelector('p').id='fault-home-status';
 const scope=element('p','fault-note',explorer.hostLogs?'Reopen Studio Explorer to include newer logs.':'');
 if(!explorer.hostLogs)scope.append(faultButton('Rescan logs',()=>{startFaultScan();state.selected=CAPTURED_PATH;updateAreas();renderDocument(capturedHome());}));
 $('content').replaceChildren(prompt,summary,progress,scope);
 renderFaultIndex();updateFaultLoading();
 document.querySelector('#doc-layout .document').scrollTop=0;
}
function faultLoadingMessage(text){
 const row=element('div','fault-loading');row.setAttribute('role','status');
 const spinner=document.querySelector('#explorer-loading svg').cloneNode(true);spinner.classList.add('fault-spinner');
 row.append(spinner,element('p','',text));return row;
}

function loadFault(file,view,source){
 const key=source?'source':'header';
 if(view[key]||view.pending.has(key)||view.errors[key])return;
 view.pending.add(key);
 const run=faults.run;
 readFaultLog(key,file.handle,true).then(result=>{
  if(run!==faults.run||faults.selection!==view)return;
  if(result.ignored)throw new Error('This record is no longer supported.');
  if(source)view.source=result;
  else{
   view.header=result.header;
   indexFault(file,result.header);
  }
 }).catch(error=>{view.errors[key]=error.message;}).finally(()=>{
  view.pending.delete(key);
  if(run===faults.run&&faults.selection===view&&state.selected===file.path)renderDocument(file,true);
 });
}
function patchLocation(patches,issue){
 const line=issueDetail(issue)?.responseLine;
 if(!Number.isSafeInteger(line)||line<1||!issue.sha256)return;
 const matches=patches.filter(p=>p&&p.editSha256===issue.sha256&&
  p.acquisitionCandidate===issue.acquisitionCandidate&&p.bodyInCandidate===issue.bodyInCandidate);
 if(matches.length!==1)return;
 const patch=matches[0],text=patch.validatedTextIsReceived?patch.receivedText:patch.validatedText;
 if(typeof text!=='string'||typeof patch.receivedText!=='string')return;
 let start=0;
 for(let n=1;n<line;n++){
  start=text.indexOf('\n',start)+1;
  if(!start)return;
 }
 const end=text.indexOf('\n',start);
 if(start>=text.length)return;
 return {index:patches.indexOf(patch),start,end:end<0?text.length:end,line};
}
function faultText(view,text,kind,location){
 view.copy=text;
 const pageSize=32768;
 if(location)view.page=Math.floor(location.start/pageSize);
 const pages=Math.max(1,Math.ceil(text.length/pageSize));
 view.page=Math.max(0,Math.min(view.page,pages-1));
 if(pages>1){
  const controls=element('div','fault-source-controls');
  const previous=faultButton('Previous',()=>{view.page--;renderDocument(view.file);});
  const next=faultButton('Next',()=>{view.page++;renderDocument(view.file);});
  previous.disabled=!view.page;next.disabled=view.page===pages-1;
  controls.append(previous,element('span','','Page '+(view.page+1)+' of '+pages),next);
  $('metadata').append(controls);
 }
 const boundary=page=>{
  const at=page*pageSize;
  return /[\uD800-\uDBFF]/.test(text[at-1])&&/[\uDC00-\uDFFF]/.test(text[at])?at-1:at;
 };
 const start=boundary(view.page),end=boundary(view.page+1);
 const pre=element('pre','raw',text.slice(start,end));
 if(location){
  const mark=element('mark','patch-line',text.slice(location.start,Math.min(location.end,end)));
  pre.replaceChildren(text.slice(start,location.start),mark,text.slice(Math.min(location.end,end),end));
  requestAnimationFrame(()=>{if(mark.isConnected)mark.scrollIntoView({block:'center'});});
 }
 pre.setAttribute('aria-label',kind);
 $('content').append(pre);
}
function faultEvidence(view){
 const patches=view.source.patches;
 const note=text=>$('content').append(element('p','fault-note',text));
 if(!patches)return note('Patch data could not be decoded. The original log is still available.');
 if(!patches.length)return note('Studio did not retain a patch for this fault.');
 const location=view.target&&patchLocation(patches,view.target);
 if(view.target&&!location){
  view.target=null;
  return note('The recorded line could not be matched to a retained patch. Open Report to try another issue, or see Full log.');
 }
 if(location){
  view.target=null;view.patch=location.index;view.validated=true;
 }
 const bar=element('div','fault-source-controls');
 $('metadata').append(bar);
 if(patches.length>1){
  const select=element('select');select.setAttribute('aria-label','Patch');
  patches.forEach((_,i)=>select.add(new Option('Patch '+(i+1),i)));
  select.value=view.patch;
  select.onchange=()=>{view.patch=select.selectedIndex;view.validated=false;view.page=0;renderDocument(view.file);};
  bar.append(select);
 }
 const patch=patches[view.patch];
 if(!patch||typeof patch.receivedText!=='string'){
  return note('Patch text unavailable'+(typeof patch?.storage==='string'?' · '+typeLabel(patch.storage):'')+'.');
 }
 const distinct=typeof patch.validatedText==='string'&&!patch.validatedTextIsReceived&&patch.validatedText!==patch.receivedText;
 if(distinct){
  const select=element('select');select.setAttribute('aria-label','Patch version');
  select.add(new Option('Received','original'));select.add(new Option('Validated','validated'));
  select.selectedIndex=Number(view.validated);
  select.onchange=()=>{view.validated=!!select.selectedIndex;view.page=0;renderDocument(view.file);};
  bar.append(select);
 }
 const text=distinct&&view.validated?patch.validatedText:patch.receivedText;
 const label=detectedFormat(text);
 bar.append(element('span','',label?'Detected '+label:'Format unrecognised'));
 if(patch.route)bar.append(element('span','',String(patch.route)));
 if(view.header?.omittedPatchCount)bar.append(element('span','',view.header.omittedPatchCount+' omitted'));
 if(location)bar.append(element('span','','Line '+location.line));
 faultText(view,text,'Patch text',location);
}
function renderCapturedFault(file,keep){
 const body=document.querySelector('#doc-layout .document'),content=$('content');
 const previous=keep&&content.querySelector('.fault-report,pre.raw');
 if(faults.selection?.file!==file)faults.selection={file,path:file.path,mode:'Report',page:0,patch:0,pending:new Set(),errors:{}};
 const view=faults.selection;
 view.copy=null;
 const source=view.mode==='Patch'||view.mode==='Full log';
 const key=source?'source':'header';
 loadFault(file,view,false);
 if(source)loadFault(file,view,true);
 $('welcome').hidden=true;$('doc-layout').hidden=false;$('docbar').hidden=false;$('colour-legend').hidden=true;
 const home=faultButton('Captured faults',()=>{state.selected=CAPTURED_PATH;renderDocument(capturedHome());});
 $('breadcrumb').replaceChildren(home,element('span','',' › '+file.name));
 $('doc-category').textContent='';
 $('doc-title').replaceChildren(agentMark(file.provider),document.createTextNode(file.title));
 const metadata=$('metadata');
 const time=element('time','',recordedDate(file.recordedTime));time.title=file.recordedTime;
 metadata.replaceChildren(time,element('span','fault-tag',file.types.map(typeLabel).join(' · ')));
 if(file.format)metadata.append(element('span','','Requested '+file.format));
 const modes=$('fault-modes');modes.replaceChildren();
 for(const [mode,hint] of [['Report','Why the update was rejected'],['Patch','Patch text retained by Studio'],['Details','Record fields and validation decision'],['Full log','Original JSON including all stored evidence']]){
  const button=faultButton(mode,()=>{
   if(view.mode===mode)return;
   view.target=null;view.mode=mode;view.page=0;renderDocument(file);
   $('fault-modes').querySelector('[aria-pressed=true]').focus();
  });
  button.title=hint;button.setAttribute('aria-pressed',String(view.mode===mode));modes.append(button);
 }
 content.replaceChildren();
 if(view.errors[key]){
  content.append(element('p','fault-note',view.errors[key]),faultButton('Retry',()=>{delete view.errors[key];renderDocument(file);}));
 }else if(!view[key])content.append(faultLoadingMessage('Loading '+view.mode.toLowerCase()+'…'));
 else if(view.mode==='Report'){
  view.copy=view.header.report;
  const report=element('div','fault-report');
  const issues=view.header.decision?.issues;
  if(Array.isArray(issues))for(const issue of issues){
   const detail=issueDetail(issue);
   if(!issue?.sha256||!Number.isSafeInteger(detail?.responseLine)||detail.responseLine<1)continue;
   const link=faultButton([detail.path,detail.block&&'Block '+detail.block,'Patch line '+detail.responseLine].filter(Boolean).join(' · '),()=>{
    view.mode='Patch';view.target=issue;renderDocument(file);
   });
   link.className='patch-link';link.title='Show this line in the validated patch';
   report.append(link);
  }
  // Fold only verbatim diagnostic payloads. Copy always uses the original report.
  const payloads=new Set(Array.isArray(issues)?issues.map(issue=>issue?.Details):[]);
  const lines=view.copy.split(/\r?\n/);
  for(const [i,line] of lines.entries()){
   if(payloads.has(line)&&line.startsWith('{')){
    const more=element('details','report-data');
    more.append(element('summary','','Validation data'),element('code','',line));
    report.append(more);
   }else report.append(document.createTextNode(line+(i+1<lines.length?'\n':'')));
  }
  content.append(report);
 }else if(view.mode==='Details'){
  const {report,...fields}=view.header;
  view.copy=JSON.stringify(fields,null,2);
  const list=element('dl','fault-fields');
  for(const [name,value] of Object.entries(fields)){
   if(value==null)continue;
   const label=name.replace(/([a-z])([A-Z])/g,'$1 $2');
   const dd=element('dd','',typeof value==='object'?JSON.stringify(value,null,2):String(value));
   if(name==='utc'){dd.title=String(value);dd.textContent=recordedDate(value);}
   list.append(element('dt','',label.charAt(0).toUpperCase()+label.slice(1)),dd);
  }
  content.append(list);
 }else if(view.mode==='Patch')faultEvidence(view);
 else faultText(view,view.source.text,'Original log');
 $('copy').disabled=view.copy===null;
 $('copy').title='Copy '+(view.mode==='Patch'?'complete selected patch':view.mode.toLowerCase());
 $('copy').setAttribute('aria-label',$('copy').title);
 renderFaultIndex();$('scroll').scrollTop=0;
 if(!keep)body.scrollTop=0;
 if(previous)content.querySelector('.fault-report,pre.raw')?.scrollTo(previous.scrollLeft,previous.scrollTop);
}
