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

/**
 * Picks the disk image from GitHub's release list, newest first.
 * @param {{ tag_name: string; draft: boolean; prerelease: boolean; assets?: { name: string; size: number; browser_download_url: string }[] }[]} releases
 * @returns {{ name: string; size: number; browser_download_url: string } | undefined}
 */
export function macDmg(releases) {
  for (const r of releases) {
    if (r.draft || r.prerelease || !TAG.test(r.tag_name)) continue;
    const dmg = r.assets?.find(a => a.name === MAC_DMG && a.browser_download_url.startsWith(ASSET));
    if (dmg) return dmg;
  }
  return undefined;
}
