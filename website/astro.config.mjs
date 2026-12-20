import { defineConfig } from 'astro/config';
import sitemap from '@astrojs/sitemap';

export default defineConfig({
  site: 'https://qnot.ch',
  // /pricing/ stays unlisted until theme packs go on sale: noindex on the page, and not in the sitemap.
  integrations: [sitemap({ filter: (page) => !page.endsWith('/pricing/') })],
  devToolbar: { enabled: false },
});
