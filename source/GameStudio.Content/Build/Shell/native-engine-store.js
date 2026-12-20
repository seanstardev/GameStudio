import {redoRow} from './history-range.js';
// Compatibility facade only. All hosted mutations and validation belong to ProjectEngine.
export class NativeEngineStore {
 constructor(bridge,projectName){if(!bridge||typeof bridge.request!=='function')throw new TypeError('An owned native engine bridge is required.');if(typeof projectName!=='string'||!projectName)throw new TypeError('An exact game scope is required.');this.bridge=bridge;this.projectName=projectName;this.rejectedInbox=new Map();}
 async request(command,options={}){const reply=await this.bridge.request('engine',{...options,command,projectName:this.projectName});if(!reply?.ok)throw Object.assign(new Error(reply?.error?.message||'Native project operation failed.'),{contentRejected:reply?.error?.contentRejected===true});return reply.value;}
 list(){return this.request('list');}
 read(name){return this.request('read',{name});}
 async latest(rows){return (rows||await this.list()).find(row=>row.record.undo.state!=='undone')||null;}
 async redoCandidate(rows){return redoRow(rows||await this.list());}
 changeRange(direction,names){return this.request('range',{direction,names});}
 clearHistory(){return this.request('clear');}
 async importResponse({diffId,patch}){const result=await this.request('apply',{id:diffId,body:patch});return 'Patch processed: '+result.outcome;}
 async pollInbox(){const items=await this.request('inbox');for(const item of items){if(this.rejectedInbox.get(item.name)===item.hash)continue;try{await this.request('import-inbox',{name:item.name});this.rejectedInbox.delete(item.name);}catch(error){if(!error.contentRejected)throw error;this.rejectedInbox.set(item.name,item.hash);throw error;}}}
}
