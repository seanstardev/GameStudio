import {updateBrowserExports} from './source-export.js';
import { validateReturnDiff,inboxPatch } from './return-contract.js';
import {PATCH_LIMIT,patchMetadata} from './search-replace.js';
import { parseBundle, serializeBundle } from './bundle.js';
import {validateKey,validateJson,MAX_RECORD_BYTES,MAX_PROJECT_BYTES,StorageError} from './storage-values.js';
import {authoredPath,authoredRecord,authoredRecords} from './authored-data.js';
import {historyRangeNames,redoRow} from './history-range.js';
// Owns filesystem snapshots, durable history records and latest-first undo.
export class DiffHistoryStore {
  constructor(root, fileName = 'game.html', beforeApply = async()=>{}, diagnostics=null) {
    if (!root) throw new TypeError('root directory is required');
    if (!/^[^\\/:]+\.html$/i.test(fileName)) throw new TypeError('A standalone HTML filename is required');
    this.diagnostics=diagnostics;
    this.root = root;
    this.fileName = fileName;
    if(typeof beforeApply!=='function')throw new TypeError('Apply boundary callback is required.');this.beforeApply=beforeApply;
  }

  diagnosticStep(stage,work) { return this.diagnostics?this.diagnostics.step(stage,work):work(); }

  exclusive(operation) {
    const result=(this.tail||Promise.resolve()).then(operation);
    this.tail=result.catch(()=>{});return result;
  }

  apply(item) {return this.exclusive(()=>this.applyCore(item));}
  importResponse(diff) {return this.exclusive(()=>this.importCore(diff));}
  importInbox(item) {return this.exclusive(async()=>{
    if(typeof item.text!=='string'||item.text.length>PATCH_LIMIT){const error=new Error('Patch exceeds the response limit.');error.contentRejected=true;throw error;}
    const patch=inboxPatch(item.text);
    const bytes=new TextEncoder().encode(this.patchText(patch));
    const hash=Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',bytes)),value=>value.toString(16).padStart(2,'0')).join('');
    const id='diff-'+hash,name=id+'.patch',parsed={diffId:id,patch,summary:'Source update'};
    const applied=await this.applyCore({name,text:patch,parsed});
    await this.archive({...item,historyName:name});
    return applied;
  });}
  patchText(text){return patchMetadata(inboxPatch(text)).patch.replace(/\n+$/,'');}
  undoLatest(name) {return this.exclusive(()=>this.undoCore(name));}
  redoLatest(name) {return this.exclusive(()=>this.redoCore(name));}
  changeRange(direction,names) {
    if(!Array.isArray(names)||!names.length||names.some(name=>typeof name!=='string')||new Set(names).size!==names.length)
      return Promise.reject(new TypeError('Select a nonempty, distinct history range.'));
    const selected=Object.freeze([...names]);
    return this.exclusive(()=>this.changeRangeCore(direction,selected));
  }

  async historyFingerprint(record) {
    const digest=await crypto.subtle.digest('SHA-256',new TextEncoder().encode(JSON.stringify(record)));
    return Array.from(new Uint8Array(digest),value=>value.toString(16).padStart(2,'0')).join('');
  }

