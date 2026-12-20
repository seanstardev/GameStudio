import {writeChanged} from './write-changed.mjs';
import {packageStorage} from './package-storage.mjs';
import fs from 'node:fs';
import {fileURLToPath} from 'node:url';

// Build the JavaScript payload from the same module sources tested by the Host.
const modules = JSON.parse(fs.readFileSync(new URL('./game-api.json', import.meta.url)));
for (const module of Object.values(modules)) {
  module.text = fs.readFileSync(new URL('./Shell/' + module.source, import.meta.url), 'utf8').replaceAll('\r\n', '\n');
}
const storage = modules['host/storage.js'];
storage.text = packageStorage(storage.text);
if (process.argv[1] === fileURLToPath(import.meta.url)) {
  writeChanged(process.argv[2], JSON.stringify(modules));
}
const protectedPaths = new Set([...Object.keys(modules), 'project-manifest.json', 'host/bridge.js']);
export const isProtectedPath = path => protectedPaths.has(path.toLowerCase());
export default modules;
