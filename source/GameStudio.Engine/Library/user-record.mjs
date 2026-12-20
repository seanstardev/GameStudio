import {byteLength, readPayload, RecordError, serialize} from './record-values.mjs';

export function checkRevision(value) {
  if (value !== null && (typeof value !== 'string' || !value)) throw new RecordError('invalid-revision');
}

export function checkQuota(size, max, count, adding) {
  if (!Number.isSafeInteger(count) || count < 0 || count > 256)
    throw new RecordError('invalid-count');
  if (size > max || (count === 256 && adding)) throw new RecordError('quota');
}

// Count only top-level members after syntax validation. JSON.parse collapses
// duplicate names (including escaped equivalents). Payloads keep JSON semantics.
function envelopeFields(text) {
  let depth = 0, fields = 0;
  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (c === '"') {
      while (text[++i] !== '"') if (text[i] === '\\') i++;
    } else if (c === '{') depth++;
    else if (c === '}') depth--;
    else if (c === ':' && depth === 1) fields++;
  }
  return fields;
}

export function readUser(text, key, storage) {
  if (typeof text !== 'string' || byteLength(text) > storage.MAX_RECORD_BYTES)
    throw new RecordError('corrupt-record');
  try {
    const record = JSON.parse(text);
    if (record?.format !== storage.STORAGE_FORMAT || record.kind !== 'user' ||
        (key!==undefined && record.key!==key) || typeof record.revision !== 'string' || !record.revision ||
        typeof record.updatedAt !== 'string' || !Number.isFinite(Date.parse(record.updatedAt)) ||
        !Object.hasOwn(record, 'payload') || envelopeFields(text) !== Object.keys(record).length) throw new RecordError('corrupt-record');
    storage.validateKey('user',record.key);
    storage.validateJson(record.payload);
    return record;
  } catch {
    throw new RecordError('corrupt-record');
  }
}

// Synchronous so a browser can validate and commit within one transaction.
export function planUser(storage, {key,operation,expectedRevision,current,payload,id,updatedAt,count,otherBytes}) {
  const kind='user';
  const path=storage.validateKey(kind,key);
  if (operation!=='put' && operation!=='delete') throw new RecordError('invalid-operation');
  checkRevision(expectedRevision);
  const adding=current===null;
  const normalized=operation==='put' ? readPayload(payload,storage) : null;
  const base=adding ? null : readUser(current.text,key,storage).revision;
  if (base!==expectedRevision) throw new RecordError('conflict',base);
  const facts={path,baseRevision:base};
  if (operation==='delete')
    return {...facts,action:adding?'unchanged':'delete',revision:null,text:null,payload:null};
  const compact=serialize(normalized);
  if (typeof id!=='string' || !/^[A-Za-z0-9_-]+$/.test(id)) throw new RecordError('invalid-id');
  if (id === base) throw new RecordError('invalid-id');
  if (typeof updatedAt !== 'string' || !Number.isFinite(Date.parse(updatedAt)) ||
      new Date(updatedAt).toISOString() !== updatedAt) throw new RecordError('invalid-time');
  // otherBytes includes authored Data and all User slots except this one.
  if (!Number.isSafeInteger(otherBytes) || otherBytes < 0) throw new RecordError('invalid-quota');
  const envelope = {
    format:storage.STORAGE_FORMAT, kind, key, revision:id, updatedAt, payload:normalized
  };
  const result = serialize(envelope, true) + '\n';
  const size = byteLength(result);
  checkQuota(size, storage.MAX_RECORD_BYTES, count, adding);
  if (size + otherBytes > storage.MAX_PROJECT_BYTES) throw new RecordError('quota');
  return {...facts, action:'put', revision:id, text:result, payload:compact};
}
