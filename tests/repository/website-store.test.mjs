import assert from 'node:assert/strict';
import { createHmac } from 'node:crypto';
import test from 'node:test';
import { handle, linksEmail, packsIn, verifySignature } from '../../website/store/worker.js';

const SECRET = 'test-webhook-secret';
const NOW = new Date('2026-12-21T10:00:00Z');
const TXN = 'txn_01maaskppz2y200810rk45m4aq';
const OTHER_TXN = 'txn_01maaskppz2y200810rk45m4zz';
const PRICE = { id: 'pri_01maaskppz2y200810rk45m4aq', custom_data: { qnotch_item: 'theme-pack-1' } };

function sign(body, at = NOW, secret = SECRET) {
  const ts = Math.floor(at.getTime() / 1000);
  return `ts=${ts};h1=${createHmac('sha256', secret).update(`${ts}:${body}`).digest('hex')}`;
}

/** An in-memory stand-in for the D1 order store, with the same methods as d1Store(). */
function fakeStore() {
  const rows = [];
  return {
    rows,
    createOrder: async ({ txn, item, token, customerId, createdAt }) => {
      if (!rows.some(r => r.txn === txn && r.item === item)) {
        rows.push({ txn, item, token, customer_id: customerId, email: null, created_at: createdAt, emailed_at: null, refunded_at: null, downloads: 0, last_download_at: null });
      }
    },
    ordersFor: async txn => rows.filter(r => r.txn === txn).map(r => ({ ...r })),
    orderByToken: async token => rows.find(r => r.token === token) ?? null,
    markEmailed: async (txn, email, at) => rows.filter(r => r.txn === txn).forEach(r => { r.email = email; r.emailed_at ??= at; }),
    markRefunded: async (txn, at) => rows.filter(r => r.txn === txn).forEach(r => { r.refunded_at = at; }),
    countDownload: async (txn, item, at) => rows.filter(r => r.txn === txn && r.item === item).forEach(r => { r.downloads += 1; r.last_download_at = at; }),
  };
}

/** Fake Paddle and Resend: records every request, answers from `answers` by URL prefix. */
function fakeSend(answers = {}) {
  const calls = [];
  const send = async (url, init = {}) => {
    calls.push({ url, init });
    const key = Object.keys(answers).find(prefix => url.startsWith(prefix));
    const answer = key ? answers[key] : { status: 200, body: {} };
    return new Response(JSON.stringify(answer.body ?? {}), { status: answer.status ?? 200 });
  };
  return { send, calls };
}

const paddleOk = { 'https://api.paddle.com/customers/': { body: { data: { id: 'ctm_1', email: 'buyer@example.com' } } } };

function env(extra = {}) {
  const file = new TextEncoder().encode('{"format":"qnotchpack"}');
  return {
    PADDLE_WEBHOOK_SECRET: SECRET,
    PADDLE_API_KEY: 'test-paddle-api-key',
    RESEND_API_KEY: 'test-resend-key',
    PACKS: { get: async key => (key === 'theme-pack-1.qnotchpack' ? { body: file, size: file.length } : null) },
    ...extra,
  };
}

function webhookRequest(event, { signature } = {}) {
  const body = JSON.stringify(event);
  return new Request('https://qnot.ch/store/paddle', {
    method: 'POST',
    headers: { 'content-type': 'application/json', 'paddle-signature': signature ?? sign(body) },
    body,
  });
}

const completedEvent = (items = [{ price: PRICE, quantity: 1 }], id = TXN) => ({
  event_id: 'evt_1', event_type: 'transaction.completed', occurred_at: NOW.toISOString(),
  data: { id, status: 'completed', customer_id: 'ctm_1', items },
});

test('a signature is accepted only with the right secret, body and a recent timestamp', async () => {
  const body = '{"a":1}';
  assert.equal(await verifySignature(body, sign(body), SECRET, NOW), true);
  assert.equal(await verifySignature(body, sign(body, NOW, 'other'), SECRET, NOW), false);
  assert.equal(await verifySignature('{"a":2}', sign(body), SECRET, NOW), false);
  assert.equal(await verifySignature(body, sign(body, new Date(NOW.getTime() - 10 * 60_000)), SECRET, NOW), false);
  assert.equal(await verifySignature(body, null, SECRET, NOW), false);
  // During a secret rotation Paddle sends one h1 per secret.
  const ts = Math.floor(NOW.getTime() / 1000);
  const two = `ts=${ts};h1=${'0'.repeat(64)};h1=${createHmac('sha256', SECRET).update(`${ts}:${body}`).digest('hex')}`;
  assert.equal(await verifySignature(body, two, SECRET, NOW), true);
});

