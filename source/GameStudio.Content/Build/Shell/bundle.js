import {createGameLoader,OFFLINE_POLICY} from './game-loader.js';
import {validateProjectModules} from './module-validation.js';
export const BUNDLE_FORMAT = 'gamestudio.single-file/v1';
export const DIFF_FORMAT = 'aider-search-replace';
export const CATALOG_ID = 'gamestudio-bundle';
const REQUIRED = ['project-manifest.json','host/bridge.js','host/shell.html','host/main.js','host/theme.css','host/utilities.css'];

export function entryText(entry) { return entry.lines.join('\n'); }
export function validateBundle(bundle) {
  if (bundle?.format !== BUNDLE_FORMAT || !/^uid_[\w-]+$/.test(bundle.gameUid) || !Array.isArray(bundle.entries)) throw new Error('Invalid standalone bundle header.');
  const uids = new Set([bundle.gameUid]), paths = new Set(['game.html']);
  for (const entry of bundle.entries) {
    if (!/^uid_[\w-]+$/.test(entry.uid) || uids.has(entry.uid)) throw new Error(`Duplicate/invalid UID: ${entry.uid}`);
    if (typeof entry.path !== 'string' || entry.path.includes('\\') || entry.path.includes(':') || entry.path.split('/').some(part=>!part||part==='.'||part==='..') || entry.path.startsWith('diffs/') || paths.has(entry.path)) throw new Error(`Duplicate/invalid embedded path: ${entry.path}`);
    if (!Array.isArray(entry.lines) || entry.lines.some(line=>typeof line!=='string') || typeof entry.mediaType !== 'string') throw new Error(`Invalid embedded text: ${entry.path}`);
    uids.add(entry.uid); paths.add(entry.path);
  }
  for (const path of REQUIRED) if (!paths.has(path)) throw new Error(`Required resource missing: ${path}`);
  return bundle;
}

export function parseBundle(html) {
  if (typeof html !== 'string') throw new TypeError('HTML text is required');
  const match=html.match(/<script type="application\/json" id="gamestudio-bundle">([\s\S]*?)<\/script>/);
  if (!match) throw new Error('Standalone bundle catalog not found.');
  const bundle=validateBundle(JSON.parse(match[1]));
  const executable=html.match(/<script data-gs-executable="bridge">\r?\n([\s\S]*?)\r?\n<\/script>/);
  if(!executable || executable[1].replace(/\r\n/g,'\n')!==entryText(bundle.entries.find(entry=>entry.path==='host/bridge.js'))) throw new Error('Executable bridge does not match its UID resource.');
  const manifest=JSON.parse(entryText(bundle.entries.find(entry=>entry.path==='project-manifest.json')));
  const expected=new Map(bundle.entries.map(entry=>[entry.path,entry.uid]));expected.set('game.html',bundle.gameUid);
  if (Object.keys(manifest.files || {}).length!==expected.size || [...expected].some(([path,uid])=>manifest.files[path]?.uid!==uid)) throw new Error('Manifest does not match embedded UID inventory.');
  return bundle;
}

export function refreshManifest(bundle) {
  validateBundle(bundle);
  const manifestEntry=bundle.entries.find(entry=>entry.path==='project-manifest.json');
  delete bundle.projectName;
  const manifest={format:BUNDLE_FORMAT,container:{path:'game.html',uid:bundle.gameUid},files:{'game.html':{uid:bundle.gameUid,path:'game.html',storage:'container'}}};
  for (const entry of bundle.entries) manifest.files[entry.path]={uid:entry.uid,path:entry.path,mediaType:entry.mediaType,storage:'embedded'};
  manifestEntry.lines=JSON.stringify(manifest,null,2).split('\n');
  return bundle;
}

export function serializeBundle(input) {
  const bundle=validateBundle(structuredClone(input));
  // Documentation is first; executable resources follow it. This order is part of cold-start onboarding.
  bundle.entries.sort((a,b)=>{
    const rank=entry=>entry.path==='AGENTS.md'?0:entry.path==='agents_docs/README.md'?1:entry.path.startsWith('agents_docs/')?2:entry.path==='project-manifest.json'?3:4;
    return rank(a)-rank(b)||a.path.localeCompare(b.path);
  });
  refreshManifest(bundle);
  bundle.entries.find(entry=>entry.path==='host/bridge.js').lines=createGameLoader().split('\n');
  validateProjectModules(bundle);
  const bridge=entryText(bundle.entries.find(entry=>entry.path==='host/bridge.js'));
  if (/<\/script/i.test(bridge)) throw new Error('The executable bridge must not contain a literal closing script tag.');
  const json=JSON.stringify(bundle,null,2).replace(/</g,'\\u003c');
  const icon=bundle.entries.find(entry=>entry.path==='host/favicon.svg');
  const favicon=icon?'<link rel="icon" href="data:image/svg+xml,'+encodeURIComponent(entryText(icon))+'">':'';
  return '<!DOCTYPE html>\n<!-- Standalone game and creation workspace. Studio maintains readable source exports separately. -->\n<html lang="en"><head><meta charset="UTF-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta http-equiv="Content-Security-Policy" content="'+OFFLINE_POLICY+'"><title>Game workspace</title><style>html:not(:has(>body)),html:has(>body>#boot-status){background:#000}body>#boot-status{display:none}body>pre[role=alert]:only-child{background:#000;color:#eee;white-space:pre-wrap}</style>'+favicon+'\n<script type="application/json" id="gamestudio-bundle">'+json+'\n</script>\n</head><body><div id="boot-status" hidden></div>\n<script data-gs-executable="bridge">\n'+bridge+'\n</script>\n</body></html>\n';
}
