import {gunzipSync} from 'node:zlib';
import {serializeCatalog} from '../../Library/game-reader.mjs';
import assert from 'node:assert/strict';
import {test} from 'node:test';
import {spawnSync} from 'node:child_process';
import {createHash} from 'node:crypto';
import fs from 'node:fs';
import {fileURLToPath} from 'node:url';
import {catalogOf, fixture, runtime, starter, tools} from './publisher-fixtures.mjs';
import {createPublishingTools} from '../../../GameStudio.Content/Build/publishing-tools.mjs';

const {publish, inspect, plan} = tools;
const digest = bytes => createHash('sha256').update(bytes).digest('hex');
const dll = process.env.GAME_ENGINE_TEST_DLL ??
  fileURLToPath(new URL('../bin/Release/net10.0/ProjectEngine.Tests.dll', import.meta.url));
function oracle(images, mode = '--publisher-oracle') {
  const run = spawnSync('dotnet', [dll, mode], {
    input:images.map(bytes => Buffer.from(bytes).toString('base64')).join('\n') + '\n',
    encoding:'utf8', timeout:120000, maxBuffer:64 * 1024 * 1024
  });
  assert.equal(run.status, 0, run.stderr || run.error?.message);
  const lines = run.stdout.trim().split(/\r?\n/);
  assert.equal(lines.length, images.length);
  return lines;
}

const mapGame = await fixture((root,set) => {
  root.projectName = 'Doors \u{1f600}';
  set('data/map.json','{\r\n "door": 1\r\n}\r\n','application/json');
  set('data/remove.json','true','application/json');
  set('data/keep.json','[  1.200, -0 ]\r\n','application/json');
  set('host/favicon.svg','<svg title="\u96ea & #"></svg>','image/svg+xml');
  set('AGENTS.md','Instructions','text/plain');
  set('host/extra.js','export const danger = "</script>";');
  set('tests/check.js','import fs from "node:fs";');
  set('host/imports.js','export * from "./extra.js"; export const later = () => import("./extra.js");');
});
const textOf = (root,path) => root.entries.find(entry => entry.path === path)?.lines.join('\n');
const withoutEnvelope = bytes => Buffer.from(bytes).toString().replace(
  /(<script type="application\/json" id="gamestudio-bundle">)[\s\S]*?(\n<\/script>)/,'$1$2');

test('Studio and index builds agree on the wrapper, loader and every catalog field', async () => {
  const images = [starter, mapGame, ...['template','virtual-village'].map(name =>
    fs.readFileSync(new URL('../Fixtures/Games/'+name+'.html',import.meta.url)))];
  const originals = images.map(digest);
  const native = oracle(images);
  const results = [];
  for (const [i,input] of images.entries()) {
    assert.doesNotMatch(native[i], /^(invalid|rejected:)/);
    const reference = Buffer.from(native[i],'base64');
    const result = await publish(input);
    assert.equal(withoutEnvelope(result.bytes),withoutEnvelope(reference));
    const catalog = await catalogOf(result.bytes);
    assert.deepEqual(catalog,await catalogOf(reference));
    assert(!Object.hasOwn(catalog,'projectName'));
    assert(!Object.hasOwn(JSON.parse(textOf(catalog,'project-manifest.json')),'project'));
    assert(!Object.hasOwn(result.report,'projectName'));
    assert.equal(result.report.hash,digest(result.bytes));
    assert.equal(digest(input),originals[i]);
    assert.match(Buffer.from(result.bytes).toString(), /"encoding":"gzip-base64\/v1"/);
    results.push(result);
  }
  const reports = oracle(results.map(r => r.bytes),'--reader-oracle').map(line => JSON.parse(line));
  assert.deepEqual(results.map(r => r.report),reports);
});

