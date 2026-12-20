// Cache only completed source jobs. Match the exact text so edits invalidate offsets.
const syntaxCache=new Map();
const syntaxBudget=8*1024*1024;
const maxColourLine=16384;
function rememberSyntax(job,runs){
 const size=job.text.length*2+runs.byteLength;
 if(size>syntaxBudget)return;
 let total=size;
 for(const entry of syntaxCache.values())total+=entry.size;
 while(total>syntaxBudget){
  const oldest=syntaxCache.keys().next().value;
  total-=syntaxCache.get(oldest).size;
  syntaxCache.delete(oldest);
 }
 syntaxCache.set(job.text,{language:job.language,runs,size});
}
// Replacing the view cancels even a slow grammar.
const sourceColours=['key','string','number','comment','property'];
let stopColouring=()=>{};
// One worker per view. Only send the next visible block when the worker is free.
function syntaxSession(reuse=false){
 let worker,timer;
 function stop(){
  clearTimeout(timer);
  worker?.terminate();
  worker=null;
 }
 stopColouring=()=>{
  stop();
  for(const name of sourceColours)CSS.highlights.delete('source-'+name);
  stopColouring=()=>{};
 };
 return (job,done)=>{
  const cached=syntaxCache.get(job.text);
  if(cached?.language===job.language){done(cached.runs);return;}
  const fail=()=>{stop();done(new Uint32Array());};
  try{
   if(!worker){
    const url=URL.createObjectURL(new Blob([syntaxWorkerSource],{type:'text/javascript'}));
    try{worker=new Worker(url);}
    finally{URL.revokeObjectURL(url);}
   }
   timer=setTimeout(fail,8000);
   worker.onerror=fail;
   worker.onmessage=event=>{
    clearTimeout(timer);
    if(!reuse)stop();
    const runs=event.data[0];
    rememberSyntax(job,runs);
    done(runs);
   };
   worker.postMessage([job]);
  }catch{fail();}
 };
}
function colourText(job,paint){
 if(!CSS.highlights||!window.Highlight||!window.Worker)return;
 syntaxSession()(job,paint);
}
function publishRanges(groups){
 for(const [i,name] of sourceColours.entries())CSS.highlights.set('source-'+name,groups[i]);
}
function rangeGroups(){
 return sourceColours.map(()=>new Highlight());
}
// Find only tokens overlapping this slice, including tokens spanning many lines.
function addRanges(groups,runs,node,from,to,base=0){
 let lo=0,hi=runs.length/3;
 while(lo<hi){
  const mid=(lo+hi)>>>1;
  if(runs[mid*3+1]<=from)lo=mid+1;
  else hi=mid;
 }
 for(let i=lo*3;i<runs.length&&runs[i]<to;i+=3){
  groups[runs[i+2]-1].add(new StaticRange({
   startContainer:node,startOffset:Math.max(from,runs[i])-base,
   endContainer:node,endOffset:Math.min(to,runs[i+1])-base
  }));
 }
}
function colourContainer(pre){
 // The two text nodes surround the fold. Never send the embedded payload to Prism.
 const before=pre.firstChild,after=pre.lastChild,split=before.length;
 const text=before.data+after.data;
 colourText({language:'html',text},runs=>{
  const lines=text.split('\n'),offsets=[0];
  for(const line of lines)offsets.push(offsets.at(-1)+line.length+1);
  const height=parseFloat(getComputedStyle(pre).lineHeight);
  const payload=pre.querySelector('.bundle-payload');
  let start=-1,end=-1;
  function paint(){
   const first=Math.max(0,Math.floor((pre.scrollTop-payload.offsetHeight)/height)-2);
   const last=Math.ceil((pre.scrollTop+pre.clientHeight)/height)+2;
   if(first>=start&&last<=end)return;
   start=Math.max(0,first-12);
   end=last+12;
   const groups=rangeGroups();
   for(let i=start;i<Math.min(end,lines.length);i++){
    if(lines[i].length>maxColourLine)continue;
    const from=offsets[i],to=from+lines[i].length;
    if(from<split)addRanges(groups,runs,before,from,Math.min(to,split));
    if(to>split)addRanges(groups,runs,after,Math.max(from,split),to,split);
   }
   publishRanges(groups);
  }
  const observer=new ResizeObserver(paint);
  observer.observe(pre);
  observer.observe(payload);
  pre.addEventListener('scroll',paint);
  const stop=stopColouring;
  stopColouring=()=>{
   pre.removeEventListener('scroll',paint);
   observer.disconnect();
   stop();
  };
  paint();
 });
}
function colourFences(){
 if(!CSS.highlights||!window.Highlight||!window.Worker)return;
 const blocks=[...$('content').querySelectorAll('pre > code[data-language]')]
  .filter(code=>code.dataset.language!=='text'&&code.childNodes.length===1&&code.firstChild.nodeType===Node.TEXT_NODE);
 if(!blocks.length)return;
 const tokenize=syntaxSession(true),stop=stopColouring;
 const visible=new Map();
 let busy=false,frame;
 function publish(){
  const groups=rangeGroups();
  for(const {node,runs,offsets,start,end} of visible.values()){
   if(!runs)continue;
   for(let i=start;i<end;i++){
    const from=offsets[i],to=offsets[i+1]-1;
    if(to-from<=maxColourLine)addRanges(groups,runs,node,from,to);
   }
  }
  publishRanges(groups);
 }
 function paint(block){
  const {pre,offsets}=block;
  const style=getComputedStyle(pre),height=parseFloat(style.lineHeight);
  const first=Math.max(0,Math.floor((pre.scrollTop-parseFloat(style.paddingTop))/height));
  const last=Math.min(offsets.length-1,first+Math.ceil(pre.clientHeight/height)+2);
  if(first>=block.start&&last<=block.end)return;
  block.start=Math.max(0,first-12);
  block.end=Math.min(offsets.length-1,last+12);
  publish();
 }
 function next(){
  if(busy)return;
  const block=[...visible.values()].find(item=>!item.runs);
  if(!block)return;
  busy=true;
  const {node,pre}=block;
  tokenize({language:node.parentElement.dataset.language,text:node.data},runs=>{
   busy=false;
   if(visible.get(pre)===block){
    block.runs=runs;
    const offsets=block.offsets=[0],text=node.data;
    for(let i=text.indexOf('\n');i>=0;i=text.indexOf('\n',i+1))offsets.push(i+1);
    offsets.push(text.length+1);
    paint(block);
   }
   frame=requestAnimationFrame(next);
  });
 }
 const resize=new ResizeObserver(entries=>{
  for(const {target} of entries){
   const block=visible.get(target);
   if(block?.runs)paint(block);
  }
 });
 function remove(pre){
  const block=visible.get(pre);
  if(!block)return;
  clearTimeout(block.timer);
  pre.removeEventListener('scroll',block.scroll);
  resize.unobserve(pre);
  visible.delete(pre);
 }
 const observer=new IntersectionObserver(entries=>{
  for(const {target:pre,isIntersecting} of entries){
   if(!isIntersecting){remove(pre);continue;}
   const block={pre,node:pre.firstElementChild.firstChild,start:-1,end:-1};
   block.scroll=()=>{
    if(!block.runs)return;
    clearTimeout(block.timer);
    if(block.node.length>250000)block.timer=setTimeout(()=>paint(block),80);
    else paint(block);
   };
   visible.set(pre,block);
   resize.observe(pre);
   pre.addEventListener('scroll',block.scroll);
  }
  publish();
  next();
 },{rootMargin:'120px 0px'});
 for(const code of blocks)observer.observe(code.parentElement);
 stopColouring=()=>{
  observer.disconnect();
  resize.disconnect();
  cancelAnimationFrame(frame);
  for(const pre of visible.keys())remove(pre);
  stop();
 };
}
