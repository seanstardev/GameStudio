// Re-read contents, not just modification dates. Replacements can have the same size and date.
async function digest(bytes){
 const hash=await crypto.subtle.digest('SHA-256',bytes);
 return Array.from(new Uint8Array(hash),v=>v.toString(16).padStart(2,'0')).join('');
}
async function referenceDocument(path,file){
 if(file.size>MAX_FILE_BYTES)throw new Error(path+' exceeds the 2 MiB Explorer limit.');
 const bytes=await file.arrayBuffer();
 let text;
 try{text=new TextDecoder('utf-8',{fatal:true}).decode(bytes);}
 catch{throw new Error(path+' is not valid UTF-8.');}
 return {path,text,size:file.size,modified:file.lastModified,...classification(path)};
}
async function checkFormatter(root){
 for(const [path,expected] of Object.entries(sourceFingerprints)){
  const at=path.lastIndexOf('/');
  try{
   const folder=await directoryAt(root,path.slice(0,at));
   const file=await (await folder.getFileHandle(path.slice(at+1))).getFile();
   const text=new TextDecoder('utf-8',{fatal:true}).decode(await file.arrayBuffer());
   if(await digest(new TextEncoder().encode(text.replaceAll('\r\n','\n')))!==expected)
    return path+' differs from this Explorer build. Rebuild and reopen Studio Explorer.';
  }catch{return 'Cannot verify '+path+'. Check the repository and reconnect.';}
 }
 return '';
}
function exportProblem(docs){
 for(const {path} of docs){
  if(path!==path.trim()||/[\\:<>"|?*\x00-\x1f\x7f]/.test(path)||
   path.split('/').some(part=>/[. ]$/.test(part)||/^(con|prn|aux|nul|com[0-9¹²³]|lpt[0-9¹²³])(?:\.|$)/i.test(part)))
   return 'Studio cannot export this path: '+path;
 }
 return '';
}
// Match Studio's creation rule without loading any prototype attachments.
async function savedIntent(folder){
 let state;
 try{
  const studio=await folder.getDirectoryHandle('studio');
  state=await (await studio.getFileHandle('studio-state.xml')).getFile();
 }catch(error){
  if(error.name==='NotFoundError')return 'change';
  throw error;
 }
 const xml=new DOMParser().parseFromString(await state.text(),'application/xml');
 if(xml.documentElement.nodeName!=='StudioState')throw new Error('Invalid Studio state.');
 const creation=xml.querySelector('StudioState > Creation');
 if(!creation||creation.getAttribute('baselineCreated')==='true')return 'change';
 const applied=await optionalFolder(folder,'state/applied');
 if(applied)for await(const [name,handle] of applied.entries()){
  if(handle.kind!=='file'||!name.endsWith('.xml'))continue;
  const header=await (await handle.getFile()).slice(0,4096).text();
  const metadata=header.match(/<Metadata\s[^>]*>/)?.[0];
  if(!metadata)throw new Error('Invalid history metadata.');
  const node=new DOMParser().parseFromString(metadata.endsWith('/>')?metadata:metadata+'</Metadata>','application/xml').documentElement;
  if(node.nodeName!=='Metadata'||!node.hasAttribute('kind'))throw new Error('Invalid history metadata.');
  if(node.getAttribute('kind')==='regular')return 'change';
 }
 const origin=creation.getAttribute('origin');
 if(origin==='empty')return 'create';
 if(origin==='resource'||origin==='import')return 'port';
 throw new Error('Unknown game creation state.');
}
async function readInputs(choice){
 const file=await choice.read();
 if(file.size>64*1024*1024)throw new Error('Game exceeds the 64 MiB reader limit.');
 const bytes=new Uint8Array(await file.arrayBuffer());
 const stamp=await digest(bytes);
 const agent=choice.data&&await optionalFolder(choice.data,'Agent');
 const references=agent?await collect(agent):await Promise.all((explorer.hostReferences||[]).map(async({key,path})=>
  referenceDocument(path,await readHostedFile(key,path))));
 references.sort((a,b)=>a.path<b.path?-1:a.path>b.path?1:0);
 const problem=explorer.repo&&!choice.data?'Open Explorer in Studio for live references and prompt simulation.':explorer.repo?await checkFormatter(state.root):'';
 let intent='change';
 if(choice.intent){
  try{intent=await choice.intent();}
  catch{intent='unknown';}
 }
 return {file,bytes,stamp,references,problem,intent};
}
function sameInputs(a,b){
 return a.intent===b.intent&&a.stamp===b.stamp&&a.problem===b.problem&&a.references.length===b.references.length&&
  a.references.every((doc,i)=>doc.path===b.references[i].path&&doc.text===b.references[i].text&&doc.size===b.references[i].size);
}
function invalidatePreview(message){
 const active=explorer.active;
 if(!active)return;
 active.stale=true;
 for(const [key,item] of explorer.pages)if(item.section==='request')explorer.pages.delete(key);
 pruneTabs();
 if(explorer.section==='request'&&!isCapturedPage())openPage('game.html');
 else renderTabs();
 updateAreas();
 $('sync-time').textContent='Out of date';
 notice(message+' Previous snapshot only. Prompt preview paused.',true);
}
function simulationProblem(project){
 if(project.label==='Demos')return 'Create a game from this demo to use Prompt.';
 if(project.intent==='unknown')return 'Could not read game creation details. Refresh to retry.';
 if(project.stale)return 'Refresh the project before simulating.';
 if(project.problem)return project.problem;
 if(!project.references.length)return 'Open the Game Studio repository to use Prompt and Reference.';
 if(!project.ref)return 'Missing Data/Agent/agent-reference.txt. Prompt preview paused.';
 return project.pathProblem;
}
function validateExample(mode,intent,task,files){
 if(mode==='project'&&intent!=='port'&&!task.trim())throw new Error('Enter a task to preview this request.');
 if(mode==='prompt'&&!task.trim()&&!files.length)throw new Error('Enter a prompt or attach an example.');
 const names=new Set();
 let total=0;
 for(const file of files){
  const name=file.name.toLowerCase();
  if(names.has(name))throw new Error('Duplicate attachment name: '+file.name);
  names.add(name);
  const bytes=file.size??(typeof file.text==='string'?sizeOf(file.text):0);
  total+=bytes;
  if(bytes>128*1024*1024||total>256*1024*1024)throw new Error('The attachments exceed Studio’s upload size limit.');
 }
 if(files.length>10002)throw new Error('Too many attachments.');
}
