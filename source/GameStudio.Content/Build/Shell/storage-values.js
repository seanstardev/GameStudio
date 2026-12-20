// Game Studio SDK — framework-owned implementation; game code uses its public interfaces.
export const STORAGE_FORMAT='gamestudio.record/v1';
export const MAX_RECORD_BYTES=2*1024*1024;
export const MAX_PROJECT_BYTES=64*1024*1024;
export const KINDS=Object.freeze(['data','user']);
export class StorageError extends Error {
  constructor(code,message,extra={}){super(message);this.code=code;Object.assign(this,extra);}
}
export function validateKey(kind,key){
 if(!KINDS.includes(kind))throw new StorageError('invalid-kind','Use data or user.');
 if(typeof key!=='string'||!/^[a-z0-9][a-z0-9_-]{0,63}$/.test(key)||/^(con|prn|aux|nul|com[0-9]|lpt[0-9])$/.test(key))throw new StorageError('invalid-key','Record keys must be filename-safe lowercase letters, digits, hyphens or underscores.');
 return kind==='data'?'data/'+key+'.json':'user/'+key+'.json';
}
function validateString(value){
 if(/[\uD800-\uDFFF]/u.test(value))throw new StorageError('invalid-payload','Invalid Unicode in JSON.');
}
export function validateJson(value,seen=new Set(),depth=0){
 if(typeof value==='string')return validateString(value);
 if(depth>64)throw new StorageError('invalid-payload','Payload nesting exceeds 64 levels.');
 if(value===null||typeof value==='boolean')return;
 if(typeof value==='number'&&Number.isFinite(value))return;
 if(!value||typeof value!=='object'||seen.has(value))throw new StorageError('invalid-payload','Payload must contain only finite JSON values.');
 seen.add(value);
 if(Array.isArray(value)){for(let i=0;i<value.length;i++)validateJson(value[i],seen,depth+1);}
 else {if(Object.getPrototypeOf(value)!==Object.prototype&&Object.getPrototypeOf(value)!==null)throw new StorageError('invalid-payload','Payload must be plain JSON.');for(const key of Object.keys(value)){validateString(key);validateJson(value[key],seen,depth+1);}}
 seen.delete(value);
}
