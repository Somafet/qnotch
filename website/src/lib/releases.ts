// What the download buttons and Other ways to install point at, checked once per build and shared by every page.
import { MAC_PATH, macDmg } from '../../edge/mac-release.js';

export const GH = 'https://github.com/Somafet/qnotch';
export const DL = `${GH}/releases/latest`;
// The paid Microsoft Store listing: the Windows site's main button. The same app, and buying it funds development.
export const STORE = 'https://apps.microsoft.com/detail/9MTFK5R4799F';

const token = () => import.meta.env.GITHUB_TOKEN ?? process.env.GITHUB_TOKEN;
const github = (path: string) => fetch(`https://api.github.com/repos/${path}`, {
  headers: { accept: 'application/vnd.github+json', ...(token() ? { authorization: `Bearer ${token()}` } : {}) },
  signal: AbortSignal.timeout(8000),
});

// Every Mac button points at the Worker's redirect (edge/worker.js), which sends the newest stable macos-v* disk image,
// so a Mac release needs no rebuild. The build still looks that release up for the size shown on the page; if GitHub
// can't be reached, the last known size stands in.
export const MAC_LINK = `https://qnot.ch${MAC_PATH}`;
const MAC_FALLBACK_MB = 8;
async function macDownload() {
  try {
    const res = await github('Somafet/qnotch/releases?per_page=40');
    if (!res.ok) throw new Error(`GitHub answered ${res.status}`);
    const dmg = macDmg(await res.json());
    if (!dmg) throw new Error('no stable Mac release with a disk image');
    return { url: MAC_LINK, mb: Math.max(1, Math.round(dmg.size / 1048576)) };
  } catch (e) {
    console.warn(`Mac download size: using ${MAC_FALLBACK_MB} MB (${(e as Error).message})`);
    return { url: MAC_LINK, mb: MAC_FALLBACK_MB };
  }
}

// winget, Scoop, Chocolatey and Homebrew show up only once they carry QNotch, so every command on the site works.
// If a source can't be reached, the channel stays hidden until the next build.
async function liveOnGitHub(name: string, path: string) {
  try {
    const res = await github(path);
    if (res.ok) return true;
    if (res.status !== 404) throw new Error(`GitHub answered ${res.status}`);
    console.info(`${name}: not published yet, left out of Other ways to install`);
  } catch (e) {
    console.warn(`${name}: left out of Other ways to install (${(e as Error).message})`);
  }
  return false;
}
// The community feed lists a package only after moderators approve it, not while it waits for review.
async function liveOnChocolatey() {
  try {
    const res = await fetch("https://community.chocolatey.org/api/v2/FindPackagesById()?id='qnotch'&$top=1", {
      signal: AbortSignal.timeout(8000),
    });
    if (!res.ok) throw new Error(`Chocolatey answered ${res.status}`);
    if ((await res.text()).includes('<entry')) return true;
    console.info('Chocolatey: not approved yet, left out of Other ways to install');
  } catch (e) {
    console.warn(`Chocolatey: left out of Other ways to install (${(e as Error).message})`);
  }
  return false;
}

let checked: ReturnType<typeof check> | undefined;
async function check() {
  const [mac, winget, scoop, chocolatey, homebrew] = await Promise.all([
    macDownload(),
    liveOnGitHub('winget', 'microsoft/winget-pkgs/contents/manifests/s/Somafet/QNotch'),
    liveOnGitHub('Scoop', 'Somafet/scoop-bucket/contents/bucket/qnotch.json'),
    liveOnChocolatey(),
    liveOnGitHub('Homebrew', 'Somafet/homebrew-tap/contents/Casks/qnotch.rb'),
  ]);
  return { mac, winget, scoop, chocolatey, homebrew };
}
export const releases = () => (checked ??= check());
