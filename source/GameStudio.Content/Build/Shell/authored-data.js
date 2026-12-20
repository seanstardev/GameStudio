// Game Studio SDK — framework-owned implementation; game code uses its public interfaces.
import {validateKey,validateJson,MAX_RECORD_BYTES,StorageError} from './storage-values.js';
export const AUTHORED_PREFIX='data/';
export const authoredPath=key=>{validateKey('data',key);return AUTHORED_PREFIX+key+'.json';};
export async function authoredRecord(entries,key){
 const path=authoredPath(key),entry=entries.find(item=>item.path===path);if(!entry)return null;
 if(entry.mediaType!=='application/json')throw new StorageError('corrupt-record','Authored document must be JSON: '+key);
 const text=entry.lines.join('\n'),bytes=new TextEncoder().encode(text);
 if(bytes.length>MAX_RECORD_BYTES)throw new StorageError('quota','Authored document exceeds 2 MiB.');
 let payload;try{payload=JSON.parse(text);validateJson(payload);}catch{throw new StorageError('corrupt-record','Authored document is invalid: '+key);}
 const hash=Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',bytes)),v=>v.toString(16).padStart(2,'0')).join('');
 return {format:'gamestudio.record/v1',kind:'data',key,revision:entry.uid+':'+hash,updatedAt:null,payload};
}
export async function authoredRecords(entries){
 const keys=entries.filter(entry=>entry.path.startsWith(AUTHORED_PREFIX)).map(entry=>{
  const key=entry.path.slice(AUTHORED_PREFIX.length,-5);if(authoredPath(key)!==entry.path)throw new StorageError('invalid-key','Invalid authored resource path.');return key;
 }).sort();
 if(keys.length>256)throw new StorageError('quota','Too many authored documents.');
 const records=[];for(const key of keys)records.push(await authoredRecord(entries,key));return records;
}
