import assert from 'node:assert/strict';
import {spawnSync} from 'node:child_process';
import {createHash} from 'node:crypto';
import {readFileSync} from 'node:fs';
import {test} from 'node:test';
import {fileURLToPath} from 'node:url';
import {formatDataSource} from '../../Library/data-format.mjs';
import {createRecordPlanner, describeRecords} from '../../Library/record-plan.mjs';
import {RecordError} from '../../Library/record-values.mjs';

const values = readFileSync(new URL('../../../GameStudio.Content/Build/Shell/storage-values.js', import.meta.url));
const storage = await import('data:text/javascript;base64,' + values.toString('base64'));
const plan = createRecordPlanner(storage);
const updatedAt = '1970-01-01T00:00:00.000Z';
const current = '{\r\n "door": 1.00\r\n}\r\n';
const revision = 'uid_seed:' + createHash('sha256').update(current).digest('hex');
const slot = JSON.stringify({
  format:storage.STORAGE_FORMAT, kind:'user', key:'map', revision:'old', updatedAt, payload:{door:1}
});
const cases = [];
function add(name, input, outcome = 'put') {
  cases.push({name, input:{key:'map', current:null, expectedRevision:null, ...input}, outcome});
}
const map = JSON.stringify({rooms:Array.from({length:400}, (_, i) => ({x:i, y:i%8, tag:'room '+i}))});
const samples = [
  'null','true','[]','{}','-0','{"x":1,"x":2,"10":"a","2":true,"01":1}',
  '{"x":[1e-7,0.0001,0.00001,1.20,-0,1e16,1e17,1e20,1e30,5e-324,90071992547409931234567890]}',
  String.raw`{"a":"\u0061 \u000B \u000f \\u000f \\ \" \n </script>","__proto__":"safe"}`,
  JSON.stringify({name:'\u96ea \u{1f600} \u00a0\u2028\u0085\ue000', a:'a'.repeat(580)}),
  JSON.stringify(Array.from({length:300}, (_, i) => [i, i%3])),
  JSON.stringify({a:Array(500).fill('x')}),
  JSON.stringify({castle:'\u96ea \u{1f600}',other:'\u2028\u00a0\ue000',items:Array(15).fill('a')}),
  map, '['.repeat(63)+'0'+']'.repeat(63), '['.repeat(64)+'0'+']'.repeat(64)
];
for (const [i, payload] of samples.entries()) {
  for (const kind of ['source','user','data']) {
    // Both FracturedJson implementations reject literal C1 control characters.
    const invalidSource = kind === 'source' && payload.includes('\u0085');
    add(kind + ' sample ' + i, {kind,payload}, invalidSource ? 'invalid' : 'put');
  }
}
add('source stays verbatim beyond formatter depth', {kind:'source', payload:'['.repeat(10000)+'0'+']'.repeat(10000)});
add('source cannot hide malformed deep input', {kind:'source', payload:'['.repeat(10000)}, 'invalid');
for (const kind of ['source','data','user']) {
  for (const payload of ['[1,]', '{"x":/*comment*/1}', '1 2','']) add(kind+' malformed '+payload,{kind,payload},'invalid');
}
for (const kind of ['data','user']) {
  for (const key of ['COM1','con','lpt0','../slot','a.b','','x'.repeat(65)])
    add(kind+' rejects key '+key,{kind,key,payload:'1'},'invalid');
  add(kind+' longest key',{kind,key:'x'.repeat(64),payload:'1'});
  add(kind+' nonfinite',{kind,payload:'1e999'},'invalid');
  add(kind+' depth',{kind,payload:'['.repeat(65)+'0'+']'.repeat(65)},'invalid');
  add(kind+' missing delete',{kind,delete:true},'unchanged');
  add(kind+' stale create',{kind,payload:'1',expectedRevision:'old'},'conflict');
  add(kind+' empty revision',{kind,payload:'1',expectedRevision:''},'invalid');
  add(kind+' output limit',{kind,payload:JSON.stringify('x'.repeat(2097150))},'invalid');
  add(kind+' raw limit',{kind,payload:JSON.stringify('x'.repeat(2097151))},'invalid');
}
const data = {kind:'data',current,expectedRevision:revision};
add('data no-op preserves original spelling', {...data,payload:'{"door":1}'},'unchanged');
add('data stale before no-op', {...data,payload:'{"door":1}',expectedRevision:'old'},'conflict');
add('data replacement preserves UID', {...data,payload:map});
add('data delete', {...data,delete:true},'delete');
add('data stale delete', {...data,delete:true,expectedRevision:null},'conflict');
const user = {key:'map',kind:'user',current:slot,expectedRevision:'old'};
for (const kind of ['user','data']) {
  for (const payload of ['"\\uD800"','"\\uDC00"','{"\\uD800":1}'])
    add(kind+' invalid Unicode '+payload,{kind,payload},'invalid');
  add(kind+' surrogate pair',{kind,payload:'"\\uD83D\\uDE00"'});
}
for (const field of ['format','kind','key','revision','updatedAt','payload','revi\\u0073ion']) {
  const damaged = '{"'+field+'":"other",'+slot.slice(1);
  add('duplicate stored '+field,{...user,current:damaged,payload:'42'},'invalid');
  add('delete duplicate stored '+field,{...user,current:damaged,delete:true},'invalid');
}
add('nested payload field names and escaped quotes',{...user,payload:'42',
  current:JSON.stringify({...JSON.parse(slot),payload:[{revision:'":{}\\'}]})});
