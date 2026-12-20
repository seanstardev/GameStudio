import {createHash} from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import assert from 'node:assert/strict';
import {test} from 'node:test';
import {gzipSync} from 'node:zlib';
import {collectDemos,demoBytes} from './demo-export.mjs';

const game = Buffer.from('<script type="application/json" id="gamestudio-bundle">{"format":"gamestudio.single-file/v1"}</script>');
const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jN1sAAAAASUVORK5CYII=', 'base64');

test('legacy readable demo is published without changing the source or recompressing an archive',async()=>{
  const bytes=fs.readFileSync(new URL('../Data/Template/game-template.html',import.meta.url));
  const original=Buffer.from(bytes);
  const file={relative:'Demo/Legacy/game.html',bytes};
  const output=await demoBytes(file);
  assert.match(output.toString(),/id="gamestudio-bundle">\{"encoding":"gzip-base64\/v1"/);
  assert.deepEqual(bytes,original);
  assert.equal(await demoBytes({...file,bytes:output}),output);
});

test('compressed demo exports exact original bytes and rejects invalid compressed catalogs', () => fixture((area,projects) => {
  const source=add(projects,'Compressed');
  const raw=Buffer.from('{"format":"gamestudio.single-file/v1"}');
  const envelope={encoding:'gzip-base64/v1',decodedBytes:raw.length,payload:gzipSync(raw).toString('base64')};
  const html=value=>Buffer.from('<script type="application/json" id="gamestudio-bundle">'+JSON.stringify(value)+'</script>');
  const compressed=html(envelope);
  fs.writeFileSync(path.join(source,'game.html'),compressed);seal(source);
  assert.deepEqual(collectDemos(projects)[0].bytes,compressed);
  for(const invalid of [{...envelope,encoding:'gzip-base64/v2'},{...envelope,decodedBytes:67108865},
    {...envelope,decodedBytes:1},{...envelope,payload:'bad base64!'},{...envelope,payload:envelope.payload+'\n'}]){
    fs.writeFileSync(path.join(source,'game.html'),html(invalid));seal(source);
    assert.throws(()=>collectDemos(projects));
  }
}));

function fixture(run) {
  const area = fs.mkdtempSync(path.join(os.tmpdir(), 'gs-demo-export-'));
  try { run(area, path.join(area, 'games')); }
  finally { fs.rmSync(area, {recursive:true, force:true}); }
}

const hash = bytes=>createHash('sha256').update(bytes).digest('hex');
function seal(directory) {
  const [,number,tag,name]=/^(\d+)-checkpoint-(\w+)-(.+)$/.exec(path.basename(directory));
  const stamp='2026-12-18T10:00:00.0000000+00:00';
  const files=['game.html','snap.png','state/base.html'].map(file=>{
    const data=fs.readFileSync(path.join(directory,file));
    return `<File path="${file}" bytes="${data.length}" sha256="${hash(data)}" />`;
  });
  const xml=`<Checkpoint version="2" number="${number}" highWater="${number}" gameName="${name}" tag="${tag}" createdAt="${stamp}" modifiedAt="${stamp}" stateHash="${hash(game)}"><Description>Demo</Description><Receipts /><Files>${files.join('')}</Files></Checkpoint>`;
  fs.writeFileSync(path.join(directory,'checkpoint.xml'),xml.replace('>',` integrity="${hash(xml)}">`));
}

function add(projects, name, number=1, tag='release', html=game) {
  const directory = path.join(projects,name,'checkpoint',`${number}-checkpoint-${tag}-${name}`);
  fs.mkdirSync(path.join(directory,'state'), {recursive:true});
  fs.writeFileSync(path.join(directory,'game.html'), html);
  fs.writeFileSync(path.join(directory,'state/base.html'),game);
  fs.writeFileSync(path.join(directory,'snap.png'),png);
  seal(directory);
  return directory;
}

test('Release export verifies the stored archive and keeps its exact bytes and matching snap',()=>fixture((area,projects)=>{
  const folder=add(projects,'Archived');
  const raw=Buffer.from('{"format":"gamestudio.single-file/v1"}');
  const envelope={encoding:'gzip-base64/v1',decodedBytes:raw.length,payload:gzipSync(raw).toString('base64')};
  const stored=Buffer.from('<!-- gamestudio:archive/v1 -->\n'+game.toString().replace(raw.toString(),JSON.stringify(envelope)));
  for(const file of ['game.html','state/base.html'])fs.writeFileSync(path.join(folder,file),stored);
  seal(folder);
  assert.deepEqual(collectDemos(projects).map(file=>file.bytes),[stored,png]);
  fs.appendFileSync(path.join(folder,'state/base.html'),'tampered');
  assert.throws(()=>collectDemos(projects),/integrity/i);
}));

test('only the highest numbered Release ships, never newer working files or Alpha and Beta',()=>fixture((area,projects)=>{
  add(projects,'One',11,'alpha');
  add(projects,'Two',1,'beta');
  fs.writeFileSync(path.join(projects,'One','game.html'),'PRIVATE');
  assert.deepEqual(collectDemos(projects),[]);
  add(projects,'One',2);
  const latest=Buffer.concat([game,Buffer.from('<!-- latest -->')]);
  const folder=add(projects,'One',10,'release',latest);
  assert.deepEqual(collectDemos(projects)[0].bytes,latest);
  fs.appendFileSync(path.join(folder,'game.html'),'damage');
  assert.throws(()=>collectDemos(projects),/integrity/i);
}));

test('dynamic catalogue exports exact allowed bytes only, never other project state or shape placeholders', () => fixture((area, projects) => {
  add(projects,'One');
  const source = path.join(projects,'One');
  for (const file of ['state/applied/private.xml','state/redo/private.xml','state/pending/private.xml',
    'state/base.html','studio/studio-state.xml','studio/prompts.xml',
    'user/private.json','source/project.txt','snapshot/old.png']) {
    const target = path.join(source,file);
    fs.mkdirSync(path.dirname(target),{recursive:true});
    fs.writeFileSync(target,'PRIVATE');
  }
  add(path.join(area,'demos'),'Square');
  fs.mkdirSync(path.join(projects,'Not a game'));
  assert.deepEqual(collectDemos(projects).map(file=>file.relative), ['Demo/One/game.html','Demo/One/snap.png']);
  const second=add(projects,'New game with spaces');
  const files = collectDemos(projects);
  assert.equal(files.length,4);
  for (const file of files) assert.deepEqual(file.bytes, file.relative.endsWith('.png') ? png : game);
  fs.rmSync(path.join(projects,'One'),{recursive:true});
  assert.equal(collectDemos(projects).length,2);
  assert.deepEqual(fs.readFileSync(path.join(second,'game.html')),game);
}));

test('missing authoring projects produces an empty catalogue', () => fixture((area, projects) => assert.deepEqual(collectDemos(projects),[])));
test('missing promised preview fails even with a live snap',()=>fixture((area,projects)=>{
  const folder=add(projects,'One');
  fs.unlinkSync(path.join(folder,'snap.png'));
  fs.writeFileSync(path.join(projects,'One','snap.png'),png);
  assert.throws(()=>collectDemos(projects),/missing/i);
}));
test('invalid PNG and non-container HTML refuse packaging', () => fixture((area, projects) => {
  const source=add(projects,'One');fs.writeFileSync(path.join(source,'snap.png'),'PRIVATE');seal(source);assert.throws(()=>collectDemos(projects),/PNG/);
  fs.writeFileSync(path.join(source,'snap.png'),png);fs.writeFileSync(path.join(source,'game.html'),'<html>not a Studio game</html>');seal(source);
  assert.throws(()=>collectDemos(projects),/container/);
}));
test('links into payload files and project directories are rejected', () => fixture((area, projects) => {
  const source=add(projects,'One');const outside=add(area,'Outside');
  fs.symlinkSync(outside,path.join(projects,'Linked'),'junction');assert.throws(()=>collectDemos(projects),/linked/);
  fs.unlinkSync(path.join(projects,'Linked'));
  fs.unlinkSync(path.join(source,'snap.png'));
  fs.symlinkSync(path.join(outside,'snap.png'),path.join(source,'snap.png'),'file');
  assert.throws(()=>collectDemos(projects));
}));

test('linked project roots, including dangling links, cannot masquerade as missing projects', () => fixture((area, projects) => {
  const outside=path.join(area,'Outside');fs.mkdirSync(outside);
  fs.symlinkSync(outside,projects,'junction');assert.throws(()=>collectDemos(projects),/linked/);
  fs.rmdirSync(outside);assert.throws(()=>collectDemos(projects));
}));

test('invalid UTF-8 and a directory masquerading as snap.png are rejected', () => fixture((area, projects) => {
  const source=add(projects,'One');fs.writeFileSync(path.join(source,'game.html'),Buffer.from([0xff,0xfe,0xff]));
  assert.throws(()=>collectDemos(projects));fs.writeFileSync(path.join(source,'game.html'),game);
  fs.unlinkSync(path.join(source,'snap.png'));fs.mkdirSync(path.join(source,'snap.png'));
  assert.throws(()=>collectDemos(projects));
}));
