// Reruns a CI run whose Mac job never got a machine (docs/releases.md, Required checks).
// GitHub cancels a job that no hosted runner picks up within about 15 minutes: https://github.com/actions/runner-images/issues/15291
// Usage: node scripts/retry-unstarted-mac.mjs <run id> <attempt> [--dry-run]   (gh must be signed in; GITHUB_REPOSITORY names the repository)
// --dry-run prints the decision without waiting or rerunning.
import { execFileSync } from 'node:child_process';
import { setTimeout as sleep } from 'node:timers/promises';
import { pathToFileURL } from 'node:url';

/** Minutes to wait after each failed attempt before the next one. Its length is the number of retries. */
export const WAITS = [5, 15, 45];

/** True when the Mac job never started and nothing else failed, so a rerun cannot hide a real failure. */
export function neverGotMac(run, jobs) {
  // A run that a newer push replaced ends as cancelled, not failure.
  if (run.status !== 'completed' || run.conclusion !== 'failure') return false;
  const mac = jobs.find(job => job.name === 'macos');
  if (mac?.conclusion !== 'cancelled' || mac.runner_name || mac.steps?.length) return false;
  // build fails because the Mac job did not pass.
  return jobs.every(job => job === mac || job.name === 'build' || ['success', 'skipped'].includes(job.conclusion));
}

/** Why a rerun is no longer wanted after the wait, or null. Rerunning a replaced run would cancel the newer one. */
export function outdated(run, attempt, newest, openPulls) {
  if (run.run_attempt !== attempt || run.status !== 'completed') return 'someone already reran it';
  if (newest && newest.id !== run.id) return `a newer run replaced it: ${newest.id}`;
  if (run.event === 'pull_request' && !openPulls.length) return 'its pull request is closed';
  return null;
}

/** Decides, waits and reruns. `api` calls the GitHub REST API under repos/<repository>/. Returns what happened. */
export async function retry({ id, attempt, api, wait, dryRun = false }) {
  const minutes = WAITS[attempt - 1];
  if (minutes === undefined) return `Not retried: attempt ${attempt} was the last.`;
  const { jobs } = api(`actions/runs/${id}/attempts/${attempt}/jobs?per_page=100`);
  if (!neverGotMac(api(`actions/runs/${id}/attempts/${attempt}`), jobs)) return 'Not retried: the Mac job started, or something else failed.';
  if (dryRun) return `Would rerun in ${minutes} minutes.`;
  await wait(minutes);
  const run = api(`actions/runs/${id}`);
  const branch = encodeURIComponent(run.head_branch);
  // Forks can use the same branch name, so compare the repository the branch is in too.
  const newest = api(`actions/workflows/${run.workflow_id}/runs?event=${run.event}&branch=${branch}&per_page=50`)
    .workflow_runs.find(other => other.head_repository?.id === run.head_repository?.id);
  const pulls = run.event === 'pull_request' && run.head_repository
    ? api(`pulls?state=open&head=${run.head_repository.owner.login}:${branch}`) : [];
  const reason = outdated(run, attempt, newest, pulls);
  if (reason) return `Not retried: ${reason}.`;
  api(`actions/runs/${id}/rerun-failed-jobs`, 'POST');
  return `Started attempt ${attempt + 1}.`;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const [id, attempt] = process.argv.slice(2).map(Number);
  const repository = process.env.GITHUB_REPOSITORY;
  if (!Number.isSafeInteger(id) || !Number.isSafeInteger(attempt) || !repository) {
    console.error('Usage: GITHUB_REPOSITORY=<owner/name> node scripts/retry-unstarted-mac.mjs <run id> <attempt> [--dry-run]');
    process.exit(2);
  }
  console.log(await retry({
    id, attempt, dryRun: process.argv.includes('--dry-run'),
    api: (path, method = 'GET') => JSON.parse(execFileSync('gh', ['api', '-X', method, `repos/${repository}/${path}`],
      { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 }) || 'null'),
    wait: minutes => {
      console.log(`The Mac job never got a machine. Rerunning in ${minutes} minutes.`);
      return sleep(minutes * 60_000);
    },
  }));
}
