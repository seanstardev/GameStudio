import {readFileSync} from 'node:fs';
import {createHash} from 'node:crypto';

const read=path=>readFileSync(new URL(path,import.meta.url),'utf8').replaceAll('\r\n','\n');
const prism=read('vendor/prism.min.js');
if(createHash('sha256').update(prism).digest('hex')!=='fb2cea7f69c70f4d1578b53da1eab9b0b00728e2f7d5d3c357becf895f4e8a64'){
 throw new Error('Unexpected Prism bundle. Check Highlighting/README.md before updating.');
}
export const workerSource=[
 '/*! PrismJS 1.30.0\n'+read('vendor/prism.LICENSE')+'\n*/',
 'self.Prism={disableWorkerMessageHandler:true};',
 prism,read('tokenize.js')
].join('\n');
