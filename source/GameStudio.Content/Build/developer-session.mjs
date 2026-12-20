import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';

const build = path.dirname(fileURLToPath(import.meta.url));
const app = path.resolve(build,'../../GameStudio.App');
const [operation, output] = process.argv.slice(2);
if (operation==='build' && output) {
    const normal = path.resolve(output);
    // Do not redirect isolated test/check output to the real developer Workspace.
    if (path.dirname(path.dirname(normal))!==path.join(app,'bin')) process.exit(0);
    const session = path.join(path.resolve(output),'session');
    let valid = false;
    try {
      const selected=fs.readFileSync(session,'utf8').replace(/^\uFEFF/,'').trim();
      valid=path.isAbsolute(selected) && (process.platform!=='win32' || path.parse(selected).root.length>=3)
        && !/[\r\n\0]/.test(selected) && fs.statSync(selected).isDirectory();
    } catch {}
    if (!valid) fs.writeFileSync(session,path.dirname(build)+'\n');
} else throw new Error('Usage: developer-session.mjs build <output>');
