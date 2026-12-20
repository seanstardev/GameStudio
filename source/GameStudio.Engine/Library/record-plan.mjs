import {formatDataSource} from './data-format.mjs';
import {checkQuota, checkRevision, planUser, readUser} from './user-record.mjs';
import {byteLength, dataRevision, hash, readPayload, RecordError, serialize} from './record-values.mjs';

const encoder = new TextEncoder();

// The Host supplies a snapshot, including the slot being replaced. It must
// compare the base again under its mutation guard before committing the result.
export function createRecordPlanner(storage) {
  if (typeof storage?.validateKey !== 'function' || typeof storage.validateJson !== 'function' ||
      !Number.isSafeInteger(storage.MAX_RECORD_BYTES) || storage.MAX_RECORD_BYTES <= 0 ||
      !Number.isSafeInteger(storage.MAX_PROJECT_BYTES) || storage.MAX_PROJECT_BYTES <= 0 ||
      !storage.STORAGE_FORMAT) throw new TypeError('Missing storage contract.');

  return async function plan({
    kind, key, operation, expectedRevision, current, payload, id, updatedAt,
    count, otherBytes
  }) {
    let path;
    try {
      path = storage.validateKey(kind, key);
    } catch {
      throw new RecordError('invalid-key');
    }
    if (kind==='user')
      return planUser(storage,{key,operation,expectedRevision,current,payload,id,updatedAt,count,otherBytes});
    if (operation !== 'put' && operation !== 'delete') throw new RecordError('invalid-operation');
    checkRevision(expectedRevision);
    const adding = current === null;
    const deleting = operation === 'delete';
    const text = current?.text;
    const uid = current?.uid;
    if (!adding && typeof text !== 'string') throw new RecordError('corrupt-record');

    const previous = adding ? null : serialize(readPayload(text, storage));
    const base = adding ? null : dataRevision(uid, await hash(encoder.encode(text)));
    if (expectedRevision !== base) throw new RecordError('conflict', base);
    const facts = {path, baseRevision:base};
    if (deleting) {
      return {...facts, action:adding ? 'unchanged' : 'delete', revision:null, text:null, payload:null};
    }

    const normalized = readPayload(payload, storage);
    const compact = serialize(normalized);
    if (compact === previous)
      return {...facts, action:'unchanged', revision:base, text, payload:compact};

    if (adding && (typeof id !== 'string' || !/^[A-Za-z0-9_-]+$/.test(id)))
      throw new RecordError('invalid-id');

    const result = formatDataSource(compact);
    const bytes = encoder.encode(result);
    checkQuota(bytes.length, storage.MAX_RECORD_BYTES, count, adding);
    const documentUid = adding ? 'uid_authored_' + id : uid;
    const revision = dataRevision(documentUid, await hash(bytes));
    return {...facts, action:'put', uid:documentUid, revision, text:result, payload:compact};
  };
}

// The Host supplies exact stored text. Only Data uses a content-derived revision.
// A submitted value also binds a proposed write to the original request.
export async function describeRecords(storage, {kind, rows, submitted}) {
  if (!Array.isArray(rows) || rows.length > 256) throw new RecordError('quota');
  const results = [];
  for (const {key, uid, text} of rows) {
    storage.validateKey(kind, key);
    let record;
    if (kind === 'user') {
      record = readUser(text, key, storage);
    } else if (kind === 'data') {
      const payload = readPayload(text, storage);
      const revision = dataRevision(uid, await hash(encoder.encode(text)));
      record = {format:storage.STORAGE_FORMAT,kind,key,revision,updatedAt:null,payload};
    } else throw new RecordError('invalid-key');

    const payload = serialize(record.payload);
    if (submitted != null && serialize(readPayload(submitted,storage)) !== payload)
      throw new RecordError('payload-mismatch');
    const envelope = serialize(record);
    const size = byteLength(serialize(record,true)) + 1;
    results.push({key,revision:record.revision,updated:record.updatedAt === null ? null :
      Date.parse(record.updatedAt),payload,envelope,size});
  }
  return results;
}