  async changeRangeCore(direction,names) {
    const rows=await this.list(),expected=historyRangeNames(rows,direction,names.at(-1));
    if(!this.equal(expected,names))throw new Error('History range changed. Review the selection and try again.');
    const plan=names.map(name=>rows.find(row=>row.name===name));
    let current=await this.capture([this.fileName]);
    const fingerprints=[];
    for(const [index,row] of plan.entries()) {
      const undo=row.record.undo;
      this.validateSnapshots(undo);
      const before=direction==='undo'?undo.after:undo.before,after=direction==='undo'?undo.before:undo.after;
      const interrupted=undo.state!==(direction==='undo'?'applied':'undone');
      const safe=interrupted&&index===0?this.compatible(current,before,after):this.equal(current,before);
      if(!safe)throw new Error('History range blocked: snapshots do not form an exact chain at '+row.name+'.');
      if(direction==='undo') {
        const inbox=await this.lookup('diffs/'+row.name.replace(/\.json$/i,'.patch'));
        if(inbox&&(await(await inbox.getFile()).text())!==undo.sourceText)
          throw new Error('History range blocked: a pending original package changed.');
      }
      current=after;
      fingerprints.push(await this.historyFingerprint(row.record));
    }
    // Validate the whole chain before unloading; keep each existing durable recovery step.
    let completed=0;
    try {
      await this.beforeApply();
      for(const [index,row] of plan.entries()) {
        if(await this.historyFingerprint(await this.read(row.name))!==fingerprints[index])throw new Error('History record changed during the operation.');
        if(direction==='undo')await this.undoCore(row.name,true);
        else await this.redoCore(row.name,true);
        completed++;
      }
      return {direction,completed,total:names.length};
    } catch(error) {
      error.historyProgress={direction,completed,total:names.length,failedName:names[completed]||null};
      throw error;
    }
  }
  clearHistory() {return this.exclusive(()=>this.clearCore());}
  async authoredBundle(){return parseBundle(await(await(await this.root.getFileHandle(this.fileName)).getFile()).text());}
  async readAuthored(key){return authoredRecord((await this.authoredBundle()).entries,key);}
  async listAuthored(){return authoredRecords((await this.authoredBundle()).entries);}
  commitAuthored(action,key,payload,expectedRevision,historyKind='data'){
    return this.exclusive(async()=>{
      validateKey('data',key);
      if(!['save','delete'].includes(action)||!['editor','data'].includes(historyKind))throw new StorageError('invalid-request','Invalid authoring operation.');
      if(expectedRevision!==null&&(typeof expectedRevision!=='string'||!expectedRevision))throw new StorageError('revision-required','Supply the read revision, or null.');
      const history=await this.list(),latest=await this.latest(history);
      if(latest&&['applying','undoing','redoing'].includes(latest.record.undo.state))throw new StorageError('busy','Recover the interrupted commit first.');
      const before=await this.capture([this.fileName]),html=new TextDecoder().decode(Uint8Array.from(atob(before[0].node.base64),c=>c.charCodeAt(0))),bundle=parseBundle(html);
      const current=await authoredRecord(bundle.entries,key),path=authoredPath(key);
      if((current?.revision??null)!==expectedRevision)throw new StorageError('revision-conflict','Authored document changed since it was loaded.',{currentRevision:current?.revision??null});
      if(action==='delete'&&!current)return {revision:null,deleted:true};
      if(action==='save'){
        validateJson(payload);const text=JSON.stringify(payload,null,2)+'\n';
        if(new TextEncoder().encode(text).length>MAX_RECORD_BYTES)throw new StorageError('quota','Authored document exceeds 2 MiB.');
        if(current&&JSON.stringify(current.payload)===JSON.stringify(payload))return {revision:current.revision,record:current,saved:false};
        let entry=bundle.entries.find(item=>item.path===path);
        if(!entry){if((await authoredRecords(bundle.entries)).length>=256)throw new StorageError('quota','Too many authored documents.');entry={uid:'uid_authored_'+crypto.randomUUID().replaceAll('-',''),path,mediaType:'application/json',lines:[]};bundle.entries.push(entry);}
        entry.lines=text.split('\n');
      }else bundle.entries=bundle.entries.filter(item=>item.path!==path);
      const output=serializeBundle(bundle);
      if(new TextEncoder().encode(output).length>MAX_PROJECT_BYTES)throw new StorageError('quota','Game exceeds 64 MiB.');
      const snapshots=await this.plan([{op:'modify',path:this.fileName,content:output}]);
      if(!this.equal(snapshots.before,before))throw new StorageError('revision-conflict','Game changed while preparing the save.');
      const now=new Date(),id='diff-'+now.toISOString().replace(/[-:.TZ]/g,'')+'-'+crypto.randomUUID().slice(0,8);
      const summary=(action==='save'?'Save ':'Delete ')+historyKind+' document: '+key;
      const source={format:'scg.history/v1',diffId:id,createdAt:now.toISOString(),summary,historyKind,documentKey:key,operations:[{op:action==='delete'?'delete':current?'modify':'add',uid:(bundle.entries.find(e=>e.path===path)?.uid||parseBundle(html).entries.find(e=>e.path===path).uid),path,description:summary}]};
      const capturedAt=new Date(Math.max(Date.now(),...history.map(row=>Date.parse(row.record.undo.capturedAt)+1))).toISOString();
      const record={...source,undo:{version:1,state:'applying',capturedAt,sourceText:JSON.stringify(source),...snapshots}};
      await this.write(id+'.json',record);
      await this.restore(this.fileName,snapshots.after[0].node,before[0].node);
      if(!this.equal(await this.capture([this.fileName]),snapshots.after))throw new Error('Authored commit verification failed; recover using Undo.');
      record.undo.state='applied';await this.write(id+'.json',record);
      const result=await authoredRecord(bundle.entries,key);
      return {revision:result?.revision??null,record:result,deleted:action==='delete',saved:true};
    });
  }

