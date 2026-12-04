# qnot.ch Worker

A Cloudflare Worker with three jobs: the analytics relay on `qnot.ch/qn/*`, the install count on `qnot.ch/qn/installs`, and the Mac download on `qnot.ch/download/*`.

## Analytics relay

The site's analytics script (`src/scripts/stats.ts`) sends PostHog events to `https://qnot.ch/qn/e/`. The Worker forwards `POST`s to PostHog's capture paths at `eu.i.posthog.com`, removes the `/qn` prefix, and passes on the visitor's IP from `CF-Connecting-IP`, which PostHog's cookieless count and country lookup need. It forwards a short list of headers and no cookies. Anything else under `/qn/` gets a 404, so it is not an open proxy, apart from the install count below. [The website analytics spec](../../spec/website-analytics.md) describes what the site sends.

The Worker runs on Cloudflare's network in front of the site, so the server that hosts the site needs no change. It fits easily in the Workers Free plan's 100,000 requests a day. Set the routes to **fail open**: if that limit is ever reached, the site keeps working and events are lost until midnight UTC.

## Install count

`GET https://qnot.ch/qn/installs` answers `{"installs": N}`, the number the site's hero shows. The Worker runs one fixed HogQL query (`installsQuery()` in `worker.js`) against the app's PostHog project and has Cloudflare keep the answer for a day. It needs two settings, kept out of the repository:

```bash
cd website/edge                             # wrangler finds the Worker's name in wrangler.toml here
npx wrangler secret put POSTHOG_QUERY_KEY   # a PostHog personal API key with only the Query: Read scope, for the QNotch project
npx wrangler secret put INSTALLS_EXCLUDE    # optional: comma-separated distinct or install IDs of your own installs
```

Without the key it answers 503, and the site keeps the number it was built with, or its plain fine print.

## Mac download

`https://qnot.ch/download/QNotch-macos-arm64.dmg` answers with a `302` to the disk image of the highest stable `macos-vX.Y.Z` release on GitHub, so the site's Mac buttons follow a release without a rebuild. `mac-release.js` picks the release, the same rule the site build uses. Cloudflare keeps GitHub's release list for five minutes and doesn't store a refusal or an error. With a token, check `cf-cache-status` in `npx wrangler tail` after deploying: Cloudflare may skip its cache for requests that carry an `Authorization` header, and then every click asks GitHub (well within the 5,000 an hour a token allows).

Workers share their outgoing addresses, so GitHub's 60 requests an hour without a token can run out on other people's traffic. Two things cover that:

- An optional read-only token: `npx wrangler secret put GITHUB_TOKEN`, a fine-grained token with no permissions beyond public read access. Without it the Worker asks anonymously.
- The last disk image GitHub named stays in the Workers cache for up to a week, in each Cloudflare location, while the cache keeps it. When GitHub refuses or fails, the redirect uses it. When GitHub answers but lists no disk image (a pulled release), it doesn't.

Only when neither is there does the redirect go to the Mac releases page, uncached. Any other path under `/download/` is a 404.

## Deploy

Deploy the Worker before a site build that loads analytics, shows the install count or links `/download/`, or those events have nowhere to go, the build leaves the count out and the Mac buttons lead to a 404:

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
curl -I https://qnot.ch/download/QNotch-macos-arm64.dmg   # 302 to .../releases/download/macos-vX.Y.Z/QNotch-macos-arm64.dmg
```

On the site, the browser's Network tab shows `POST /qn/e/` returning `200`.

`tests/repository/website-stats.test.mjs` runs the relay against a fake upstream, `tests/repository/website-installs.test.mjs` runs the install count against a fake PostHog and cache, and `tests/repository/website-download.test.mjs` runs the download against a fake GitHub.
