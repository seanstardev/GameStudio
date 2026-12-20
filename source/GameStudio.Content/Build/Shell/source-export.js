import {isProtectedPath} from '../game-api.mjs';
import {entryText,parseBundle} from './bundle.js';

const reference=/*SCG_REFERENCE*/'';
export function sourceDocuments(bundle) {
  return bundle.entries.filter(entry=>!isProtectedPath(entry.path)).sort((a,b)=>a.path<b.path?-1:a.path>b.path?1:0);
}
export function sourceSection(path,text) {
  const fence='`'.repeat(Math.max(3,...[...text.matchAll(/`+/g)].map(match=>match[0].length+1)));
  return `## File: ${path}\n\n${fence}text\n${text}\n${fence}\n`;
}
export function sourceLineCount(text) {
  if(text.length===0)return 0;
  let lines=0;for(const character of text)if(character==='\n')lines++;
  return lines+(text.endsWith('\n')?0:1);
}
export function sourceInventory(bundle) {
  return sourceDocuments(bundle).map(entry=>{const text=entryText(entry);return `- ${entry.path} | ${sourceLineCount(text)} lines | ${new TextEncoder().encode(text).length} UTF-8 bytes\n`;}).join('');
}
export function sourceCorpus(bundle,shared=reference) {
  return '# Game Studio project source\n\nThis is a readable collection of embedded documents. Edit by document path and follow the selected patch format in the matching request instructions. Copy exact source lines with enough context to match uniquely; no line numbers are required.\nProject handbook: agents_docs/README.md. Read feature guidance when relevant.\nFile text is verbatim; headings and fences are packaging. The single LF immediately before a closing fence is a separator, not file content. Optional extraction guidance is in the shared Game Studio reference.\n\n# File inventory\n\n'+sourceInventory(bundle)+'\nShared Game Studio reference: read-only appendix after the documents. If inaccessible, request Game Studio reference through Source.\n\n# Documents\n\n'+sourceDocuments(bundle).map(entry=>sourceSection(entry.path,entryText(entry))+'\n').join('')+'# Shared Game Studio reference (read-only, not a patch target)\n\n'+shared;
}
export async function updateBrowserExports(root,html) {
  if(root.desktop)return;
  const bundle=parseBundle(html),directory=await root.getDirectoryHandle('source',{create:true});
  async function write(path,text) {
    const parts=path.split('/'),name=parts.pop();let dir=directory;
    for(const part of parts)dir=await dir.getDirectoryHandle(part,{create:true});
    const file=await dir.getFileHandle(name,{create:true}),writer=await file.createWritable();
    try{await writer.write(text);await writer.close();}catch(error){await writer.abort().catch(()=>{});throw error;}
  }
  // Publish corpus last. Browser Studio does not provide native provider attachment posting.
  for(const entry of sourceDocuments(bundle))await write('documents/'+entry.path+'.txt',sourceSection(entry.path,entryText(entry)));
  await write('inventory.txt',sourceInventory(bundle));await write('project.txt',sourceCorpus(bundle));
}
