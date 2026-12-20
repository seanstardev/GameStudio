import {DiffHistoryStore} from '../diff-history-store.js';
export function filesystem() {
  const rootNode = { kind: 'directory', children: new Map() };
  let fail = null;
  const missing = () => Object.assign(new Error('Not found'), { name: 'NotFoundError' });
  function handle(node, name = '') {
    const base = { kind: node.kind, name };
    if (node.kind === 'file') return { ...base,
      getFile: async () => ({ text: async () => new TextDecoder().decode(node.bytes), arrayBuffer: async () => node.bytes.slice().buffer }),
      createWritable: async () => {
        let pending = node.bytes;
        return {
          write: async content => { if (fail?.(name, content)) throw new Error('Injected write failure'); pending = typeof content === 'string' ? new TextEncoder().encode(content) : new Uint8Array(content); },
          close: async () => { node.bytes = pending; }, abort: async () => {}
        };
      }
    };
    const get = (name, kind, options) => {
      let child = node.children.get(name);
      if (!child && options?.create) { child = kind === 'file' ? {kind,bytes:new Uint8Array()} : {kind,children:new Map()}; node.children.set(name, child); }
      if (!child) throw missing();
      if (child.kind !== kind) throw Object.assign(new Error('Wrong type'), {name:'TypeMismatchError'});
      return handle(child, name);
    };
    return { ...base,
      getFileHandle: async (name, options) => get(name,'file',options),
      getDirectoryHandle: async (name, options) => get(name,'directory',options),
      removeEntry: async name => { if (!node.children.delete(name)) throw missing(); },
      async *entries() { for (const [name, child] of [...node.children]) yield [name, handle(child,name)]; }
    };
  }
  const root = handle(rootNode);
  const store = new DiffHistoryStore(root);
  async function put(path, content) {
    const parts=path.split('/'),name=parts.pop();const dir=await store.directory(parts,true);
    const file=await dir.getFileHandle(name,{create:true});const writer=await file.createWritable();await writer.write(content);await writer.close();
  }
  return {store,root,put,setFailure: fn=>{fail=fn;},text:async path=>{const h=await store.lookup(path);return h?(await h.getFile()).text():null;}};
}
