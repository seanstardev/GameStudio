import {STORAGE_FORMAT,MAX_RECORD_BYTES,MAX_PROJECT_BYTES,KINDS,StorageError,validateKey,validateJson} from './storage-values.js';
export {STORAGE_FORMAT,MAX_RECORD_BYTES,MAX_PROJECT_BYTES,KINDS,StorageError,validateKey,validateJson} from './storage-values.js';
export class StorageStore {
 constructor(root,history){if(!root||!history)throw new TypeError('Storage requires an owned root and history store.');this.root=root;this.history=history;this.tail=Promise.resolve();}
 async directory(kind,create=false){validateKey(kind,'record');if(kind==='data')throw new StorageError('invalid-kind','Authored documents live in the embedded catalog.');return this.root.getDirectoryHandle(kind,{create});}
 async read(kind,key){
  validateKey(kind,key);if(kind==='data')return this.history.readAuthored(key);let file;
  try{file=await(await this.directory(kind)).getFileHandle(key+'.json');}catch(error){if(error.name==='NotFoundError')return null;throw error;}
  const blob=await file.getFile();if(blob.size>MAX_RECORD_BYTES)throw new StorageError('corrupt-record','Stored record exceeds the size limit.');
  let record;try{record=JSON.parse(await blob.text());}catch{throw new StorageError('corrupt-record','Stored JSON is invalid: '+kind+'/'+key);}
  if(record?.format!==STORAGE_FORMAT||record.kind!==kind||record.key!==key||typeof record.revision!=='string'||!record.revision||!Object.hasOwn(record,'payload')||!Number.isFinite(Date.parse(record.updatedAt)))throw new StorageError('corrupt-record','Stored record envelope is invalid: '+kind+'/'+key);
  try{validateJson(record.payload);}catch{throw new StorageError('corrupt-record','Stored payload is invalid: '+kind+'/'+key);}
  return record;
 }
 async list(kind){
  validateKey(kind,'record');if(kind==='data')return this.history.listAuthored();let dir;try{dir=await this.directory(kind);}catch(error){if(error.name==='NotFoundError')return [];throw error;}
  const keys=[];for await(const[name,handle]of dir.entries())if(handle.kind==='file'&&name.endsWith('.json')){const key=name.slice(0,-5);validateKey(kind,key);keys.push(key);}
  if(keys.length>256)throw new StorageError('quota','Too many records in this namespace.');
  const records=[];for(const key of keys.sort())records.push(await this.read(kind,key));return records;
 }
 async initial(userKey='slot-1'){
  validateKey('user',userKey);const data=await this.list('data'),user=await this.read('user',userKey);
  const records=[],deferred=[];let size=0;for(const record of [...data,...(user?[user]:[])]){const bytes=new TextEncoder().encode(JSON.stringify(record)).length;if(size+bytes>8*1024*1024)deferred.push({kind:record.kind,key:record.key});else{records.push(record);size+=bytes;}}
  return {available:true,records,deferred,capabilities:{kinds:[...KINDS],maxRecordBytes:MAX_RECORD_BYTES,historyKinds:['data']}};
 }
 write(...args){const result=this.tail.then(()=>this.writeCore(...args));this.tail=result.catch(()=>{});return result;}
 async writeCore(action,kind,key,payload,expectedRevision,historyKind='data'){
  if(kind==='data')return this.history.commitAuthored(action,key,payload,expectedRevision,historyKind);
  const path=validateKey(kind,key);
  if(action!=='save'&&action!=='delete')throw new StorageError('invalid-action','Unknown storage write action.');
  if(expectedRevision!==null&&(typeof expectedRevision!=='string'||!expectedRevision))throw new StorageError('revision-required','Supply the last read revision, or null for a missing record.');
  const before=await this.read(kind,key);
  if((before?.revision??null)!==expectedRevision)throw new StorageError('revision-conflict','This record changed after you loaded it.',{currentRevision:before?.revision??null});
  if(action==='delete'&&!before)return {revision:null,deleted:true};
  let record=null,text=null;
  if(action==='save'){
   validateJson(payload);record={format:STORAGE_FORMAT,kind,key,revision:crypto.randomUUID(),updatedAt:new Date().toISOString(),payload};
   text=JSON.stringify(record,null,2)+'\n';const size=new TextEncoder().encode(text).length;
   if(size>MAX_RECORD_BYTES)throw new StorageError('quota','Record exceeds the 2 MiB limit.');
   let total=0;for(const space of KINDS){const rows=await this.list(space);if(space===kind&&!before&&rows.length>=256)throw new StorageError('quota','Namespace record limit reached.');for(const row of rows)if(!(row.kind===kind&&row.key===key))total+=new TextEncoder().encode(JSON.stringify(row,null,2)+'\n').length;}
   if(total+size>MAX_PROJECT_BYTES)throw new StorageError('quota','Project storage exceeds 64 MiB.');
  }
  if(this.root.storageCommit){
   try{await this.root.storageCommit(path,text,expectedRevision);}
   catch(error){if(error.message.includes('STORAGE_CONFLICT')){const current=await this.read(kind,key);throw new StorageError('revision-conflict','This record changed after you loaded it.',{currentRevision:current?.revision??null});}throw error;}
  }else {
   const dir=await this.directory(kind,true);
   // Bounded last-good copies are private operational backups, not game records.
   if(before){const backup=await dir.getFileHandle(key+'.json.bak',{create:true}),writer=await backup.createWritable();try{await writer.write(JSON.stringify(before,null,2)+'\n');await writer.close();}catch(error){await writer.abort().catch(()=>{});throw error;}
    const backups=[];for await(const[name,file]of dir.entries())if(file.kind==='file'&&/^[a-z0-9][a-z0-9_-]{0,63}\.json\.bak$/.test(name)){const blob=await file.getFile();backups.push({name,size:blob.size||0,time:blob.lastModified||0});}
    backups.sort((a,b)=>b.time-a.time);let count=0,total=0;for(const backup of backups){total+=backup.size;if(++count>16||total>8*1024*1024)await dir.removeEntry(backup.name);}
   }
   if(action==='delete')await dir.removeEntry(key+'.json');
   else {const file=await dir.getFileHandle(key+'.json',{create:true}),writer=await file.createWritable();try{await writer.write(text);await writer.close();}catch(error){await writer.abort().catch(()=>{});if(!before&&(await(await file.getFile()).text())==='')await dir.removeEntry(key+'.json');throw error;}}
  }
  return {revision:record?.revision??null,deleted:action==='delete',record};
 }
}
