import { execFileSync } from 'node:child_process';
import { mkdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { parseArgs } from 'node:util';
import { releasePolicy, repository } from '../release-policy.mjs';

// The Homebrew cask in Somafet/homebrew-tap installs the notarized disk image of a published stable Mac release,
// unchanged. It never changes release assets or names. Sparkle updates installed copies, so the cask is auto_updates.
export const tap = 'Somafet/homebrew-tap';
export const caskName = 'qnotch';
const asset = 'QNotch-macos-arm64.dmg';
const stableTag = /^macos-v\d+\.\d+\.\d+$/;

function gh(args) {
  return execFileSync('gh', args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
}

function compare(a, b) {
  const [x, y] = [a, b].map(version => version.split('.').map(Number));
  return x.map((n, i) => n - y[i]).find(n => n !== 0) ?? 0;
}

// The release must be the newest published stable Mac release, so a rerun of an old tag can never downgrade the
// cask. Its digest is the one the publisher compared with the local build.
function stablePolicy(tag) {
  const policy = releasePolicy(tag, 'macos');
  if (policy.prerelease) throw new Error(`${tag} is a prerelease; the Homebrew cask follows stable Mac releases only.`);
  return policy;
}

export function caskSource(release, releases, tag) {
  const policy = stablePolicy(tag);
  if (!release || release.draft || release.prerelease || release.tag_name !== tag) throw new Error(`${tag} is not a published stable release.`);
  const newest = releases
    .filter(item => !item.draft && !item.prerelease && stableTag.test(item.tag_name ?? ''))
    .map(item => releasePolicy(item.tag_name, 'macos').version)
    .reduce((a, b) => (compare(a, b) >= 0 ? a : b), policy.version);
  if (newest !== policy.version) throw new Error(`${tag} is older than macos-v${newest}; refusing to downgrade the Homebrew cask.`);
  const dmg = release.assets?.find(item => item.name === asset);
  const url = `https://github.com/${repository}/releases/download/${tag}/${asset}`;
  const sha256 = /^sha256:([0-9a-f]{64})$/i.exec(dmg?.digest ?? '')?.[1];
  if (dmg?.state !== 'uploaded' || !(dmg.size > 0) || dmg.browser_download_url !== url || !sha256) {
    throw new Error(`${tag} has no verified ${asset}.`);
  }
  return { tag, version: policy.version, url, sha256: sha256.toLowerCase() };
}

export function homebrewCask({ version, sha256 }) {
  if (!/^\d+\.\d+\.\d+$/.test(version) || !/^[0-9a-f]{64}$/.test(sha256)) throw new Error('A cask needs a stable version and a SHA-256.');
  return `# Written by the QNotch release workflow after each stable Mac release:
# https://github.com/${repository}/blob/main/scripts/macos/homebrew-cask.mjs
cask "${caskName}" do
  version "${version}"
  sha256 "${sha256}"

  url "https://github.com/${repository}/releases/download/macos-v#{version}/${asset}"
  name "QNotch"
  desc "Notch for music, system stats, files, clipboard history and coding agents"
  homepage "https://qnot.ch/"

  livecheck do
    url :url
    regex(/^macos-v(\\d+(?:\\.\\d+)+)$/i)
    strategy :github_releases
  end

  auto_updates true
  depends_on arch: :arm64
  depends_on macos: :ventura

  app "QNotch.app"

  uninstall quit: "dev.qnotch.mac"

  zap trash: [
    "~/Library/Application Support/QNotch.Mac",
    "~/Library/Caches/dev.qnotch.mac",
    "~/Library/HTTPStorages/dev.qnotch.mac",
    "~/Library/Preferences/dev.qnotch.mac.plist",
    "~/Library/Saved Application State/dev.qnotch.mac.savedState",
  ]
end
`;
}

// <out>/Casks/qnotch.rb, the path the tap keeps it at.
export function writeCask(source, out) {
  const casks = join(out, 'Casks');
  mkdirSync(casks, { recursive: true });
  const path = join(casks, `${caskName}.rb`);
  writeFileSync(path, homebrewCask(source));
  return path;
}

export function fetchSource(tag, run = gh) {
  stablePolicy(tag);
  const release = JSON.parse(run(['api', `repos/${repository}/releases/tags/${encodeURIComponent(tag)}`]));
  const releases = JSON.parse(run(['api', `repos/${repository}/releases?per_page=100`]));
  return caskSource(release, releases, tag);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  try {
    const { values } = parseArgs({ options: { tag: { type: 'string' }, out: { type: 'string' } } });
    if (!values.out) throw new Error('--out is required.');
    const source = fetchSource(values.tag);
    console.log(`Wrote the Homebrew cask for ${source.version} to ${writeCask(source, values.out)}.`);
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}
