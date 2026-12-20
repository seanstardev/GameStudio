// JSON.parse validates syntax but discards repeated fields and number spellings.
// Scan only structural tokens outside strings. Source lines stay opaque.
function parseCatalog(text, preserveNumber) {
  const value = JSON.parse(text);
  const stack = [];
  // The Host can retain number tokens in extension metadata. The gzip
  // envelope's decodedBytes is a checked integer, never an extension.
  const preserve = preserveNumber && value?.format === 'gamestudio.single-file/v1';
  let start = -1, end = -1;
  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (c === '"') {
      start = i;
      while (text[++i] !== '"') if (text[i] === '\\') i++;
      end = i + 1;
    } else if (c === '{' || c === '[') {
      const parent = stack[stack.length - 1];
      const node = parent && preserve ? parent.node[parent.key] : value;
      stack.push({node, key:0, keys:c === '{' ? new Set() : null});
    } else if (c === '}' || c === ']') stack.pop();
    else if (c === ',') {
      const parent = stack[stack.length - 1];
      if (!parent.keys) parent.key++;
    } else if (preserve && (c === '-' || (c >= '0' && c <= '9'))) {
      const {node,key} = stack[stack.length - 1];
      const first = i;
      while (i+1 < text.length && /[0-9eE.+-]/.test(text[i+1])) i++;
      const token = text.slice(first,i+1);
      if (JSON.stringify(node[key]) !== token) node[key] = preserveNumber(token);
    } else if (c === ':') {
      const key = JSON.parse(text.slice(start, end));
      const parent = stack[stack.length - 1];
      parent.key = key;
      const keys = parent.keys;
      if (keys.has(key)) throw Error('Duplicate game catalog field.');
      keys.add(key);
      if (stack.length === 1 && key === 'decodedBytes' && value?.encoding === 'gzip-base64/v1' &&
          !/^\s*\d+\s*[,}]/.test(text.slice(i + 1))) throw Error('Invalid decoded length.');
    }
  }
  const invalid = s => typeof s === 'string' && /[\uD800-\uDFFF]/u.test(s);
  if (invalid(value?.projectName) || (Array.isArray(value?.entries) && value.entries.some(entry =>
      invalid(entry?.path) || invalid(entry?.mediaType) || (Array.isArray(entry?.lines) && entry.lines.some(invalid)))))
    throw Error('Invalid Unicode in game catalog.');
  return value;
}

async function decodeCatalog(text, preserveNumber) {
  const catalog = parseCatalog(text, preserveNumber);
  if (catalog?.format === 'gamestudio.single-file/v1') return catalog;
  if (!catalog || catalog.encoding !== 'gzip-base64/v1' || Object.keys(catalog).length !== 3 ||
      !Number.isSafeInteger(catalog.decodedBytes) || catalog.decodedBytes < 0 || catalog.decodedBytes > 67108864 ||
      typeof catalog.payload !== 'string') throw new Error('The compressed game catalog header is invalid or unsupported.');
  if (typeof DecompressionStream !== 'function') throw new Error('This browser cannot decompress this game. Use a browser with gzip DecompressionStream support.');
  const binary = atob(catalog.payload);
  if (btoa(binary) !== catalog.payload) throw new Error('The compressed game catalog is not canonical base64.');
  const compressed = Uint8Array.from(binary, value => value.charCodeAt(0));
  const reader = new Blob([compressed]).stream().pipeThrough(new DecompressionStream('gzip')).getReader();
  const chunks = [];
  let length = 0;
  try {
    for (;;) {
      const { done, value } = await reader.read();
      if (done) break;
      length += value.length;
      if (length > catalog.decodedBytes) throw new Error('The compressed game catalog exceeds its declared decoded size.');
      chunks.push(value);
    }
  } finally {
    await reader.cancel();
  }
  if (length !== catalog.decodedBytes) throw new Error('The compressed game catalog decoded length is invalid.');
  const bytes = new Uint8Array(length);
  let offset = 0;
  for (const chunk of chunks) { bytes.set(chunk, offset); offset += chunk.length; }
  const decoded = parseCatalog(new TextDecoder('utf-8', { fatal: true }).decode(bytes), preserveNumber);
  if (decoded?.format !== 'gamestudio.single-file/v1') throw new Error('The decoded game catalog format is unsupported.');
  return decoded;
}
