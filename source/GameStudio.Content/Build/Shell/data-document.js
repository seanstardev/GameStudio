// Game Studio SDK — framework-owned implementation; game code uses its public interfaces.
// Manages game-defined authored JSON; no game entities, DOM, native API or filesystem knowledge.
const copy=value=>structuredClone(value);
const text=value=>JSON.stringify(value);
const problem=(code,message)=>Object.assign(new Error(message),{code});

export function createDataManager(storage){
 if(!storage)throw new TypeError('An initialized storage client is required.');
 const documents=new Map();let tail=Promise.resolve();
 const serialize=work=>{const result=tail.then(work);tail=result.catch(()=>{});return result;};
 async function open(key,options){
  if(typeof key!=='string'||!/^[a-z0-9][a-z0-9_-]{0,63}$/.test(key)||/^(con|prn|aux|nul|com[0-9]|lpt[0-9])$/.test(key))throw problem('invalid-key','Use a filename-safe Data document key.');
  if(!options||!Object.hasOwn(options,'defaults'))throw new TypeError('Data defaults are required.');
  if(documents.has(key))throw problem('already-open','This Data document already has an owner in this game session.');
  // Reserve before awaiting IO so two opens cannot create conflicting owners.
  const document={dirty:false};documents.set(key,document);
  try{
   const validate=options.validate;
   if(validate!==undefined&&typeof validate!=='function')throw new TypeError('Data validation must be a function.');
   const checked=value=>{
    // Reject lossy JSON conversions as well as values unsupported by structuredClone.
    const encoded=JSON.stringify(value,(_,item)=>{
     if(item===undefined||typeof item==='function'||typeof item==='symbol'||typeof item==='bigint'||(typeof item==='number'&&!Number.isFinite(item)))throw problem('invalid-payload','Data must contain finite JSON values only.');
     return item;
    });
    if(encoded===undefined)throw problem('invalid-payload','Data must contain JSON.');
    const snapshot=JSON.parse(encoded);
    if(validate&&validate(snapshot)!==true)throw problem('invalid-payload','The Data document has an unsupported or invalid schema.');
    return snapshot;
   };
   const record=await storage.read('data',key);
   let current=checked(record?record.payload:options.defaults),committed=copy(current),revision=record?.revision??null;
   let generation=0,savedGeneration=0,saving=false,phase='ready',error=null,saveTask=null,invalidDraft=false,discarded=false;
   let unconfirmed=null;
   async function reconcile(){
    const pending=unconfirmed;
    let record;
    try{record=await storage.read('data',key);}catch{/* A failed read cannot establish a write outcome. */}
    if(!record?.revision||record.revision===pending.revision||text(record.payload)!==text(pending.payload))
     throw problem('unconfirmed','Save unconfirmed. Edits are retained. Save again to check the stored version without repeating the write.');
    unconfirmed=null;
    return record;
   }
   const listeners=new Set();
   const state=()=>Object.freeze({available:storage.available,dirty:document.dirty,saving,phase,generation,savedGeneration,revision,error});
   function notify(){for(const listener of listeners){try{listener(state());}catch{/* Presentation callbacks cannot change a storage result. */}}}
   function failed(reason,label){error=reason.message||String(reason);phase=label;notify();}
   const api=Object.freeze({
    get snapshot(){return copy(current);},
    get committed(){return copy(committed);},
    get state(){return state();},
    subscribe(listener){if(typeof listener!=='function')throw new TypeError('A Data state listener is required.');listeners.add(listener);return()=>listeners.delete(listener);},
    edit(operation){
     if(typeof operation!=='function')return Promise.reject(new TypeError('A synchronous Data edit operation is required.'));
     return serialize(async()=>{
      if(held)throw problem('busy','A progress reset is in progress.');
      if(discarded)throw problem('discarded','Unsaved changes were discarded. Reload the committed game.');
      try{
       // The caller can mutate its editor then return the complete authored payload.
       // Mark conservatively first: a throwing callback might already have mutated it.
       const previousDirty=document.dirty;document.dirty=true;
       const value=operation(copy(current));
       if(value&&typeof value.then==='function')throw new TypeError('Data edit operations must be synchronous.');
       const candidate=checked(value);invalidDraft=false;
       if(text(candidate)!==text(current)){current=candidate;generation++;}
       document.dirty=text(current)!==text(committed);
       if(!document.dirty&&previousDirty)savedGeneration=generation;
       phase=unconfirmed?'unconfirmed':'ready';if(!unconfirmed)error=null;notify();return copy(current);
      }catch(reason){invalidDraft=true;document.dirty=true;failed(reason,'edit-failed');throw reason;}
     });
    },
    save(){
     if(saveTask)return saveTask;
     saveTask=(async()=>{
      try{
       const snapshot=await serialize(()=>{
        if(discarded)throw problem('discarded','Unsaved changes were discarded. Reload the committed game.');
        if(unconfirmed){saving=true;phase='saving';notify();return unconfirmed;}
        if(invalidDraft)throw problem('invalid-payload','The authored snapshot is invalid.');
        if(!storage.available)throw problem('unavailable','This standalone game cannot save project changes.');
        saving=true;phase='saving';error=null;notify();
        return {payload:copy(current),revision,generation,changed:text(current)!==text(committed)};
       });
       let saved=null;
       if(unconfirmed)saved=await reconcile();
       else if(snapshot.changed){
        try{
         saved=await storage.save('data',key,snapshot.payload,{expectedRevision:snapshot.revision});
         if(!saved?.revision)throw problem('unconfirmed','Missing save revision.');
        }catch(reason){
         if(!['unconfirmed','timeout','session-ended'].includes(reason.code))throw reason;
         unconfirmed=snapshot;
         if(reason.code==='session-ended')throw reason;
         saved=await reconcile();
        }
       }
       return await serialize(()=>{
        if(saved){revision=saved.revision;committed=copy(snapshot.payload);savedGeneration=snapshot.generation;}
        document.dirty=text(current)!==text(committed);phase='ready';error=null;
        return {saved:!!saved,newerEdits:document.dirty,revision};
       });
      }catch(reason){
       await serialize(()=>{
        if(unconfirmed){failed(reason,'unconfirmed');return;}
        if(storage.retainEditsOnFailure){failed(reason,'save-failed');return;}
        discarded=true;current=copy(committed);generation++;savedGeneration=generation;invalidDraft=false;document.dirty=false;
        if(typeof options.restore==='function'){try{options.restore(copy(current));}catch{/* The pending committed-state reload remains authoritative. */}}
        phase='discarded';error=reason.message||String(reason);notify();storage.discardChanges?.(reason);
       });
       throw reason;
      }finally{await serialize(()=>{saving=false;notify();});}
     })().finally(()=>{saveTask=null;});
     return saveTask;
    },
    async discard(restore){
     if(restore!==undefined&&typeof restore!=='function')throw new TypeError('Data restore must be a function.');
     if(saveTask){try{await saveTask;}catch{/* Save is settled; Discard may restore the confirmed baseline. */}}
     return serialize(async()=>{
      if(unconfirmed)throw problem('unconfirmed','Check the pending save before discarding edits.');
      if(discarded){if(restore)restore(copy(committed));return copy(committed);}
      try{
       const baseline=copy(committed);
       document.dirty=true;
       if(restore)restore(copy(baseline));
       invalidDraft=false;
       current=baseline;generation++;savedGeneration=generation;document.dirty=false;
       phase='ready';error=null;notify();return copy(current);
      }catch(reason){failed(reason,'discard-failed');throw reason;}
     });
    }
   });
   return api;
  }catch(error){documents.delete(key);throw error;}
 }
 // The local editor must not reload over unsaved Data during a progress reset.
 let held=false;
 function holdForReset(){
  if(held||[...documents.values()].some(doc=>doc.dirty))return false;
  held=true;
  return true;
 }
 return Object.freeze({open,holdForReset,releaseReset(){held=false;}});
}