  validatePath(path) {
    if(path!==this.fileName)throw new Error('History can only rewrite the game HTML container.');
    return [path];
  }

  async directory(parts, create = false) {
    let dir = this.root;
    for (const part of parts) dir = await dir.getDirectoryHandle(part, { create });
    return dir;
  }

  async lookup(path) {
    const parts = path.split('/');
    const name = parts.pop();
    try {
      const parent = await this.directory(parts);
      for await (const [key, handle] of parent.entries()) if (key === name) return handle;
      return null;
    } catch (err) {
      if (err.name === 'NotFoundError') return null;
      throw err;
    }
  }

  async snapshot(handle) {
    if (!handle) return null;
    if (handle.kind === 'file') {
      const bytes = new Uint8Array(await (await handle.getFile()).arrayBuffer());
      let binary = '';
      for (let i = 0; i < bytes.length; i += 8192) binary += String.fromCharCode(...bytes.subarray(i, i + 8192));
      return { kind: 'file', base64: btoa(binary) };
    }
    throw new Error('Only standalone HTML file snapshots are supported.');
  }

  equal(a, b) { return JSON.stringify(a) === JSON.stringify(b); }

  async capture(paths) {
    const result = [];
    for (const path of paths) result.push({ path, node: await this.snapshot(await this.lookup(path)) });
    return result;
  }

  async plan(operations) {
    if (operations.length !== 1 || operations[0].op !== 'modify' || typeof operations[0].content !== 'string') throw new Error('Expected one standalone HTML replacement.');
    const operation = operations[0];
    this.validatePath(operation.path);
    const before = await this.capture([this.fileName]);
    if (before[0].node?.kind !== 'file') throw new Error('The standalone HTML file must already exist.');
    const bytes = new TextEncoder().encode(operation.content);
    let binary = '';
    for (let i=0;i<bytes.length;i+=8192) binary += String.fromCharCode(...bytes.subarray(i,i+8192));
    return {before,after:[{path:this.fileName,node:{kind:'file',base64:btoa(binary)}}]};
  }

  async restore(path, desired, expected) {
    this.validatePath(path);
    if (desired?.kind !== 'file') throw new Error('Source files and folders are never deleted; restore requires HTML bytes.');
    const current=await this.snapshot(await this.lookup(path));
    if (this.equal(current,desired)) return;
    if(expected!==undefined&&!this.equal(current,expected))throw new Error('Files changed before restore; operation stopped.');
    const hash=async node=>node?Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',Uint8Array.from(atob(node.base64),char=>char.charCodeAt(0)))),value=>value.toString(16).padStart(2,'0')).join(''):null;
    const parts=path.split('/'),name=parts.pop(),directory=await this.directory(parts,true);
    const file=await directory.getFileHandle(name,{create:path!==this.fileName});
    const writer=await file.createWritable({expectedSha256:await hash(current)});
    try {
      await writer.write(Uint8Array.from(atob(desired.base64),char=>char.charCodeAt(0)));
      await writer.close();
      await updateBrowserExports(this.root,new TextDecoder().decode(Uint8Array.from(atob(desired.base64),c=>c.charCodeAt(0))));
    } catch(error) {
      await writer.abort().catch(()=>{});
      throw error;
    }
  }

