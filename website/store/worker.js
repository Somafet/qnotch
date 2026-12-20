// Delivers theme packs bought on qnot.ch. See README.md here.
// - POST /store/paddle: Paddle's webhook. A completed transaction for a pack makes an order with a private download
//   link and emails it to the buyer; an approved refund or chargeback turns the link off.
// - GET /store/order?txn=txn_…: what the thank-you page asks after checkout, until the webhook has made the order.
//   It shows the link for a day; after that the link is only in the buyer's email.
// - GET /store/d/<token>: the download itself, from the private R2 bucket.
// The pack file is not copy protected: the link only keeps the file off the open web.

const PREFIX = '/store';
const PADDLE_API = 'https://api.paddle.com';
const RESEND_API = 'https://api.resend.com/emails';
const SITE = 'https://qnot.ch';
const FROM = 'QNotch <hello@qnot.ch>';
const REPLY_TO = 'hello@qnot.ch';
// Paddle signs every delivery when it sends it; an older signature is a replay.
const SIGNATURE_TOLERANCE = 300;
// The thank-you page shows the link this long after the order; later it lives only in the buyer's email.
const ORDER_WINDOW_MS = 24 * 60 * 60 * 1000;

/** What can be sold, by the `qnotch_item` in the Paddle price's custom data. `file` is the R2 key. */
export const ITEMS = {
  'theme-pack-1': { name: 'QNotch Theme Pack', file: 'theme-pack-1.qnotchpack', download: 'QNotch Theme Pack.qnotchpack' },
};

const TXN = /^txn_[a-z\d]{26}$/;
const TOKEN = /^[\w-]{43}$/;

export default {
  fetch: (request, env) => handle(request, { env, store: d1Store(env.DB) }),
};

/** Handles one request. `store`, `send` (fetch) and `now` are swapped out in tests. */
export async function handle(request, { env, store, send = fetch, now = () => new Date() }) {
  const url = new URL(request.url);
  const path = url.pathname;
  if (path === `${PREFIX}/paddle`) {
    if (request.method !== 'POST') return text('Method not allowed', 405, { allow: 'POST' });
    return webhook(request, { env, store, send, now });
  }
  if (request.method !== 'GET' && request.method !== 'HEAD') return text('Method not allowed', 405, { allow: 'GET, HEAD' });
  if (path === `${PREFIX}/order`) return order(url.searchParams.get('txn'), { store, now });
  if (path.startsWith(`${PREFIX}/d/`)) return download(path.slice(`${PREFIX}/d/`.length), { env, store, now, head: request.method === 'HEAD' });
  return text('Not found', 404);
}

// --- Paddle webhook ---------------------------------------------------------------------------------------------

async function webhook(request, { env, store, send, now }) {
  const body = await request.text();
  if (!env.PADDLE_WEBHOOK_SECRET) return text('Not configured', 503);
  const valid = await verifySignature(body, request.headers.get('paddle-signature'), env.PADDLE_WEBHOOK_SECRET, now());
  if (!valid) return text('Bad signature', 401);

  let event;
  try { event = JSON.parse(body); } catch { return text('Bad JSON', 400); }
  const { event_type: type, data } = event;

  // Anything that fails below answers 500, so Paddle delivers the event again later. Every step is safe to repeat.
  try {
    if (type === 'transaction.completed') await completed(data, { env, store, send, now });
    else if (type === 'adjustment.created' || type === 'adjustment.updated') await adjusted(data, { store, now });
  } catch (error) {
    console.error(`${type} ${data?.id}: ${error.message}`);
    return text('Failed, retry later', 500);
  }
  return text('OK', 200);
}

/** Paddle-Signature is `ts=<unix seconds>;h1=<hex HMAC-SHA256 of "<ts>:<body>">`, with one h1 per active secret. */
export async function verifySignature(body, header, secret, at = new Date()) {
  if (!header) return false;
  const parts = header.split(';').map(part => part.split('='));
  const ts = parts.find(([key]) => key === 'ts')?.[1];
  const signatures = parts.filter(([key]) => key === 'h1').map(([, value]) => value);
  if (!ts || !/^\d+$/.test(ts) || !signatures.length) return false;
  if (Math.abs(at.getTime() / 1000 - Number(ts)) > SIGNATURE_TOLERANCE) return false;
  const expected = await hmacHex(secret, `${ts}:${body}`);
  return signatures.some(signature => safeEqual(signature, expected));
}

async function hmacHex(secret, message) {
  const enc = new TextEncoder();
  const key = await crypto.subtle.importKey('raw', enc.encode(secret), { name: 'HMAC', hash: 'SHA-256' }, false, ['sign']);
  const mac = new Uint8Array(await crypto.subtle.sign('HMAC', key, enc.encode(message)));
  return [...mac].map(b => b.toString(16).padStart(2, '0')).join('');
}

