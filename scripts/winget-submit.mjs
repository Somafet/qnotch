import { execFileSync, spawnSync } from 'node:child_process';
import { pathToFileURL } from 'node:url';
import { parseArgs } from 'node:util';
import { wingetId } from './package-managers.mjs';
import { releasePolicy } from './release-policy.mjs';

// Keeps one open winget-pkgs pull request for QNotch at a time, so a rerun of the package-managers job opens no
// duplicate of its own version. Until the first one merges, that PR adds a new package, which only a moderator can
// approve; closing it for each release put QNotch back at the end of that queue, so releases leave it open instead.
const upstream = 'microsoft/winget-pkgs';
const packagePath = `manifests/${wingetId[0].toLowerCase()}/${wingetId.replace('.', '/')}`;
const titleVersion = new RegExp(`\\b${wingetId.replace('.', '\\.')} (?:version |v)(\\d+\\.\\d+\\.\\d+)\\b`);

const parts = version => version.split('.').map(Number);
function compare(a, b) {
  const [x, y] = [parts(a), parts(b)];
  for (let i = 0; i < 3; i++) if (x[i] !== y[i]) return x[i] - y[i];
  return 0;
}

// openPulls: this account's open PRs on winget-pkgs, as { number, title }. listed: whether winget-pkgs has any
// version of the package yet. Once it has, submits only when no open PR already carries this version or a newer
// one. Before that, any open PR is the new-package one waiting for review: the newest stays open and nothing is
// submitted (waiting marks a release it skips). The open PRs for older versions are closed in favour of the new or
// kept one, so a rerun also retries a cleanup that failed.
export function wingetPlan(openPulls, version, listed = true) {
  const ours = openPulls
    .map(pull => ({ ...pull, version: titleVersion.exec(pull.title)?.[1] }))
    .filter(pull => pull.version);
  const keep = listed ? version : ours.reduce((newest, pull) => compare(pull.version, newest) > 0 ? pull.version : newest, '0.0.0');
  const current = ours.find(pull => compare(pull.version, keep) >= 0);
  const supersede = ours.filter(pull => compare(pull.version, keep) < 0).map(pull => pull.number);
  if (!current) return { submit: true, supersede };
  return compare(current.version, version) < 0
    ? { submit: false, current: current.number, supersede, waiting: true }
    : { submit: false, current: current.number, supersede };
}

export function pullUrl(output) {
  return /https:\/\/github\.com\/microsoft\/winget-pkgs\/pull\/\d+/.exec(output)?.[0];
}

export function submit({ version, manifests, wingetcreate, token }, run = args => execFileSync('gh', args, {
  encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], env: { ...process.env, GH_TOKEN: token },
}), create = args => spawnSync(wingetcreate, args, { encoding: 'utf8' })) {
  let merged = [];
  try {
    // The package folder holds one folder per merged version, next to files such as .validation.
    merged = run(['api', `repos/${upstream}/contents/${packagePath}`, '--jq', '.[] | select(.type == "dir") | .name']).split(/\r?\n/).filter(Boolean);
  } catch (error) {
    if (!/HTTP 404/.test(error.message)) throw error; // Only a 404 means not merged yet; anything else may hide a merge.
  }
  if (merged.includes(version)) {
    console.log(`${wingetId} ${version} is already in winget-pkgs; skipped the winget submission.`);
    return 0;
  }
  const open = JSON.parse(run(['pr', 'list', '-R', upstream, '--author', '@me', '--state', 'open', '--search', `${wingetId} in:title`, '--json', 'number,title']));
  const plan = wingetPlan(open, version, merged.length > 0);
  let url = `https://github.com/${upstream}/pull/${plan.current}`;
  if (plan.submit) {
    const result = create(['submit', '--token', token, '--prtitle', `New version: ${wingetId} v${version}`, manifests]);
    process.stdout.write(result.stdout ?? '');
    process.stderr.write(result.stderr ?? '');
    if (result.status !== 0) return result.status ?? 1;
    url = pullUrl(result.stdout ?? '');
  } else if (plan.waiting) {
    console.log(`::warning::winget-pkgs#${plan.current} is still adding ${wingetId} to winget-pkgs; skipped the ${version} submission so that pull request keeps its place in the review queue. After it merges, the next release submits its version, or rerun this job if ${version} is still the latest.`);
  } else {
    console.log(`::warning::winget-pkgs#${plan.current} already submits ${wingetId} ${version} or newer; skipped the winget submission.`);
  }
  if (plan.supersede.length && !url) {
    console.log(`::warning::wingetcreate printed no pull request address; left winget-pkgs#${plan.supersede.join(', #')} open.`);
    return 0;
  }
  for (const number of plan.supersede) {
    try {
      run(['pr', 'close', String(number), '-R', upstream, '--comment', `Superseded by ${url}.`]);
      console.log(`Closed winget-pkgs#${number}, superseded by ${version}.`);
    } catch (error) {
      console.log(`::warning::Could not close winget-pkgs#${number}: ${error.message.split('\n')[0]}`);
    }
  }
  return 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  try {
    const { values } = parseArgs({ options: { tag: { type: 'string' }, manifests: { type: 'string' }, wingetcreate: { type: 'string' } } });
    if (!values.manifests || !values.wingetcreate) throw new Error('--tag, --manifests and --wingetcreate are required.');
    if (!process.env.WINGET_TOKEN) throw new Error('WINGET_TOKEN is not set.');
    const { version } = releasePolicy(values.tag, 'windows');
    process.exitCode = submit({ version, manifests: values.manifests, wingetcreate: values.wingetcreate, token: process.env.WINGET_TOKEN });
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}
