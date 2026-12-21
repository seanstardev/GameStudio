import {spawnSync} from 'node:child_process';
import {createHash} from 'node:crypto';
import {fileURLToPath} from 'node:url';
import os from 'node:os';
import fs from 'node:fs';
import path from 'node:path';
import {gunzipSync} from 'node:zlib';

const png = Buffer.from([137,80,78,71,13,10,26,10]);
const maximum = 64 * 1024 * 1024;

function catalogFormat(text) {
  const header = JSON.parse(text);
  if (header?.format === 'gamestudio.single-file/v1') return header.format;
  if (!header || header.encoding !== 'gzip-base64/v1' || Object.keys(header).length !== 3 ||
      !Number.isSafeInteger(header.decodedBytes) || header.decodedBytes < 0 || header.decodedBytes > maximum ||
      typeof header.payload !== 'string')
    throw new Error('Invalid compressed demo catalog.');
  const compressed = Buffer.from(header.payload, 'base64');
  if (compressed.toString('base64') !== header.payload) throw new Error('Invalid compressed demo base64.');
  const bytes = gunzipSync(compressed, {maxOutputLength: Math.max(1,header.decodedBytes)});
  if (bytes.length !== header.decodedBytes) throw new Error('Invalid compressed demo catalog length.');
  return JSON.parse(new TextDecoder('utf-8',{fatal:true}).decode(bytes)).format;
}

// Current checkpoint archives and older published games are already playable and compressed.
// Only legacy editable checkpoints need a published copy for distribution.
export async function demoBytes(file) {
  if (!file.relative.endsWith('/game.html')) return file.bytes;
  const catalog = /id="gamestudio-bundle">([\s\S]*?)<\/script>/.exec(file.bytes.toString('utf8'));
  if (JSON.parse(catalog[1]).encoding === 'gzip-base64/v1') return file.bytes;
  const {runtimeModule} = await import('./publisher-runtime.mjs');
  const {createPublishingTools} = await import('./publishing-tools.mjs');
  const runtime = await import('data:text/javascript;base64,' + Buffer.from(runtimeModule).toString('base64'));
  const result = await createPublishingTools(runtime).publish(file.bytes);
  return Buffer.from(result.bytes);
}

function guard(target) {
  for (let current = path.resolve(target);; current = path.dirname(current)) {
    let stat;
    try { stat = fs.lstatSync(current); }
    catch (error) { if (error.code !== 'ENOENT') throw error; }
    if (stat?.isSymbolicLink())
      throw new Error('Demo export refuses linked paths: ' + target);
    if (current === path.dirname(current)) break;
  }
}

// Compile once per preparation in isolation from the solution's own Engine build.
let reader;
function releases(candidates) {
  if (!candidates.length) return [];
  if (!reader) {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), 'gs-release-reader-'));
    process.once('exit', () => fs.rmSync(temp, {recursive:true, force:true}));
    const source = fileURLToPath(new URL('./ReleaseDemos.cs', import.meta.url));
    const output = path.join(temp,'out');
    const build = spawnSync('dotnet',['build',source,'--artifacts-path',temp,'-c','Release','-o',output],
      {encoding:'utf8',windowsHide:true});
    if (build.status !== 0) throw build.error || new Error(build.stdout + build.stderr);
    reader = path.join(output,'ReleaseDemos.dll');
  }
  const result = spawnSync('dotnet',[reader],{input:JSON.stringify(candidates),encoding:'utf8',windowsHide:true,maxBuffer:8388608});
  if (result.status !== 0) throw result.error || new Error(result.stderr);
  return JSON.parse(result.stdout);
}

function directories(root) {
  guard(root);
  let entries;
  try { entries = fs.readdirSync(root,{withFileTypes:true}); }
  catch (error) { if (error.code === 'ENOENT') return []; throw error; }
  if (entries.length > 4096) throw new Error('Demo export exceeds its directory allowance.');
  if (entries.some(entry=>entry.isSymbolicLink())) throw new Error('Demo export refuses linked directories: '+root);
  return entries.filter(entry=>entry.isDirectory()).sort((a,b)=>a.name.localeCompare(b.name,'en'));
}

export function collectDemos(projects) {
  const names = new Set();
  const files = [];
  const candidates = [];
  for (const entry of directories(projects)) {
    const directory = path.resolve(projects,entry.name);
    const checkpoints = directories(path.join(directory,'checkpoint'));
    // Folder names are only a fast exclusion. Engine validates identity and selects by manifest number.
    if (checkpoints.some(item=>!/^\d+-checkpoint-(alpha|beta)-/.test(item.name))) candidates.push(directory);
  }
  return collectPairs(releases(candidates),names,files);
}

// The optional JS snapshot tool consumes the same inputs as GameStudio.Build.
// Only the checkpoint test fixtures above use the old reader.
export function collectDefaults(root) {
  return collectPairs(directories(root).map(entry=>({project:path.join(root,entry.name)})),new Set(),[]);
}

function collectPairs(pairs,names,files) {
  for (const {project,folder,game,snap} of pairs) {
    const directory = folder ? path.join(project,'checkpoint',folder) : project;
    const gameName = path.basename(project);
    if (gameName === '.' || gameName === '..' || /[\\/:\x00-\x1f]/.test(gameName)
        || names.has(gameName.toLowerCase())) throw new Error('Unsafe or colliding demo name: ' + gameName);
    names.add(gameName.toLowerCase());
    for (const name of ['game.html', 'snap.png']) {
      const absolute = path.join(directory, name);
      guard(absolute);
      const stat = fs.statSync(absolute);
      if (!stat.isFile() || stat.size === 0 || stat.size > maximum) throw new Error('Invalid demo payload: ' + absolute);
      const bytes = fs.readFileSync(absolute);
      if (bytes.length !== stat.size) throw new Error('Demo changed during export: ' + absolute);
      if (name === 'snap.png' && !bytes.subarray(0,8).equals(png)) throw new Error('Demo snap.png must be PNG: ' + absolute);
      if (name === 'game.html') {
        const text = new TextDecoder('utf-8', {fatal:true}).decode(bytes);
        const catalog = /<script type="application\/json" id="gamestudio-bundle">([\s\S]*?)<\/script>/.exec(text);
        if (!catalog || catalogFormat(catalog[1]) !== 'gamestudio.single-file/v1')
          throw new Error('Demo game.html must be a Studio game container: ' + absolute);
      }
      if (folder && createHash('sha256').update(bytes).digest('hex') !== (name==='game.html'?game:snap))
        throw new Error('Release checkpoint changed during export: '+absolute);
      files.push({relative:'Demo/' + gameName + '/' + name, absolute, bytes});
    }
  }
  return files;
}
