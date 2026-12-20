# QNotch website

The site and interactive demo describe both released apps. A switch in the hero picks Windows or Mac; `Base.astro` preselects the visitor's OS before the first paint (a `?os=mac` or `?os=windows` link overrides it, and the choice lasts for the tab). Content for one platform carries the `os-win` or `os-mac` class, and scripts listen for the `qnotch:os` event (`src/scripts/platform.ts`). The same page is also built at `/windows/` and `/mac/` for people searching for one platform ("notch for Windows", "MacBook notch app"). Those two have their own title, description, headline, an intro with the platform's facts, and only that platform's FAQ; their switch links to the other page instead of switching in place, and `?os=` doesn't apply. Describe each platform by what its app actually does: the [Mac README](../docs/macos/README.md) and [parity table](../docs/macos/parity.md) say what differs.

Every Mac download button links to `https://qnot.ch/download/QNotch-macos-arm64.dmg` (`MAC_LINK` in `src/lib/releases.ts`). The Worker in `edge/` answers it with a redirect to the newest stable `macos-v*` release's disk image, never `/releases/latest`, which is Windows. A Mac release reaches the buttons within five minutes, with no rebuild. `edge/mac-release.js` picks the release for both the Worker and the build, which still looks it up once for every page for the size shown beside the button (set `GITHUB_TOKEN` to avoid rate limits); if GitHub can't be reached, the last known size stands in. See [release compatibility](../docs/releases.md).

