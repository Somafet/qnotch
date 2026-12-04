// The install count in the hero's fine print. The Worker's /qn/installs (edge/worker.js) counts every install that has
// sent a usage event, kept for a day. The build bakes that number in, and scripts/installs.ts refreshes it on qnot.ch.

export const INSTALLS_URL = 'https://qnot.ch/qn/installs';

/** Rounded down, so it never claims more than it counts: 896 → "890+ installs", 1,234 → "1,200+ installs",
 *  23,456 → "23,000+ installs". Under 100 there's nothing to show. */
export function installsLabel(n: unknown) {
  if (typeof n !== 'number' || !Number.isInteger(n) || n < 100) return '';
  const step = n < 1000 ? 10 : n < 10000 ? 100 : 1000;
  return `${(Math.floor(n / step) * step).toLocaleString('en-US')}+ installs`;
}

/** The label at build time, or '' if the Worker can't be reached, so the fine print falls back to its plain text. */
let built: Promise<string> | undefined;
export const buildInstalls = () => (built ??= (async () => {
  try {
    const res = await fetch(INSTALLS_URL, { signal: AbortSignal.timeout(8000) });
    if (!res.ok) throw new Error(`the Worker answered ${res.status}`);
    const label = installsLabel((await res.json()).installs);
    if (!label) throw new Error('no count');
    return label;
  } catch (e) {
    console.warn(`Install count: left out of the hero (${(e as Error).message})`);
    return '';
  }
})());
