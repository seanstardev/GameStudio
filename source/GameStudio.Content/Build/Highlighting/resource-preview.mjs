import {readFileSync} from 'node:fs';
import {workerSource} from './worker-source.mjs';
import {writeChanged} from '../write-changed.mjs';

const page=readFileSync(new URL('./resource-preview.html',import.meta.url),'utf8').replaceAll('\r\n','\n');
const worker=JSON.stringify(workerSource).replaceAll('<','\\u003c');
writeChanged(process.argv[2],page.replace('/* worker */',()=>worker));
