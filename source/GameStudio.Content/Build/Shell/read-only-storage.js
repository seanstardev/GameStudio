import {authoredRecords} from './authored-data.js';
import {validateKey} from './storage-values.js';
import {decodeCatalog} from './catalog-codec.js';
export async function readEmbeddedDefaults(html){
  const parsed=document.createElement('template');parsed.innerHTML=html;
  const bundle=parsed.content.querySelector('script#gamestudio-bundle[type="application/json"]');
  if(!bundle)throw new Error('This file is not a self-contained Game Studio game. Choose its published game HTML.');
  const catalog=await decodeCatalog(bundle.textContent);
  if(!Array.isArray(catalog.entries)||catalog.entries.length>10000||catalog.entries.some(entry=>!entry||typeof entry.path!=='string'||typeof entry.uid!=='string'||!Array.isArray(entry.lines)||entry.lines.some(line=>typeof line!=='string')))throw new Error('The game resource catalog is invalid.');
  // Shared SDK reader, not the retired patch/container validation backend.
  return authoredRecords(catalog.entries);
}
// No mutations or private browser storage. This adapter never reports successful writes.
export class ReadOnlyStorage {
 constructor(){this.records=[];}
 async storage(request){
  let result;
  const status={version:1,canSave:false,changesAtRisk:false};
  switch(request.action){
   case 'ready':{
    // Match the SDK's bounded reply protocol; large authored sets are read in pieces.
    const records=[],deferred=[];let bytes=0;
    for(const record of this.records){
     const size=new TextEncoder().encode(JSON.stringify(record)).length;
     if(bytes+size>256*1024)deferred.push({kind:record.kind,key:record.key});
     else{records.push(record);bytes+=size;}
    }
    result={available:false,records,deferred,capabilities:{kinds:['data'],maxRecordBytes:2097152,historyKinds:[]},status};break;
   }
   case 'authoring-status':result=status;break;
   case 'read':validateKey(request.kind,request.key);result=request.kind==='data'?this.records.find(record=>record.key===request.key)||null:null;break;
   case 'list':if(!['data','user'].includes(request.kind))throw new Error('Unknown storage kind.');result=request.kind==='data'?this.records.map(({kind,key,revision,updatedAt})=>({kind,key,revision,updatedAt})):[];break;
   case 'save':case 'delete':return JSON.stringify({channel:request.channel,sessionId:request.sessionId,requestId:request.requestId,ok:false,error:{code:'read-only',message:'Saving is unavailable in this standalone wrapper. The original game file has not changed.'}});
   case 'ack':result={acknowledged:true};break;
   case 'discard':result={reloading:true};break;
   default:throw new Error('Unsupported standalone storage request.');
  }
  return JSON.stringify({channel:request.channel,sessionId:request.sessionId,requestId:request.requestId,ok:true,result});
 }
}
