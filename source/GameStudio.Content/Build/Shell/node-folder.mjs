import fs from 'node:fs';
import path from 'node:path';
import {randomUUID,createHash} from 'node:crypto';

// Owned filesystem adapter for canonical offline verification. Never evaluates game code.
export function nodeFolder(directory){
 const root=path.resolve(directory);
 const translated=error=>{if(error.code==='ENOENT')error.name='NotFoundError';return error;};
 function check(target){
  const relative=path.relative(root,target);
  if(relative.startsWith('..')||path.isAbsolute(relative))throw new Error('Path escaped the project.');
  let current=root;
  for(const part of ['',...relative.split(path.sep).filter(Boolean)]){
   if(part)current=path.join(current,part);
   try{if(fs.lstatSync(current).isSymbolicLink())throw new Error('Project links are not supported.');}
   catch(error){if(error.code!=='ENOENT')throw error;}
  }
  return target;
 }
 function child(base,name){
  if(typeof name!=='string'||!name||name==='.'||name==='..'||/[\\/:]/.test(name))throw new Error('Expected a single resource name.');
  return check(path.join(base,name));
 }
 function file(target){return {
  kind:'file',name:path.basename(target),
  async getFile(){
   try{const bytes=fs.readFileSync(check(target)),stat=fs.statSync(target);return {size:bytes.length,lastModified:stat.mtimeMs,text:async()=>bytes.toString('utf8'),arrayBuffer:async()=>Uint8Array.from(bytes).buffer};}
   catch(error){throw translated(error);}
  },
  async createWritable(options={}){
   let data;
   return {
    async write(value){data=typeof value==='string'?Buffer.from(value):Buffer.from(value);},
    async abort(){data=undefined;},
    async close(){
     if(!data)throw new Error('Replacement bytes are required.');
     check(target);
     if(Object.hasOwn(options,'expectedSha256')){
      const current=fs.existsSync(target)?createHash('sha256').update(fs.readFileSync(target)).digest('hex'):null;
      if(current!==options.expectedSha256)throw new Error('Files changed before atomic replacement.');
     }
     const temp=check(path.join(path.dirname(target),'.gamestudio-'+randomUUID()+'.tmp'));
     try{fs.writeFileSync(temp,data,{flag:'wx'});const fd=fs.openSync(temp,'r+');try{fs.fsyncSync(fd);}finally{fs.closeSync(fd);}fs.renameSync(temp,target);}
     finally{if(fs.existsSync(temp))fs.unlinkSync(temp);}
    }
   };
  }
 };}
 function dir(target){return {
  kind:'directory',name:path.basename(target),
  async getDirectoryHandle(name,options={}){
   const value=child(target,name);
   try{if(options.create&&!fs.existsSync(value))fs.mkdirSync(value);if(!fs.statSync(value).isDirectory())throw new Error('Expected a directory.');return dir(value);}
   catch(error){throw translated(error);}
  },
  async getFileHandle(name,options={}){
   const value=child(target,name);
   try{if(options.create&&!fs.existsSync(value))fs.writeFileSync(value,'',{flag:'wx'});if(!fs.statSync(value).isFile())throw new Error('Expected a file.');return file(value);}
   catch(error){throw translated(error);}
  },
  async *entries(){for(const item of fs.readdirSync(check(target),{withFileTypes:true})){const value=child(target,item.name);yield [item.name,item.isDirectory()?dir(value):file(value)];}},
  async removeEntry(name){const value=child(target,name);try{if(!fs.statSync(value).isFile())throw new Error('Only files may be removed.');fs.unlinkSync(value);}catch(error){throw translated(error);}}
 };}
 return dir(check(root));
}
