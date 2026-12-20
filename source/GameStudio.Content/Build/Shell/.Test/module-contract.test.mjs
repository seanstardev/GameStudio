import assert from 'node:assert/strict';
import fs from 'node:fs';
import {test} from 'node:test';
import {parseBundle,serializeBundle,entryText} from '../bundle.js';
import {validateProjectModules} from '../module-validation.js';
import {applySearchReplace} from '../search-replace.js';
const template=()=>parseBundle(fs.readFileSync(new URL('../../../Data/Template/game-template.html',import.meta.url),'utf8'));
const add=(b,path,text,mediaType='text/javascript')=>b.entries.push({uid:'uid_test_'+b.entries.length,path,mediaType,lines:text.split('\n')});
test('ordinary imports, multiline imports, re-exports and expression imports resolve only to embedded modules',()=>{
 const b=template();add(b,'lib/a.js',`import {\n x\n} from './b.js';\nimport './effect.js';\nexport {x} from './b.js';\nexport const load=()=>import('./b.js');\nexport const chosen=p=>import(p);`);add(b,'lib/b.js','export const x=1;');add(b,'lib/effect.js','globalThis.effect=true;');
 const {plans}=validateProjectModules(b);assert.match(plans['lib/a.js'].source,/scg:\/lib\/b.js/);assert.match(plans['lib/a.js'].source,/importRelative/);assert.equal(entryText(b.entries.find(e=>e.path==='lib/a.js')).includes('scg:/'),false);
});
test('module graph supports cycles while undefined and external imports fail before serialization',()=>{
 const b=template();add(b,'lib/a.js',"import {b} from './b.js';export const a=()=>b;");add(b,'lib/b.js',"import {a} from './a.js';export const b=()=>a;");assert.doesNotThrow(()=>serializeBundle(b));
 b.entries.find(e=>e.path==='lib/b.js').lines=["import 'https://example.invalid/dependency.js';"];assert.throws(()=>serializeBundle(b),/Only embedded/);
 b.entries.find(e=>e.path==='lib/b.js').lines=["import './missing.js';"];assert.throws(()=>serializeBundle(b),e=>e.diffDiagnostic?.code==='module-invalid'&&e.diffDiagnostic.path==='lib/b.js'&&/Unresolved embedded import/.test(e.message));
});
test('syntax errors and remote asset references reject atomically; namespaces and embedded libraries remain valid',()=>{
 const b=template();add(b,'asset.svg','<svg xmlns="http://www.w3.org/2000/svg"></svg>','image/svg+xml');assert.doesNotThrow(()=>serializeBundle(b));
 add(b,'bad.css','body{background:url(https://example.invalid/asset.png)}','text/css');assert.throws(()=>serializeBundle(b),/external runtime asset/);
 const clean=template(),original=JSON.stringify(clean),entry=clean.entries.find(e=>e.path==='host/main.js');
 const line=entry.lines[0];const patch='host/main.js\n<<<<<<< SEARCH\n'+line+'\n=======\nconst broken = ;\n>>>>>>> REPLACE\n';assert.throws(()=>applySearchReplace(clean,patch),/syntax error/);assert.equal(JSON.stringify(clean),original);
});
test('standalone HTML includes offline enforcement without including parser/compiler dependencies in project source',()=>{
 const html=serializeBundle(template());assert.match(html,/connect-src 'none'/);assert.match(html,/img-src data: blob:/);assert.ok(!html.includes('node_modules'));assert.ok(!html.includes('acorn.js'));
});