add('same User value advances revision', {...user,payload:'{"door":1}'});
add('User delete', {...user,delete:true},'delete');
add('User stale delete', {...user,delete:true,expectedRevision:null},'conflict');
add('corrupt User slot', {...user,current:'{}',payload:'1'},'invalid');

const oldMap = '{"door":1}';
for (const [format,patch] of [
  ['V4A', '*** Begin Patch\n*** Update File: data/map.json\n@@\n-'+oldMap+'\n+'+map+'\n*** End Patch\n'],
  ['Aider', 'data/map.json\n<<<<<<< SEARCH\n'+oldMap+'\n=======\n'+map+'\n>>>>>>> REPLACE\n'],
  ['Aider Explicit','GAMESTUDIO_PATCH_FORMAT:aider-explicit\ndata/map.json\n<<<<<<< SEARCH\n'+
    JSON.stringify([oldMap])+'\n=======\n'+JSON.stringify([map])+'\n>>>>>>> REPLACE\n']
]) {
  add(format+' map edit', {kind:'data',current:oldMap+'\n',payload:map,patch});
}

const dll = process.env.GAME_ENGINE_TEST_DLL ??
  fileURLToPath(new URL('../bin/Release/net10.0/ProjectEngine.Tests.dll', import.meta.url));
const run = spawnSync('dotnet', [dll, '--record-oracle'], {
  input:cases.map(({input}) => JSON.stringify(input).replace(/[^\x00-\x7f]/g,
    c => '\\u' + c.charCodeAt(0).toString(16).padStart(4,'0'))).join('\n') + '\n',
  maxBuffer:32*1024*1024, encoding:'utf8', timeout:90000
});
assert.equal(run.status, 0, run.stderr || run.error?.message);
const expected = run.stdout.trim().split(/\r?\n/).map(line => JSON.parse(line));
assert.equal(expected.length, cases.length);
// Hash the exact pre-cutover results, including payload spelling, file bytes and revision.
const original = JSON.parse(readFileSync(new URL('./record-results.json',import.meta.url)));
assert.equal(original.length, cases.length);

function request(input) {
  return {
    ...input, operation:input.delete ? 'delete' : 'put', id:'testid', updatedAt,
    count:input.current === null ? 0 : 1, otherBytes:0,
    current:input.current === null ? null : {uid:'uid_seed',text:input.current}
  };
}
for (const [i, {name,input,outcome}] of cases.entries()) {
  test('record adapter and pre-cutover fixture / '+name, async () => {
    const native = expected[i];
    assert.equal(native.error ?? native.action ?? 'put',outcome,'native fixture expectation');
    let actual;
    try {
      if (input.kind === 'source' || input.patch) {
        actual = {text:formatDataSource(input.payload)};
        assert.equal(formatDataSource(actual.text),actual.text);
      } else {
        const {path,baseRevision,action,revision,text,payload} = await plan(request(input));
        assert.equal(path,input.kind+'/'+input.key+'.json');
        assert.equal(baseRevision,input.expectedRevision);
        actual = {action,revision,text,payload};
      }
    } catch (error) {
      if (!(error instanceof RecordError)) throw error;
      actual = error.code === 'conflict'
        ? {error:'conflict',revision:error.currentRevision} : {error:'invalid'};
    }
    assert.deepEqual(actual,native);
    assert.equal(createHash('sha256').update(JSON.stringify(native)).digest('hex'),original[i]);
  });
}

test('quota includes the new envelope once, and a full namespace allows replacement', async () => {
  const change = request({...user,payload:'true'});
  const result = await plan(change);
  const remaining = storage.MAX_PROJECT_BYTES - Buffer.byteLength(result.text);
  await plan({...change, count:256, otherBytes:remaining});
  await assert.rejects(plan({...change, otherBytes:remaining+1}), {code:'quota'});
  for (const kind of ['user','data'])
    await assert.rejects(plan({...change, kind, count:256, current:null, expectedRevision:null}), {code:'quota'});
});
test('a competing save invalidates a prepared revision', async () => {
  const change = request({...user,payload:'true'});
  const winner = await plan(change);
  await assert.rejects(plan({...change,current:{text:winner.text},id:'second'}),{code:'conflict',currentRevision:'testid'});
});

test('record inspection preserves source revisions, normalises payloads and checks submitted values', async () => {
  const rows = [{key:'map', uid:'uid_seed', text:current}];
  const [data] = await describeRecords(storage,{kind:'data',rows,submitted:'{"door":1}'});
  assert.equal(data.revision, revision);
  assert.equal(data.payload, '{"door":1}');
  assert.equal(data.size, Buffer.byteLength(JSON.stringify(JSON.parse(data.envelope),null,2)+'\n'));
  await assert.rejects(describeRecords(storage,{kind:'data',rows,submitted:'{"door":2}'}),{code:'payload-mismatch'});
  await assert.rejects(describeRecords(storage,{kind:'data',rows:Array(257).fill(rows[0])}),{code:'quota'});
});

test('User inspection rejects swapped slots, duplicate envelope fields and damaged values', async () => {
  const inspect = (key,text) => describeRecords(storage,{kind:'user',rows:[{key,text}]});
  const [row] = await inspect('map',slot);
  assert.equal(row.updated, 0);
  assert.equal(row.revision,'old');
  assert.equal(row.envelope,slot);
  await assert.rejects(inspect('other',slot),{code:'corrupt-record'});
  await assert.rejects(inspect('map','{"key":"map",'+slot.slice(1)),{code:'corrupt-record'});
  await assert.rejects(inspect('map',slot.replace('"door":1','"door":1e999')),{code:'corrupt-record'});
});
