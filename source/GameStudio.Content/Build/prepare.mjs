import {syncStarter,syncReview} from './content-artwork.mjs';
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import {fileURLToPath} from 'node:url';
import {spawnSync} from 'node:child_process';
import {collectDefaults as collectDemos,demoBytes} from './demo-export.mjs';

const build = path.dirname(fileURLToPath(import.meta.url));
const root = path.dirname(build);
const data = path.join(root, 'Data');
const generatedBase = path.join(build, 'Generated');
const args = process.argv.slice(2);
if (args.length && (args.length!==2 || args[0]!=='--snapshot')) throw new Error('Usage: prepare.mjs [--snapshot <generated directory>]');
const generated = args.length ? path.resolve(args[1]) : path.join(generatedBase,crypto.randomUUID());
const snapshotRelative = path.relative(generatedBase,generated);
if (!snapshotRelative || snapshotRelative.startsWith('..') || path.isAbsolute(snapshotRelative)) throw new Error('Snapshots must remain inside Build/Generated.');
const index = path.join(data, 'index.html');
const result = spawnSync(process.execPath, [path.join(build, 'Shell/build.mjs'), '--output', index], {stdio:'inherit'});
if (result.error) throw result.error;
if (result.status !== 0) throw new Error('Studio HTML generation failed; refusing to embed stale content.');

syncStarter(data);
syncReview(build);

const files = [];
const directories = [];
const seen = new Set();
function inventory(directory) {
  if (fs.lstatSync(directory).isSymbolicLink()) throw new Error('Data must not contain links.');
  for (const entry of fs.readdirSync(directory, {withFileTypes:true}).sort((a,b)=>a.name.localeCompare(b.name,'en'))) {
    const absolute = path.join(directory, entry.name);
    const relative = path.relative(data, absolute).split(path.sep).join('/');
    if (relative.length > 240 || relative.includes(':') || relative.includes('\\') || seen.has(relative.toLowerCase())) throw new Error('Unsafe or colliding Data path: ' + relative);
    seen.add(relative.toLowerCase());
    if (seen.size > 20000) throw new Error('Data exceeds its bounded file/directory inventory allowance.');
    if (entry.isSymbolicLink()) throw new Error('Data must not contain links.');
    if (entry.isDirectory()) { directories.push(relative); inventory(absolute); }
    else if (entry.isFile()) {
      const bytes = fs.readFileSync(absolute);
      if (bytes.length > 64*1024*1024 || files.length >= 4096) throw new Error('Data exceeds its packaging allowance.');
      files.push({relative, absolute, bytes, hash:crypto.createHash('sha256').update(bytes).digest('hex')});
    } else throw new Error('Data contains an unsupported entry.');
  }
}
inventory(data);
if (seen.has('demo')) throw new Error('Data/Demo is reserved for generated demo payloads; publish demos through Game Studio Authoring.');
const demos = collectDemos(path.join(root, 'Defaults', 'Demos'));
if (demos.length) directories.push('Demo');
for (const file of demos) {
  const directory = file.relative.slice(0, file.relative.lastIndexOf('/'));
  if (!directories.includes(directory)) directories.push(directory);
  if (file.relative.length > 240 || seen.has(file.relative.toLowerCase())) throw new Error('Unsafe or colliding demo payload path.');
  seen.add(file.relative.toLowerCase());
  const bytes = await demoBytes(file);
  const sourceHash = crypto.createHash('sha256').update(file.bytes).digest('hex');
  files.push({...file,bytes,sourceHash,hash:crypto.createHash('sha256').update(bytes).digest('hex')});
}
if (files.length > 4096 || seen.size + directories.length > 20000) throw new Error('Content exceeds its packaging inventory allowance.');
for (const required of ['index.html','Agent/Prompt/project-prompt.txt','Agent/Prompt/resource-prompt.txt','Agent/Prompt/create-game-prompt.txt','Agent/Prompt/port-game-prompt.txt','Agent/agent-reference.txt','Agent/Patch/v4a.txt','Agent/Patch/aider.txt','Agent/Patch/aider-common.txt','Agent/Patch/aider-explicit.txt','Template/game-template.html']) {
  if (!files.some(file=>file.relative===required && file.bytes.length)) throw new Error('Missing required authored content: '+required);
}
if (files.reduce((sum,file)=>sum+file.bytes.length,0)>256*1024*1024) throw new Error('Data exceeds its 256 MiB package allowance.');
if (fs.existsSync(generated)) throw new Error('Each build must own a new immutable content snapshot.');
fs.mkdirSync(generated,{recursive:true});
const xml = text => text.replaceAll('&','&amp;').replaceAll('"','&quot;').replaceAll('<','&lt;').replaceAll('>','&gt;');
const manifest = ['<Content version="1">',...directories.map(directory=>`  <Directory path="${xml(directory)}" />`)];
for (const [i,file] of files.entries()) {
  if (crypto.createHash('sha256').update(fs.readFileSync(file.absolute)).digest('hex')!==(file.sourceHash??file.hash)) throw new Error('Data changed during packaging; rebuild.');
  fs.writeFileSync(path.join(generated,i+'.bin'),file.bytes);
  manifest.push(`  <File path="${xml(file.relative)}" resource="GameStudio.Content.Payload.${i}" sha256="${file.hash}" />`);
}
manifest.push('</Content>');
const manifestText=manifest.join('\n')+'\n';
if (Buffer.byteLength(manifestText,'utf8')>2*1024*1024) throw new Error('The Data manifest exceeds its deployment reader limit.');
fs.writeFileSync(path.join(generated,'manifest.xml'),manifestText);
const currentDemos = collectDemos(path.join(root, 'Defaults', 'Demos'));
if (currentDemos.length !== demos.length || currentDemos.some((file,i)=>file.absolute !== demos[i].absolute || file.relative !== demos[i].relative
    || !file.bytes.equals(demos[i].bytes))) throw new Error('Supplied demos changed during packaging; rebuild.');
console.log(`Embedded content snapshot: ${files.length} files, ${files.reduce((sum,file)=>sum+file.bytes.length,0)} bytes; ${demos.filter(file=>file.relative.endsWith('/game.html')).length} demos. Other Workspace content excluded.`);
