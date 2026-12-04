# qnot.ch analytics relay

A Cloudflare Worker on `qnot.ch/qn/*`. The site's analytics script (`src/scripts/stats.ts`) sends PostHog events to `https://qnot.ch/qn/e/`. The Worker forwards `POST`s to PostHog's capture paths at `eu.i.posthog.com`, removes the `/qn` prefix, and passes on the visitor's IP from `CF-Connecting-IP`, which PostHog's cookieless count and country lookup need. It forwards a short list of headers and no cookies. Anything else gets a 404, so it is not an open proxy, apart from the install count below. [The website analytics spec](../../spec/website-analytics.md) describes what the site sends.

The Worker runs on Cloudflare's network in front of the site, so the server that hosts the site needs no change. It fits easily in the Workers Free plan's 100,000 requests a day. Set the route to **fail open**: if that limit is ever reached, the site keeps working and events are lost until midnight UTC.

## Install count

`GET https://qnot.ch/qn/installs` answers `{"installs": N}`, the number the site's hero shows. The Worker runs one fixed HogQL query (`installsQuery()` in `worker.js`) against the app's PostHog project and has Cloudflare keep the answer for a day. It needs two settings, kept out of the repository:

```bash
cd website/edge                             # wrangler finds the Worker's name in wrangler.toml here
npx wrangler secret put POSTHOG_QUERY_KEY   # a PostHog personal API key with only the Query: Read scope, for the QNotch project
npx wrangler secret put INSTALLS_EXCLUDE    # optional: comma-separated distinct or install IDs of your own installs
```

Without the key it answers 503, and the site keeps the number it was built with, or its plain fine print.

## Deploy

Deploy the Worker before a site build that loads analytics or shows the install count, or those events have nowhere to go and the build leaves the count out:

```bash
cd website/edge
npx wrangler deploy        # needs CLOUDFLARE_ACCOUNT_ID and a Cloudflare login or API token
```

Then turn on **Enable cookieless tracking** in the PostHog project's Web analytics settings. Without it, PostHog discards the events of visitors who haven't accepted the cookie.

## Check

```bash
curl -i https://qnot.ch/qn/anything      # 404 from the Worker
curl -i https://qnot.ch/qn/e/            # 405: only POST is forwarded
curl -i https://qnot.ch/qn/installs      # 200 {"installs": N}
```

On the site, the browser's Network tab shows `POST /qn/e/` returning `200`.

`tests/repository/website-stats.test.mjs` runs the relay against a fake upstream, and `tests/repository/website-installs.test.mjs` runs the install count against a fake PostHog and cache.
