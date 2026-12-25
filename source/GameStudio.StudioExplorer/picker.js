const projectPicker=$('project-picker');
const projectDate=new Intl.DateTimeFormat('en-GB',{day:'numeric',month:'short',year:'numeric',hour:'2-digit',minute:'2-digit'});
// Keep file reads and image decoding near the visible rows, even in large workspaces.
const pendingRows=new WeakMap();
const visibleRows=new IntersectionObserver(entries=>{
 for(const entry of entries){
  if(!entry.isIntersecting)continue;
  const row=entry.target;
  visibleRows.unobserve(row);
  if(row.isConnected)pendingRows.get(row)?.();
  pendingRows.delete(row);
 }
},{root:projectPicker,rootMargin:'128px 0px'});
function projectThumb(choice){
 const box=element('span','project-thumb');
 box.innerHTML=icon(!choice?'book':choice.key==='starter'?'create-game':'game-window');
 return box;
}
// Directory scans recreate reader functions. Keys stay stable until the workspace changes.
const projectSnaps=new Map();
async function readProjectSnap(choice){
 let url;
 try{
  const file=await choice.snap();
  if(file.size>32*1024*1024)return;
  const signature=new Uint8Array(await file.slice(0,8).arrayBuffer());
  if(signature.join()!=='137,80,78,71,13,10,26,10')return;
  const image=new Image();
  image.alt='';
  image.src=url=URL.createObjectURL(file.slice(0,file.size,'image/png'));
  await image.decode();
  const scale=Math.min(1,328/image.naturalWidth,192/image.naturalHeight);
  const snap=element('canvas');
  snap.width=Math.max(1,Math.round(image.naturalWidth*scale));
  snap.height=Math.max(1,Math.round(image.naturalHeight*scale));
  snap.getContext('2d').drawImage(image,0,0,snap.width,snap.height);
  return snap;
 }catch{/* Missing and unreadable snaps keep the shared artwork. */}
 finally{if(url)URL.revokeObjectURL(url);}
}
async function loadProjectSnap(choice,box){
 if(!projectSnaps.has(choice.key))projectSnaps.set(choice.key,readProjectSnap(choice));
 const snap=await projectSnaps.get(choice.key);
 if(!snap||!box.isConnected)return;
 const canvas=element('canvas');
 const scale=Math.min(1,Math.max(1,box.clientHeight)*2/snap.height);
 canvas.width=Math.max(1,Math.round(snap.width*scale));
 canvas.height=Math.max(1,Math.round(snap.height*scale));
 canvas.getContext('2d').drawImage(snap,0,0,canvas.width,canvas.height);
 box.replaceChildren(canvas);
}
function showCurrentProject(choice){
 const button=$('project');
 const name=choice?.name||'Select a project';
 const thumb=projectThumb(choice);
 button.replaceChildren(thumb,element('strong','',name));
 if(choice?.snap)loadProjectSnap(choice,thumb);
 button.insertAdjacentHTML('beforeend',icon('chevron'));
 button.title='Project · '+name;
 button.setAttribute('aria-label',button.title);
}
async function projectFacts(choice,size,dates){
 try{
  const file=explorer.repo?await choice.read():null;
  const bytes=file?.size??choice.size;
  if(bytes!=null)size.textContent=readableSize(bytes);
  for(const [label,value] of [['Created',choice.created],['Edited',file?.lastModified??choice.edited]]){
   if(value)dates.append(element('span','',label+' '+projectDate.format(value)));
  }
 }catch{/* An incomplete project can still be selected for diagnostics. */}
}
function projectRow(choice){
 const row=element('button','project-row');
 const current=(choice?.key??'')===(explorer.active?.key??'');
 const title=element('strong','',choice.name);
 title.title=title.textContent;
 const size=element('span','project-size'),dates=element('span','project-dates');
 const thumb=projectThumb(choice);
 row.append(thumb,title,size,dates);
 if(current){
  row.setAttribute('aria-current','true');
  row.append(element('span','project-tick','✓'));
 }
 pendingRows.set(row,()=>{
  projectFacts(choice,size,dates);
  if(choice.snap)loadProjectSnap(choice,thumb);
 });
 visibleRows.observe(row);
 row.onclick=()=>{
  projectPicker.hidePopover();
  $(projectView()?'project':'area-project').focus();
  if(!current)selectProject(choice);
 };
 return row;
}
function positionProjectPicker(){
 const rect=$(projectView()?'project':'area-project').getBoundingClientRect();
 const top=Math.round(rect.bottom)+6;
 projectPicker.style.top=top+'px';
 projectPicker.style.left=Math.max(8,Math.min(rect.left,innerWidth-projectPicker.offsetWidth-8))+'px';
 projectPicker.style.maxHeight=Math.max(0,innerHeight-top-10)+'px';
}
projectPicker.addEventListener('beforetoggle',event=>{
 if(event.newState==='closed'){
  visibleRows.disconnect();
  projectPicker.replaceChildren();
  return;
 }
 const choices=[...explorer.choices.values()];
 for(const label of ['Template','Games','Demos']){
  const items=choices.filter(choice=>choice.label===label);
  if(!items.length)continue;
  const section=element('section');
  if(label!=='Template'){
   const heading=element('h3','',label);
   heading.append(element('span','',items.length));
   section.append(heading);
  }
  section.append(...items.map(projectRow));
  projectPicker.append(section);
 }
 requestAnimationFrame(()=>{
  if(!projectPicker.matches(':popover-open'))return;
  positionProjectPicker();
  projectPicker.scrollTop=0;
  const current=projectPicker.querySelector('[aria-current]')||projectPicker.querySelector('button');
  current?.focus({preventScroll:true});
  current?.scrollIntoView({block:'nearest'});
 });
});
window.addEventListener('resize',()=>{if(projectPicker.matches(':popover-open'))positionProjectPicker();});
projectPicker.onkeydown=event=>{
 const rows=[...projectPicker.querySelectorAll('button')],i=rows.indexOf(event.target);
 const target={Home:0,End:rows.length-1,ArrowUp:i-1,ArrowDown:i+1}[event.key];
 if(target===undefined)return;
 event.preventDefault();
 rows[(target+rows.length)%rows.length]?.focus();
};
