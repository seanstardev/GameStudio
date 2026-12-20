import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {execFileSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';

test('offline editor tab and toolbar embed the current Studio SVG', t => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'studio-icon-'));
  t.after(() => fs.rmSync(dir, {recursive:true, force:true}));
  const output = path.join(dir, 'index.html');
  const build = fileURLToPath(new URL('../build.mjs', import.meta.url));
  execFileSync(process.execPath, [build, '--output', output]);
  const html = fs.readFileSync(output, 'utf8');
  const master = fs.readFileSync(new URL('../../../../GameStudio.App/Assets/game-studio.svg', import.meta.url));
  const icon = 'data:image/svg+xml;base64,' + master.toString('base64');
  assert.ok(html.includes('<link rel="icon" type="image/svg+xml" href="' + icon + '">'));
  assert.ok(html.includes('class="wrapper-title"><img src="' + icon + '"'));
});
