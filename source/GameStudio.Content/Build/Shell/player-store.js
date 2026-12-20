import {openStore,transact} from './browser-store.js';
import * as storage from './storage-values.js';
import {planUser,readUser} from '../../../GameStudio.Engine/Library/user-record.mjs';
import {byteLength,RecordError} from '../../../GameStudio.Engine/Library/record-values.mjs';

const stores=['progress','sizes'];
const corrupt=()=>new RecordError('corrupt-record');

export async function openPlayerStore({gameUid,entries}) {
  if (typeof gameUid!=='string' || !/^uid_[A-Za-z0-9_-]+$/.test(gameUid))
    throw new RecordError('invalid-identity');
  const dataBytes=entries.filter(entry=>entry.path.startsWith('data/'))
    .reduce((sum,entry)=>sum+byteLength(entry.lines.join('\n')),0);
  const db=await openStore('gamestudio.player',1,connection=>{
    for (const name of stores) connection.createObjectStore(name);
  });
  try {
    // Probe with a unique non-slot key. Both operations commit together.
    await transact(db,['sizes'],'readwrite',tx=>{
      const sizes=tx.objectStore('sizes');
      const probe=['probe',crypto.randomUUID()];
      sizes.add(1,probe);
      sizes.delete(probe);
    });
    return new PlayerStore(db,gameUid,dataBytes);
  } catch (error) {
    db.close();
    throw error;
  }
}

class PlayerStore {
  constructor(db,gameUid,dataBytes) {
    this.db=db;
    this.gameUid=gameUid;
    this.dataBytes=dataBytes;
  }

  close() { this.db.close(); }

  list() {
    return transact(this.db,['progress'],'readonly',(tx,finish,guard)=>{
      const range=IDBKeyRange.bound([this.gameUid],[this.gameUid,[]],false,true);
      const records=[];
      const request=tx.objectStore('progress').openCursor(range);
      request.onsuccess=guard(()=>{
        const cursor=request.result;
        if (!cursor) return finish(records);
        const {kind,key,revision,updatedAt}=readUser(cursor.value,cursor.key[1],storage);
        records.push({kind,key,revision,updatedAt});
        cursor.continue();
      });
    });
  }

  read(key) { return this.slot(key,null); }

  write(key,operation,payload,expectedRevision) {
    if (operation==='put') storage.validateJson(payload);
    return this.slot(key,{operation,expectedRevision,payload:JSON.stringify(payload)});
  }

  // Only read one payload. The small per-game byte counts are updated in
  // the same transaction so frequent saves don't scan every other slot.
  slot(key,change) {
    storage.validateKey('user',key);
    const id=[this.gameUid,key];
    return transact(this.db,stores,change?'readwrite':'readonly',(tx,finish,guard)=>{
      const records=tx.objectStore('progress');
      const sizes=tx.objectStore('sizes');
      const counts=sizes.get(this.gameUid);
      const request=records.get(id);
      request.onsuccess=guard(()=>{
        const bytes=counts.result===undefined ? new Map() : counts.result;
        if (!(bytes instanceof Map) || bytes.size>256) throw corrupt();
        const text=request.result;
        if (text===undefined ? bytes.has(key) : typeof text!=='string' || bytes.get(key)!==byteLength(text))
          throw corrupt();
        if (!change) return finish(text===undefined ? null : readUser(text,key,storage));

        let otherBytes=this.dataBytes;
        for (const [slot,size] of bytes) {
          if (!Number.isSafeInteger(size) || size<1) throw corrupt();
          if (slot!==key) otherBytes+=size;
        }
        const plan=planUser(storage,{...change,key,current:text===undefined?null:{text},
          count:bytes.size,otherBytes,id:crypto.randomUUID(),updatedAt:new Date().toISOString()});
        if (plan.action==='put') {
          records.put(plan.text,id);
          bytes.set(key,byteLength(plan.text));
        } else if (plan.action==='delete') {
          records.delete(id);
          bytes.delete(key);
        }
        if (plan.action!=='unchanged') {
          if (bytes.size) sizes.put(bytes,this.gameUid);
          else sizes.delete(this.gameUid);
        }
        finish({revision:plan.revision,deleted:change.operation==='delete',
          record:plan.text===null?null:JSON.parse(plan.text)});
      });
    });
  }
}
