import {createGameOpener, openCatalog, openImage, readEntries, serializeCatalog} from './game-reader.mjs';
import {dataRevision, hash, readPayload, serialize} from './record-values.mjs';
import {encodeGame} from './game-html.mjs';

const utf8 = new TextEncoder();
const manifestPath = 'project-manifest.json';
const bridgePath = 'host/bridge.js';

export class PublishError extends Error {
  constructor(code, path = null, cause) {
    super(path ? code + ': ' + path : code, {cause});
    this.code = code;
    this.path = path;
    this.location = cause?.diffDiagnostic ?? null;
  }
}

function rank(path) {
  if (path === 'AGENTS.md') return 0;
  if (path === 'agents_docs/README.md') return 1;
  if (path.startsWith('agents_docs/')) return 2;
  // Keep frequently edited Data at the end to keep the preceding source stable.
  if (path.startsWith('data/')) return 5;
  return path === manifestPath ? 3 : 4;
}

function refreshManifest(catalog, loader) {
  delete catalog.projectName;
  const {gameUid, entries, format} = catalog;
  entries.sort((a, b) => rank(a.path) - rank(b.path) ||
    (a.path < b.path ? -1 : a.path > b.path ? 1 : 0));
  const files = Object.create(null);
  files['game.html'] = {uid:gameUid, path:'game.html', storage:'container'};
  for (const {uid, path, mediaType} of entries) files[path] = {uid, path, mediaType, storage:'embedded'};
  const manifest = {
    format, container:{path:'game.html', uid:gameUid}, files
  };
  entries.find(e => e.path === manifestPath).lines = serialize(manifest, true).split('\n');
  entries.find(e => e.path === bridgePath).lines = loader.split('\n');
}

// Preserve the native compatibility boundary. Incomplete generations require a
// separate port. Recognised releases may only replace their own known modules.
async function installApi(entries, api) {
  const byPath = new Map(entries.map(entry => [entry.path, entry]));
  if (!byPath.has('host/data-document.js') ||
      api.filter(([path]) => byPath.has(path)).length < api.length - 1) return;
  for (const [path, {text, previous}] of api) {
    let entry = byPath.get(path);
    if (entry) {
      const original = entry.lines.join('\n');
      if (original === text) continue;
      if (!previous.includes(await hash(utf8.encode(original))))
        throw new PublishError('unknown-api-module', path);
    } else {
      const name = path.slice(path.lastIndexOf('/') + 1, -3).replaceAll('-', '_');
      entry = {path, uid:'uid_api_' + name, mediaType:'text/javascript'};
      entries.push(entry);
    }
    entry.lines = text.split('\n');
  }
}

// Consume one committed delta per changed document, relative to the original
// opened file. Do not merge arbitrary entries or copy Host metadata into it.
export async function applyData(catalog, report, data, storage) {
  if (data === null) return;
  if (data.gameUid !== report.gameUid || data.hash !== report.hash)
    throw new PublishError('wrong-base');
  if (!Array.isArray(data.changes) || data.changes.length > 512)
    throw new PublishError('invalid-data');
  const revisions = new Map(report.data.map(({key,revision}) => [storage.validateKey('data',key), revision]));
  const entries = new Map(catalog.entries.map(entry => [entry.path, entry]));
  const seen = new Set();
  for (const change of data.changes) {
    const path = change?.path;
    if (typeof path !== 'string' || !path.startsWith('data/') || !path.endsWith('.json') || seen.has(path))
      throw new PublishError('invalid-data');
    seen.add(path);
    try {
      if (storage.validateKey('data', path.slice(5,-5)) !== path) throw new Error();
    } catch {
      throw new PublishError('invalid-document', path);
    }
    const original = entries.get(path);
    if ((revisions.get(path) ?? null) !== change.baseRevision) throw new PublishError('conflict', path);
    if (change.action === 'delete' && original && change.revision === null) {
      entries.delete(path);
      continue;
    }
    if (change.action !== 'put' || (original && original.uid !== change.uid))
      throw new PublishError('invalid-data', path);
    const {uid, text, revision} = change;
    try {
      readPayload(text, storage);
      if (dataRevision(uid, await hash(utf8.encode(text))) !== revision) throw new Error();
    } catch {
      throw new PublishError('invalid-document', path);
    }
    const entry = original ?? {uid, path, mediaType:'application/json'};
    entry.lines = text.split('\n');
    entries.set(path, entry);
  }
  if ([...entries.keys()].filter(path => path.startsWith('data/')).length > 256)
    throw new PublishError('too-many-records');
  catalog.entries = [...entries.values()];
}

