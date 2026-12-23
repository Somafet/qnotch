import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { cpSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import test from 'node:test';
import { pack, readEntry } from '../../scripts/theme-pack.mjs';

const fixtures = resolve(import.meta.dirname, '../fixtures/themes/pictures');
const script = resolve(import.meta.dirname, '../../scripts/theme-pack.mjs');
const blocks = join(fixtures, 'blocks'), block = join(fixtures, 'block');

/** The example theme or pet in a folder of its own, changed. */
function changed(t, change, from = blocks) {
  const folder = mkdtempSync(join(tmpdir(), 'qnotch-theme-'));
  t.after(() => rmSync(folder, { recursive: true, force: true }));
  cpSync(from, folder, { recursive: true });
  const file = join(folder, from === block ? 'pet.json' : 'theme.json');
  const entry = JSON.parse(readFileSync(file, 'utf8'));
  change(entry, folder);
  writeFileSync(file, JSON.stringify(entry));
  return folder;
}

test('the example folders make exactly the shared fixture', t => {
  const fixture = readFileSync(join(fixtures, 'valid/blocks.qnotchpack'));
  assert.deepEqual(Buffer.from(pack('Examples', [blocks, block])), fixture);
  assert.deepEqual(Buffer.from(pack('Examples', [block, blocks])), fixture, 'a pet is never an entry of themes');
  const out = join(changed(t, () => {}), 'out.qnotchpack');
  const run = spawnSync(process.execPath, [script, '--name', 'Examples', '--out', out, blocks, block], { encoding: 'utf8' });
  assert.equal(run.status, 0, run.stderr);
  assert.deepEqual(readFileSync(out), fixture);
});

test('a theme without pictures goes in as it is, and the order is the order of the folders', t => {
  const plain = changed(t, theme => { theme.name = 'Plain'; for (const key of ['pictures', 'pill', 'frames']) delete theme[key]; });
  const collection = JSON.parse(pack('Two', [plain, blocks]));
  const { version, name, themes } = collection;
  assert.deepEqual([version, name, themes.map(theme => theme.name)], [2, 'Two', ['Plain', 'Blocks']]);
  assert.ok(!('pictures' in themes[0]) && !('pets' in collection));
});

test('one pet without a collection name is the file of a built-in pet', t => {
  const out = join(changed(t, () => {}), 'pet.json.out');
  const run = spawnSync(process.execPath, [script, '--out', out, block], { encoding: 'utf8' });
  assert.equal(run.status, 0, run.stderr);
  assert.deepEqual(JSON.parse(readFileSync(out, 'utf8')), readEntry(block));
  assert.equal(readEntry(block).name, 'Block');
  for (const folders of [[blocks], [block, block]]) assert.equal(spawnSync(process.execPath, [script, '--out', out, ...folders], { encoding: 'utf8' }).status, 2);
});

test('only PNG files of the folder itself can be pictures', t => {
  for (const picture of ['../block.png', 'sub/block.png', 'C:\\block.png', 'block.jpg', 'https://example.invalid/block.png', 7])
    assert.throws(() => pack('A', [changed(t, theme => { theme.pictures.card = picture; })]), /not the name of a PNG file/, String(picture));
  assert.throws(() => pack('A', [changed(t, (theme, folder) => writeFileSync(join(folder, 'card.png'), 'GIF89a'))]), /card\.png: not a PNG/);
  assert.throws(() => pack('A', [changed(t, (theme, folder) => rmSync(join(folder, 'card.png')))]), /ENOENT/);
  assert.throws(() => pack('A', [blocks, changed(t, pet => { pet.pictures.block = '../block.png'; }, block)]), /pet\.json: "block" is not the name of a PNG file/);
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
  assert.throws(() => pack('A', [block]), /1 to 8/);
  assert.throws(() => pack('A', [blocks, ...Array(9).fill(block)]), /at most 8 pets/);
});
