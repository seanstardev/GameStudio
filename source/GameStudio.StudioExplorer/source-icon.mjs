// Icons describe declared formats. Never infer a language from the document contents.
const sourceIcons=new Map([
 ['js',['text/javascript','javascript-icon']],
 ['mjs',['text/javascript','javascript-icon']],
 ['html',['text/html','code']],
 ['css',['text/css','stylesheet-icon']],
 ['json',['application/json','json-icon']],
 ['md',['text/markdown','book']],
 ['txt',['text/plain','text-file']],
 ['svg',['image/svg+xml','landscape']]
]);
function sourceFormatForPath(path){
 const extension=/\.([^.\/]+)$/.exec(path)?.[1].toLowerCase();
 return sourceIcons.get(extension);
}
// Fault logs supply a path without the original project manifest.
export function faultPathIcon(path){
 return sourceFormatForPath(path)?.[1]??'text-file';
}
export function sourceIcon(path,mediaType,manifestType){
 const match=sourceFormatForPath(path);
 if(!match||match[0]!==mediaType||mediaType!==manifestType)return 'source-braces';
 return match[1];
}

const fenceFormats=new Map([
 ['js','JavaScript'],['mjs','JavaScript'],['html','HTML'],['css','CSS'],
 ['json','JSON'],['svg','SVG'],['md','Markdown'],['txt','Text']
]);
// Project packets use text fences for verbatim files and JSON arrays for explicit lines.
export function fenceFormat(tag,doc){
 const language=tag.toLowerCase();
 if(doc){
  const extension=doc.path.split('.').pop().toLowerCase();
  const known=sourceIcons.get(extension)?.[0]===doc.mediaType&&
   doc.icon!=='source-braces';
  const explicit=language==='json';
  const name=known?fenceFormats.get(extension):'Text';
  return {markdown:known&&extension==='md'&&!explicit,label:name+(explicit?' · JSON array':''),icon:known?doc.icon:'file',
   language:explicit?'json':known&&extension!=='md'&&extension!=='txt'?extension:'text'};
 }
 const key=language==='javascript'?'js':language==='markdown'?'md':language;
 return {label:fenceFormats.get(key)||tag,icon:sourceIcons.get(key)?.[1]||'source-braces',language};
}
