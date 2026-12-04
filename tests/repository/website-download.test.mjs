// The Mac download: qnot.ch/download/QNotch-macos-arm64.dmg redirects to the newest stable Mac release's disk image,
// and the site's Mac buttons link there.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import worker, * as entry from '../../website/edge/worker.js';
import { MAC_DMG, MAC_PATH, MAC_RELEASES } from '../../website/edge/mac-release.js';

const { download } = entry;

const base = 'https://github.com/Somafet/qnotch/releases/download';
const release = (tag, { draft = false, prerelease = false, assets = [MAC_DMG] } = {}) => ({
  tag_name: tag,
  draft,
  prerelease,
  assets: assets.map(name => ({ name, size: 8786449, browser_download_url: `${base}/${tag}/${name}` })),
});

// A stand-in for the Workers cache: what put stores, match returns.
function memoryCache() {
  const kept = new Map();
  return {
    kept,
    put: async (key, response) => { kept.set(String(key), await response.text()); },
    match: async key => (kept.has(String(key)) ? new Response(kept.get(String(key))) : undefined),
  };
}

async function get(path, answer, init = {}, { cache = memoryCache(), token } = {}) {
  const calls = [];
  const send = async (url, options) => {
    calls.push({ url, options });
    if (answer instanceof Error) throw answer;
    return answer;
  };
  const response = await download(new Request(`https://qnot.ch${path}`, init), { send, cache, token });
  return { response, calls, cache };
}
const json = body => new Response(JSON.stringify(body), { status: 200, headers: { 'content-type': 'application/json' } });

test('redirects to the newest stable Mac disk image, skipping Windows, drafts, prereleases and releases without one', async () => {
  const { response, calls } = await get(MAC_PATH, json([
    release('macos-v1.0.0', { draft: true }),
    release('v0.14.0', { assets: ['QNotch-self-contained.zip'] }),
    release('macos-v0.10.0-beta.1', { prerelease: true }),
    release('macos-v0.9.1', { assets: ['QNotch-macos-arm64.zip'] }),
    release('macos-v0.9.0'),
    release('macos-v0.8.0'),
  ]));
  assert.equal(response.status, 302);
  assert.equal(response.headers.get('location'), `${base}/macos-v0.9.0/${MAC_DMG}`);
  assert.equal(response.headers.get('cache-control'), 'public, max-age=300');
  assert.equal(calls.length, 1);
  assert.match(calls[0].url, /^https:\/\/api\.github\.com\/repos\/Somafet\/qnotch\/releases\?/);
  assert.ok(calls[0].options.headers['user-agent'], 'GitHub refuses API requests without a User-Agent');
  assert.equal(calls[0].options.headers.authorization, undefined);
  // GitHub's list is kept for five minutes, a refusal or an error not at all.
  assert.deepEqual(calls[0].options.cf, { cacheTtlByStatus: { '200-299': 300, '300-599': -1 }, cacheEverything: true });
});

test('the highest version wins, wherever GitHub lists it', async () => {
  // GitHub orders by the tagged commit's date, so a hotfix on an older commit can come later in the list.
  const { response } = await get(MAC_PATH, json([release('macos-v0.9.0'), release('macos-v0.10.0'), release('macos-v0.9.1')]));
  assert.equal(response.headers.get('location'), `${base}/macos-v0.10.0/${MAC_DMG}`);
});

test('sends the GitHub token when the Worker has one', async () => {
  const { calls } = await get(MAC_PATH, json([release('macos-v0.9.0')]), {}, { token: 'read-only' });
  assert.equal(calls[0].options.headers.authorization, 'Bearer read-only');
});

test('when GitHub fails, the last disk image it named still downloads', async () => {
  const cache = memoryCache();
  await get(MAC_PATH, json([release('macos-v0.9.0')]), {}, { cache });
  const { response } = await get(MAC_PATH, new Response('rate limited', { status: 403 }), {}, { cache });
  assert.equal(response.status, 302);
  assert.equal(response.headers.get('location'), `${base}/macos-v0.9.0/${MAC_DMG}`);
});

test('a pulled release is not served from the last good answer', async () => {
  const cache = memoryCache();
  await get(MAC_PATH, json([release('macos-v0.9.0')]), {}, { cache });
  // GitHub answers, but no release has a disk image any more.
  const { response } = await get(MAC_PATH, json([release('v0.13.0', { assets: ['QNotch.exe'] })]), {}, { cache });
  assert.equal(response.headers.get('location'), MAC_RELEASES);
});

