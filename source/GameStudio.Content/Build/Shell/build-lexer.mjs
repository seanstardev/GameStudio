import fs from 'node:fs';
import {parse} from './vendor/acorn.js';
const source=fs.readFileSync(new URL('./vendor/module-lexer.js',import.meta.url),'utf8'),ast=parse(source,{ecmaVersion:'latest',sourceType:'module'});
let body=source;const exports=[];
for(const node of [...ast.body].reverse())if(node.type==='ExportNamedDeclaration'){
 if(node.declaration){body=body.slice(0,node.start)+body.slice(node.declaration.start);for(const d of node.declaration.declarations||[])exports.push(d.id.name);if(node.declaration.id)exports.push(node.declaration.id.name);}
 else {body=body.slice(0,node.start)+body.slice(node.end);for(const s of node.specifiers)exports.push(s.exported.name+':'+s.local.name);}
}
fs.writeFileSync(new URL('./lexer-factory.js',import.meta.url),'// Generated from pinned es-module-lexer. Regenerate with node studio/build-lexer.mjs.\nexport const lexerFactory='+JSON.stringify('function(){/*'+fs.readFileSync(new URL('./vendor/es-module-lexer.LICENSE',import.meta.url),'utf8')+'*/'+body+';return {'+exports.join(',')+'};}')+';\n');
console.log('Generated embedded lexer factory',body.length);
