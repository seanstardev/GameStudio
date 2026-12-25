// Discovery retains short labels and issue codes. Only the selected record loads patch text.
const agentIcons=new Map();
let agentImages=new Map();
const faultDateFormat=new Intl.DateTimeFormat('en-GB',{day:'numeric',month:'short',year:'numeric'});
const faultTimeFormat=new Intl.DateTimeFormat('en-GB',{hour:'2-digit',minute:'2-digit',second:'2-digit',hourCycle:'h23'});
function recordedDate(value){
 const stamp=Date.parse(value);
 return Number.isFinite(stamp)?faultDateFormat.format(stamp)+', '+faultTimeFormat.format(stamp):'Time unavailable';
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
 if(code==='search-not-found')return 'Patch context mismatch';
 if(code==='module-invalid')return 'Invalid module';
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
 item.gameName=typeof header.project==='string'?header.project:'';
 item.provider=short(header.provider)||'Unknown agent';
 item.title=item.project+' · '+item.provider;
 item.types=issueTypes(header);
 item.format=patchLabel(header.outgoingFormat);
 item.recordedTime=short(header.utc);
 const issues=header.decision?.issues;
 const paths=Array.isArray(issues)?issues.map(issue=>issueDetail(issue)?.path).filter(Boolean):[];
 item.searchText=[...new Set(paths),...item.types,item.name,item.title,...item.types.map(typeLabel),
  item.format,recordedDate(item.recordedTime),header.report].join(' ').toLowerCase();
}
function agentImageSources(provider,source){
 const url=new URL(provider);
 const custom=source==='favicon'?null:new URL(source);
 if([url,custom].some(u=>u&&(u.protocol!=='https:'||u.username||u.password)))return [];
 if(custom)return [custom.href];
 const sources=[url.origin+'/favicon.ico',url.origin+'/apple-touch-icon.png'];
 // Match Studio's public favicon fallbacks. Never forward a provider path or query.
 const host=url.hostname;
 if(host.includes('.')&&!/^[\d.]+$/.test(host)&&!/\.(local|internal|localhost|invalid|test|home|lan|arpa)$/i.test(host)){
  sources.push('https://www.google.com/s2/favicons?domain='+encodeURIComponent(host)+'&sz=32',
   'https://icons.duckduckgo.com/ip3/'+encodeURIComponent(host)+'.ico');
 }
 return sources;
}
async function workspaceAgents(root){
 const file=await (await root.getFileHandle('agents.xml')).getFile();
 if(file.size>1024*1024)return new Map();
 const xml=await file.text();
 if(/<!DOCTYPE/i.test(xml))return new Map();
 const agents=new DOMParser().parseFromString(xml,'application/xml');
 const keys=new Map();
 for(const agent of agents.querySelectorAll('GameStudioAgents > agents > agent')){
  const field=name=>agent.querySelector(':scope > '+name)?.textContent.trim();
  const name=field('name')?.toLowerCase();
  if(!name)continue;
  if(keys.has(name)){keys.set(name,null);continue;}
  keys.set(name,null);
  try{
   const sources=agentImageSources(field('url'),field('iconSource')??'favicon');
   if(sources.length)keys.set(name,sources);
  }catch{}
 }
 return keys;
}
function invertDarkAgentIcon(data,{enabled,minAlpha,maxChannel,maxSpread}){
 if(!enabled)return false;
 let visible=false;
 for(let i=0;i<data.length;i+=4){
  if(!data[i+3]||data[i+3]<minAlpha)continue;
  const high=Math.max(data[i],data[i+1],data[i+2]);
  if(high>maxChannel||high-Math.min(data[i],data[i+1],data[i+2])>maxSpread)return false;
  visible=true;
 }
 if(!visible)return false;
 for(let i=0;i<data.length;i+=4){
  if(!data[i+3])continue;
  for(let j=i;j<i+3;j++)data[j]=255-data[j];
 }
 return true;
}
function loadAgentImage(src,inspect=agentIconContrast.enabled){
 return new Promise(resolve=>{
  const image=new Image();
  const timer=setTimeout(()=>{finish(null);image.removeAttribute('src');},6000);
  function finish(value){
   clearTimeout(timer);image.onerror=image.onload=null;
   resolve(value);
  }
  image.referrerPolicy='no-referrer';
  const remote=inspect&&src.startsWith('https:');
  if(remote)image.crossOrigin='anonymous';
  // A remote server may permit display but decline pixel access.
  image.onerror=()=>finish(remote?loadAgentImage(src,false):null);
  image.onload=()=>{
   // Keep one small drawable per source, even when the server forbids HTTP caching.
   const canvas=element('canvas');
   canvas.width=canvas.height=32;
   const scale=32/Math.max(image.naturalWidth,image.naturalHeight);
   const w=image.naturalWidth*scale,h=image.naturalHeight*scale;
   try{
    const context=canvas.getContext('2d');
    context.drawImage(image,(32-w)/2,(32-h)/2,w,h);
    if(inspect){
     const pixels=context.getImageData(0,0,32,32);
     if(invertDarkAgentIcon(pixels.data,agentIconContrast))context.putImageData(pixels,0,0);
    }
    finish(canvas);
   }catch{finish(null);}
  };
  image.src=src;
 });
}
async function fetchAgentImage(source,session){
 if(typeof source==='string'){
  // Hosted SE uses the native catalogue's opaque, session-specific reader.
  const file=await readHostedFile(source,'icon');
  const url=URL.createObjectURL(file);
  try{return await loadAgentImage(url);}
  finally{URL.revokeObjectURL(url);}
 }
 for(const url of source){
  if(session!==agentImages)return null;
  const image=await loadAgentImage(url);
  if(image)return image;
 }
 return null;
}
function agentMark(name){
 const mark=element('span','agent-mark');
 mark.innerHTML=icon('globe');mark.setAttribute('aria-hidden','true');
 const session=agentImages;
 const catalogue=explorer.hostLogs?Promise.resolve(agentIcons):
  (faults.catalogue??=workspaceAgents(faults.root).catch(()=>new Map()));
 catalogue.then(async keys=>{
  const source=keys.get(name.toLowerCase());
  if(!source||session!==agentImages||!mark.isConnected)return;
  const key=JSON.stringify(source);
  if(!session.has(key))session.set(key,fetchAgentImage(source,session).catch(()=>null));
  const image=await session.get(key);
  if(!image||session!==agentImages||!mark.isConnected)return;
  const canvas=element('canvas');canvas.width=canvas.height=32;
  canvas.getContext('2d').drawImage(image,0,0);
  mark.replaceChildren(canvas);
 });
 return mark;
}
function faultButton(text,action){
 const button=element('button','',text);button.type='button';button.onclick=action;
 return button;
}
function faultPosition(){
 const view=faults.selection;
 const pane=$('content').querySelector('.fault-report,pre.raw')||document.querySelector('#doc-layout .document');
 return {top:pane.scrollTop,left:pane.scrollLeft,mode:view?.mode,
  inner:[...pane.querySelectorAll('.record-patch')].map(item=>[item.scrollLeft,item.scrollTop]),
  expanded:[...pane.querySelectorAll('details')].map(item=>item.open)};
}
function openFaultPage(file,options={}){
 if(!file)return;
 rememberPage();
 cancelPendingDocument();
 if(!options.route)routeVersion++;
 if(explorer.loading){explorer.version++;explorer.loading=false;}
 toggleMenu(false);pageMenu.hidePopover();scenarioVisibility(false);
 $('source-format').hidden=$('colour-key').hidden=true;
 const reader=diagnosticReader;
 if(!options.automatic){faults.autoOpen=false;faults.resume=null;}
 const position=options.route?options.position:reader.positions.get(file.path);
 if(options.pin)reader.pinned.add(file.path);
 if(!reader.pages.has(file.path))reader.pages.set(file.path,file);
 if(file.capturedFault)reader.tabs=reader.tabs.filter(path=>path!==CAPTURED_PATH);
 activateTab(reader,file);
 recordVisit(file,options);
 state.selected=file.path;state.raw=false;
 faults.selection=null;faults.restore=position;
 updateAreas();renderTabs();renderDocument(file);
}
function selectFault(file,replace=false){
 openFaultPage(file,{replace});
}
function revealSelectedFault(){
 const list=$('fault-index-items');
 const row=list.querySelector('[aria-current=page]');
 if(!row)return;
 const bounds=list.getBoundingClientRect(),item=row.getBoundingClientRect();
 if(item.height>bounds.height)return;
 if(item.top<bounds.top)list.scrollTop-=Math.ceil(bounds.top-item.top);
 else if(item.bottom>bounds.bottom)list.scrollTop+=Math.ceil(item.bottom-bounds.bottom);
}
function faultScope(file){
 return (!faults.project||file.project===faults.project)&&(!faults.provider||file.provider===faults.provider)&&
  (!faults.query||faults.query.split(/\s+/).every(term=>file.searchText.includes(term)));
}
function faultMatches(file){
 return faultScope(file)&&(!faults.type||file.types.includes(faults.type));
}
function faultNavigation(matches){
 const nav=$('fault-navigation');
 if(!nav)return;
 const index=matches.findIndex(file=>file.path===state.selected);
 for(const [i,step] of [-1,1].entries()){
  const button=nav.children[i],target=index>=0&&matches[index+step];
  button.disabled=!target;
  button.onclick=()=>{
   faults.limit=Math.max(faults.limit,index+step+1);
   selectFault(target,true);
   revealSelectedFault();
   $('fault-navigation').children[i].focus();
  };
 }
 nav.lastChild.textContent=index<0?'Outside filter':'Entry '+number(index+1)+' of '+number(matches.length);
}
function faultGroups(scope){
 const counts=new Map();
 if(faults.type)counts.set(faults.type,0);
 for(const file of scope)for(const code of file.types)counts.set(code,(counts.get(code)||0)+1);
 return [...counts];
}
function agentFilter(change){
 const button=faultButton('',event=>{event.preventDefault();open();});
 button.id='fault-provider';
 button.setAttribute('aria-haspopup','listbox');
 button.setAttribute('aria-expanded','false');
 const list=element('div','agent-options');
 list.id='fault-agents';list.popover='auto';list.setAttribute('role','listbox');
 list.setAttribute('aria-label','Filter by agent');
 button.setAttribute('aria-controls',list.id);
 button.popoverTargetElement=list;
 function caption(node,name){
  node.replaceChildren();
  if(name)node.append(agentMark(name));
  node.append(element('span','agent-name',name||'All agents'));
 }
 function choose(name){
  list.hidePopover();button.focus();
  faults.provider=name;change();
 }
 function updateOptions(){
  const names=[...new Set(faults.order.map(file=>file.provider))].sort((a,b)=>a.localeCompare(b));
  for(const name of ['',...names]){
   const existing=[...list.children].find(item=>item.dataset.name===name);
   if(existing){
    existing.setAttribute('aria-selected',String(name===faults.provider));
    continue;
   }
   const option=element('div');option.dataset.name=name;
   option.setAttribute('role','option');option.tabIndex=-1;
   option.setAttribute('aria-selected',String(name===faults.provider));
   caption(option,name);
   option.onclick=()=>choose(name);
   const next=[...list.children].find(item=>item.dataset.name.localeCompare(name)>0);
   list.insertBefore(option,next||null);
  }
 }
 function open(){
  if(list.matches(':popover-open'))return list.hidePopover();
  updateOptions();
  list.showPopover();
  button.setAttribute('aria-expanded','true');
  place();
  (list.querySelector('[aria-selected=true]')||list.firstChild).focus();
 }
 function place(){
  const box=button.getBoundingClientRect();
  list.style.left=Math.max(4,Math.min(box.left,innerWidth-list.offsetWidth-4))+'px';
  list.style.top=Math.max(4,Math.min(box.bottom+4,innerHeight-list.offsetHeight-4))+'px';
 }
 list.addEventListener('toggle',()=>button.setAttribute('aria-expanded',String(list.matches(':popover-open'))));
 button.onkeydown=event=>{
  if(['ArrowDown','ArrowUp'].includes(event.key)){event.preventDefault();open();}
 };
 list.onkeydown=event=>{
  const row=event.target;
  if(event.key==='Tab'){list.hidePopover();button.focus();return;}
  if(event.key==='Escape'){list.hidePopover();button.focus();return;}
  if(event.key==='Enter'||event.key===' '){event.preventDefault();row.click();return;}
  const next={ArrowDown:row.nextElementSibling||list.firstChild,ArrowUp:row.previousElementSibling||list.lastChild,
   Home:list.firstChild,End:list.lastChild}[event.key]||
   (event.key.length===1&&[...list.children].find(item=>item.textContent.toLowerCase().startsWith(event.key.toLowerCase())));
  if(next){event.preventDefault();next.focus();}
 };
 const group=element('div','fault-filter');
 group.innerHTML=icon('agent-icon');
 group.append(selectField(button),list);
 button.refresh=()=>{
  if(list.matches(':popover-open')){updateOptions();place();}
  const name=faults.provider;
  if(button.dataset.name===name)return;
  button.dataset.name=name;
  button.title=name||'All agents';
  button.setAttribute('aria-label','Filter by agent, '+button.title);
  caption(button,name);
 };
 return group;
}
function faultFormat(label){
 const format=element('span','fault-format');
 format.append(element('span','',label));
 format.insertAdjacentHTML('afterbegin',icon('file-diff'));
 return format;
}
function faultTimestamp(value){
 const time=element('time','fault-timestamp');
 time.title=value;
 const stamp=Date.parse(value);
 if(Number.isFinite(stamp)){
  time.dateTime=new Date(stamp).toISOString();
  for(const [symbol,formatter] of [['calendar-icon',faultDateFormat],['clock-icon',faultTimeFormat]]){
   const part=element('span');
   part.append(element('span','',formatter.format(stamp)));
   part.insertAdjacentHTML('afterbegin',icon(symbol));
   time.append(part);
  }
 }else time.textContent='Time unavailable';
 return time;
}
function faultGames(){
 const games=new Map();
 for(const choice of explorer.choices.values()){
  if(choice.label!=='Template')games.set(choice.name,games.has(choice.name)?null:choice);
 }
 return games;
}
function faultThumbnail(file,games){
 const game=games.get(file.gameName);
 const thumb=projectThumb(game||{key:'game'});
 thumb.setAttribute('aria-hidden','true');
 if(game?.snap)loadProjectSnap(game,thumb);
 return thumb;
}
function renderFaultIndex(background=false){
 if(!isCapturedPage())return;
 const toc=$('fault-browser');
 if(!$('fault-index-items')){
  toc.replaceChildren();toc.classList.add('fault-index');
  const searchBox=$('search').closest('.search-wrap').cloneNode(true);
  const search=searchBox.querySelector('input');search.id='fault-index-filter';search.disabled=false;
  search.placeholder='Search fault logs…';search.title='Search reports, games, agents, dates, files, formats and issue codes';search.setAttribute('aria-label','Search fault logs');search.value=faults.query;
  const filters=element('div','fault-filters');
  const reset=faultButton('',()=>{search.value='';faults.provider='';for(const select of filters.querySelectorAll('select'))select.value='';filter();});
  reset.id='reset-filters';
  reset.append(element('span','','Reset filters'));
  reset.insertAdjacentHTML('afterbegin',icon('refresh-icon'));
  const list=element('div');list.id='fault-index-items';
  function filter(){
   faults.query=search.value.trim().toLowerCase();
   for(const select of filters.querySelectorAll('select'))faults[select.dataset.field]=select.value;
   faults.limit=50;list.scrollTop=0;
   const first=faults.order.find(faultMatches);
   faults.autoOpen=!first&&faults.scanning;
   if(first&&first.path!==state.selected)selectFault(first,true);
   else if(first)renderFaultIndex();
   else openFaultPage(capturedHome(),{replace:true,automatic:faults.scanning});
  }
  for(const [field,label] of [['project','games'],['type','fault types']]){
   const select=element('select');select.id='fault-'+field;select.dataset.field=field;
   select.setAttribute('aria-label','Filter by '+label);
   select.onchange=filter;
   const group=element('label','fault-filter');
   group.innerHTML=icon(field==='project'?'joystick':'fault-signal');
   group.append(selectField(select));filters.append(group);
   if(field==='project')filters.append(agentFilter(filter));
  }
  search.oninput=filter;
  const count=element('span');count.id='fault-count';
  count.append(document.querySelector('#explorer-loading svg').cloneNode(true));
  count.insertAdjacentHTML('beforeend',icon('check-icon'));
  count.append(element('span'));
  const results=element('div','fault-results');results.append(count,reset);
  toc.append(searchBox,filters,results,list);
 }
 const list=$('fault-index-items'),scope=faults.order.filter(faultScope);
 const matches=faults.type?scope.filter(file=>file.types.includes(faults.type)):scope;
 faults.matches=matches;
 const selected=matches.findIndex(file=>file.path===state.selected);
 if(selected>=faults.limit)faults.limit=selected+1;
 faultNavigation(matches);
 $('fault-provider').refresh();
 for(const select of toc.querySelectorAll('select')){
  if(select===document.activeElement&&background)continue;
  const field=select.dataset.field,isType=field==='type';
  const values=isType?faultGroups(scope):[...new Set(faults.order.map(file=>file[field]))].map(value=>[value]);
  values.sort(([a],[b])=>a.localeCompare(b));
  // Constrain long values to the label area when the browser paints a custom select.
  const face=CSS.supports('appearance','base-select')?[element('button')]:[];
  if(face.length)face[0].append(element('selectedcontent'));
  select.replaceChildren(...face,new Option(select.getAttribute('aria-label').replace('Filter by','All'),''),
   ...values.map(([value,n])=>new Option(isType?typeLabel(value)+' ('+number(n)+')':value,value)));
  select.value=faults[field]||'';
 }
 $('reset-filters').disabled=!faults.type&&!faults.query&&!faults.project&&!faults.provider;
 const count=$('fault-count');
 count.children[0].toggleAttribute('hidden',!faults.scanning);
 count.children[1].toggleAttribute('hidden',!!(faults.scanning||faults.error||faults.skipped));
 const total=number(matches.length)+' of '+number(faults.order.length)+(faults.order.length===1?' fault log':' fault logs')+(faults.skipped?' · '+number(faults.skipped)+' skipped':'');
 count.lastElementChild.textContent=total;
 count.setAttribute('aria-label',total+(faults.scanning?' · Loading…':faults.error?' · Scan failed':' · Scan complete'));
 if(background&&list.contains(document.activeElement)){faults.deferredIndex=true;return;}
 faults.deferredIndex=false;
 const scroll=list.scrollTop;list.replaceChildren();
 const games=faultGames();
 for(const file of matches.slice(0,faults.limit)){
  const link=element('a','doc');link.href='#'+file.name;link.dataset.fault=file.path;link.dataset.document=file.path;
  link.setAttribute('aria-current',state.selected===file.path?'page':'false');
  const text=element('div','fault-caption');
  const label=element('b','',file.project);label.title=file.project;
  const agent=element('span','fault-row');
  const provider=element('span','fault-provider-name');provider.title=file.provider;
  provider.append(agentMark(file.provider),element('span','',file.provider));
  agent.append(provider);
  if(file.format)agent.append(faultFormat(file.format));
  text.append(label,agent,faultTimestamp(file.recordedTime));
  const kind=element('span','fault-tag');kind.title=file.types.join(', ');
  kind.innerHTML=icon('fault-signal');
  kind.append(element('span','',file.types.map(typeLabel).join(' · ')));
  link.append(faultThumbnail(file,games),text,kind);
  link.onclick=event=>{
   event.preventDefault();
   if(state.selected!==file.path)selectFault(file);
   revealSelectedFault();
  };
  list.append(link);
 }
 if(!matches.length){
  const empty=faults.scanning?'Looking for captured faults…':'No captured faults loaded.';
  list.append(element('div','fault-index-empty',faults.error||($('reset-filters').disabled?empty:'No matches. Try resetting the filters.')));
 }
 if(matches.length>faults.limit)list.append(faultButton('Show 50 more',()=>{faults.limit+=50;renderFaultIndex();}));
 list.scrollTop=scroll;
}
function updateFaultPrompt(){
 const prompt=$('fault-prompt');
 if(!prompt)return;
 prompt.textContent=faults.error||(!faults.items.size?
  faults.scanning?'Looking for captured faults…':faults.skipped?'No readable rejection logs.':'No captured faults in this workspace.':
  faults.order.some(faultMatches)?'Select a captured fault.':'No matching faults. Try resetting the filters.');
}
function renderFaultStatus(){
 state.raw=false;
 $('welcome').hidden=true;$('doc-layout').hidden=false;$('docbar').hidden=false;$('colour-legend').hidden=true;
 $('breadcrumb').textContent='Diagnostics';$('doc-category').textContent='';$('doc-title').textContent=capturedHome().title;
 $('metadata').replaceChildren();
 const prompt=element('p');prompt.id='fault-prompt';
 const progress=faultLoadingMessage('');progress.querySelector('.fault-spinner').id='fault-home-spinner';
 progress.querySelector('p').id='fault-home-status';
 $('content').replaceChildren(prompt,progress);
 if(explorer.hostLogs)$('content').append(element('p','fault-note','Reopen Studio Explorer to include newer logs.'));
 renderFaultIndex();updateFaultLoading();
 document.querySelector('#doc-layout .document').scrollTop=faults.restore?.top||0;faults.restore=null;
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
 if(source){
  view.source=result;
  view.source.patches=Array.isArray(result.record?.patches)?result.record.patches:null;
 }
  else{
   view.header=result.header;
   const previous=file.searchText;
   indexFault(file,result.header);
   view.indexChanged=previous!==file.searchText;
  }
 }).catch(error=>{view.errors[key]=error.message;}).finally(()=>{
  view.pending.delete(key);
  if(run!==faults.run||faults.selection!==view||state.selected!==file.path)return;
  if(source&&view.mode==='Report'){view.fillFacts?.();return;}
  if(source!==(view.mode!=='Report'))return;
  renderDocument(file,true);
 });
}
function issuePatch(patches,issue){
 if(!patches||typeof issue?.sha256!=='string'||!issue.sha256||
  !Number.isSafeInteger(issue.acquisitionCandidate)||!Number.isSafeInteger(issue.bodyInCandidate))return;
 const matches=patches.filter(p=>p&&p.editSha256===issue.sha256&&
  p.acquisitionCandidate===issue.acquisitionCandidate&&p.bodyInCandidate===issue.bodyInCandidate);
 if(matches.length!==1)return;
 return matches[0];
}
function patchLocation(patches,issue,indexes){
 const line=issueDetail(issue)?.responseLine;
 if(!Number.isSafeInteger(line)||line<1)return;
 const patch=issuePatch(patches,issue);
 if(!patch)return;
 const text=patch.validatedTextIsReceived?patch.receivedText:patch.validatedText;
 if(typeof text!=='string'||typeof patch.receivedText!=='string')return;
 const index=patches.indexOf(patch);
 const version=patch.validatedTextIsReceived?'received':'validated';
 const info=indexes?.[index]?.[version];
 if(info&&line>info.count)return;
 const checkpoint=info?.blocks[Math.floor((line-1)/patchBlockLines)];
 let start=checkpoint?.start??0;
 for(let n=(checkpoint?.offset??0)+1;n<line;n++){
  start=text.indexOf('\n',start)+1;
  if(!start)return;
 }
 const end=text.indexOf('\n',start);
 if(start>=text.length)return;
 return {index,start,end:end<0?text.length:end,line};
}
// The gutter and CSS highlights never add characters to the retained text.
function patchSyntax(line,format,section){
 if(format==='V4A'){
  if(line.startsWith('*** '))return ['file',''];
  if(line.startsWith('@@'))return ['marker',''];
  return [line.startsWith('+')?'add':line.startsWith('-')?'remove':'',''];
 }
 if(!format)return ['',''];
 if(/^\s*<{5,9} SEARCH\s*$/.test(line))return ['marker','remove'];
 if(section==='remove'&&/^\s*={5,9}\s*$/.test(line))return ['marker','add'];
 if(section==='add'&&/^\s*>{5,9} REPLACE\s*$/.test(line))return ['marker',''];
 return [section||'file',section];
}
function faultBoundary(text,position){
 const at=Math.min(text.length,position);
 return /[\uD800-\uDBFF]/.test(text[at-1])&&/[\uDC00-\uDFFF]/.test(text[at])?at-1:at;
}
// Sparse line checkpoints let the viewport seek directly into the unmodified patch.
const patchBlockLines=128;
function indexPatchText(text){
 if(typeof text!=='string')return null;
 const format=detectedFormat(text),aider=format.startsWith('Aider'),blocks=[];
 let count=0,start=0,section='';
 while(start<text.length){
  if(count%patchBlockLines===0)blocks.push({offset:count,start,section});
  count++;
  const next=text.indexOf('\n',start);
  if(next<0)break;
  if(aider)section=patchSyntax(text.slice(start,next),format,section)[1];
  start=next+1;
 }
 return {format,blocks,count};
}
function indexPatchVersions(patches){
 return patches?.map(patch=>({
  received:indexPatchText(patch?.receivedText),
  validated:indexPatchText(patch?.validatedText),
  endingsOnly:patch?.validatedTextIsReceived===false&&typeof patch.receivedText==='string'&&
   patch.receivedText.includes('\r\n')&&patch.receivedText.replaceAll('\r\n','\n')===patch.validatedText
 }));
}
function patchWindow(text,index,first,last){
 const block=index.blocks[Math.floor(first/patchBlockLines)];
 let from=block.start,section=block.section;
 const rows=[];
 for(let line=block.offset;line<last;line++){
  const next=text.indexOf('\n',from),end=next<0?text.length:next;
  const [style,after]=patchSyntax(text.slice(from,end),index.format,section);
  if(line>=first)rows.push({from,end,style});
  section=after;from=end+1;
 }
 return rows;
}
// A record may display several independent patch panes. Only replace the ranges
// belonging to the pane that scrolled. Share one syntax worker for the record.
function faultPatchColourSession(){
 const pending=new Map();
 let tokenize,busy=false;
 function next(){
  if(busy||!pending.size)return;
  const [pre,job]=pending.entries().next().value;
  pending.delete(pre);
  if(!pre.isConnected)return;
  busy=true;
  tokenize??=syntaxSession(true);
  tokenize({language:'json',text:job.text},runs=>{
   busy=false;
   if(job.node.isConnected){
    const colours=rangeGroups();
    addRanges(colours,runs,job.node,0,job.text.length);
    sourceColours.forEach((name,i)=>job.set('source-'+name,colours[i]));
   }
   next();
  });
 }
 return (pre,node,text,set)=>{
  pending.delete(pre);
  if(!node||text.length>maxColourLine*2)return;
  pending.set(pre,{node,text,set});next();
 };
}
function mountPatch(pre,text,index,location,colour){
 const extent=element('span','patch-extent'),windowText=element('span','patch-window');
 pre.append(extent,windowText);
 if(!index.count)return;
 const names=['file','marker','remove','add'];
 const previous=new Map();
 function set(key,ranges){
  let combined=CSS.highlights.get(key);
  if(!combined){combined=new Highlight();CSS.highlights.set(key,combined);}
  for(const range of previous.get(key)||[])combined.delete(range);
  for(const range of ranges)combined.add(range);
  previous.set(key,ranges);
 }
 function paint(first,last,top){
  const rows=patchWindow(text,index,first,last);
  const base=rows[0].from;
  const visible=text.slice(base,rows.at(-1).end);
  windowText.style.top=top+'px';
  windowText.textContent=visible;
  if(!CSS.highlights)return;
  const node=windowText.firstChild,groups=new Map();
  for(const {style,from,end} of rows){
   if(!style||from===end)continue;
   if(!groups.has(style))groups.set(style,new Highlight());
   groups.get(style).add(new StaticRange({startContainer:node,startOffset:from-base,endContainer:node,endOffset:end-base}));
  }
  for(const name of names)set('patch-'+name,groups.get(name)||[]);
  if(index.format==='Aider Explicit'){
   for(const name of sourceColours)set('source-'+name,[]);
   if(window.Worker)colour(pre,node,visible,set);
  }
 }
 decorateSource(pre,null,null,{count:index.count,extent,paint,target:location?location.line-1:null,names});
}
function renderRawLog(view){
 const text=view.source.text;
 view.copy=text;
 const pre=element('pre','raw fault-json');
 pre.setAttribute('aria-label','Original log');
 $('content').append(pre);
 // One scroll surface. Let the browser defer layout of distant runs, including a single long JSON line.
 const style=getComputedStyle(pre);
 const width=pre.clientWidth-parseFloat(style.paddingLeft)-parseFloat(style.paddingRight);
 const columns=Math.max(1,Math.floor(width/(parseFloat(style.fontSize)*.56)));
 const fragment=document.createDocumentFragment();
 for(let start=0;start<text.length;){
  let end=faultBoundary(text,start+16384);
  if(text[end-1]==='\r'&&text[end]==='\n')end++;
  const run=element('span','',text.slice(start,end));
  run.style.containIntrinsicBlockSize='auto '+Math.ceil((end-start)/columns)+'lh';
  fragment.append(run);
  start=end;
 }
 pre.append(fragment);
 // Block layout must not add line breaks when copying a selection across runs.
 pre.oncopy=event=>{
  const selection=getSelection();
  if(!selection?.rangeCount||selection.isCollapsed||!event.clipboardData)return;
  const range=selection.getRangeAt(0);
  if(!pre.contains(range.commonAncestorContainer))return;
  event.clipboardData.setData('text/plain',range.toString());
  event.preventDefault();
 };
}
function faultIssues(view){
 const issues=view.header?.decision?.issues;
 return Array.isArray(issues)?issues.filter(Boolean):[];
}
function faultPatchPreview(source,issue){
 const patch=issuePatch(source?.patches,issue);
 if(!patch)return null;
 const indexes=source.indexes[source.patches.indexOf(patch)];
 const received=typeof patch.receivedText==='string'&&patch.receivedText.length>0;
 const checked=typeof patch.validatedText==='string'&&patch.validatedText.length>0;
 if(!received&&!checked)return null;
 const distinct=received&&checked&&!indexes.endingsOnly&&patch.receivedText!==patch.validatedText;
 const location=patchLocation(source.patches,issue,source.indexes);
 return {patch,indexes,location,distinct,initial:!received||distinct&&location?'validated':'received'};
}
function openFaultPatch(preview,issue,link){
 const {patch,indexes,location,distinct,initial}=preview;
 const dialog=element('dialog','fault-overlay');
 const path=issueDetail(issue)?.path;
 dialog.setAttribute('aria-label',path?'Patch for '+path:'Patch');
 const bar=element('div','fault-overlay-bar');
 const version=element('select');
 version.setAttribute('aria-label','Patch version');
 version.add(new Option('Received','received'));
 version.add(new Option('Checked','validated'));
 version.value=initial;
 version.disabled=!distinct;
 const size=element('span','patch-size');
 const lines=element('span','patch-lines');
 const status=element('span','patch-copy-status');
 status.setAttribute('role','status');
 const copyButton=faultButton('',async()=>{
  const text=patch[version.value+'Text'];
  try{
   await navigator.clipboard.writeText(text);
   status.textContent='Copied';
  }catch{status.textContent='Copy failed';}
 });
 copyButton.className='icon';copyButton.innerHTML=icon('copy-icon');
 copyButton.title='Copy complete patch';copyButton.setAttribute('aria-label',copyButton.title);
 const close=faultButton('',()=>dialog.close());
 close.className='icon';close.innerHTML=icon('clear');
 close.setAttribute('aria-label','Close patch');close.title='Close patch (Esc)';
 bar.innerHTML=icon('file-diff');
 const name=element('strong','patch-path',path||'Patch');
 name.title=name.textContent;
 bar.append(name,size,lines,status,selectField(version),copyButton,close);
 dialog.append(bar);
 link.closest('.fault-report').append(dialog);
 function display(){
  releaseGutter();stopColouring();
  const key=version.value,text=patch[key+'Text'],index=indexes[key];
  const bytes=patch[key+'Utf8Bytes'];
  size.textContent=readableSize(Number.isSafeInteger(bytes)?bytes:sizeOf(text));
  lines.textContent=number(index.count)+(index.count===1?' line':' lines');
  status.textContent='';
  const pre=element('pre','raw fault-patch');
  pre.tabIndex=0;pre.setAttribute('aria-label','Patch text');
  dialog.querySelector('pre')?.remove();
  dialog.append(pre);
  // CRLF conversion preserves line positions. Extracted bodies need the checked text.
  mountPatch(pre,text,index,distinct&&key==='received'?null:location,faultPatchColourSession());
 }
 version.onchange=display;
 dialog.onclose=()=>{
  if(!dialog.isConnected)return;
  releaseGutter();stopColouring();
  dialog.remove();
  link.focus({preventScroll:true});
 };
 dialog.showModal();
 display();
 dialog.querySelector('pre').focus({preventScroll:true});
}
function patchAction(link,issue,source,error){
 const preview=faultPatchPreview(source,issue);
 const line=preview?.location?.line;
 link.disabled=!preview;
 link.textContent=line?'Patch line '+number(line):preview?'View patch':source||error?'Patch unavailable':'Loading patch…';
 link.insertAdjacentHTML('afterbegin',icon('file-diff'));
 link.title=error||link.textContent;
 link.onclick=preview?()=>openFaultPatch(preview,issue,link):null;
}
// Keep the captured wording. Use the issue's own reason to delimit multiline
// messages without including the JSON payload or the agent correction request.
function reportEntries(header){
 const issues=faultIssues({header}),text=header.report||'';
 if(!issues.length)return [{code:issueTypes(header)[0],reason:text}];
 let cursor=0;
 return issues.map(issue=>{
  const detail=issueDetail(issue);
  const code=issueTypes({decision:{issues:[issue],decision:header.decision.decision}})[0];
  const reason=issue.Reason??issue.reason;
  const rejection=reason?'Patch rejected: '+reason:'';
  const at=rejection?text.indexOf(rejection,cursor):-1;
  const lines=at<0?[]:text.slice(cursor,at).trimEnd().split(/\r?\n/);
  const candidate=lines.at(-1);
  const caption=candidate?.startsWith('Response candidate ')?candidate:'';
  const repeated=issue.repeated&&caption?lines.at(-2):'';
  if(at>=0)cursor=at+rejection.length;
  return {issue,detail,code,caption,repeated,reason:at>=0?text.slice(at,cursor):reason};
 });
}
function captureRoute(route){
 if(typeof route!=='string'||!route)return null;
 const routes={'page-dom':'Page DOM',clipboard:'Clipboard',download:'Download',
  'page-dom+download':'Page DOM + Download','browser+clipboard':'Browser + Clipboard','browser-unspecified':'Browser'};
 return Object.hasOwn(routes,route)?routes[route]:route;
}
function faultFact(label,value){
 const field=element('div','fault-fact');
 const content=element('span');
 content.append(element('span','',value));
 field.append(element('span','',label),content);
 return field;
}
function captureFacts(row,issue,source){
 const patch=issuePatch(source?.patches,issue);
 const index=patch&&source.indexes[source.patches.indexOf(patch)];
 const route=issue.route||patch?.route;
 const capture=captureRoute(route);
 row.replaceChildren();
 if(capture){
  const field=faultFact('Captured via',capture);
  field.title='Captured via '+route;
  row.append(field);
 }
 if(patch){
  const bytes=patch.validatedUtf8Bytes;
  const lines=(patch.validatedTextIsReceived?index.received:index.validated)?.count;
  if(Number.isSafeInteger(bytes))row.append(faultFact('Patch size',readableSize(bytes)));
  if(Number.isSafeInteger(lines))row.append(faultFact('Lines',number(lines)));
 }
 if(typeof issue.repeated==='boolean'){
  row.append(faultFact('Previously rejected',issue.repeated?'Yes':'No'));
 }
 if(patch?.validatedTextIsReceived===false)row.append(faultFact('Validation input',index.endingsOnly?'Line endings normalised':'Differs from received'));
}
function faultReport(view){
 const report=element('div','fault-report fault-cards');
 const entries=reportEntries(view.header);
 const facts=[];
 view.fillFacts=()=>{
  for(const {row,issue,link} of facts){
   captureFacts(row,issue,view.source);
   patchAction(link,issue,view.source,view.errors.source);
  }
 };
 for(const [index,{issue,detail,code,caption,repeated,reason}] of entries.entries()){
  const card=element('section','fault-card');
  const header=element('div','fault-card-header');
  const heading=element('div','fault-reason');
  heading.innerHTML=icon('fault-signal');
  heading.append(element('h2','',typeLabel(code)),element('code','',code));
  header.append(heading,
   element('span','issue-number',number(index+1)+'/'+number(entries.length)));
  card.append(header);
  if(detail?.path){
   const path=element('strong','fault-file');
   path.append(element('span','',String(detail.path)));
   path.insertAdjacentHTML('afterbegin',icon(faultPathIcon(detail.path)));
   card.append(path);
  }
  const row=element('div','fault-location');
  card.append(row);
  for(const [key,label] of [['block','Block'],['hunk','Hunk'],['sourceLine','Source line'],['column','Column'],['matches','Matches']]){
   if(Number.isSafeInteger(detail?.[key])){
    row.append(faultFact(label,number(detail[key])));
   }
  }
  if(issue){
   const capture=element('div','capture-facts');
   const link=faultButton('',null);
   link.className='patch-link';
   header.lastChild.before(link);
   facts.push({row:capture,issue,link});
   row.append(capture);
  }
  const body=element('div','fault-verbatim');
  if(repeated)body.append(element('div','',repeated));
  if(caption)body.append(element('div','',caption));
  if(reason)body.append(element('div','rejection-text',reason));
  if(body.childElementCount)card.append(body);
  report.append(card);
 }
 view.fillFacts();
 if(facts.length&&!view.source)loadFault(view.file,view,true);
 return report;
}
function renderFaultView(view){
 const {text,record,indexes}=view.source;
 view.copy=text;
 if(!record){
  renderRawLog(view);
  return;
 }
 const pane=element('div','fault-report fault-view');
 const colour=faultPatchColourSession();
 const jobs=new Map();
 const observer=new IntersectionObserver(entries=>{
  for(const entry of entries){
   if(!entry.isIntersecting||!entry.target.isConnected)continue;
   const mount=jobs.get(entry.target);
   observer.unobserve(entry.target);jobs.delete(entry.target);
   mount?.();
  }
 },{root:pane,rootMargin:'240px 0px'});
 releaseGutter=()=>{observer.disconnect();jobs.clear();releaseGutter=()=>{};};
 const saved=view.restore?.inner;
 function field(parent,key,value,patchIndex,version){
  const row=element('div','record-field');
  const label=element('span','record-key',key);
  const isPatch=version&&typeof value==='string'&&value.length;
  const long=typeof value==='string'&&(isPatch||key==='report'||value.includes('\n')||value.length>160);
  row.append(label);
  if(long){
   row.classList.add('record-block');
   const button=faultButton('',()=>copy(value));
   button.innerHTML=icon('copy-icon');button.title='Copy '+key;
   button.setAttribute('aria-label',button.title);
   label.append(button);
  }
  if(isPatch){
   const pre=element('pre','raw fault-patch record-patch');
   pre.setAttribute('aria-label',key);pre.tabIndex=0;
   const position=saved?.[jobs.size];
   const index=indexes[patchIndex][version];
   pre.style.setProperty('--record-lines',index.count);
   jobs.set(pre,()=>{
    mountPatch(pre,value,index,null,colour);
    if(position)pre.scrollTo(...position);
   });
   row.append(pre);
  }else{
   const type=value===null?'null':typeof value;
   const data=element('span','record-value',value===''?'""':String(value));
   data.dataset.type=type;data.title=type;
   if(key==='report')data.classList.add('record-report');
   row.append(data);
  }
  parent.append(row);
 }
 function fields(parent,object,path){
  for(const [key,value] of Object.entries(object)){
   const name=Array.isArray(object)?'['+key+']':key;
   if(value!==null&&typeof value==='object'){
    const group=element('details','record-group');
    group.open=true;
    const summary=element('summary','',name);
    summary.append(element('span','',Array.isArray(value)?'Array · '+value.length:'Object'));
    group.append(summary);
    fields(group,value,[...path,key]);
    parent.append(group);
   }else{
    const patch=path.length===2&&path[0]==='patches'&&Array.isArray(record.patches);
    const version=patch&&(key==='receivedText'?'received':key==='validatedText'?'validated':null);
    field(parent,name,value,path[1],version);
   }
  }
 }
 fields(pane,record,[]);
 $('content').append(pane);
 for(const pre of jobs.keys())observer.observe(pre);
}
function renderCapturedFault(file,keep){
 const body=document.querySelector('#doc-layout .document'),content=$('content');
 const previous=keep&&content.querySelector('.fault-report,pre.raw');
 const opening=faults.selection?.file!==file;
 if(opening){
  const restore=faults.restore?.mode===faults.mode?faults.restore:null;
  faults.restore=null;
  faults.selection={file,path:file.path,mode:faults.mode,restore,pending:new Set(),errors:{}};
 }
 const view=faults.selection;
 view.copy=null;
 const source=view.mode!=='Report';
 const key=source?'source':'header';
 loadFault(file,view,false);
 if(source)loadFault(file,view,true);
 $('welcome').hidden=true;$('doc-layout').hidden=false;$('docbar').hidden=false;$('colour-legend').hidden=true;
 const nav=element('span');nav.id='fault-navigation';
 for(const label of ['Previous entry','Next entry']){
  const button=faultButton('',null);button.innerHTML=icon('chevron');
  button.title=label;button.setAttribute('aria-label',label);nav.append(button);
 }
 nav.append(element('span'));
 const filename=element('span','fault-filename',file.name);filename.title=file.name;
 $('breadcrumb').replaceChildren(filename);
 $('doc-category').textContent='';
 const game=element('span','fault-identity'),agent=element('span','fault-identity');
 game.append(faultThumbnail(file,faultGames()),element('span','fault-title',file.project));
 agent.append(agentMark(file.provider),element('span','fault-title',file.provider));
 $('doc-title').replaceChildren(game,agent);
 const metadata=$('metadata');
 metadata.replaceChildren(faultTimestamp(file.recordedTime));
 if(file.format)metadata.append(faultFormat(file.format));
 metadata.append(nav);
 const modes=$('fault-modes');modes.replaceChildren();
 for(const [mode,hint] of [['Report','Why the update was rejected'],['View','Complete log by field'],['Raw','Original JSON including all stored evidence']]){
  const button=faultButton(mode,()=>{
   if(view.mode===mode)return;
   view.fillFacts=null;
   view.restore=null;faults.mode=view.mode=mode;renderDocument(file);
   $('fault-modes').querySelector('[aria-pressed=true]').focus();
  });
  button.title=hint;button.setAttribute('aria-pressed',String(view.mode===mode));modes.append(button);
 }
 content.replaceChildren();
 if(view.errors[key]){
  content.append(element('p','fault-note',view.errors[key]),faultButton('Retry',()=>{delete view.errors[key];renderDocument(file);}));
 }else if(!view[key])content.append(faultLoadingMessage('Loading '+view.mode.toLowerCase()+'…'));
 else if(view.mode==='View')renderFaultView(view);
 else if(view.mode==='Report'){
  view.copy=view.header.report;
  content.append(faultReport(view));
 }
 else renderRawLog(view);
 $('copy').disabled=view.copy===null;
 $('copy').title='Copy '+(view.mode==='View'?'original log JSON':view.mode.toLowerCase());
 $('copy').setAttribute('aria-label',$('copy').title);
 if(opening||view.indexChanged){
  view.indexChanged=false;renderFaultIndex();
 }else{
  faultNavigation(faults.matches);
 }
 $('scroll').scrollTop=0;
 if(!keep)body.scrollTop=0;
 const pane=content.querySelector('.fault-report,pre.raw');
 if(view.restore&&pane){
  const position=view.restore;view.restore=null;
  pane.querySelectorAll('details').forEach((details,i)=>{details.open=!!position.expanded?.[i];});
  pane.scrollTo(position.left,position.top);
  requestAnimationFrame(()=>{if(pane.isConnected)pane.scrollTo(position.left,position.top);});
 }else if(previous)pane?.scrollTo(previous.scrollLeft,previous.scrollTop);
}
