import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {spawnSync} from 'node:child_process';
import {runtimeModule} from '../../GameStudio.Content/Build/publisher-runtime.mjs';

const [builder,destination]=process.argv.slice(2);
const here=fileURLToPath(new URL('.',import.meta.url));
const tools=path.resolve(here,'../../GameStudio.Content/Build/publishing-tools.mjs');
fs.mkdirSync(destination,{recursive:true});
fs.writeFileSync(path.join(destination,'runtime.mjs'),runtimeModule);
const built=spawnSync(path.resolve(builder),['--bundle','--platform=browser','--format=iife',
  '--target=es2022','--charset=utf8','--legal-comments=inline'],{
  cwd:destination,windowsHide:true,maxBuffer:8*1024*1024,encoding:'utf8',
  input:`import * as runtime from './runtime.mjs';
import {createPublishingTools} from ${JSON.stringify(tools)};
`+fs.readFileSync(path.join(here,'service.js'),'utf8')
});
if(built.status!==0) throw built.error??Error(built.stderr);
if(/<\/script/i.test(built.stdout)) throw Error('Unsafe inline script');
fs.writeFileSync(path.join(destination,'bridge.html'),
  '<!doctype html><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="default-src \'none\'; script-src \'unsafe-inline\'; base-uri \'none\'"><script>'+built.stdout+'</script>');
