import {openStore,transact} from './browser-store.js';
// Only the trusted index document opens this database. Game frames never
// supply the game identity, data key, or individual database operations.
export function openIndexStore() {
  return openStore('gamestudio.index',2,(db,tx,oldVersion)=>{
    if (oldVersion===0) {
      for (const name of ['data','metadata','progress']) db.createObjectStore(name);
      return;
    }
    // Rename in place in the same upgrade transaction as the metadata.
    // No game contents or User progress need to be copied.
    tx.objectStore('drafts').name='data';
    const records=tx.objectStore('metadata').openCursor();
    records.onsuccess=()=>{
      const cursor=records.result;
      if (!cursor) return;
      const {draftFormatVersion,...info}=cursor.value;
      cursor.update({...info,dataFormatVersion:draftFormatVersion});
      cursor.continue();
    };
  });
}

// Keep asynchronous hashing and formatting outside IndexedDB. Recheck both
// versions in the write transaction so quota and record checks stay atomic.
export function snapshot(db, report, update = null) {
  const key = [report.gameUid, report.hash];
  return transact(db,['data','metadata','progress'],update ? 'readwrite' : 'readonly',(tx,finish,guard)=>{
    const dataStore = tx.objectStore('data');
    const metadata = tx.objectStore('metadata');
    const progress = tx.objectStore('progress');
    const data = dataStore.get(key);
    const info = metadata.get(key);
    const user = progress.get(report.gameUid);
    user.onsuccess = guard(()=>{
      const current = {data:data.result, metadata:info.result, user:user.result};
      if (!update) {
        finish(current);
        return;
      }
      if (current.data?.version !== update.base.data?.version ||
          current.user?.version !== update.base.user?.version) return;
      if (update.kind === 'reset') {
        progress.delete(report.gameUid);
        finish({...current,user:undefined});
        return;
      }
      if (update.kind === 'data') {
        dataStore.put(update.next.data,key);
        metadata.put(update.next.metadata,key);
      } else {
        progress.put(update.next.user,report.gameUid);
      }
      finish(update.next);
    });
  });
}
