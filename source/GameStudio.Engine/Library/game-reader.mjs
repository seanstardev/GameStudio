import {hash, readPayload, dataRevision} from './record-values.mjs';

// Host tooling only. Supply the trusted loader decoder and Game API validators
// at composition time. No filesystem, DOM, game modules or evaluation.
export const maxBytes = 64 * 1024 * 1024;
const required = [
  'project-manifest.json', 'host/bridge.js', 'host/shell.html',
  'host/main.js', 'host/theme.css', 'host/utilities.css'
];
const privateRoots = new Set([
  'diffs', 'state', 'checkpoint', 'checkpoints', 'studio', 'resource', 'resources'
]);
const encoder = new TextEncoder();
const isObject = value => value !== null && typeof value === 'object' && !Array.isArray(value);
const validUid = value => typeof value === 'string' && /^uid_[A-Za-z0-9_-]+$/.test(value);

export class GameReadError extends Error {
  constructor(stage, code, path = null) {
    super(code);
    this.stage = stage;
    this.code = code;
    this.path = path;
  }
}

function openError(code, path) {
  throw new GameReadError('open', code, path);
}

export function readEntries(catalog) {
  if (catalog?.format !== 'gamestudio.single-file/v1' ||
      !validUid(catalog.gameUid) || !Array.isArray(catalog.entries)) openError('invalid-header');
  const entries = new Map();
  const ids = new Set([catalog.gameUid]);
  for (const entry of catalog.entries) {
    if (!isObject(entry) || !validUid(entry.uid) || ids.has(entry.uid)) openError('invalid-uid');
    const { uid, path, mediaType, lines } = entry;
    if (typeof path !== 'string' || path === 'game.html' || entries.has(path) ||
        path.includes('\\') || path.includes(':')) openError('invalid-path');
    const parts = path.split('/');
    if ((parts.length > 1 && privateRoots.has(parts[0])) ||
        parts.some(part => !part || part === '.' || part === '..')) openError('invalid-path');
    if (typeof mediaType !== 'string' || !Array.isArray(lines) ||
        lines.some(line => typeof line !== 'string')) openError('invalid-text', path);
    entries.set(path, { uid, path, mediaType, text: lines.join('\n') });
    ids.add(uid);
  }
  for (const path of required) {
    if (!entries.has(path)) openError('missing-entry', path);
  }
  return entries;
}

function verifyShell(html, entries, gameUid) {
  const bridge = /<script data-gs-executable="bridge">\r?\n([\s\S]*?)\r?\n<\/script>/.exec(html);
  if (!bridge || bridge[1].replaceAll('\r\n', '\n') !== entries.get('host/bridge.js').text)
    openError('invalid-bridge');
  let files;
  try {
    files = JSON.parse(entries.get('project-manifest.json').text)?.files;
  } catch {
    openError('invalid-manifest');
  }
  if (!isObject(files) || Object.keys(files).length !== entries.size + 1 ||
      files['game.html']?.uid !== gameUid) openError('invalid-manifest');
  for (const [path, entry] of entries) {
    if (!Object.hasOwn(files, path) || files[path]?.uid !== entry.uid) openError('invalid-manifest', path);
  }
}

// Only validated JSON number tokens reach this private type. Retain the
// spelling even on browsers without JSON.rawJSON. A generic serialization
// must fail visibly rather than silently round a value or emit null.
class CatalogNumber {
  constructor(token) {
    if (typeof token !== 'string' || !/^-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?$/.test(token))
      throw new TypeError('Invalid catalog number.');
    this.token = token;
    Object.freeze(this);
  }
  toJSON() { throw new TypeError('Use serializeCatalog for lossless metadata.'); }
}

export function serializeCatalog(value) {
  if (value instanceof CatalogNumber) return value.token;
  if (!isObject(value) && !Array.isArray(value)) return JSON.stringify(value);
  if (Array.isArray(value)) {
    if (value.every(item => typeof item === 'string')) return JSON.stringify(value);
    return '[' + value.map(serializeCatalog).join(',') + ']';
  }
  return '{' + Object.keys(value).map(key =>
    JSON.stringify(key) + ':' + serializeCatalog(value[key])).join(',') + '}';
}

