import {snapshot} from './index-store.js';
import {readUser} from '../../../GameStudio.Engine/Library/user-record.mjs';
import * as storage from './storage-values.js';
import {validateKey,STORAGE_FORMAT,MAX_RECORD_BYTES,MAX_PROJECT_BYTES,StorageError} from './storage-values.js';
import {byteLength,dataRevision,hash} from '../../../GameStudio.Engine/Library/record-values.mjs';

const encoder = new TextEncoder();
const invalid = () => new StorageError('corrupt-record','The saved browser data could not be verified.');
function metadata(previous, file, updatedAt) {
  return {createdAt:previous?.createdAt ?? updatedAt,updatedAt,
    originalFilename:previous?.originalFilename ?? file.name,lastSavedFilename:file.name,
    sourceBytes:file.size,dataFormatVersion:1};
}

export class IndexSession {
  constructor(db,tools,opened,file,notify) {
    this.db=db;
    this.tools=tools;
    this.opened=opened;
    this.file=file;
    this.notify=notify;
    this.original=new Map(opened.report.data.map(item=>[validateKey('data',item.key),item.revision]));
    this.tail=Promise.resolve();
  }

  async restore() {
    const base=this.db ? await snapshot(this.db,this.opened.report) : {};
    if (!!base.metadata!==!!base.data) throw invalid();
    if (base.data && (base.metadata?.dataFormatVersion!==1 || !base.data.version)) throw invalid();
    const data=await this.tools.dataView(this.opened,base.data ?? null);
    const records=new Map();
    for (const [path,{uid,text}] of data) {
      const revision=dataRevision(uid,await hash(encoder.encode(text)));
      const record={kind:'data',key:path.slice(5,-5),revision,format:STORAGE_FORMAT,
        updatedAt:null,payload:JSON.parse(text)};
      records.set(path,{uid,text,record});
    }
    if (base.user && (!Array.isArray(base.user.texts) || !base.user.version ||
        base.user.texts.length>256)) throw invalid();
    for (const text of base.user?.texts ?? []) {
      const record=readUser(text,undefined,storage);
      const path=validateKey('user',record.key);
      if (records.has(path)) throw invalid();
      records.set(path,{text,record});
    }
    this.records=records;
    this.base=base;
  }

  async reviewProgress() {
    const {user}=await snapshot(this.db,this.opened.report);
    if (!user || user.texts?.length===0) return null;
    if (!user.version || !Array.isArray(user.texts) || user.texts.length>256) throw invalid();
    let bytes=0,last=0;
    for (const text of user.texts) {
      const record=readUser(text,undefined,storage);
      bytes+=byteLength(text);
      last=Math.max(last,Date.parse(record.updatedAt));
    }
    return {count:user.texts.length,bytes,last,version:user.version};
  }

  async resetProgress(version) {
    // Validate the replacement session before deleting anything. Keep the
    // running game's snapshot intact on conflict or transaction failure.
    const fresh=new IndexSession(this.db,this.tools,this.opened,this.file,this.notify);
    await fresh.restore();
    if (!version || fresh.base.user?.version!==version) return null;
    const committed=await snapshot(this.db,this.opened.report,{base:fresh.base,kind:'reset'});
    if (!committed) return null;
    fresh.base=committed;
    for (const [path,item] of fresh.records) {
      if (item.record.kind==='user') fresh.records.delete(path);
    }
    return fresh;
  }

  ready(userKey,status) {
    validateKey('user',userKey);
    const records=[],deferred=[];
    let size=0;
    for (const {record} of this.records.values()) {
      if (record.kind==='user' && record.key!==userKey) continue;
      const length=byteLength(JSON.stringify(record));
      if (size+length>256*1024) deferred.push({kind:record.kind,key:record.key});
      else {records.push(record);size+=length;}
    }
    return {available:!!this.db,records,deferred,status,
      capabilities:{kinds:['data','user'],maxRecordBytes:MAX_RECORD_BYTES,historyKinds:[]}};
  }