test('the Studio bridge returns the exact index package without browser compression', async t => {
  const original = globalThis.CompressionStream;
  t.after(() => { globalThis.CompressionStream = original; });
  globalThis.CompressionStream = undefined;
  const changed = Buffer.from(mapGame.toString().replace('Instructions', 'InstructionX'));
  const hashes = new Set();
  for (const image of [starter, mapGame, changed]) {
    const expected = await publish(image);
    const reply = await tools.processDocument('publish', image.toString());
    const body = reply.slice(130);
    assert.equal(reply.slice(0,130), digest(image) + '\n' + digest(expected.bytes) + '\n');
    assert.ok(Buffer.from(body).equals(expected.bytes));
    hashes.add(digest(expected.bytes));
  }
  assert.equal(hashes.size, 3);
});

async function edits() {
  const report = await inspect(mapGame);
  const record = (key,operation,payload) => plan({
    kind:'data', key, operation, payload, count:report.data.length, id:'new',
    expectedRevision:report.data.find(d => d.key === key)?.revision ?? null,
    current:null
  });
  const catalog = await catalogOf(mapGame);
  const changes = [await record('add','put','{"new":true}')];
  for (const key of ['map','remove']) {
    const path = 'data/'+key+'.json';
    const {uid} = report.inventory.find(e => e.path === path);
    changes.push(await plan({
      kind:'data',key, operation:key === 'map' ? 'put' : 'delete',payload:'{"door":2}',
      current:{uid,text:textOf(catalog,path)}, count:report.data.length,
      expectedRevision:report.data.find(d => d.key === key).revision
    }));
  }
  return {gameUid:report.gameUid, hash:report.hash, changes};
}

test('only committed Data changes reach a portable copy, including create, edit and delete', async () => {
  const data = await edits();
  data.privateMetadata = 'never-include-this';
  const result = await publish(mapGame,data);
  const root = await catalogOf(result.bytes);
  assert.equal(root.gameUid,data.gameUid);
  assert.equal(textOf(root,'data/map.json'),'{"door":2}\n');
  assert.equal(textOf(root,'data/add.json'),'{"new":true}\n');
  assert.equal(textOf(root,'data/remove.json'),undefined);
  assert.equal(textOf(root,'data/keep.json'),'[  1.200, -0 ]\r\n');
  assert.equal(root.entries[0].path,'AGENTS.md');
  assert.ok(!JSON.stringify(root).includes(data.privateMetadata));
  assert.deepEqual(JSON.parse(oracle([result.bytes],'--reader-oracle')[0]),result.report);
  assert.deepEqual(await publish(result.bytes),result);
  await assert.rejects(publish(result.bytes,data),{code:'wrong-base'});
});

test('snapshot and isolation across asynchronous work', async () => {
  const input = Buffer.from(mapGame);
  const data = await edits();
  const pending = publish(input,data);
  data.changes.length = 0;
  input.fill(0);
  assert.equal(textOf(await catalogOf((await pending).bytes),'data/map.json'),'{"door":2}\n');
});

test('stale, duplicate, private, protected and tampered changes fail closed', async () => {
  const data = await edits();
  const [,edit] = data.changes;
  for (const change of [
    {path:'user/score.json'}, {path:'host/bridge.js'}, {path:'data/../host/main.js'},
    {uid:'uid_replacement'}, {baseRevision:'stale'}, {revision:'wrong'}, {text:'{"door":3}'}
  ]) await assert.rejects(publish(mapGame,{...data,changes:[{...edit,...change}]}));
  await assert.rejects(publish(mapGame,{...data,gameUid:'uid_other'}),{code:'wrong-base'});
  await assert.rejects(publish(mapGame,{...data,changes:[edit,edit]}),{code:'invalid-data'});
  await assert.rejects(publish(await fixture((_,set) => set('user/save.json','{}','application/json'))),
    {code:'private-record'});
});

test('unknown API rejected, known prior release upgraded, missing compatible module installed', async () => {
  const path = 'host/mode.js';
  const changed = await fixture((_,set) => set(path,'// locally changed'));
  assert.equal(oracle([changed])[0],'invalid');
  await assert.rejects(publish(changed),{code:'unknown-api-module',path});
  const gameApi = structuredClone(runtime.gameApi);
  gameApi[path].previous.push(digest('// locally changed'));
  const upgraded = await createPublishingTools({...runtime,gameApi}).publish(changed);
  assert.equal(textOf(await catalogOf(upgraded.bytes),path),gameApi[path].text);
  const missing = await fixture(root => root.entries = root.entries.filter(e => e.path !== 'host/game-startup.js'));
  const repaired = await publish(missing);
  assert.deepEqual(await catalogOf(repaired.bytes),await catalogOf(Buffer.from(oracle([missing])[0],'base64')));
  assert.throws(() => createPublishingTools({...runtime,loader:'</SCRIPT>'}));
});

