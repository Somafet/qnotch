// Which file the Mac download is: the disk image of the newest stable macos-vX.Y.Z release. Never /releases/latest,
// which is Windows. Shared by the site build (src/lib/releases.ts) and the Worker's /download/ redirect (worker.js).

export const MAC_DMG = 'QNotch-macos-arm64.dmg';
// The site's stable link to it on qnot.ch, answered by the Worker.
export const MAC_PATH = `/download/${MAC_DMG}`;
// Where the Worker sends a visitor when GitHub can't be asked: the Mac releases, newest first.
export const MAC_RELEASES = 'https://github.com/Somafet/qnotch/releases?q=macos-v&expanded=true';
const TAG = /^macos-v\d+\.\d+\.\d+$/;
// Only files from this repository's releases are ever handed out.
const ASSET = 'https://github.com/Somafet/qnotch/releases/download/';
export const isMacAsset = url => typeof url === 'string' && url.startsWith(ASSET) && url.endsWith(`/${MAC_DMG}`);

const version = tag => tag.slice('macos-v'.length).split('.').map(Number);
const newer = (a, b) => { const x = version(a), y = version(b); return x[0] - y[0] || x[1] - y[1] || x[2] - y[2]; };

/**
 * Picks the disk image of the highest stable Mac version. GitHub orders its list by the tagged commit's date, so a
 * hotfix tagged on an older commit can come after a newer release; the version decides, not the position.
 * @param {{ tag_name: string; draft: boolean; prerelease: boolean; assets?: { name: string; size: number; browser_download_url: string }[] }[]} releases
 * @returns {{ name: string; size: number; browser_download_url: string } | undefined}
 */
export function macDmg(releases) {
  let best;
  for (const r of releases) {
    if (r.draft || r.prerelease || !TAG.test(r.tag_name)) continue;
    const dmg = r.assets?.find(a => a.name === MAC_DMG && isMacAsset(a.browser_download_url));
    if (dmg && (!best || newer(r.tag_name, best.tag) > 0)) best = { tag: r.tag_name, dmg };
  }
  return best?.dmg;
}