  enqueue(request,status) {
    const result=this.tail.then(()=>this.handle(request,status));
    this.tail=result.catch(()=>{});
    return result;
  }

  async handle(request,status) {
    const {action,kind,key}=request;
    switch (action) {
      case 'ready': return this.ready(request.userKey ?? 'slot-1',status);
      case 'authoring-status': return status;
      case 'ack': return {acknowledged:true};
      case 'read': return this.records.get(validateKey(kind,key))?.record ?? null;
      case 'list':
        validateKey(kind,'record');
        return [...this.records.values()].filter(item=>item.record.kind===kind)
          .map(({record:{key,revision,updatedAt}})=>({kind,key,revision,updatedAt}));
      case 'save': case 'delete':
        try {
          if (!this.db) throw new StorageError('unavailable','Browser storage is unavailable.');
          // Another tab may have saved an unrelated document. Replan once
          // using fresh quota totals, always retaining the caller's revision.
          const result=await this.write(request);
          if (result) return result;
          await this.restore();
          const retry=await this.write(request);
          if (!retry) throw new StorageError('conflict');
          return retry;
        } catch (error) {
          const message=error.code==='conflict' ? 'A different copy saved first. Your changes are unsaved.'
            : error.name==='QuotaExceededError' ? 'Browser storage is full. Changes are unsaved.'
            : 'Could not save in this browser. Changes are unsaved.';
          this.notify(kind,message,true);
          throw new StorageError(typeof error.code==='string'?error.code:'storage-error',message);
        }
      default: throw new StorageError('invalid-request','Unsupported storage request.');
    }
  }

  async write({action,kind,key,payload,expectedRevision}) {
    const path=validateKey(kind,key);
    const current=this.records.get(path) ?? null;
    let count=0,otherBytes=0;
    for (const item of this.records.values()) {
      if (item.record.kind===kind) count++;
      if (item!==current) otherBytes+=byteLength(item.text);
    }
    const updatedAt=new Date().toISOString();
    const plan=await this.tools.plan({kind,key,operation:action==='save'?'put':'delete',
      expectedRevision,payload:JSON.stringify(payload),current,count,otherBytes,
      updatedAt,id:crypto.randomUUID()});
    if (plan.action==='unchanged') return {revision:plan.revision,record:current?.record ?? null,deleted:action==='delete'};
    if (plan.text && otherBytes+byteLength(plan.text)>MAX_PROJECT_BYTES) throw new StorageError('quota');
    const records=new Map(this.records);
    const next={...this.base};
    const version=crypto.randomUUID();
    const {gameUid,hash:sourceHash}=this.opened.report;
    const baseRevision=this.original.get(path) ?? null;
    const uid=baseRevision?.split(':')[0] ?? plan.uid;
    if (plan.action==='delete') records.delete(path);
    else {
      if (kind==='data' && uid!==plan.uid)
        plan.revision=dataRevision(uid,await hash(encoder.encode(plan.text)));
      const record=kind==='user'?readUser(plan.text,key,storage):
        {format:STORAGE_FORMAT,kind,key,payload:JSON.parse(plan.payload),revision:plan.revision,updatedAt};
      records.set(path,{uid,text:plan.text,record});
    }
    if (kind==='data') {
      const changes=(next.data?.changes ?? []).filter(item=>item.path!==path);
      if (plan.action==='put' || baseRevision!==null)
        changes.push({path,baseRevision,uid,action:plan.action,text:plan.text,revision:plan.revision});
      next.data={gameUid,hash:sourceHash,version,changes};
      next.metadata=metadata(next.metadata,this.file,updatedAt);
    } else {
      next.user={version,texts:[...records.values()].filter(item=>item.record.kind==='user').map(item=>item.text)};
    }
    const committed=await snapshot(this.db,this.opened.report,{base:this.base,kind,next});
    if (!committed) return null;
    this.records=records;
    this.base=committed;
    if (kind==='data') this.notify(kind,'Saved in this browser');
    return {revision:plan.revision,record:records.get(path)?.record ?? null,deleted:action==='delete'};
  }
}
