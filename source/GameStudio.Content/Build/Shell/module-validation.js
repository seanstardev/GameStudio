import {parse as parseScript} from './vendor/acorn.js';
import {parse as parseImports} from './vendor/module-lexer.js';
import {planModules} from './module-plan.js';

function invalid(message,path,location={}){const error=new Error(message);error.diffDiagnostic={code:'module-invalid',path,block:null,...location};return error;}
const checked=new Map();let checkedBytes=0;
export function validateProjectModules(bundle, reuse=true){
 for(const e of bundle.entries){
  const source=e.lines.join('\n');
  if(e.mediaType==='application/json'){try{JSON.parse(source);}catch{throw invalid('Invalid JSON document: '+e.path,e.path);}}
  if(['text/javascript','application/javascript'].includes(e.mediaType)){
   const cacheKey=e.path.length+':'+e.path+source;
   if(reuse && checked.has(cacheKey))continue;
   let ast;
   try{ast=parseScript(source,{ecmaVersion:'latest',sourceType:e.path==='host/bridge.js'?'script':'module'});}
   catch(error){throw invalid(e.path+': JavaScript syntax error at '+error.loc?.line+':'+((error.loc?.column??0)+1)+' — '+error.message,e.path,{sourceLine:error.loc?.line,column:(error.loc?.column??0)+1});}
   // Known literal fetches are diagnosed here; standalone CSP also blocks computed network access.
   for(const node of nodes(ast)){
    if(node.type==='CallExpression'&&node.callee.type==='Identifier'&&node.callee.name==='fetch'&&node.arguments[0]?.type==='Literal'&&/^https?:|^\/\//i.test(node.arguments[0].value))throw invalid(e.path+': external runtime fetch is forbidden. Embed the resource.',e.path);
   }
   if(!reuse)continue;
   checked.set(cacheKey,true);checkedBytes+=cacheKey.length;while(checkedBytes>4194304){const first=checked.keys().next().value;checked.delete(first);checkedBytes-=first.length;}
  }
  if(['text/html','text/css','image/svg+xml'].includes(e.mediaType)){
   if(/(?:\b(?:src|href)\s*=\s*["']\s*(?:https?:)?\/\/|\burl\(\s*["']?(?:https?:)?\/\/|@import\s*["'](?:https?:)?\/\/)/i.test(source))throw invalid(e.path+': external runtime asset reference is forbidden. Embed the asset.',e.path);
  }
 }
 return planModules(bundle.entries,parseImports);
}
// Long valid expression chains can exceed the browser call stack during a recursive walk.
function* nodes(root) {
  const pending = [root];
  while (pending.length) {
    const node = pending.pop();
    yield node;
    for (const value of Object.values(node)) {
      if (Array.isArray(value)) {
        for (const item of value) {
          if (item?.type) pending.push(item);
        }
      } else if (value?.type) pending.push(value);
    }
  }
}