test('a webhook without a valid signature changes nothing', async () => {
  const store = fakeStore();
  const { send, calls } = fakeSend(paddleOk);
  const res = await handle(webhookRequest(completedEvent(), { signature: 'ts=1;h1=00' }), { env: env(), store, send, now: () => NOW });
  assert.equal(res.status, 401);
  assert.equal(store.rows.length, 0);
  assert.equal(calls.length, 0);
});

test('only prices tagged with a known qnotch_item are packs', () => {
  assert.deepEqual(packsIn({ items: [{ price: PRICE }, { price: { id: 'pri_x' } }, { price: { custom_data: { qnotch_item: 'nope' } } }] }), ['theme-pack-1']);
  assert.deepEqual(packsIn({ items: [{ price: PRICE }, { price: PRICE }] }), ['theme-pack-1']);
  assert.deepEqual(packsIn({}), []);
});

test('a completed transaction makes an order and emails the link once, even when Paddle delivers it again', async () => {
  const store = fakeStore();
  const { send, calls } = fakeSend(paddleOk);
  const deps = { env: env(), store, send, now: () => NOW };

  assert.equal((await handle(webhookRequest(completedEvent()), deps)).status, 200);
  assert.equal(store.rows.length, 1);
  const [row] = store.rows;
  assert.match(row.token, /^[\w-]{43}$/);
  assert.equal(row.email, 'buyer@example.com');
  assert.equal(row.emailed_at, NOW.toISOString());

  const mail = calls.find(c => c.url === 'https://api.resend.com/emails');
  assert.equal(mail.init.headers['idempotency-key'], `order-${TXN}`);
  const sent = JSON.parse(mail.init.body);
  assert.deepEqual(sent.to, ['buyer@example.com']);
  assert.equal(sent.from, 'QNotch <hello@qnot.ch>');
  assert.ok(sent.text.includes(`https://qnot.ch/store/d/${row.token}`));

  // The same event again: same token, no second email.
  assert.equal((await handle(webhookRequest(completedEvent()), deps)).status, 200);
  assert.equal(store.rows.length, 1);
  assert.equal(store.rows[0].token, row.token);
  assert.equal(calls.filter(c => c.url === 'https://api.resend.com/emails').length, 1);
});

test('a transaction without a pack is ignored', async () => {
  const store = fakeStore();
  const { send, calls } = fakeSend(paddleOk);
  const res = await handle(webhookRequest(completedEvent([{ price: { id: 'pri_other' }, quantity: 1 }])), { env: env(), store, send, now: () => NOW });
  assert.equal(res.status, 200);
  assert.equal(store.rows.length, 0);
  assert.equal(calls.length, 0);
});

test('a failed customer lookup or email answers 500, so Paddle retries, and the retry sends it', async () => {
  const store = fakeStore();
  const failing = fakeSend({ 'https://api.paddle.com/': { status: 503 } });
  const res = await handle(webhookRequest(completedEvent()), { env: env(), store, send: failing.send, now: () => NOW });
  assert.equal(res.status, 500);
  assert.equal(store.rows.length, 1);
  assert.equal(store.rows[0].emailed_at, null);

  const noKey = await handle(webhookRequest(completedEvent()), { env: env({ RESEND_API_KEY: undefined }), store, send: fakeSend(paddleOk).send, now: () => NOW });
  assert.equal(noKey.status, 500);

  const ok = fakeSend(paddleOk);
  assert.equal((await handle(webhookRequest(completedEvent()), { env: env(), store, send: ok.send, now: () => NOW })).status, 200);
  assert.equal(store.rows[0].emailed_at, NOW.toISOString());
});

