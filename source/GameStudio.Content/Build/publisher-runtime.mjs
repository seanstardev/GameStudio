// Trusted build inputs only. The browser module produced here needs no file access.
import fs from 'node:fs';
import {fileURLToPath} from 'node:url';
import gameApi from './game-api.mjs';

const runtime = new URL('../../GameStudio.Engine/Container/Runtime/', import.meta.url);
const decoder = fs.readFileSync(new URL('catalog-codec.js', runtime), 'utf8');
const template = fs.readFileSync(new URL('loader.js', runtime), 'utf8');
const paths = [...Object.keys(gameApi), 'project-manifest.json', 'host/bridge.js'].sort();

for (const marker of ['/* protected-paths */', '/* catalog-decoder */']) {
  if (template.split(marker).length !== 2) throw new Error('Invalid loader marker: ' + marker);
}
const loader = template.replace('/* protected-paths */', () => JSON.stringify(paths))
  .replace('/* catalog-decoder */', () => decoder);
if (/<\/script/i.test(loader)) throw new Error('Unsafe script terminator in the game loader.');

export const runtimeModule = decoder + '\nexport {decodeCatalog};\n'
  + 'export const loader = ' + JSON.stringify(loader) + ';\n'
  + 'export const gameApi = ' + JSON.stringify(gameApi) + ';\n';

if (process.argv[1] === fileURLToPath(import.meta.url))
  fs.writeFileSync(process.argv[2], runtimeModule);
