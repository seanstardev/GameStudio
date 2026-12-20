import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {createGameLoader} from '../../../artifacts/App/check/portable-engine-audit/baseline/studio/game-loader.js';

const here=path.dirname(fileURLToPath(import.meta.url));
const destination=path.join(here,'../Container/Runtime');
fs.mkdirSync(destination,{recursive:true});
fs.writeFileSync(path.join(destination,'loader.js'),createGameLoader());
