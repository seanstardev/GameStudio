// Adapts the narrowly scoped Electron project bridge to the history store handle contract.
export function desktopFolderAccess(bridge, diagnostics=null) {
  if(!bridge||typeof bridge.request!=='function')throw new TypeError('Desktop project bridge is required.');
  async function ask(action,options){
    const area=options?.path==='game.html'?'game':options?.path?.startsWith('diffs/history')?'history':options?.path?.startsWith('diffs')?'inbox':'workspace';
    const read=async()=>{
      const reply=await bridge.request(action,options);
      if(!reply?.ok)throw Object.assign(new Error(reply?.error?.message||'Desktop project operation failed.'),{name:reply?.error?.name||'Error'});
      return reply.value;
    };
    return diagnostics?diagnostics.step('bridge-'+action+'-'+area,read):read();
  }
  function handle(metadata){
    const {path,name,kind,projectName}=metadata;
    const scoped=(action,options={})=>ask(action,{...options,projectName});
    if(kind==='directory')return {
      kind,name,desktop:true,
      queryPermission:async()=> 'granted',requestPermission:async()=> 'granted',
      getDirectoryHandle:async(name,options={})=>handle(await scoped('stat',{path:path?path+'/'+name:name,kind:'directory',create:!!options.create})),
      getFileHandle:async(name,options={})=>handle(await scoped('stat',{path:path?path+'/'+name:name,kind:'file',create:!!options.create})),
      async *entries(){for(const item of await scoped('entries',{path}))yield [item.name,handle(item)];},
      removeEntry:name=>scoped('remove',{path:path?path+'/'+name:name}),
      storageCommit:(path,content,expectedRevision)=>scoped('storage-commit',{path,content,expectedRevision})
    };
    return {kind,name,
      async getFile(){const bytes=Uint8Array.from(await scoped('read',{path}));return {size:bytes.length,text:async()=>new TextDecoder().decode(bytes),arrayBuffer:async()=>bytes.slice().buffer};},
      async createWritable(options={}){
        let data,closed=false;
        return {
          async write(content){if(closed)throw new Error('Writer is closed.');if(typeof content==='string')data=content;else if(content instanceof Uint8Array)data=Array.from(content);else if(content instanceof ArrayBuffer)data=Array.from(new Uint8Array(content));else throw new TypeError('Expected full replacement text or bytes.');},
          async close(){if(closed)throw new Error('Writer is closed.');closed=true;if(data===undefined)throw new Error('Cannot commit an empty write.');await scoped('write',{path,content:data,...(Object.hasOwn(options,'expectedSha256')?{expectedSha256:options.expectedSha256}:{})});},
          async abort(){closed=true;data=undefined;}
        };
      }
    };
  }
  return {choose:async()=>handle(await ask('choose')),restore:async()=>{const value=await ask('restore');return value?handle(value):null;}};
}
