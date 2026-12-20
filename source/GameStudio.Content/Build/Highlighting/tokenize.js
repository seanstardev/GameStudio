// No renderer or HTML output. Return ordered UTF-16 offsets into the original text.
const languages=new Map([
 ['js','javascript'],['mjs','javascript'],['javascript','javascript'],
 ['css','css'],['json','json'],['html','markup'],['svg','svg'],['xml','xml'],
 ['ts','typescript'],['typescript','typescript'],['cs','csharp'],['csharp','csharp'],
 ['py','python'],['python','python']
]);
const styles=new Map([
 ['keyword',1],['tag',1],['boolean',1],['null',1],['atrule',1],['selector',1],
 ['string',2],['template-string',2],['attr-value',2],['regex',2],['url',2],
 ['unit',3],['number',3],['hexcode',3],['comment',4],['doctype',4],['prolog',4],
 ['attr-name',5],['property',5],['interpolation',0],['punctuation',0]
]);
function tokenize(text,language){
 const name=languages.get(language.toLowerCase());
 if(!name)return new Uint32Array();
 const runs=[];
 let offset=0;
 function visit(token,style){
  if(typeof token==='string'){
   const start=offset;
   offset+=token.length;
   if(!text.startsWith(token,start))throw new Error('Source mismatch');
   if(style&&offset>start&&token.trim())runs.push(start,offset,style);
  }else if(Array.isArray(token)){
   for(const child of token)visit(child,style);
  }else{
   visit(token.content,styles.get(token.type)??style);
  }
 }
 visit(Prism.tokenize(text,Prism.languages[name]),0);
 if(offset!==text.length)throw new Error('Incomplete source');
 return Uint32Array.from(runs);
}
self.onmessage=({data})=>{
 const results=data.map(({text,language})=>{
  try{return tokenize(text,language);}
  catch{return new Uint32Array();}
 });
 self.postMessage(results,results.map(result=>result.buffer));
};