test('reject syntax, invalid JSON, external assets and unresolved or forbidden imports without executing', async () => {
  const invalid = [
    ['host/bad.js','const a = ;'],
    ['host/bad.js','import "./missing.js"'],
    ['host/bad.js','import("./theme.css")'],
    ['host/bad.js','import "https://example.invalid/module.js"'],
    ['host/bad.js','fetch("https://example.invalid")'],
    ['host/theme.css','body{background:url(//example.invalid/a)}','text/css'],
    ['host/a.json','[1,]','application/json']
  ];
  const images = await Promise.all(invalid.map(args => fixture((_,set) => set(...args))));
  assert.deepEqual(oracle(images),invalid.map(([path]) => 'rejected:'+path));
  for (const [index,bytes] of images.entries()) {
    await assert.rejects(publish(bytes),{code:'module-invalid',path:invalid[index][0]});
  }
  const inert = await fixture((_,set) => set('host/main.js','throw new Error("must never execute")'));
  await publish(inert);
});

test('multi-megabyte input survives compression blocks, wrapping and reopening', async () => {
  const lines = Array.from({length:24000}, (_,i) => digest('fixture '+i) + ' \u96ea </script>\r\n').join('');
  const large = await fixture((_,set) => set('notes.txt',lines,'text/plain'));
  const {bytes,report} = await publish(large);
  assert.ok(bytes.length > 500000);
  assert.equal(textOf(await catalogOf(bytes),'notes.txt'),lines);
  assert.deepEqual(JSON.parse(oracle([bytes],'--reader-oracle')[0]),report);
});

test('a duplicate UID introduced by an otherwise valid Data addition fails verification', async () => {
  const data = await edits();
  const create = data.changes[0];
  create.uid = data.gameUid;
  create.revision = create.uid + ':' + digest(create.text);
  await assert.rejects(publish(mapGame,data),{code:'invalid-uid'});
});

test('the publisher rejects invalid source before generating a new loader', async () => {
  const damaged = Buffer.from(mapGame.toString().replace('data-gs-executable="bridge"', 'data-missing="bridge"'));
  await assert.rejects(publish(damaged),{code:'invalid-bridge'});
});

test('Host reading and repeated compressed publication preserve exact extension numbers', async () => {
  const tokens = '[9007199254740993,-0,1.2000,1e400,{"deep":[1.23e-50,-9007199254740995]}]';
  const source = await fixture((root,set,byPath) => {
    root.extra = 'rawNumbers';
    byPath('host/main.js').nested = {literal:'9007199254740993',counter:'rawNumbers'};
  });
  let bytes = Buffer.from(source.toString().replaceAll('"rawNumbers"',tokens));
  for (let i = 0; i < 2; i++) {
    const {catalog} = await tools.open(bytes);
    const json = serializeCatalog(catalog);
    assert.equal(json.split(tokens).length,3);
    assert.equal(await tools.readDocument('read',Buffer.from(bytes).toString()),digest(bytes)+'|'+json);
    ({bytes} = await publish(bytes));
    const envelope = JSON.parse(Buffer.from(bytes).toString().split('id="gamestudio-bundle">')[1].split('</script>')[0]);
    const raw = gunzipSync(Buffer.from(envelope.payload,'base64')).toString();
    assert.equal(raw.split(tokens).length,3);
    assert.ok(raw.includes('"literal":"9007199254740993"'));
  }
});

