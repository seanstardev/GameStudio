// Only foreground work owns the status. A late completion cannot hide a newer operation.
const loadingTasks=new Map();
function startLoading(label,delay=120){
 const token=Symbol();
 loadingTasks.set(token,null);
 const panel=$('explorer-loading');
 function update(){
  const current=Array.from(loadingTasks.values()).filter(Boolean).at(-1);
  panel.hidden=!current;
  $('loading-label').textContent=current||'';
  document.querySelector('.shell').setAttribute('aria-busy',String(!!current));
 }
 function reveal(){loadingTasks.set(token,label);update();}
 const timer=delay?setTimeout(reveal,delay):null;
 if(!delay)reveal();
 return ()=>{
  clearTimeout(timer);
  if(loadingTasks.delete(token))update();
 };
}
async function trackLoading(label,work){
 const finish=startLoading(label);
 try{return await work;}
 finally{finish();}
}

let pendingDocument;
function cancelPendingDocument(){
 if(!pendingDocument)return;
 delete document.documentElement.dataset.starting;
 cancelAnimationFrame(pendingDocument.frame);
 clearTimeout(pendingDocument.timer);
 pendingDocument.finish();
 pendingDocument=null;
}
function showDocument(file,paint){
 cancelPendingDocument();
 if(document.hidden||(file?.text?.length??0)<128*1024)return paint();

 // Give Chrome a paint before synchronous parsing, layout and source highlighting.
 const finish=startLoading('Opening '+(file.title||file.path)+'…',0);
 const started=performance.now();
 const task=pendingDocument={finish};
 task.frame=requestAnimationFrame(()=>{
  task.frame=requestAnimationFrame(()=>{
   pendingDocument=null;
   try{paint();}
   finally{
    delete document.documentElement.dataset.starting;
    // Never hold back the result or a subsequent navigation to meet the visual minimum.
    if(!pendingDocument){
     pendingDocument=task;
     task.timer=setTimeout(cancelPendingDocument,Math.max(0,200-(performance.now()-started)));
    }else finish();
   }
  });
 });
}
