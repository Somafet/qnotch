import assert from 'node:assert/strict';
import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import test from 'node:test';
import { parse } from 'yaml';
import { caskSource, fetchSource, homebrewCask, writeCask } from '../../scripts/macos/homebrew-cask.mjs';
import { repository } from '../../scripts/release-policy.mjs';

const root = resolve(import.meta.dirname, '../..');
const sha = 'ab'.repeat(32);
const url = tag => `https://github.com/${repository}/releases/download/${tag}/QNotch-macos-arm64.dmg`;
function release(tag = 'macos-v0.9.0', overrides = {}, dmg = {}) {
  return {
    tag_name: tag, draft: false, prerelease: false, ...overrides,
    assets: [
      { name: 'QNotch-macos-arm64.zip', state: 'uploaded', size: 10, digest: `sha256:${'cd'.repeat(32)}`, browser_download_url: url(tag).replace('.dmg', '.zip') },
      { name: 'QNotch-macos-arm64.dmg', state: 'uploaded', size: 20, digest: `sha256:${sha.toUpperCase()}`, browser_download_url: url(tag), ...dmg },
    ],
  };
}
// The Windows latest and a newer Mac beta never count as the newest stable Mac release.
const others = [release('macos-v0.10.0-beta.1', { prerelease: true }), { tag_name: 'v1.4.0', draft: false, prerelease: false }];

test('the cask points at the verified disk image of the newest stable Mac release', () => {
  const source = caskSource(release(), [...others, release(), release('macos-v0.8.9')], 'macos-v0.9.0');
  assert.deepEqual(source, { tag: 'macos-v0.9.0', version: '0.9.0', url: url('macos-v0.9.0'), sha256: sha });
});

for (const [name, args, message] of [
  ['a prerelease tag', [release('macos-v0.9.0-beta.1', { prerelease: true }), [], 'macos-v0.9.0-beta.1'], /prerelease/],
  ['a Windows tag', [release('v0.9.0'), [], 'v0.9.0'], /belongs to windows/],
  ['a draft', [release('macos-v0.9.0', { draft: true }), [], 'macos-v0.9.0'], /not a published stable release/],
  ['an older release than the newest stable one', [release(), [release('macos-v0.10.0')], 'macos-v0.9.0'], /refusing to downgrade/],
  ['a disk image still uploading', [release('macos-v0.9.0', {}, { state: 'new' }), [], 'macos-v0.9.0'], /no verified/],
  ['a disk image without a digest', [release('macos-v0.9.0', {}, { digest: null }), [], 'macos-v0.9.0'], /no verified/],
  ['a disk image from another address', [release('macos-v0.9.0', {}, { browser_download_url: 'https://example.com/QNotch.dmg' }), [], 'macos-v0.9.0'], /no verified/],
]) {
  test(`the cask refuses ${name}`, () => assert.throws(() => caskSource(...args), message));
}

test('a prerelease tag is refused before GitHub is asked', () => {
  assert.throws(() => fetchSource('macos-v0.9.0-rc.1', () => assert.fail('GitHub was called')), /prerelease/);
});

test('the cask installs the app unchanged, defers updates to Sparkle and lists what zap removes', () => {
  const cask = homebrewCask({ version: '0.9.0', sha256: sha });
  assert.ok(cask.includes('cask "qnotch" do'));
  assert.ok(cask.includes('version "0.9.0"') && cask.includes(`sha256 "${sha}"`));
  // Interpolated by Homebrew, so the URL must resolve to exactly the asset the publisher verified.
  const template = /url "([^"]+)"/.exec(cask)[1];
  assert.equal(template.replace('#{version}', '0.9.0'), url('macos-v0.9.0'));
  assert.ok(!cask.includes('verified:'), 'Homebrew 6 deprecates verified: and warns on every install.');
  for (const text of ['homepage "https://qnot.ch/"', 'auto_updates true', 'depends_on arch: :arm64',
    'depends_on macos: :ventura', 'app "QNotch.app"', 'uninstall quit: "dev.qnotch.mac"', 'strategy :github_releases',
    '~/Library/Application Support/QNotch.Mac', '~/Library/Preferences/dev.qnotch.mac.plist']) {
    assert.ok(cask.includes(text), text);
  }
  // Matches Info.plist, so uninstall quits the right app and macOS 13 stays the floor.
  const plist = readFileSync(resolve(root, 'src/QNotch.Mac/Info.plist'), 'utf8');
  assert.ok(plist.includes('<key>CFBundleIdentifier</key><string>dev.qnotch.mac</string>'));
  assert.ok(plist.includes('<key>LSMinimumSystemVersion</key><string>13.0</string>'));
  assert.match('macos-v0.9.0', new RegExp(/regex\(\/(.+)\/i\)/.exec(cask)[1].replaceAll('\\\\', '\\')));
  assert.throws(() => homebrewCask({ version: '0.9.0-beta.1', sha256: sha }));
  assert.throws(() => homebrewCask({ version: '0.9.0', sha256: 'nope' }));
});

test('the cask is written where the tap keeps it', t => {
  const out = mkdtempSync(join(tmpdir(), 'qnotch homebrew ü '));
  t.after(() => rmSync(out, { recursive: true }));
  const path = writeCask({ version: '0.9.0', sha256: sha }, out);
  assert.equal(path, join(out, 'Casks', 'qnotch.rb'));
  assert.ok(readFileSync(path, 'utf8').includes('version "0.9.0"'));
});

test('the tap is updated after publication, for stable tags only, with the deploy key only in its own step', () => {
  const workflow = parse(readFileSync(resolve(root, '.github/workflows/release-macos.yml'), 'utf8'));
  const job = workflow.jobs.homebrew;
  assert.equal(job.needs, 'release');
  assert.equal(job.if, "github.repository == 'Somafet/qnotch' && !contains(github.ref_name, '-')");
  assert.ok(!job.permissions, 'The job only reads this repository; the deploy key writes the tap.');
  const steps = job.steps.filter(step => step.run);
  assert.ok(steps[0].run.includes('scripts/macos/homebrew-cask.mjs') && steps[0].run.includes('GITHUB_REF_NAME'));
  const using = Object.entries(workflow.jobs).flatMap(([name, item]) => item.steps
    .filter(step => JSON.stringify(step).includes('HOMEBREW_TAP_DEPLOY_KEY')).map(step => [name, step]));
  assert.equal(using.length, 1);
  const [name, push] = using[0];
  assert.equal(name, 'homebrew');
  for (const text of ['if [ -z "$HOMEBREW_TAP_DEPLOY_KEY" ]', 'git@github.com:Somafet/homebrew-tap.git', 'StrictHostKeyChecking=yes',
    'Casks/qnotch.rb', "trap 'rm -f \"$key\"' EXIT"]) {
    assert.ok(push.run.includes(text), text);
  }
});