test('the thank-you page sees pending, then ready with the download link', async () => {
  const store = fakeStore();
  const deps = { env: env(), store, send: fakeSend(paddleOk).send, now: () => NOW };
  const ask = async txn => {
    const res = await handle(new Request(`https://qnot.ch/store/order?txn=${txn}`), deps);
    return { status: res.status, body: await res.json() };
  };

  assert.deepEqual(await ask('nope'), { status: 400, body: { status: 'unknown' } });
  assert.deepEqual(await ask(TXN), { status: 200, body: { status: 'pending' } });
  await handle(webhookRequest(completedEvent()), deps);
  const ready = await ask(TXN);
  assert.equal(ready.body.status, 'ready');
  assert.equal(ready.body.emailed, true);
  assert.deepEqual(ready.body.packs, [{ name: 'QNotch Theme Pack', url: `/store/d/${store.rows[0].token}` }]);
  assert.deepEqual(await ask(OTHER_TXN), { status: 200, body: { status: 'pending' } });

  // A day later the page no longer hands out the link: a leaked transaction ID isn't a download.
  deps.now = () => new Date(NOW.getTime() + 25 * 60 * 60 * 1000);
  assert.deepEqual(await ask(TXN), { status: 200, body: { status: 'expired' } });
});

test('the download link serves the file, counts it, and stops after an approved refund', async () => {
  const store = fakeStore();
  const deps = { env: env(), store, send: fakeSend(paddleOk).send, now: () => NOW };
  await handle(webhookRequest(completedEvent()), deps);
  const link = `https://qnot.ch/store/d/${store.rows[0].token}`;

  const res = await handle(new Request(link), deps);
  assert.equal(res.status, 200);
  assert.match(res.headers.get('content-disposition'), /attachment; filename="QNotch Theme Pack.qnotchpack"/);
  assert.equal(res.headers.get('cache-control'), 'private, no-store');
  assert.equal(await res.text(), '{"format":"qnotchpack"}');
  assert.equal(store.rows[0].downloads, 1);

  assert.equal((await handle(new Request(link, { method: 'HEAD' }), deps)).status, 200);
  assert.equal(store.rows[0].downloads, 1, 'HEAD does not count');

  assert.equal((await handle(new Request('https://qnot.ch/store/d/not-a-token'), deps)).status, 404);
  assert.equal((await handle(new Request(`https://qnot.ch/store/d/${'a'.repeat(43)}`), deps)).status, 404);

  // A pending refund changes nothing; an approved one turns the link off; a reversed chargeback turns it on again.
  const adjust = (action, status) => webhookRequest({ event_type: 'adjustment.updated', data: { id: 'adj_1', action, status, transaction_id: TXN } });
  await handle(adjust('refund', 'pending_approval'), deps);
  assert.equal((await handle(new Request(link), deps)).status, 200);
  await handle(adjust('refund', 'approved'), deps);
  assert.equal((await handle(new Request(link), deps)).status, 410);
  const order = await handle(new Request(`https://qnot.ch/store/order?txn=${TXN}`), deps);
  assert.deepEqual(await order.json(), { status: 'refunded' });
  await handle(adjust('chargeback_reverse', 'approved'), deps);
  assert.equal((await handle(new Request(link), deps)).status, 200);
});

test('a missing pack file answers 503 instead of an empty download', async () => {
  const store = fakeStore();
  const deps = { env: env({ PACKS: { get: async () => null } }), store, send: fakeSend(paddleOk).send, now: () => NOW };
  await handle(webhookRequest(completedEvent()), deps);
  const res = await handle(new Request(`https://qnot.ch/store/d/${store.rows[0].token}`), deps);
  assert.equal(res.status, 503);
  assert.equal(store.rows[0].downloads, 0);
});

test('other paths and methods are refused', async () => {
  const deps = { env: env(), store: fakeStore(), send: fakeSend().send, now: () => NOW };
  assert.equal((await handle(new Request('https://qnot.ch/store/'), deps)).status, 404);
  assert.equal((await handle(new Request('https://qnot.ch/store/paddle'), deps)).status, 405);
  assert.equal((await handle(new Request('https://qnot.ch/store/order', { method: 'POST' }), deps)).status, 405);
  const unset = await handle(webhookRequest(completedEvent()), { ...deps, env: env({ PADDLE_WEBHOOK_SECRET: undefined }) });
  assert.equal(unset.status, 503);
});

test('the email names the pack and says how to add it', () => {
  const mail = linksEmail([{ item: 'theme-pack-1', token: 'T'.repeat(43) }]);
  assert.equal(mail.subject, 'Your QNotch Theme Pack');
  assert.ok(mail.text.includes('Settings, Appearance, choose Import…'));
  assert.ok(mail.html.includes(`https://qnot.ch/store/d/${'T'.repeat(43)}`));
});