async function prepareCatalog(catalog, api, loader) {
  await installApi(catalog.entries, api);
  refreshManifest(catalog, loader);
  return readEntries(catalog);
}

export function createGamePublisher({decodeCatalog, storage, validateProjectModules, loader, gameApi}) {
  const open = createGameOpener({...storage, decodeCatalog});
  if (typeof validateProjectModules !== 'function' || typeof loader !== 'string' ||
      !loader || /<\/script/i.test(loader) || !Object.hasOwn(gameApi, 'host/data-document.js'))
    throw new TypeError('Invalid Host publication assets.');
  const api = Object.entries(structuredClone(gameApi));

  return async function publish(input, committed = null) {
    const data = structuredClone(committed);
    const {catalog, report} = await open(input);
    await applyData(catalog, report, data, storage);
    const entries = await prepareCatalog(catalog, api, loader);
    for (const path of entries.keys()) {
      if (/^user\/[^/]+\.json(?:\.bak)?$/i.test(path)) throw new PublishError('private-record', path);
    }
    try {
      validateProjectModules(catalog);
    } catch (error) {
      throw new PublishError('module-invalid', error.diffDiagnostic?.path, error);
    }
    const json = serializeCatalog(catalog);
    const bytes = await encodeGame(json, loader, entries.get('host/favicon.svg')?.text);
    const verified = await open(bytes);
    if (serializeCatalog(verified.catalog) !== json) throw new PublishError('verification-failed');
    return {bytes, report:verified.report};
  };
}

// Keep only the last canonical output. A retired renderer or another game's
// publication may evict it. A miss requests the exact source from Studio.
export function createStudioWriter({decodeCatalog, loader, gameApi, storage, validateProjectModules}) {
  const api = Object.entries(gameApi);
  const decoder = new TextDecoder('utf-8',{fatal:true});
  let last;

  return async function write(input) {
    const separator = input.indexOf('\n');
    if (separator < 0) throw new PublishError('invalid-request');
    const {change, base} = JSON.parse(input.slice(0,separator));
    const source = input.slice(separator + 1);
    const cached = base && last?.key === base ? last : null;
    if (!source && !cached) return 'miss';
    if (source && base && await hash(utf8.encode(source)) !== base)
      throw new PublishError('wrong-base');

    // Never mutate a shared entry, even when simultaneous saves race.
    const catalog = cached ? {...cached.catalog,entries:cached.catalog.entries.slice()}
      : await openCatalog(source,decodeCatalog);
    let incremental = false;
    if (change) {
      const {path, uid, action} = change;
      const index = catalog.entries.findIndex(entry => entry.path === path);
      const old = catalog.entries[index];
      if (old && old.uid !== uid) throw new PublishError('wrong-base');
      if (old) catalog.entries[index] = {...old};
      const revision = old ? dataRevision(uid,await hash(utf8.encode(old.lines.join('\n')))) : null;
      const report = {gameUid:catalog.gameUid,hash:base,
        data:old ? [{key:path.slice(5,-5),revision}] : []};
      await applyData(catalog,report,{gameUid:catalog.gameUid,hash:base,changes:[change]},storage);
      incremental = !!cached && !!old && action === 'put';
    }

    const icon = incremental ? cached.icon :
      (await prepareCatalog(catalog,api,loader)).get('host/favicon.svg')?.text;
    // Only an existing Data replacement on the verified base preserves the module graph.
    if (!incremental) validateProjectModules(catalog);
    // Unchanged, immutable entries reuse their exact serialization.
    const parts = incremental ? cached.parts.slice() : catalog.entries.map(serializeCatalog);
    if (incremental) {
      const index = catalog.entries.findIndex(entry => entry.path === change.path);
      parts[index] = serializeCatalog(catalog.entries[index]);
    }
    const json = '{' + Object.keys(catalog).map(key => JSON.stringify(key)+':' +
      (key === 'entries' ? '['+parts.join(',')+']' : serializeCatalog(catalog[key]))).join(',') + '}';
    const bytes = await encodeGame(json, loader, icon, true);
    if (!incremental) {
      const verified = await openImage(bytes,decodeCatalog);
      if (serializeCatalog(verified.catalog) !== json) throw new PublishError('verification-failed');
    }
    const [key,request,image] = await Promise.all([hash(utf8.encode(json)),hash(utf8.encode(input)),hash(bytes)]);
    last = {key,catalog,parts,icon};
    return [request,key,image,incremental?'delta':'full',json,decoder.decode(bytes)].join('\n');
  };
}
