// The install count on qnot.ch: the Worker's /qn/installs runs one fixed PostHog query and keeps the answer, and the
// site rounds it down.
import assert from 'node:assert/strict';
import test from 'node:test';
import worker, { installs, installsQuery } from '../../website/edge/worker.js';
import { installsLabel } from '../../website/src/lib/installs.ts';

function fakeCache() {
  const store = new Map();
  return {
    store,
    match: async req => store.get(req.url)?.clone(),
    put: async (req, res) => { store.set(req.url, res); },
  };
}

function posthog(body, status = 200) {
  const calls = [];
  const send = async (url, options) => {
    calls.push({ url, options });
    return new Response(JSON.stringify(body), { status });
  };
  return { calls, send };
}

const get = (method = 'GET') => new Request('https://qnot.ch/qn/installs', { method });

test('installs asks PostHog once with the read key, answers the count and keeps it for a day', async () => {
  const cache = fakeCache();
  const { calls, send } = posthog({ results: [[896]] });
  const env = { POSTHOG_QUERY_KEY: 'phx_test', INSTALLS_EXCLUDE: 'abc123' };

  const first = await installs(get(), env, { send, cache });
  assert.equal(first.status, 200);
  assert.deepEqual(await first.json(), { installs: 896 });
  assert.match(first.headers.get('cache-control'), /s-maxage=86400/);
  assert.equal(calls.length, 1);
  const [{ url, options }] = calls;
  assert.equal(url, 'https://eu.posthog.com/api/projects/327250/query/');
  assert.equal(options.method, 'POST');
  assert.equal(options.headers.authorization, 'Bearer phx_test');
  const { query } = JSON.parse(options.body);
  assert.equal(query.kind, 'HogQLQuery');
  assert.equal(query.query, installsQuery('abc123'));

  const second = await installs(get(), env, { send, cache });
  assert.deepEqual(await second.json(), { installs: 896 });
  assert.equal(calls.length, 1, 'the second request comes from the cache');
});

test('installs answers 503 without a key, on a PostHog error or a bad answer, and keeps that only briefly', async () => {
  for (const [env, body, status] of [
    [{}, { results: [[1]] }, 200],
    [{ POSTHOG_QUERY_KEY: 'k' }, { detail: 'nope' }, 403],
    [{ POSTHOG_QUERY_KEY: 'k' }, { results: [['many']] }, 200],
    [{ POSTHOG_QUERY_KEY: 'k' }, { results: [] }, 200],
  ]) {
    const { send } = posthog(body, status);
    const res = await installs(get(), env, { send, cache: fakeCache() });
    assert.equal(res.status, 503);
    assert.match(res.headers.get('cache-control'), /max-age=0, s-maxage=300/);
  }
  const failing = async () => { throw new Error('offline'); };
  assert.equal((await installs(get(), { POSTHOG_QUERY_KEY: 'k' }, { send: failing, cache: fakeCache() })).status, 503);
});

test('installs answers only GET and HEAD', async () => {
  const { calls, send } = posthog({ results: [[1]] });
  for (const method of ['POST', 'PUT', 'DELETE']) {
    assert.equal((await installs(get(method), { POSTHOG_QUERY_KEY: 'k' }, { send, cache: fakeCache() })).status, 405, method);
  }
  assert.equal(calls.length, 0);
});

test('the Worker sends /qn/installs to the count and everything else under /qn to the relay', async () => {
  const relayed = await worker.fetch(new Request('https://qnot.ch/qn/installs/', { method: 'GET' }), {});
  assert.equal(relayed.status, 404, 'a near miss is the relay 404, not the count');
});

test('the query counts install IDs, leaves out test runs, and takes only well-formed excluded IDs', () => {
  const q = installsQuery(' 9a7f, bad id, x\'); DROP, diag-1 ');
  assert.match(q, /uniqExact\(properties\.install_id\)/);
  assert.match(q, /event IN \('qnotch_action', 'qnotch_active'\)/);
  assert.match(q, /'validation'/);
  assert.match(q, /'diagnostic-'/);
  assert.match(q, /distinct_id NOT IN \('9a7f', 'diag-1'\)/);
  assert.match(q, /install_id NOT IN \('9a7f', 'diag-1'\)/);
  assert.doesNotMatch(installsQuery(''), /NOT IN \(/);
});

test('the label rounds down and hides small numbers', () => {
  assert.equal(installsLabel(896), '890+ installs');
  assert.equal(installsLabel(100), '100+ installs');
  assert.equal(installsLabel(1234), '1,200+ installs');
  assert.equal(installsLabel(23456), '23,000+ installs');
  for (const n of [99, 0, -5, 12.5, '900', undefined, null]) assert.equal(installsLabel(n), '', String(n));
});
