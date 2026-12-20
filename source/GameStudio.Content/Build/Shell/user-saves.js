// The Host owns confirmation. The game can only report whether a reload is safe.
export function userSavesDialog({frame,session,store,name,lock,unlock,reload,notice}){
 const $=id=>document.getElementById(id);
 const dialog=$('userSaves'),button=$('userSavesBtn'),reset=$('resetProgress');
 let reviewed=null,busy=false;
 function message(text){
  $('resetNotice').textContent=text;
  $('resetNotice').hidden=!text;
 }
 function setBusy(value){
  busy=value;
  $('closeSaves').disabled=value;
  reset.disabled=value||!reviewed;
  dialog.setAttribute('aria-busy',String(value));
 }
 function close(){if(!busy)dialog.close();}
 $('closeSaves').onclick=close;
 dialog.oncancel=event=>{if(busy)event.preventDefault();};
 dialog.onclick=event=>{
  if(event.target!==dialog)return;
  const rect=dialog.getBoundingClientRect();
  if(event.clientX<rect.left||event.clientX>rect.right||event.clientY<rect.top||event.clientY>rect.bottom)close();
 };
 function show(summary){
  reviewed=summary;
  $('saveCount').textContent=(summary?.count??0).toLocaleString();
  const bytes=summary?.bytes??0;
  $('saveSize').textContent=bytes<1024?bytes+' B':bytes<1048576?(bytes/1024).toFixed(1)+' KiB':(bytes/1048576).toFixed(1)+' MiB';
  $('saveDate').textContent=summary?new Date(summary.last).toLocaleString():'—';
 }
 async function review(current){
  await current.tail;
  show(await current.reviewProgress());
  if(!reviewed)message('There is no saved progress for this game.');
 }
 button.onclick=async()=>{
  if(button.disabled||busy||dialog.open)return;
  $('saveGameName').textContent=name();
  show(null);message('');setBusy(true);dialog.showModal();
  try{await review(store());}
  catch{message('Could not read progress. Close this window and try again.');}
  finally{setBusy(false);$('closeSaves').focus();}
 };
 function holdData(){
  return new Promise((resolve,reject)=>{
   const {port1,port2}=new MessageChannel();
   const timer=setTimeout(()=>{port1.close();reject(Error('Could not check for unsaved edits. Try again.'));},5000);
   port1.onmessage=event=>{clearTimeout(timer);port1.close();resolve(event.data===true);};
   frame.contentWindow.postMessage(JSON.stringify({channel:'gamestudio.storage/v1',sessionId:session.id,action:'hold-data'}),'*',[port2]);
  });
 }
 reset.onclick=async()=>{
  if(!dialog.open||busy||!reviewed||!lock())return;
  const current=store(),id=session.id;
  setBusy(true);message('');
  let committed=false;
  try{
   if(!await holdData()){
    message('Save or discard your editor changes before resetting progress.');
    return;
   }
   await current.tail;
   const fresh=await current.resetProgress(reviewed.version);
   if(!fresh){
    message('Saved progress changed. Review the latest details before resetting.');
    await review(current);
    return;
   }
   committed=true;
   dialog.close();
   await reload(fresh);
  }catch{
   if(committed)notice('Progress was reset. Reopen the game to continue.');
   else message('Could not reset progress. Your game is still open. Try again.');
  }finally{
   if(session.id===id)frame.contentWindow.postMessage(JSON.stringify({channel:'gamestudio.storage/v1',sessionId:id,action:'release-data'}),'*');
   setBusy(false);unlock();
  }
 };
 return dialog;
}
