// Use the same commit boundary for both browser owners. Each caller supplies
// its own database name and schema. A blocked upgrade never changes owners.
export function openStore(name,version,upgrade) {
  return new Promise((resolve,reject)=>{
    const request=indexedDB.open(name,version);
    request.onupgradeneeded=event=>upgrade(request.result,request.transaction,event.oldVersion);
    request.onerror=()=>reject(request.error);
    let blocked=false;
    request.onblocked=()=>{
      blocked=true;
      reject(new Error('Close other copies and reopen the game.'));
    };
    request.onsuccess=()=>{
      const db=request.result;
      if (blocked) return db.close();
      db.onversionchange=()=>db.close();
      resolve(db);
    };
  });
}

// Requests must be scheduled synchronously or from the previous request's
// success handler. Only the transaction completion confirms a write.
export function transact(db,stores,mode,work) {
  return new Promise((resolve,reject)=>{
    const tx=db.transaction(stores,mode);
    let value,error;
    tx.onabort=()=>reject(error || tx.error || new Error('Browser save interrupted.'));
    tx.oncomplete=()=>resolve(value);
    const guard=operation=>(...args)=>{
      try {operation(...args);}
      catch (cause) {
        error=cause;
        // A request may already have aborted the transaction. Its abort
        // event still settles the promise and no later write is attempted.
        try { tx.abort(); }
        catch (abortError) { if (abortError.name!=='InvalidStateError') reject(abortError); }
      }
    };
    guard(work)(tx,result=>{value=result;},guard);
  });
}
