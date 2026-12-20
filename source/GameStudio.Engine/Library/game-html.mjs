import {gzip} from './vendor/pako-deflate-3.0.3.mjs';
import {maxBytes} from './game-reader.mjs';

const utf8 = new TextEncoder();
const policy = "default-src 'none'; script-src 'unsafe-inline' blob:; style-src 'unsafe-inline'; img-src data: blob:; font-src data:; media-src data: blob:; connect-src 'none'; frame-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'";

// Identical compressor and input boundaries for every publishing host.
function compress(bytes, available) {
  const compressed = gzip(bytes, {level:6});
  const length = compressed.length;
  if (4 * Math.ceil(length / 3) > available) throw new RangeError('Published game exceeds 64 MiB.');
  // Keep intermediate strings small. Only the final block may need padding.
  const encoded = [];
  for (let i = 0; i < length; i += 24576)
    encoded.push(btoa(String.fromCharCode(...compressed.subarray(i, i + 24576))));
  return encoded.join('');
}

export async function encodeGame(json, loader, icon, editable = false) {
  const bytes = utf8.encode(json);
  if (bytes.length > maxBytes) throw new RangeError('Decoded game exceeds 64 MiB.');
  const favicon = icon === undefined ? '' : '<link rel="icon" href="data:image/svg+xml,' + encodeURIComponent(icon) + '">';
  const head = '<!DOCTYPE html>\n<!-- Standalone game and creation workspace. Studio maintains readable source exports separately. -->\n'
    + '<html lang="en"><head><meta charset="UTF-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta http-equiv="Content-Security-Policy" content="'
    + policy + '"><title>Game workspace</title><style>html:not(:has(>body)),html:has(>body>#boot-status){background:#000}body>#boot-status{display:none}body>pre[role=alert]:only-child{background:#000;color:#eee;white-space:pre-wrap}</style>'
    + favicon + '\n<script type="application/json" id="gamestudio-bundle">';
  const tail = '\n</script>\n</head><body><div id="boot-status" hidden></div>\n<script data-gs-executable="bridge">\n'
    + loader + '\n</script>\n</body></html>\n';
  if (editable) {
    // Preserve string escapes and numeric spellings. Split only between JSON tokens.
    const body = json.replace(/"(?:\\[\s\S]|[^"\\])*"|[{},\[\]]|\s+/g, token => {
      if (token[0] === '"') return token.replaceAll('<', '\\u003c');
      if ('}]'.includes(token)) return '\n' + token;
      if ('{[,'.includes(token)) return token + '\n';
      return '';
    });
    const html = utf8.encode(head + '\n' + body + tail);
    if (html.length > maxBytes) throw new RangeError('Editable HTML exceeds 64 MiB.');
    return html;
  }
  const envelope = {encoding:'gzip-base64/v1', decodedBytes:bytes.length, payload:''};
  const available = maxBytes - utf8.encode(head + JSON.stringify(envelope) + tail).length;
  envelope.payload = compress(bytes, available);
  return utf8.encode(head + JSON.stringify(envelope) + tail);
}