  async history() { return this.directory(['diffs', 'history'], true); }

  async read(name) {
    name=name.replace(/\.patch$/i,'.json');
    try {
      const handle = await (await this.history()).getFileHandle(name);
      const record = JSON.parse(await (await handle.getFile()).text());
      const undo = record?.undo;
      if (record?.format !== 'scg.history/v1' || undo?.version !== 1 || typeof undo.capturedAt !== 'string'
        || !Number.isFinite(Date.parse(undo.capturedAt))
        || !['applying', 'applied', 'undoing', 'undone', 'redoing'].includes(undo.state)
        || typeof undo.sourceText !== 'string' || !Array.isArray(undo.before)
        || !Array.isArray(undo.after)) throw new Error(`Invalid diff history record: ${name}`);
      return record;
    } catch (err) {
      if (err.name === 'NotFoundError') return null;
      throw err;
    }
  }

  async write(name, record) {
    name=name.replace(/\.patch$/i,'.json');
    const directory=await this.history(),existed=!!await this.lookup('diffs/history/'+name);
    const handle = await directory.getFileHandle(name, { create: true });
    const text = JSON.stringify(record, null, 2) + '\n';
    const writer = await handle.createWritable();
    try { await writer.write(text); await writer.close(); }
    catch (err) {
      await writer.abort().catch(() => {});
      // A failed first write may leave a newly-created empty placeholder. It is
      // not a recovery journal; never remove an existing or nonempty record.
      if(!existed){try{if(await(await handle.getFile()).text()==='')await directory.removeEntry(name);}catch{}}
      throw err;
    }
    if (await (await handle.getFile()).text() !== text) throw new Error('History write verification failed.');
  }

  async list() {
    const records = [];
    for await (const [name, handle] of (await this.history()).entries()) {
      if (handle.kind !== 'file' || !/^diff-.*\.json$/i.test(name)) continue;
      const record = await this.read(name);
      records.push({ name, record });
    }
    records.sort((a, b) => b.record.undo.capturedAt.localeCompare(a.record.undo.capturedAt) || b.name.localeCompare(a.name));
    return records;
  }

  async clearCore() {
    if((await this.list()).some(row=>['applying','undoing','redoing'].includes(row.record.undo.state)))throw new Error('Recover the interrupted commit before clearing history.');
    const directory = await this.history();
    const names = [];
    for await (const [name, handle] of directory.entries()) {
      if (handle.kind === 'file' && /^diff-.*\.json$/i.test(name)) names.push(name);
    }
    const inbox = await this.directory(['diffs']);
    for await (const [name, handle] of inbox.entries()) {
      if (handle.kind === 'file' && names.includes(name.replace(/\.patch$/i,'.json'))) throw new Error('Finish archiving pending packages before clearing history.');
    }
    for (const name of names) await directory.removeEntry(name);
    return names.length;
  }

  async latest(records) {
    records ??= await this.list();
    return records.find(item => item.record.undo.state !== 'undone') || null;
  }

  async redoCandidate(records) {
    records ??= await this.list();
    return redoRow(records);
  }

  async removeInbox(item) {
    const dir = await this.directory(['diffs']);
    let file;
    try { file = await dir.getFileHandle(item.name); }
    catch (err) { if (err.name === 'NotFoundError') return; throw err; }
    if (await (await file.getFile()).text() !== item.text) throw new Error('Inbox package changed; original retained.');
    await dir.removeEntry(item.name);
  }

  async archive(item) {
    const record = await this.read(item.historyName||item.name);
    if (!record || this.patchText(record.undo.sourceText) !== this.patchText(item.text)) throw new Error('History source differs from inbox.');
    if (!['applied', 'undone'].includes(record.undo.state)) throw new Error('Diff needs recovery before archiving.');
    await this.removeInbox(item);
  }

