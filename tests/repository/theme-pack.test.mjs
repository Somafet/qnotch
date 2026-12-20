import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { cpSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import test from 'node:test';
import { pack } from '../../scripts/theme-pack.mjs';

const fixtures = resolve(import.meta.dirname, '../fixtures/themes/pictures');
const script = resolve(import.meta.dirname, '../../scripts/theme-pack.mjs');
const blocks = join(fixtures, 'blocks');

/** The example theme in a folder of its own, changed. */
function changed(t, change) {
  const folder = mkdtempSync(join(tmpdir(), 'qnotch-theme-'));
  t.after(() => rmSync(folder, { recursive: true, force: true }));
  cpSync(blocks, folder, { recursive: true });
  const file = join(folder, 'theme.json');
  const theme = JSON.parse(readFileSync(file, 'utf8'));
  change(theme, folder);
  writeFileSync(file, JSON.stringify(theme));
  return folder;
}

test('the example folder makes exactly the shared fixture', t => {
  const fixture = readFileSync(join(fixtures, 'valid/blocks.qnotchpack'));
  assert.deepEqual(Buffer.from(pack('Examples', [blocks])), fixture);
  const out = join(changed(t, () => {}), 'out.qnotchpack');
  const run = spawnSync(process.execPath, [script, '--name', 'Examples', '--out', out, blocks], { encoding: 'utf8' });
  assert.equal(run.status, 0, run.stderr);
  assert.deepEqual(readFileSync(out), fixture);
});

test('a theme without pictures goes in as it is, and the order is the order of the folders', t => {
  const plain = changed(t, theme => { theme.name = 'Plain'; for (const key of ['pictures', 'pill', 'parts', 'frames']) delete theme[key]; });
  const { version, name, themes } = JSON.parse(pack('Two', [plain, blocks]));
  assert.deepEqual([version, name, themes.map(theme => theme.name)], [2, 'Two', ['Plain', 'Blocks']]);
  assert.ok(!('pictures' in themes[0]));
});

test('only PNG files of the folder itself can be pictures', t => {
  for (const picture of ['../block.png', 'sub/block.png', 'C:\\block.png', 'block.jpg', 'https://example.invalid/block.png', 7])
    assert.throws(() => pack('A', [changed(t, theme => { theme.pictures.block = picture; })]), /not the name of a PNG file/, String(picture));
  assert.throws(() => pack('A', [changed(t, (theme, folder) => writeFileSync(join(folder, 'block.png'), 'GIF89a'))]), /block\.png: not a PNG/);
  assert.throws(() => pack('A', [changed(t, (theme, folder) => rmSync(join(folder, 'block.png')))]), /ENOENT/);
});

test('a problem is named with its file, and nothing is written', t => {
  const folder = changed(t, () => {});
  writeFileSync(join(folder, 'theme.json'), '{');
  const out = join(folder, 'out.qnotchpack');
  const run = spawnSync(process.execPath, [script, '--name', 'A', '--out', out, folder], { encoding: 'utf8' });
  assert.equal(run.status, 1);
  assert.match(run.stderr, /theme\.json: /);
  assert.throws(() => readFileSync(out), /ENOENT/);
  assert.equal(spawnSync(process.execPath, [script, folder], { encoding: 'utf8' }).status, 2);
  assert.throws(() => pack('A', []), /1 to 8/);
  assert.throws(() => pack('A', Array(9).fill(blocks)), /1 to 8/);
});