On Windows the main button is the paid [Microsoft Store listing](https://apps.microsoft.com/detail/9MTFK5R4799F) (`STORE` in `src/lib/releases.ts`), which funds development; the free channels sit one click away beside it. **Other ways to install** (`src/components/InstallDialog.astro`, Windows only) always offers the direct downloads. winget, Scoop and Chocolatey appear only when the build finds QNotch in `microsoft/winget-pkgs`, in `Somafet/scoop-bucket` and among the approved packages of the Chocolatey community feed, so the page never shows a command that fails. The same check shows the Homebrew command among the Mac facts once `Somafet/homebrew-tap` has the cask. Rebuild the site once a channel goes live; [docs/releases.md](../docs/releases.md#winget-scoop-and-chocolatey) describes how releases reach them.

Use Node.js 24 or newer. CI installs from `website/package-lock.json` and runs `npm run build` independently of root repository tooling.

The static landing page, built with Astro. No framework, no runtime dependencies: the interactive demo is plain TypeScript in `src/scripts/demo.ts`, styled after the app's dark theme in `src/styles/demo.css`.

```bash
npm ci
npm run dev      # http://localhost:4321
npm run build    # static site in dist/
```

| File | What it is |
| --- | --- |
| `src/pages/[...platform].astro` | The page, built at `/` (both platforms), `/windows/` and `/mac/`: hero, platform intro, numbers, hotkeys, privacy, FAQ |
| `src/pages/privacy.astro` | The privacy policy at /privacy, also the Microsoft Store listing's policy URL. Update it, and its date, with any change to what the apps store or send, or to what a purchase shares |
| `src/pages/terms.astro` + `src/pages/refunds.astro` | The terms of service at /terms and the refund policy at /refunds, which Paddle's checkout and website review link to. Theme packs sold on qnot.ch go through Paddle as merchant of record; keep the two pages' refund terms the same |
| `src/pages/pricing.astro` | /pricing: the app, the Store copy and the theme pack's price, which must match the Paddle catalog. Unlisted until theme packs go on sale: `noindex`, left out of the sitemap in `astro.config.mjs`, linked from nowhere |
| `src/pages/thanks.astro` + `store/` | /thanks, where checkout ends, and the Worker on `qnot.ch/store/*` that emails and serves the download link for a theme pack. Unlisted, like pricing. See [store/README.md](store/README.md) |
| `src/layouts/Doc.astro` | The plain document layout of those three pages, with its own header and footer |
| `src/lib/contact.ts` | The public contact address, hello@qnot.ch, which Cloudflare Email Routing forwards |
| `src/lib/releases.ts` | Build-time checks for the Mac download and the winget, Scoop and Chocolatey listings |
| `src/components/Demo.astro` + `src/scripts/demo.ts` | The notch itself (pill, panel, tabs, terminal, scenarios) |
| `src/scripts/desktop.ts` + `src/styles/desktop.css` | The fake desktop around it: windows, taskbar, Start, calendar, tray menu, Explorer, Music, browser upload |
| `src/styles/mac.css` | The Mac version of that desktop: menu bar, Dock, traffic lights, and the notch's wings around the camera housing |
| `src/components/HeroBackdrop.astro` + `src/scripts/backdrop.ts` | The hero's backdrop: a WebGL glow from behind the demo, in its wallpaper's colors, with an ordered dither and grain. Colors and dither levels are custom properties per theme; without WebGL a CSS gradient stands in |
| `src/components/OsSwitch.astro` + `src/scripts/platform.ts` | The Windows/Mac switch and the shared platform state |
| `src/components/Features.astro` | The feature grid |
| `src/components/ExtendTeaser.astro` | The landing page's short extensions section, linking to `/developers/` |
| `src/pages/developers.astro` + `src/components/OpenSource.astro` | `/developers/`: extensions, the five slots, the source layout, contributing, the script interface |
| `src/lib/guides.ts` + `src/pages/guides/` + `src/layouts/Guide.astro` | The guides at `/guides/`. Add an entry to the list and a page with the same slug; the index, footer and `llms.txt` pick it up |
| `src/components/SiteHeader.astro` + `SiteFooter.astro` | The header and footer every page except the legal pages and 404 shares |
| `src/components/SendLink.astro` | The phone-only buttons that send or copy the page's link for a computer |
| `src/lib/stats.ts` + `src/scripts/stats.ts` | Visit counting with PostHog: the fixed list of events and values, and the loader that sends them. [The website analytics spec](../spec/website-analytics.md) is the contract |
| `src/components/ConsentBanner.astro` | The cookie question on every page, and the Cookie settings links that reopen it |
| `edge/` | The Cloudflare Worker on `qnot.ch/qn/*`, which passes events on to PostHog and serves the install count the hero shows, and on `qnot.ch/download/*`, which redirects to the newest Mac disk image. [Its README](edge/README.md) covers deploying it |
| `src/icons.ts` | Stroke icons used everywhere |
| `og/og.html` | Source of the social preview `src/assets/og.png`; rerender with `node og/render.mjs` (needs Edge or Chrome). `og/github.html` is the 1280×640 GitHub repository preview, `docs/images/social-preview.png`; rerender with `node og/render.mjs github` and upload it under the repository's Settings → Social preview |
| `src/layouts/Base.astro` | The head: title, description, canonical, Open Graph and Twitter tags. Pass `noindex` for pages search engines should skip |
| `src/pages/404.astro` | The not-found page (`noindex`, left out of the sitemap) |
| `src/pages/llms.txt.ts` | `/llms.txt`, a plain summary for AI assistants, built from the same release checks. Keep its claims in line with the page |
| `public/robots.txt` | Points crawlers at `sitemap-index.xml`, which `@astrojs/sitemap` writes on every build |

Analytics run only on `qnot.ch`, so `npm run dev` and preview builds send nothing. To try the whole path locally, build with `PUBLIC_STATS_HOST=localhost` and serve `/qn/*` through `edge/worker.js`. A new button that should be counted needs a `[data-placement]` around it, or a `track()` call with an event from `src/lib/stats.ts`. Add new events to the spec and the privacy policy too. A link to the Microsoft Store uses `storeCampaign()`.

Rule for the demo: anything that looks clickable must work. If a control can't be backed by real behavior, remove it.

Search engines read the structured data (JSON-LD) at the top of `[...platform].astro`: the app, the site, the page on `/windows/` and `/mac/`, and the FAQ that page shows. The FAQ part is built from the same `faq` list the page shows, so the two stay in sync. Only real page headings should use `<h1>` to `<h6>`; titles inside the demo's mock UI use `.qn-h`.

Keep claims on the page in line with the repo README: numbers, hotkeys and privacy statements come from there.

Guides state what the apps do, so they follow the same rule. `guides/mac-notch-apps` also describes other apps: keep that to what their own pages say, leave prices out, and move the guide's `updated` date when you recheck it.

Headlines (`h1`, `h2`) use Bricolage Grotesque (`--display`); everything else stays in Inter. Phones and tablets get `<html data-phone>` from `Base.astro`: elements with `.on-phone` show only there, and primary buttons inside `.cta` step back so the send-the-link button leads.