  async applyCore(item) {
    this.diagnostics?.identify(item.parsed.diffId);
    const existing = await this.read(item.name);
    if (existing) {
      if (this.patchText(existing.undo.sourceText) !== this.patchText(item.text)) throw new Error('History filename already exists with different content.');
      if (['applied', 'undone'].includes(existing.undo.state)) return false;
      throw new Error('Interrupted diff requires Undo Latest Diff before more changes can apply.');
    }
    const history = await this.diagnosticStep('read-history',()=>this.list());
    const latest = await this.latest(history);
    if (latest && ['applying', 'undoing', 'redoing'].includes(latest.record.undo.state)) throw new Error('Recover the interrupted latest diff with Undo Latest Diff first.');
    const sourceHandle = await this.root.getFileHandle(this.fileName);
    const sourceBytes = new Uint8Array(await (await sourceHandle.getFile()).arrayBuffer());
    const sourceText = new TextDecoder().decode(sourceBytes);
    const currentBundle=await this.diagnosticStep('parse-current',()=>parseBundle(sourceText));let result;
    try{result=await this.diagnosticStep('validate-diff',()=>validateReturnDiff(currentBundle,item.parsed));}
    catch(error){error.contentRejected=true;throw error;}
    const snapshots = await this.diagnosticStep('plan-snapshots',()=>this.plan([{op:'modify',path:this.fileName,content:serializeBundle(result.bundle)}]));
    const plannedBytes=Uint8Array.from(atob(snapshots.before[0].node.base64),char=>char.charCodeAt(0));
    if(plannedBytes.length!==sourceBytes.length||plannedBytes.some((byte,index)=>byte!==sourceBytes[index]))throw new Error('Game changed while preparing the diff; nothing was applied.');
    const capturedAt=new Date(Math.max(Date.now(),...history.map(row=>Date.parse(row.record.undo.capturedAt)+1))).toISOString();
    const record = { ...item.parsed, summary:result.summary, format:'scg.history/v1', createdAt:new Date().toISOString(), operations:result.operations, undo: { version: 1, state: 'applying', capturedAt, sourceText: item.text, ...snapshots } };
    await this.diagnosticStep('prepare-overlay',()=>this.beforeApply());
    await this.diagnosticStep('journal-applying',()=>this.write(item.name, record));
    if (!this.equal(await this.diagnosticStep('verify-before',()=>this.capture(snapshots.before.map(entry => entry.path))), snapshots.before)) throw new Error('Files changed while preparing diff; application stopped.');
    for (let i=0;i<snapshots.after.length;i++)await this.diagnosticStep('write-game',()=>this.restore(snapshots.after[i].path,snapshots.after[i].node,snapshots.before[i].node));
    if (!this.equal(await this.diagnosticStep('verify-after',()=>this.capture(snapshots.after.map(entry => entry.path))), snapshots.after)) throw new Error('Applied content verification failed; use Undo Latest Diff.');
    record.undo.state = 'applied';
    await this.diagnosticStep('journal-applied',()=>this.write(item.name, record));
    return true;
  }

  // Apply to current committed documents; source snapshots are not upload prerequisites.
  async importCore(diff) {
    const directory=await this.directory(['diffs'],true),name=diff.diffId+'.patch';
    const existing=await this.read(name);
    if(existing){if(this.patchText(existing.undo.sourceText)===this.patchText(diff.patch)&&['applied','undone'].includes(existing.undo.state))return 'Already received '+diff.diffId;throw new Error('This patch already has a different or incomplete history entry.');}
    const current=parseBundle(await(await(await this.root.getFileHandle(this.fileName)).getFile()).text());
    try{validateReturnDiff(current,diff);}catch(error){error.contentRejected=true;throw error;}
    let previous=null;
    try{previous=await directory.getFileHandle(name);}catch(error){if(error.name!=='NotFoundError')throw error;}
    if(previous&&await(await previous.getFile()).text()!==diff.patch)throw new Error('A different patch already occupies this request inbox.');
    const inbox=previous||await directory.getFileHandle(name,{create:true}),writer=await inbox.createWritable();
    try{await writer.write(diff.patch);await writer.close();}catch(error){await writer.abort().catch(()=>{});throw error;}
    const item={name,text:diff.patch,parsed:diff};
    await this.applyCore(item);await this.archive(item);
    return 'Applied '+diff.diffId+' and saved to diffs/history/';
  }

