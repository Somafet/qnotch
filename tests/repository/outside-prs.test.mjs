import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import test from 'node:test';
import { parse } from 'yaml';

const workflow = parse(readFileSync(resolve(import.meta.dirname, '../../.github/workflows/outside-prs.yml'), 'utf8'));
const job = workflow.jobs.evaluate;

test('only a pull request someone else opened starts an evaluation', () => {
  assert.deepEqual(workflow.on, { pull_request_target: { types: ['opened'] } });
  assert.ok(job.if.includes("github.repository == 'Somafet/qnotch'"));
  assert.ok(job.if.includes("user.login != 'Somafet'"), "The task's own pull requests must not start another evaluation.");
  assert.ok(job.if.includes("user.type != 'Bot'"));
});

test('the job holds a secret, so it never touches the code or text of the pull request', () => {
  assert.deepEqual(workflow.permissions, {});
  assert.equal(job.permissions, undefined);
  assert.ok(job.steps.every(step => !step.uses), 'No checkout and no other actions.');
  assert.ok(job.steps.every(step => !step.run.includes('${{')), 'Event values reach the shell only through env.');
  const values = job.steps.flatMap(step => Object.values(step.env));
  assert.deepEqual(values, ['${{ github.event.pull_request.number }}', '${{ secrets.PR_EVALUATION_TOKEN }}']);
});

test('it sends only the number, and fails when the token is missing or the request is refused', () => {
  // Stands in for curl: prints the body to stderr, then exits as told.
  const start = env => spawnSync('bash', ['-e', '-c', `curl() { printf '%s' "\${@: -1}" >&2; return "$CURL_EXIT"; }\n${job.steps[0].run}`],
    { env: { ...process.env, NUMBER: '12', TOKEN: 'secret', CURL_EXIT: '0', ...env }, encoding: 'utf8' });
  const sent = start({});
  assert.equal(sent.status, 0);
  assert.deepEqual(JSON.parse(sent.stderr), { text: 'PR 12' });
  assert.notEqual(start({ CURL_EXIT: '22' }).status, 0);
  const missing = start({ TOKEN: '' });
  assert.notEqual(missing.status, 0);
  assert.equal(missing.stderr, '', 'Nothing is sent without a token.');
});
