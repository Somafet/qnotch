// qnot.ch/qn/*, two jobs. See README.md here and spec/website-analytics.md.
// - Passes the site's analytics events on to PostHog's EU Cloud, so they come from qnot.ch itself. It forwards only
//   event POSTs and nothing else, so it can't be used as an open proxy.
// - GET /qn/installs: the number of QNotch installs the site shows, from one fixed PostHog query kept for a day.

export const PREFIX = '/qn';
// posthog-js with flags and remote config off sends events to /e/; the others are the ingestion's capture paths.
const CAPTURE = ['/e/', '/i/v0/e/', '/batch/', '/capture/'];
const UPSTREAM = 'https://eu.i.posthog.com';

/** Handles one request. `send` is fetch, swapped out in tests. */
export async function proxy(request, { upstream = UPSTREAM, send = fetch } = {}) {
  const url = new URL(request.url);
  if (!url.pathname.startsWith(`${PREFIX}/`)) return new Response('Not found', { status: 404 });
  const path = url.pathname.slice(PREFIX.length);
  if (!CAPTURE.includes(path)) return new Response('Not found', { status: 404 });
  if (request.method === 'OPTIONS') return new Response(null, { status: 204, headers: { allow: 'POST, OPTIONS' } });
  if (request.method !== 'POST') return new Response('Method not allowed', { status: 405, headers: { allow: 'POST, OPTIONS' } });

  const headers = new Headers();
  for (const name of ['content-type', 'content-encoding', 'user-agent', 'accept-language', 'origin', 'referer']) {
    const value = request.headers.get(name);
    if (value) headers.set(name, value);
  }
  // PostHog's cookieless count and the country come from the visitor's IP, which Cloudflare passes here.
  const ip = request.headers.get('cf-connecting-ip');
  if (ip) headers.set('x-forwarded-for', ip);

  return send(`${upstream}${path}${url.search}`, {
    method: 'POST',
    headers,
    body: await request.arrayBuffer(),
    redirect: 'manual',
  });
}

export const INSTALLS_PATH = `${PREFIX}/installs`;
const QUERY_API = 'https://eu.posthog.com/api/projects/327250/query/';
// Cloudflare keeps the count for a day; a browser for an hour. A failed lookup is kept for five minutes.
const INSTALLS_TTL = 86400;
const INSTALLS_BROWSER_TTL = 3600;
const INSTALLS_RETRY = 300;

/** Every install that has ever sent a usage event, from either app, counted exactly so the rounded label never claims
 *  more. Test and diagnostic runs don't count, nor the IDs in `exclude` (comma-separated distinct or install IDs; the
 *  developer's own installs, set privately). */
const list = ids => ids.map(id => `'${id}'`).join(', ');
export function installsQuery(exclude = '') {
  const ids = exclude.split(',').map(id => id.trim()).filter(id => /^[\w-]+$/.test(id));
  return [
    'SELECT uniqExact(properties.install_id) AS installs',
    'FROM events',
    "WHERE timestamp >= toDateTime('2026-01-01 00:00:00')",
    "  AND event IN ('qnotch_action', 'qnotch_active')",
    '  AND properties.install_id IS NOT NULL',
    "  AND coalesce(properties.app_version, '') != 'validation'",
    "  AND NOT startsWith(distinct_id, 'diagnostic-')",
    ...(ids.length ? [`  AND distinct_id NOT IN (${list(ids)})`, `  AND properties.install_id NOT IN (${list(ids)})`] : []),
  ].join('\n');
}

const json = (body, status, cacheControl) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json', 'cache-control': cacheControl } });

/** GET /qn/installs → {"installs": 896}. `env` holds the Worker's POSTHOG_QUERY_KEY secret (a personal API key that can
 *  only read queries) and the optional INSTALLS_EXCLUDE. `send` and `cache` are swapped out in tests. */
export async function installs(request, env = {}, { send = fetch, cache = globalThis.caches?.default } = {}) {
  if (request.method !== 'GET' && request.method !== 'HEAD') return new Response('Method not allowed', { status: 405, headers: { allow: 'GET, HEAD' } });
  const key = new Request(`https://qnot.ch${INSTALLS_PATH}`);
  const hit = await cache?.match(key);
  if (hit) return hit;

  let count;
  try {
    if (env.POSTHOG_QUERY_KEY) {
      const res = await send(QUERY_API, {
        method: 'POST',
        headers: { authorization: `Bearer ${env.POSTHOG_QUERY_KEY}`, 'content-type': 'application/json' },
        body: JSON.stringify({ name: 'qnot.ch install count', query: { kind: 'HogQLQuery', query: installsQuery(env.INSTALLS_EXCLUDE) } }),
        signal: AbortSignal.timeout(10000),
      });
      const n = res.ok ? (await res.json()).results?.[0]?.[0] : undefined;
      if (Number.isInteger(n) && n >= 0) count = n;
    }
  } catch {
    // Answered below as unavailable; the page keeps the number it was built with.
  }
  const response = count === undefined
    ? json({ error: 'unavailable' }, 503, `max-age=0, s-maxage=${INSTALLS_RETRY}`)
    : json({ installs: count }, 200, `public, max-age=${INSTALLS_BROWSER_TTL}, s-maxage=${INSTALLS_TTL}`);
  await cache?.put(key, response.clone());
  return response;
}

export default {
  fetch: (request, env) => (new URL(request.url).pathname === INSTALLS_PATH ? installs(request, env) : proxy(request)),
};
