import fs from 'node:fs';

export const artwork = JSON.parse(fs.readFileSync(new URL('./artwork.json', import.meta.url), 'utf8'));
function validatePath(d) {
  if (typeof d !== 'string' || !/^M[MLHVZCQASTmlhvzcqast0-9., -]+$/.test(d)) throw new Error('Invalid Studio artwork path');
}
const {creationMark,windowMark,lowerFrame,controls,strokeWidth} = artwork.gameMarks;
if (!Number.isFinite(strokeWidth) || strokeWidth <= 0) throw new Error('Invalid game mark stroke');
for (const d of [creationMark,windowMark,lowerFrame,controls]) validatePath(d);
const controller = ' '+lowerFrame+' '+controls;
artwork.icons.CreateGame = creationMark+controller;
artwork.icons.GameWindow = windowMark+controller;

// Inline both pieces so offline HTML needs no external stylesheet or image.
export const spinner='<svg class="apply-spinner" viewBox="0 0 25 25" aria-hidden="true"><path transform="translate(.5 .5)" d="M12 3 A9 9 0 1 1 3 12" fill="none" stroke="#47d5fa" stroke-width="1.8" stroke-linecap="round"/></svg>';
export const spinnerCss='.apply-spinner{width:48px;height:48px;animation:apply-spin .99s linear infinite}@keyframes apply-spin{to{transform:rotate(360deg)}}@media(prefers-reduced-motion:reduce){.apply-spinner{animation:none}}';

export function gameMark(name) {
  return icon(name).replace('<svg ', '<svg fill="none" stroke="currentColor" stroke-width="'+strokeWidth+'" stroke-linecap="round" stroke-linejoin="round" ');
}

for (const [name,d] of Object.entries(artwork.icons)) {
  if (!/^[A-Z]\w*$/.test(name)) throw new Error('Invalid Studio icon name');
  validatePath(d);
}
for (const layer of artwork.headers.flat()) {
  validatePath(layer.d);
  if (!Number.isFinite(layer.opacity) || layer.opacity < 0 || layer.opacity > 1 || typeof layer.outline !== 'boolean')
    throw new Error('Invalid header layer');
}

export function icon(name) {
  if (!Object.hasOwn(artwork.icons,name)) throw new Error('Unknown Studio icon '+name);
  return '<svg viewBox="0 0 24 24" aria-hidden="true"><path d="'+artwork.icons[name]+'"/></svg>';
}