test('a kept answer that is not one of this repository’s disk images is ignored', async () => {
  const cache = memoryCache();
  cache.kept.set('https://qnot.ch/download/.last-good-mac', 'https://example.com/evil.dmg');
  const { response } = await get(MAC_PATH, new Response('rate limited', { status: 403 }), {}, { cache });
  assert.equal(response.headers.get('location'), MAC_RELEASES);
});

test('never hands out a file from somewhere else', async () => {
  const foreign = release('macos-v0.9.0');
  foreign.assets[0].browser_download_url = `https://example.com/${MAC_DMG}`;
  const { response } = await get(MAC_PATH, json([foreign]));
  assert.equal(response.headers.get('location'), MAC_RELEASES);
});

for (const [name, answer] of [
  ['GitHub fails', new Response('rate limited', { status: 403 })],
  ['GitHub is unreachable', new TypeError('fetch failed')],
  ['no release has a disk image', json([release('v0.13.0', { assets: ['QNotch.exe'] })])],
]) {
  test(`goes to the Mac releases page, uncached, when ${name} and no earlier answer is kept`, async () => {
    const { response } = await get(MAC_PATH, answer);
    assert.equal(response.status, 302);
    assert.equal(response.headers.get('location'), MAC_RELEASES);
    assert.equal(response.headers.get('cache-control'), 'no-store');
  });
}

test('answers HEAD, refuses other methods and paths without asking GitHub', async () => {
  assert.equal((await get(MAC_PATH, json([release('macos-v0.9.0')]), { method: 'HEAD' })).response.status, 302);
  for (const [path, init, status] of [
    [MAC_PATH, { method: 'POST', body: 'x' }, 405],
    ['/download/QNotch-self-contained.zip', {}, 404],
    ['/download/', {}, 404],
    [`${MAC_PATH}/x`, {}, 404],
  ]) {
    const { response, calls } = await get(path, json([]), init);
    assert.equal(response.status, status, path);
    assert.equal(calls.length, 0, path);
  }
});

test('the Worker module exports only functions, which wrangler dev needs to start', () => {
  for (const [name, value] of Object.entries(entry)) assert.equal(typeof value === 'function' || name === 'default', true, name);
});

test('the Worker sends /download/ to the redirect and everything else to the relay', async () => {
  assert.equal((await worker.fetch(new Request('https://qnot.ch/download/other.dmg'))).status, 404);
  assert.equal((await worker.fetch(new Request('https://qnot.ch/qn/anything'))).status, 404);
  const routes = readFileSync(new URL('../../website/edge/wrangler.toml', import.meta.url), 'utf8');
  assert.match(routes, /pattern = "qnot\.ch\/download\/\*"/);
  assert.match(routes, /pattern = "qnot\.ch\/qn\/\*"/);
});

test('the site links its Mac buttons to the redirect', () => {
  const releases = readFileSync(new URL('../../website/src/lib/releases.ts', import.meta.url), 'utf8');
  assert.match(releases, /export const MAC_LINK = `https:\/\/qnot\.ch\$\{MAC_PATH\}`;/);
  assert.equal(MAC_PATH, `/download/${MAC_DMG}`);
  // Each return of macDownload hands out the redirect, never a release file.
  const body = releases.slice(releases.indexOf('async function macDownload'), releases.indexOf('// winget'));
  assert.deepEqual([...body.matchAll(/url: (\w+)/g)].map(m => m[1]), ['MAC_LINK', 'MAC_LINK']);
});

test('a click on the Mac button still counts as a Mac download', () => {
  // The buttons point at qnot.ch now, and linkClick stops at any host other than GitHub after this check.
  const stats = readFileSync(new URL('../../website/src/scripts/stats.ts', import.meta.url), 'utf8');
  const qnotch = stats.indexOf("url.hostname === 'qnot.ch' && url.pathname === MAC_PATH) return track('download_clicked', { platform: 'mac', channel: 'dmg', placement: placement ?? 'other' }, true);");
  assert.ok(qnotch > 0, 'linkClick tracks the qnot.ch Mac link');
  assert.ok(qnotch < stats.indexOf("if (url.hostname !== 'github.com') return;"));
});