function checkDataTail(catalog) {
  const paths = catalog.entries.map(entry => entry.path);
  const data = paths.filter(path => path.startsWith('data/')).sort();
  assert.ok(data.length > 0);
  assert.deepEqual(paths.slice(-data.length),data);
  const manifest = JSON.parse(textOf(catalog,'project-manifest.json'));
  assert.deepEqual(Object.keys(manifest.files),['game.html',...paths]);
}

test('Data follows all other entries without changing published document identity', async () => {
  const original = await catalogOf(mapGame);
  const published = await publish(mapGame);
  const catalog = await catalogOf(published.bytes);
  checkDataTail(catalog);
  assert.equal(catalog.gameUid,original.gameUid);
  for (const entry of original.entries.filter(entry => entry.path.startsWith('data/')))
    assert.deepEqual(catalog.entries.find(item => item.path === entry.path),entry);
  assert.deepEqual((await publish(published.bytes)).bytes,published.bytes);
  checkDataTail(await catalogOf((await publish(mapGame,await edits())).bytes));
});

test('Studio publishes a verified delta, survives eviction and refuses stale input', async () => {
  const {writeDocument} = createPublishingTools(runtime);
  const request = (json,change=null,base=null) => JSON.stringify({change,base})+'\n'+json;
  const write = async input => {
    const [id,key,image,mode,json,...lines] = (await writeDocument(input)).split('\n');
    const html = lines.join('\n');
    assert.equal(digest(input),id);
    assert.equal(digest(json),key);
    assert.equal(digest(html),image);
    const reopened = (await tools.open(Buffer.from(html))).catalog;
    assert.equal(serializeCatalog(reopened),json);
    checkDataTail(reopened);
    return {key,mode,json,html};
  };
  const original = serializeCatalog((await tools.open(mapGame)).catalog);
  const initial = await write(request(original));
  const [add,edit,remove] = (await edits()).changes;
  const delta = await write(request('',edit,initial.key));
  assert.equal(delta.mode,'delta');
  assert.equal(delta.html,(await write(request(delta.json))).html);
  assert.equal(await writeDocument(request('',edit,initial.key)),'miss');
  const restored = await write(request(initial.json,edit,initial.key));
  assert.equal(restored.mode,'full');
  assert.equal(restored.html,delta.html);
  await assert.rejects(writeDocument(request('',edit,delta.key)),{code:'conflict'});
  await assert.rejects(writeDocument(request(original,edit,'wrong')),{code:'wrong-base'});
  const added = await write(request('',add,delta.key));
  assert.equal(added.mode,'full');
  const removed = await write(request('',{...remove,uid:JSON.parse(added.json).entries.find(e=>e.path===remove.path).uid},added.key));
  assert.equal(removed.mode,'full');
  const published = (await publish(mapGame,await edits())).bytes;
  assert.equal(removed.json,serializeCatalog((await tools.open(published)).catalog));
  assert.equal(removed.html,(await write(request(removed.json))).html);
  assert.match(removed.html,/id="gamestudio-bundle">\n\{\n/);
  assert.match(Buffer.from(published).toString(),/"encoding":"gzip-base64\/v1"/);
});

test('Studio validates imports even when it reuses unchanged syntax', async () => {
  const main = {path:'a.js',mediaType:'text/javascript',lines:["import './b.js';"]};
  const dep = {path:'b.js',mediaType:'text/javascript',lines:['export default 1;']};
  const validate = entries => tools.processDocument('validate', JSON.stringify({entries,reuse:true}));
  const reply = await validate([main,dep]);
  assert.equal(JSON.parse(reply.split('\n')[2])[0].source, "import 'scg:/b.js';");
  assert.match(await validate([main]), /^diagnostic\|.*Unresolved embedded import/);
  assert.match(await validate([{...main,lines:['','const x=;']}]), /^diagnostic\|.*"sourceLine":2,"column":9/);
});

test('Studio formats changed Data through the shared formatter and binds the exact response', async () => {
  const input = '{ "x": -0, "x": 1e-10 }';
  const expected = '{"x":-0,"x":1e-10}\n';
  assert.equal(await tools.processDocument('format',input), [digest(input),digest(expected),expected].join('\n'));
  assert.equal(await tools.processDocument('format','{bad'), 'invalid');
});
