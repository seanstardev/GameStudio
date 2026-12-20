// Shared by trusted validation and the standalone loader; never reads the network.
export function planModules(entries,parseImports) {
 function invalid(message,path){const error=new Error(message);error.diffDiagnostic={code:'module-invalid',path,hunk:null};return error;}
 const texts=new Map(entries.map(e=>[e.path,e.lines.join('\n')])),plans=Object.create(null);
 const development=path=>/(?:^|\/)(?:tests|\.tests)\//.test(path)&&/\.(?:m?js)$/.test(path)&&parseImports(texts.get(path)||'')[0].some(item=>typeof item.n==='string'&&(/^(?:node:|assert$|fs$|path$|url$|vm$)/.test(item.n)));
 function resolve(specifier,from){
  if(typeof specifier!=='string'||!specifier||/[\\?#\x00-\x1f]/.test(specifier)||/^[a-z][a-z\d+.-]*:/i.test(specifier)||specifier.startsWith('//'))throw invalid('Only embedded project imports are allowed: '+from,from);
  const path=specifier.startsWith('.')?decodeURIComponent(new URL(specifier,'https://embedded.invalid/'+from).pathname.slice(1)):specifier;
  if(!texts.has(path)||development(path))throw invalid('Unresolved embedded import '+JSON.stringify(specifier)+' in '+from,from);
  const entry=entries.find(e=>e.path===path);if(!['text/javascript','application/javascript','application/json'].includes(entry.mediaType))throw invalid('Embedded resource is not a JavaScript/JSON module: '+path,from);
  return path;
 }
 for(const entry of entries){
  const path=entry.path;if(path==='host/bridge.js'||development(path)||!['text/javascript','application/javascript','application/json'].includes(entry.mediaType)||path==='project-manifest.json')continue;
  const source=texts.get(path);
  if(entry.mediaType==='application/json'){plans[path]={source,type:'application/json'};continue;}
  const edits=[];
  for(const item of parseImports(source)[0]){
   if(item.d===-2)continue;
   if(item.n!==undefined){const target='scg:/'+resolve(item.n,path);edits.push({s:item.s,e:item.e,text:item.d>=0?JSON.stringify(target):target});}
   else if(item.d>=0)edits.push({s:item.ss,e:item.d,text:'window.gameStudioProject.importRelative.bind(null,'+JSON.stringify(path)+')'});
  }
  let output=source;for(const edit of edits.sort((a,b)=>b.s-a.s))output=output.slice(0,edit.s)+edit.text+output.slice(edit.e);
  plans[path]={source:output,type:'text/javascript'};
 }
 return {plans};
}