function safeEqual(a, b) {
  if (a.length !== b.length) return false;
  let diff = 0;
  for (let i = 0; i < a.length; i++) diff |= a.charCodeAt(i) ^ b.charCodeAt(i);
  return diff === 0;
}

/** The packs in a transaction, by the `qnotch_item` on each item's price. Other products are none of our business. */
export function packsIn(transaction) {
  const items = (transaction?.items ?? []).map(item => item.price?.custom_data?.qnotch_item).filter(id => ITEMS[id]);
  return [...new Set(items)];
}

async function completed(transaction, { env, store, send, now }) {
  const packs = packsIn(transaction);
  if (!packs.length || !TXN.test(transaction.id)) return;
  const at = now().toISOString();
  for (const item of packs) await store.createOrder({ txn: transaction.id, item, token: newToken(), customerId: transaction.customer_id, createdAt: at });

  const orders = await store.ordersFor(transaction.id);
  if (orders.every(o => o.emailed_at)) return;
  const email = await customerEmail(transaction.customer_id, { env, send });
  await sendLinks(transaction.id, email, orders, { env, send });
  await store.markEmailed(transaction.id, email, now().toISOString());
}

async function customerEmail(customerId, { env, send }) {
  if (!env.PADDLE_API_KEY) throw new Error('PADDLE_API_KEY is not set');
  const response = await send(`${PADDLE_API}/customers/${encodeURIComponent(customerId)}`, {
    headers: { authorization: `Bearer ${env.PADDLE_API_KEY}` },
  });
  if (!response.ok) throw new Error(`Paddle customer lookup answered ${response.status}`);
  const email = (await response.json())?.data?.email;
  if (!email) throw new Error('Paddle customer has no email address');
  return email;
}

async function sendLinks(txn, email, orders, { env, send }) {
  if (!env.RESEND_API_KEY) throw new Error('RESEND_API_KEY is not set');
  const message = linksEmail(orders);
  const response = await send(RESEND_API, {
    method: 'POST',
    headers: {
      authorization: `Bearer ${env.RESEND_API_KEY}`,
      'content-type': 'application/json',
      // Resend sends a repeated request with the same key only once, so a retried webhook can't email twice.
      'idempotency-key': `order-${txn}`,
    },
    body: JSON.stringify({ from: FROM, to: [email], reply_to: REPLY_TO, ...message }),
  });
  if (!response.ok) throw new Error(`Resend answered ${response.status}`);
}

/** The buyer's email: one download link per pack, and how to add it to QNotch. */
export function linksEmail(orders) {
  const packs = orders.map(o => ({ name: ITEMS[o.item].name, url: `${SITE}${PREFIX}/d/${o.token}` }));
  const subject = packs.length === 1 ? `Your ${packs[0].name}` : 'Your QNotch theme packs';
  const lines = [
    'Thanks for buying from QNotch!',
    '',
    ...packs.map(p => `${p.name}: ${p.url}`),
    '',
    'To add it, open QNotch on Windows, go to Settings, Appearance, choose Import… next to Style, and pick the file you downloaded.',
    '',
    'The link keeps working, so keep this email to download the pack again later.',
    'Questions, or a refund within 14 days for any reason: just reply to this email.',
    '',
    'Your receipt comes separately from Paddle, our reseller.',
  ];
  const esc = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
  const html = [
    '<div style="font-family:system-ui,-apple-system,Segoe UI,sans-serif;font-size:15px;line-height:1.55;color:#16161a;max-width:520px">',
    '<p>Thanks for buying from QNotch!</p>',
    ...packs.map(p => `<p><a href="${esc(p.url)}" style="display:inline-block;padding:10px 18px;border-radius:999px;background:#16161a;color:#ffffff;text-decoration:none;font-weight:600">Download the ${esc(p.name)}</a></p>`),
    '<p>To add it, open QNotch on Windows, go to <b>Settings</b>, <b>Appearance</b>, choose <b>Import…</b> next to Style, and pick the file you downloaded.</p>',
    '<p>The link keeps working, so keep this email to download the pack again later.</p>',
    '<p>Questions, or a refund within 14 days for any reason: just reply to this email.</p>',
    '<p style="color:#6f6f7b;font-size:13px">Your receipt comes separately from Paddle, our reseller.</p>',
    '</div>',
  ].join('\n');
  return { subject, text: lines.join('\n'), html };
}

/** An approved refund or chargeback turns the transaction's links off; a reversed chargeback turns them on again. */
async function adjusted(adjustment, { store, now }) {
  if (adjustment?.status !== 'approved' || !TXN.test(adjustment.transaction_id ?? '')) return;
  if (adjustment.action === 'refund' || adjustment.action === 'chargeback') await store.markRefunded(adjustment.transaction_id, now().toISOString());
  else if (adjustment.action === 'chargeback_reverse') await store.markRefunded(adjustment.transaction_id, null);
}

