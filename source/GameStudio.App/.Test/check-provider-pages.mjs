// One maintained command, independent of the caller's working directory.
import path from 'node:path';
import {spawnSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';

const directory=path.dirname(fileURLToPath(import.meta.url));
const checks=[
  ['--test',path.join(directory,'composer-target.test.cjs'),path.join(directory,'diff-response.test.cjs')],
  ['--experimental-websocket',path.join(directory,'collapsed-code-browser.mjs')],
  ['--experimental-websocket',path.join(directory,'resource-attachment.mjs')],
  ['--experimental-websocket',path.join(directory,'provider-page-browser.mjs'),...process.argv.slice(2)]
];
for(const args of checks){
  const result=spawnSync(process.execPath,args,{stdio:'inherit',windowsHide:true});
  if(result.error)throw result.error;
  if(result.status!==0)process.exit(result.status??1);
}
