import fs from 'node:fs';
import {runtimeModule} from '../../../GameStudio.Content/Build/publisher-runtime.mjs';
import {createPublishingTools} from '../../../GameStudio.Content/Build/publishing-tools.mjs';

// Import only the fixed repository build assets. Input games are always data.
export const runtime = await import('data:text/javascript;base64,' + Buffer.from(runtimeModule).toString('base64'));
export const tools = createPublishingTools(runtime);
export const starter = fs.readFileSync(new URL('../../../GameStudio.Content/Data/Template/game-template.html',import.meta.url));

export async function catalogOf(input) {
  const html = new TextDecoder().decode(input);
  return runtime.decodeCatalog(html.split('id="gamestudio-bundle">')[1].split('</script>')[0]);
}

export async function fixture(change) {
  const catalog = await catalogOf(starter);
  const byPath = path => catalog.entries.find(e => e.path === path);
  const set = (path, text, mediaType = 'text/javascript') => {
    let entry = byPath(path);
    if (!entry) {
      entry = {uid:'uid_extra_' + catalog.entries.length, path, mediaType};
      catalog.entries.push(entry);
    }
    entry.lines = text.split('\n');
  };
  change(catalog, set, byPath);
  const files = Object.create(null);
  for (const {path,uid} of catalog.entries) files[path] = {uid};
  files['game.html'] = {uid:catalog.gameUid};
  set('project-manifest.json',JSON.stringify({files}));
  const bridge = byPath('host/bridge.js').lines.join('\n');
  return Buffer.from('<script type="application/json" id="gamestudio-bundle">' +
    JSON.stringify(catalog).replaceAll('<','\\u003c') + '</script><script data-gs-executable="bridge">\n' +
    bridge + '\n</script>');
}
