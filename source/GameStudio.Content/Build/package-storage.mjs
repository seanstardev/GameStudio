import fs from 'node:fs';
import {parse} from './Shell/vendor/acorn.js';

// Keep the player adapter private to host/storage.js. Only this small, fixed
// graph is linked here. Game-authored modules always use the normal loader.
export function packageStorage(sdk) {
  const options = {ecmaVersion:'latest', sourceType:'module'};
  const linked = new Map();
  const parts = [];
  function link(url) {
    if (linked.has(url.href)) return linked.get(url.href);
    const code = fs.readFileSync(url, 'utf8').replaceAll('\r\n','\n');
    const imports = [], exports = [], body = [];
    for (const node of parse(code, options).body) {
      if (node.type === 'ImportDeclaration') {
        const target = new URL(node.source.value, url);
        if (target.href === new URL('./Shell/storage-values.js', import.meta.url).href) {
          if (node.specifiers.length !== 1 || node.specifiers[0].type !== 'ImportNamespaceSpecifier')
            throw new Error('Expected the storage namespace.');
          imports.push('const ' + node.specifiers[0].local.name + ' = storageValues;');
          continue;
        }
        const dependency = link(target);
        for (const spec of node.specifiers) {
          if (!dependency.exports.includes(spec.imported.name)) throw new Error('Missing player import');
          imports.push('const ' + spec.local.name + ' = ' + dependency.name + '.' + spec.imported.name + ';');
        }
      } else if (node.type === 'ExportNamedDeclaration') {
        const decl = node.declaration;
        if (decl.type === 'VariableDeclaration') exports.push(...decl.declarations.map(item => item.id.name));
        else exports.push(decl.id.name);
        body.push(code.slice(decl.start, decl.end));
      } else body.push(code.slice(node.start, node.end));
    }
    const name = 'module' + linked.size;
    const result = {name, exports};
    linked.set(url.href, result);
    parts.push('const ' + name + ' = (() => {', ...imports, ...body, 'return {' + exports.join(',') + '};', '})();');
    return result;
  }
  const entry = link(new URL('./Shell/player-store.js', import.meta.url));
  const binding = parse(sdk, options).body.find(node => node.type === 'ImportDeclaration' && node.source.value === './player-store.js');
  if (!binding || !entry.exports.includes('openPlayerStore')) throw new Error('Missing player adapter');
  return sdk.slice(0,binding.start) + [
    "import * as storageValues from './storage-values.js';",
    'const openPlayerStore = (() => {', ...parts, 'return ' + entry.name + '.openPlayerStore;', '})();'
  ].join('\n') + sdk.slice(binding.end);
}