function newToken() {
  const bytes = crypto.getRandomValues(new Uint8Array(32));
  return btoa(String.fromCharCode(...bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

// --- Thank-you page ---------------------------------------------------------------------------------------------

async function order(txn, { store, now }) {
  if (!txn || !TXN.test(txn)) return json({ status: 'unknown' }, 400);
  const orders = await store.ordersFor(txn);
  if (!orders.length) return json({ status: 'pending' });
  if (orders.some(o => o.refunded_at)) return json({ status: 'refunded' });
  if (now().getTime() - Date.parse(orders[0].created_at) > ORDER_WINDOW_MS) return json({ status: 'expired' });
  return json({
    status: 'ready',
    emailed: orders.every(o => o.emailed_at),
    packs: orders.map(o => ({ name: ITEMS[o.item]?.name ?? o.item, url: `${PREFIX}/d/${o.token}` })),
  });
}

// --- Download ---------------------------------------------------------------------------------------------------

async function download(token, { env, store, now, head }) {
  if (!TOKEN.test(token)) return page('This download link isn’t valid', 'Check that the whole link from your email was copied.', 404);
  const found = await store.orderByToken(token);
  if (!found) return page('This download link isn’t valid', 'Check that the whole link from your email was copied.', 404);
  if (found.refunded_at) return page('This purchase was refunded', 'The download link stopped working with the refund.', 410);
  const item = ITEMS[found.item];
  const object = item && await env.PACKS.get(item.file);
  if (!object) return page('The pack isn’t ready yet', 'Try the link again in a little while.', 503);

  if (!head) await store.countDownload(found.txn, found.item, now().toISOString());
  return new Response(head ? null : object.body, {
    headers: {
      'content-type': 'application/octet-stream',
      'content-disposition': `attachment; filename="${item.download}"; filename*=UTF-8''${encodeURIComponent(item.download)}`,
      'content-length': String(object.size),
      'cache-control': 'private, no-store',
      'x-robots-tag': 'noindex',
    },
  });
}

// --- Responses --------------------------------------------------------------------------------------------------

function text(body, status, headers = {}) {
  return new Response(body, { status, headers: { 'content-type': 'text/plain; charset=utf-8', 'cache-control': 'no-store', ...headers } });
}

function json(body, status = 200) {
  return new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json', 'cache-control': 'no-store' } });
}

function page(title, message, status) {
  const html = `<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="robots" content="noindex"><title>${title} · QNotch</title>
<style>body{margin:0;min-height:100vh;display:grid;place-items:center;background:#f5f4f0;color:#16161a;font:16px/1.6 system-ui,-apple-system,"Segoe UI",sans-serif}@media(prefers-color-scheme:dark){body{background:#0a0a0c;color:#ececf1}}main{max-width:440px;padding:24px}h1{font-size:24px;line-height:1.25;margin:0 0 8px}a{color:#2f6fe4;font-weight:600}@media(prefers-color-scheme:dark){a{color:#6ea8ff}}</style></head>
<body><main><h1>${title}</h1><p>${message} Questions: <a href="mailto:${REPLY_TO}">${REPLY_TO}</a>.</p><p><a href="${SITE}/">QNotch home</a></p></main></body></html>`;
  return new Response(html, { status, headers: { 'content-type': 'text/html; charset=utf-8', 'cache-control': 'no-store', 'x-robots-tag': 'noindex' } });
}

// --- Orders in D1 (schema.sql) ----------------------------------------------------------------------------------

/** The order store over the D1 database. Tests pass a fake with the same methods. */
export function d1Store(db) {
  return {
    createOrder: ({ txn, item, token, customerId, createdAt }) =>
      db.prepare('INSERT OR IGNORE INTO orders (txn, item, token, customer_id, created_at) VALUES (?, ?, ?, ?, ?)')
        .bind(txn, item, token, customerId ?? null, createdAt).run(),
    ordersFor: async txn =>
      (await db.prepare('SELECT * FROM orders WHERE txn = ? ORDER BY item').bind(txn).all()).results,
    orderByToken: token => db.prepare('SELECT * FROM orders WHERE token = ?').bind(token).first(),
    markEmailed: (txn, email, at) =>
      db.prepare('UPDATE orders SET email = ?, emailed_at = COALESCE(emailed_at, ?) WHERE txn = ?').bind(email, at, txn).run(),
    markRefunded: (txn, at) => db.prepare('UPDATE orders SET refunded_at = ? WHERE txn = ?').bind(at, txn).run(),
    countDownload: (txn, item, at) =>
      db.prepare('UPDATE orders SET downloads = downloads + 1, last_download_at = ? WHERE txn = ? AND item = ?').bind(at, txn, item).run(),
  };
}
