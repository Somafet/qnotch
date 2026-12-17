import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import test from 'node:test';
import { parse } from 'yaml';
import { neverGotMac, outdated, retry, WAITS } from '../../scripts/retry-unstarted-mac.mjs';

const failed = { id: 7, workflow_id: 1, run_attempt: 1, status: 'completed', conclusion: 'failure', event: 'pull_request',
  head_branch: 'fix/a b', head_repository: { id: 3, owner: { login: 'someone' } } };
const jobs = (mac = {}, others = {}) => [
  { name: 'changes', conclusion: 'success' }, { name: 'windows', conclusion: others.windows ?? 'skipped' },
  { name: 'macos', conclusion: 'cancelled', runner_name: '', steps: [], ...mac },
  { name: 'repository', conclusion: others.repository ?? 'success' }, { name: 'website', conclusion: 'success' },
  { name: 'build', conclusion: 'failure' },
];

test('only a Mac job that never got a machine counts, and only when nothing else failed', () => {
  assert.ok(neverGotMac(failed, jobs()));
  assert.ok(!neverGotMac({ ...failed, conclusion: 'cancelled' }, jobs()), 'replaced by a newer push');
  assert.ok(!neverGotMac({ ...failed, status: 'in_progress', conclusion: null }, jobs()));
  assert.ok(!neverGotMac(failed, jobs({ conclusion: 'failure', runner_name: 'GitHub Actions 1', steps: [{}] })), 'real failure');
  assert.ok(!neverGotMac(failed, jobs({ runner_name: 'GitHub Actions 1', steps: [{}] })), 'timed out while running');
  assert.ok(!neverGotMac(failed, jobs({ conclusion: 'skipped' })));
  assert.ok(!neverGotMac(failed, jobs({}, { windows: 'failure' })));
  assert.ok(!neverGotMac(failed, jobs({}, { repository: 'failure' })));
  assert.ok(!neverGotMac(failed, jobs().filter(job => job.name !== 'macos')));
});

test('a run is not rerun once it is replaced, already rerun, or its pull request is closed', () => {
  assert.equal(outdated(failed, 1, { id: 7 }, [{}]), null);
  assert.match(outdated(failed, 1, { id: 8 }, [{}]), /newer run/);
  assert.match(outdated({ ...failed, run_attempt: 2 }, 1, { id: 7 }, [{}]), /already reran/);
  assert.match(outdated({ ...failed, status: 'queued' }, 1, { id: 7 }, [{}]), /already reran/);
  assert.match(outdated(failed, 1, { id: 7 }, []), /closed/);
  assert.equal(outdated({ ...failed, event: 'push' }, 1, { id: 7 }, []), null);
});

function github({ newest = 7, pulls = [{}], macJobs = jobs() } = {}) {
  const calls = [];
  const api = (path, method = 'GET') => {
    calls.push(`${method} ${path}`);
    if (path.includes('/jobs?')) return { jobs: macJobs };
    if (path.startsWith('actions/workflows/')) return { workflow_runs: [{ id: 99, head_repository: { id: 4 } }, { id: newest, head_repository: { id: 3 } }] };
    if (path.startsWith('pulls?')) return pulls;
    return method === 'POST' ? null : failed;
  };
  return { api, reran: () => calls.filter(call => call.startsWith('POST')), calls };
}

test('retry waits, then reruns the failed jobs once', async () => {
  const waits = [];
  const wait = async minutes => { waits.push(minutes); };
  const gh = github();
  assert.equal(await retry({ id: 7, attempt: 1, api: gh.api, wait }), 'Started attempt 2.');
  assert.deepEqual(waits, [WAITS[0]]);
  assert.deepEqual(gh.reran(), ['POST actions/runs/7/rerun-failed-jobs']);
  assert.ok(gh.calls.some(call => call.includes('head=someone:fix%2Fa%20b')), 'Branch names are escaped.');

  for (const [options, attempt, dryRun] of [[{ newest: 8 }, 1], [{ pulls: [] }, 1], [{}, WAITS.length + 1], [{}, 1, true],
    [{ macJobs: jobs({ conclusion: 'failure', runner_name: 'GitHub Actions 1' }) }, 1]]) {
    const other = github(options);
    await retry({ id: 7, attempt, api: other.api, wait, dryRun });
    assert.deepEqual(other.reran(), [], JSON.stringify(options));
  }
});

test('the retry workflow follows CI, runs only trusted code and allows every wait to finish', () => {
  const workflow = parse(readFileSync(resolve(import.meta.dirname, '../../.github/workflows/retry-mac.yml'), 'utf8'));
  const ci = parse(readFileSync(resolve(import.meta.dirname, '../../.github/workflows/ci.yml'), 'utf8'));
  assert.deepEqual(workflow.on, { workflow_run: { workflows: [ci.name], types: ['completed'] } });
  assert.deepEqual(workflow.permissions, {});
  const job = workflow.jobs.retry;
  assert.deepEqual(job.permissions, { actions: 'write', contents: 'read', 'pull-requests': 'read' });
  assert.ok(job.if.includes("github.repository == 'Somafet/qnotch'") && job.if.includes("conclusion == 'failure'"));
  assert.ok(job.if.includes(`run_attempt < ${WAITS.length + 1}`));
  assert.ok(job['timeout-minutes'] > Math.max(...WAITS));
  const checkout = job.steps.find(step => step.uses?.startsWith('actions/checkout@'));
  assert.equal(checkout.with, undefined, 'Check out main, never the pull request.');
  assert.ok(!job.steps.some(step => step.run?.includes('${{')), 'Event values reach the shell only through env.');
});