export function createGameReader(contract) {
  const open = createGameOpener(contract);
  return async input => (await open(input)).report;
}

// Only Host tooling receives the editable copy of the verified image.
export function createGameOpener({ decodeCatalog, validateKey, validateJson, MAX_RECORD_BYTES }) {
  if (![decodeCatalog, validateKey, validateJson].every(fn => typeof fn === 'function') ||
      !Number.isSafeInteger(MAX_RECORD_BYTES) || MAX_RECORD_BYTES < 1)
    throw new TypeError('The Host must supply the catalog decoder and storage contract.');

  return async function inspect(input) {
    const {catalog, entries, bytes} = await openImage(input, decodeCatalog);
    return inspectRecords(catalog, entries, bytes);
  };

  async function inspectRecords(catalog, entries, bytes) {
    const inventory = [];
    const data = [];
    for (const { uid, path, mediaType, text } of entries.values()) {
      const source = encoder.encode(text);
      const digest = await hash(source);
      inventory.push({ uid, path, mediaType, hash: digest });
      if (!path.startsWith('data/')) continue;
      const key = path.slice(5, -5);
      if (data.length >= 256) throw new GameReadError('data', 'too-many-records');
      if (mediaType !== 'application/json')
        throw new GameReadError('data', 'invalid-document', path);
      try {
        if (validateKey('data', key) !== path) throw new Error();
        readPayload(text, {validateJson, MAX_RECORD_BYTES}, source.length);
      } catch {
        throw new GameReadError('data', 'invalid-document', path);
      }
      data.push({ key, revision: dataRevision(uid, digest) });
    }
    data.sort((a, b) => a.key < b.key ? -1 : a.key > b.key ? 1 : 0);
    const report = {
      hash: await hash(bytes),
      gameUid: catalog.gameUid,
      inventory,
      data
    };
    return { catalog, report };
  }
}

export async function openImage(input, decodeCatalog) {
  if (!(input instanceof Uint8Array) || input.length > maxBytes) openError('invalid-image');
  // Copy once before the first await so the inventory and digest describe the same bytes.
  const bytes = new Uint8Array(input);
  let html;
  try {
    html = new TextDecoder('utf-8', { fatal: true }).decode(bytes);
  } catch {
    openError('invalid-utf8');
  }
  const marker = '<script type="application/json" id="gamestudio-bundle">';
  const start = html.indexOf(marker);
  const end = html.indexOf('</script>', start + marker.length);
  if (start < 0 || end < 0) openError('missing-catalog');
  let catalog;
  try {
    catalog = await decodeCatalog(html.slice(start + marker.length, end), token => new CatalogNumber(token));
  } catch {
    openError('invalid-catalog');
  }
  const entries = readEntries(catalog);
  verifyShell(html, entries, catalog.gameUid);
  return {catalog, entries, bytes};
}

// Native Hosts request a verified document before deciding whether to open
// its Data records. Invalid Data must remain available for source repair.
export async function openCatalog(text, decodeCatalog) {
  let catalog;
  try {
    catalog = await decodeCatalog(text, token => new CatalogNumber(token));
  } catch {
    openError('invalid-catalog');
  }
  readEntries(catalog);
  return catalog;
}

export async function readDocument(decodeCatalog, kind, text) {
  if (typeof text !== 'string') openError('invalid-image');
  const bytes = encoder.encode(text);
  let catalog;
  if (kind === 'read') {
    ({catalog} = await openImage(bytes, decodeCatalog));
  } else if (kind === 'catalog') {
    catalog = await openCatalog(text, decodeCatalog);
  } else throw new TypeError('Unknown document request.');
  return await hash(bytes) + '|' + serializeCatalog(catalog);
}
