import assert from 'node:assert/strict';
import {spawnSync} from 'node:child_process';
import fs from 'node:fs';
import {test} from 'node:test';
import {fileURLToPath} from 'node:url';
import {gzipSync} from 'node:zlib';
import {createGameReader, GameReadError} from '../../Library/game-reader.mjs';

// Import only repository-owned support modules. Fixture scripts remain inert strings.
async function trustedModule(path, exports = '') {
  const text = fs.readFileSync(new URL(path, import.meta.url), 'utf8') + exports;
  return import('data:text/javascript;base64,' + Buffer.from(text).toString('base64'));
}
const codec = await trustedModule('../../Container/Runtime/catalog-codec.js', '\nexport {decodeCatalog};');
const storage = await trustedModule('../../../GameStudio.Content/Build/Shell/storage-values.js');
const inspect = createGameReader({...codec, ...storage});

function image(change = () => {}, encode = text => text, executable = 'throw "never run";') {
  const entries = [];
  function add(path, text, mediaType = 'application/json') {
    entries.push({path, uid:'uid_' + entries.length, mediaType, lines:text.split('\n')});
  }
  add('host/bridge.js', 'throw "never run";', 'text/javascript');
  add('host/shell.html', '<canvas>', 'text/html');
  add('host/theme.css', '', 'text/css');
  add('host/utilities.css', '', 'text/css');
  add('host/main.js', '/* snow 雪 \u{1f600} */\r\n', 'text/javascript');
  add('data/world.json', '{"door": 1.0}\n');
  add('data/alpha.json', 'null');
  add('project-manifest.json', '');
  const root = {format:'gamestudio.single-file/v1', gameUid:'uid_test', projectName:'Test', entries};
  const files = Object.fromEntries(entries.map(({path, uid}) => [path, {uid}]));
  files['game.html'] = {uid:root.gameUid};
  change(root, files);
  entries.find(entry => entry.path === 'project-manifest.json').lines = [JSON.stringify({files})];
  const catalog = encode(JSON.stringify(root));
  return Buffer.from('<script type="application/json" id="gamestudio-bundle">' + catalog +
    '</script><script data-gs-executable="bridge">\n' + executable + '\n</script>');
}

function compressed(text, change = () => {}) {
  const bytes = Buffer.from(text);
  const gzip = gzipSync(bytes);
  const header = {encoding:'gzip-base64/v1', decodedBytes:bytes.length};
  change(header, gzip);
  return JSON.stringify({...header, payload:gzip.toString('base64')});
}

