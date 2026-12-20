import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {createHash} from 'node:crypto';
import {runtimeModule} from '../publisher-runtime.mjs';

const here=path.dirname(fileURLToPath(import.meta.url));
export const modules={};
modules['storage-values.js']=fs.readFileSync(path.join(here,'storage-values.js'),'utf8');
// The offline editor uses the production library. Keep the same relative
// imports in Node and in the generated blob module graph.
for (const name of ['module-validation.js','module-plan.js',
    'vendor/acorn.js','vendor/module-lexer.js']) modules[name]=fs.readFileSync(path.join(here,name),'utf8');
for (const name of ['game-reader.mjs','game-publisher.mjs','game-html.mjs','record-values.mjs',
    'request-composer.mjs','project-source.mjs','data-format.mjs','record-plan.mjs','user-record.mjs','vendor/fracturedjsonjs-5.1.0.mjs','vendor/pako-deflate-3.0.3.mjs']) {
  modules['GameStudio.Engine/Library/'+name]=fs.readFileSync(path.resolve(here,'../../../GameStudio.Engine/Library',name),'utf8');
}
modules['publishing-tools.mjs']=fs.readFileSync(path.join(here,'../publishing-tools.mjs'),'utf8').replaceAll("from './Shell/", "from './");
modules['publisher-assets.js']=runtimeModule;
modules['licenses']=['vendor/acorn.LICENSE','vendor/es-module-lexer.LICENSE',
  '../../../GameStudio.Engine/ThirdParty/pako-LICENSE.txt','../../../GameStudio.Engine/ThirdParty/FracturedJsonJs-LICENSE.txt'].map(name=>fs.readFileSync(path.resolve(here,name),'utf8')).join('\n');

const deflate=modules['GameStudio.Engine/Library/vendor/pako-deflate-3.0.3.mjs'];
if(createHash('sha256').update(deflate.replaceAll('\r\n','\n')).digest('hex')!=='e266e30a723e83b8ffe5b1c750fa32d6004449d178de438e95c55f677765ff3d')
 throw new Error('Unexpected Pako compressor. Check the publisher parity tests.');
export const loadModules=`const urls=new Map();async function moduleUrl(p){if(urls.has(p))return urls.get(p);let source=sources[p];if(typeof source!=='string')throw new Error('Missing shell module '+p);for(const link of [...source.matchAll(/^(?:[ \\t]*(?:import|export(?=\\s*[{*]))\\s*[^\\n;]*?\\s+from\\s*)(['"])([^'"]+)\\1/gm)]){const target=new URL(link[2],'https://shell.invalid/'+p).pathname.slice(1);source=source.replace(link[0],link[0].replace(link[1]+link[2]+link[1],JSON.stringify(await moduleUrl(target))));}const url=URL.createObjectURL(new Blob([source],{type:'text/javascript'}));urls.set(p,url);return url;}`;
