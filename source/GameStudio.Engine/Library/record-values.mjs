// Shared by inspection and write planning. No formatter or Host storage dependencies.
const encoder = new TextEncoder();
export const byteLength = text => encoder.encode(text).length;

export async function hash(bytes) {
  const digest = await crypto.subtle.digest('SHA-256', bytes);
  return Array.from(new Uint8Array(digest), byte => byte.toString(16).padStart(2, '0')).join('');
}

export function dataRevision(uid, digest) {
  if (typeof uid !== 'string' || !/^uid_[A-Za-z0-9_-]+$/.test(uid))
    throw new TypeError('Invalid document UID.');
  return uid + ':' + digest;
}

export class RecordError extends Error {
  constructor(code, currentRevision = null) {
    super(code);
    this.code = code;
    this.currentRevision = currentRevision;
  }
}

export function readPayload(text, {validateJson, MAX_RECORD_BYTES}, knownBytes) {
  if (typeof text !== 'string') throw new RecordError('invalid-payload');
  if ((knownBytes ?? byteLength(text)) > MAX_RECORD_BYTES) throw new RecordError('quota');
  try {
    const value = JSON.parse(text);
    validateJson(value);
    return value;
  } catch {
    throw new RecordError('invalid-payload');
  }
}

// Match EngineJson.Compact for persisted text. Raw source formatting has its own
// token-preserving path, since spellings such as -0 and 1.00 are valid anchors.
function quote(value) {
  if (/[\uD800-\uDFFF]/u.test(value)) throw new RecordError('invalid-payload');
  return JSON.stringify(value).replace(/\\(?:u[0-9a-f]{4}|.)|[\u007f-\u009f\uD800-\uDFFF]|[^\x00-\x7f]/g,
    token => {
      if (token.length > 1) return token.length === 6 ? '\\u' + token.slice(2).toUpperCase() : token;
      if (/[\p{Cc}\p{Cs}\p{Co}\p{Cn}\p{Z}]/u.test(token))
        return '\\u' + token.charCodeAt(0).toString(16).toUpperCase().padStart(4, '0');
      return token;
    });
}

function numberText(value) {
  const magnitude = Math.abs(value);
  if (value === 0 || (magnitude >= 1e-4 && magnitude < 1e17)) return String(value);
  const [digits, exponent] = value.toExponential().split('e');
  return digits + 'E' + exponent[0] + exponent.slice(1).padStart(2, '0');
}

export function serialize(value, indent = false, depth = 0) {
  if (typeof value === 'string') return quote(value);
  if (typeof value === 'number') return numberText(value);
  if (value === null || typeof value === 'boolean') return String(value);
  const array = Array.isArray(value);
  const start = array ? '[' : '{';
  const end = array ? ']' : '}';
  const line = indent ? '\n' + '  '.repeat(depth) : '';
  const prefix = indent ? line + '  ' : '';
  const items = array
    ? value.map(item => serialize(item, indent, depth + 1))
    : Object.keys(value).map(key => quote(key) + (indent ? ': ' : ':') + serialize(value[key], indent, depth + 1));
  return items.length ? start + prefix + items.join(',' + prefix) + line + end : start + end;
}