const cases = [];
function add(name, bytes, error) {
  cases.push({name, bytes, error});
}
for (const name of ['template', 'virtual-village', 'willowmere']) {
  const path = new URL('../Fixtures/Games/' + name + '.html', import.meta.url);
  add(name, fs.readFileSync(path), name === 'willowmere' ? 'data' : undefined);
}
add('raw', image());
for (const [key,value] of Object.entries({gameUid:'"uid_other"',format:'"invalid"',entries:'[]',projectName:'"other"'})) {
  add('duplicate '+key,image(undefined,t=>'{"'+key+'":'+value+','+t.slice(1)),'open');
}
add('duplicate name last',image(undefined,t=>t.slice(0,-1)+',"projectName":"other"}'),'open');
add('escaped duplicate',image(undefined,t=>'{"game\\u0055id":"uid_other",'+t.slice(1)),'open');
for (const field of ['path','uid']) {
  const duplicate=t=>t.replace('"'+field+'":','"'+field+'":"other","'+field+'":');
  add('duplicate entry '+field,image(undefined,duplicate),'open');
  add('compressed duplicate '+field,image(undefined,t=>compressed(duplicate(t))),'open');
}
for (const escape of ['\\uD800','\\uDC00','\\uD83D\\uDE00']) {
  const bad = escape.length === 6;
  add('name '+escape,image(undefined,t=>t.replace('"Test"','"'+escape+'"')),bad?'open':undefined);
  add('source '+escape,image(undefined,t=>t.replace('snow',escape)),bad?'open':undefined);
  add('data '+escape,image(r=>r.entries[5].lines=['"'+escape+'"']),bad?'data':undefined);
}
add('duplicate length',image(undefined,t=>'{"decodedBytes":0,'+compressed(t).slice(1)),'open');
add('decimal length',image(undefined,t=>compressed(t).replace(/"decodedBytes":\d+/,n=>n+'.0')),'open');
add('gzip', image(undefined, compressed));
add('BOM', Buffer.concat([Buffer.from([239,187,191]), image()]));
add('CRLF', Buffer.from(image().toString().replaceAll('\n', '\r\n')));
add('bad UTF8', Buffer.concat([Buffer.from([255]), image()]), 'open');
add('no catalog', Buffer.from('plain'), 'open');
add('bridge mismatch', image(undefined, undefined, 'different'), 'open');
add('duplicate UID', image(r => r.entries[0].uid = r.gameUid), 'open');
add('duplicate path', image(r => r.entries[0].path = r.entries[1].path), 'open');
add('missing entry', image((r,f) => {r.entries.splice(1,1); delete f['host/shell.html'];}), 'open');
add('invalid line', image(r => r.entries[0].lines = [null]), 'open');
add('manifest mismatch', image((r,f) => f['game.html'].uid = 'uid_wrong'), 'open');
add('extra mapping', image((r,f) => f.extra = {uid:'uid_x'}), 'open');
for (const path of ['../x','a//b','a\\b','x:y','state/a','resources/x','studio/a','data/aux.json','data/Upper.json']) {
  add(path, image((r,f) => {
    f[path] = f['data/world.json'];
    delete f['data/world.json'];
    r.entries[5].path = path;
  }), path.startsWith('data/') ? 'data' : 'open');
}
for (const value of ['[', '1e999', '['.repeat(66) + '0' + ']'.repeat(66)]) {
  add('bad data ' + value.slice(0,5), image(r => r.entries[5].lines = [value]), 'data');
}
add('wrong media type', image(r => r.entries[5].mediaType = 'text/plain'), 'data');
add('CRC', image(undefined, text => compressed(text, (_,gz) => gz[gz.length-8] ^= 1)), 'open');
for (const decodedBytes of [1, 67108865, -1]) {
  add('size ' + decodedBytes, image(undefined, text => compressed(text, h => h.decodedBytes = decodedBytes)), 'open');
}

for (const count of [256, 257]) {
  add('records ' + count, image((root, files) => {
    for (let i = 2; i < count; i++) {
      const path = 'data/key-' + i + '.json';
      const uid = 'uid_key_' + i;
      root.entries.push({uid, path, mediaType:'application/json', lines:['true']});
      files[path] = {uid};
    }
  }, compressed), count > 256 ? 'data' : undefined);
}
for (const size of [2097152, 2097153]) {
  add('record bytes ' + size,
    image(r => r.entries[5].lines = [JSON.stringify('a'.repeat(size - 2))], compressed),
    size > 2097152 ? 'data' : undefined);
}
add('bad base64', image(undefined, () => JSON.stringify({
  encoding:'gzip-base64/v1', decodedBytes:1, payload:'%%'
})), 'open');
add('wrong format', image(r => r.format = 'future'), 'open');
add('invalid game UID', image((r,f) => r.gameUid = f['game.html'].uid = 'invalid'), 'open');

const oracle = process.env.GAME_ENGINE_TEST_DLL ??
  fileURLToPath(new URL('../bin/Release/net10.0/ProjectEngine.Tests.dll', import.meta.url));
const native = spawnSync('dotnet', [oracle, '--reader-oracle'], {
  input:cases.map(item => item.bytes.toString('base64')).join('\n') + '\n',
  encoding:'utf8', maxBuffer:32 * 1024 * 1024, timeout:90000
});
assert.equal(native.status, 0, native.error?.message ?? native.stderr);
const expected = native.stdout.trim().split(/\r?\n/).map(line => JSON.parse(line));
assert.equal(expected.length, cases.length);

for (const [i, {name, bytes, error}] of cases.entries()) {
  test('native comparison / ' + name, async () => {
    assert.equal(expected[i].error, error, 'native fixture expectation');
    let actual;
    try {
      actual = await inspect(bytes);
    } catch (failure) {
      if (!(failure instanceof GameReadError)) throw failure;
      actual = {error:failure.stage};
    }
    assert.deepEqual(actual, expected[i]);
  });
}

test('inspection captures bytes before yielding', async () => {
  const input = image();
  const result = inspect(input);
  input.fill(0);
  assert.deepEqual(await result, await inspect(image()));
});