  // File System Access commits the HTML writer on close. Recovery accepts either complete image.
  compatible(current, before, after) {
    return this.equal(current, before) || this.equal(current, after);
  }

  validateSnapshots(undo) {
    if (!['applied', 'applying', 'undoing', 'undone', 'redoing'].includes(undo.state)
      || typeof undo.sourceText !== 'string' || !Array.isArray(undo.before)
      || !Array.isArray(undo.after) || undo.before.length !== 1 || undo.after.length !== 1) {
      throw new Error('Invalid undo history record.');
    }
    const checkNode = (path, node) => {
      this.validatePath(path);
      if(node?.kind!=='file' || typeof node.base64!=='string')throw new Error('Standalone history requires complete HTML file bytes.');
      atob(node.base64);
    };
    const paths = [];
    for (let i = 0; i < undo.before.length; i++) {
      const oldEntry = undo.before[i], newEntry = undo.after[i];
      if (oldEntry.path !== newEntry.path || paths.some(path => path === oldEntry.path
        || path.startsWith(oldEntry.path + '/') || oldEntry.path.startsWith(path + '/'))) throw new Error('Invalid overlapping history paths.');
      paths.push(oldEntry.path);
      checkNode(oldEntry.path, oldEntry.node);
      checkNode(newEntry.path, newEntry.node);
    }
  }

  async undoCore(expectedName,prepared=false) {
    const latest = await this.latest();
    if (!latest || latest.name !== expectedName) throw new Error('Latest diff changed. Review history and try again.');
    const { name, record } = latest;
    const undo = record.undo;
    this.validateSnapshots(undo);
    const current = await this.capture(undo.after.map(entry => entry.path));
    for (let i = 0; i < current.length; i++) {
      const safe = undo.state === 'applied' ? this.equal(current[i].node, undo.after[i].node)
        : this.compatible(current[i].node, undo.before[i].node, undo.after[i].node);
      if (!safe) throw new Error(`Undo blocked: ${current[i].path} has later edits.`);
    }
    if(!prepared)await this.beforeApply();
    undo.state = 'undoing';
    await this.write(name, record);
    // Removing a still-pending original prevents it from being reapplied after recovery.
    await this.removeInbox({ name:name.replace(/\.json$/i,'.patch'), text: undo.sourceText });
    for (let i=0;i<undo.before.length;i++)await this.restore(undo.before[i].path,undo.before[i].node,current[i].node);
    if (!this.equal(await this.capture(undo.before.map(entry => entry.path)), undo.before)) throw new Error('Undo verification failed; retry Undo Latest Diff.');
    undo.state = 'undone';
    const times = (await this.list()).flatMap(item => [item.record.undo.undoneAt, item.record.undo.redoneAt].filter(Boolean).map(Date.parse));
    undo.undoneAt = new Date(Math.max(Date.now(), ...times.map(time => time + 1))).toISOString();
    await this.write(name, record);
    return record;
  }

  async redoCore(expectedName,prepared=false) {
    const candidate = await this.redoCandidate();
    if (!candidate || candidate.name !== expectedName) throw new Error('Redo order changed or a new diff replaced this redo branch.');
    const { name, record } = candidate;
    const undo = record.undo;
    this.validateSnapshots(undo);
    const current = await this.capture(undo.before.map(entry => entry.path));
    for (let i = 0; i < current.length; i++) {
      const safe = undo.state === 'undone' ? this.equal(current[i].node, undo.before[i].node)
        : this.compatible(current[i].node, undo.before[i].node, undo.after[i].node);
      if (!safe) throw new Error(`Redo blocked: ${current[i].path} has later edits.`);
    }
    if(!prepared)await this.beforeApply();
    undo.state = 'redoing';
    await this.write(name, record);
    for (let i=0;i<undo.after.length;i++)await this.restore(undo.after[i].path,undo.after[i].node,current[i].node);
    if (!this.equal(await this.capture(undo.after.map(entry => entry.path)), undo.after)) throw new Error('Redo verification failed; retry Redo.');
    undo.state = 'applied';
    undo.redoneAt = new Date().toISOString();
    await this.write(name, record);
    return record;
  }

}
