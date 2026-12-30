// Interface text of both apps (spec/localization.md).
// Reads the ids each app's source uses and every catalog under locales/, and checks them against each other.
//   node scripts/ui-strings.mjs             check: prints each problem and the coverage per language, exit 1 on a problem
//   node scripts/ui-strings.mjs --missing   also lists the ids each language has no translation for
// A missing translation is reported and never fails: the app shows English.
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(fileURLToPath(new URL('.', import.meta.url)), '..');

/** Each app: where its source is, and how its code names an id. `family` forms take a plural family's base id. */
export const PLATFORMS = {
  windows: {
    source: 'src/QNotch',
    files: /\.(cs|xaml)$/,
    forms: [
      { pattern: /\bL\.(T|P|Id|En)\(\s*(\$?@?"(?:[^"\\\n]|\\.)*")?\s*([^\s,)])?/g, family: 'P' },
      { pattern: /\{core:(T)\s+([^}]*)\}/g, xaml: true },
    ],
  },
  macos: {
    source: 'src/QNotch.Mac/Sources',
    files: /\.swift$/,
    forms: [{ pattern: /\bL\.(t|p|id|en)\(\s*("(?:[^"\\\n]|\\.)*")?\s*([^\s,)])?/g, family: 'p' }],
  },
};

/** The plural categories of each language, as its row in spec/localization.md lists them. */
export const CATEGORIES = { en: ['one', 'other'], es: ['one', 'other'], it: ['one', 'other'], 'zh-Hans': ['other'] };
const CLDR = ['zero', 'one', 'two', 'few', 'many', 'other'];

const ID = /^[a-z0-9-]+(\.[a-z0-9-]+)+$/;
const placeholders = (text) => [...new Set([...text.matchAll(/\{(\d+)\}/g)].map((m) => m[1]))].sort();
const strayBraces = (text) => /[{}]/.test(text.replace(/\{\d+\}/g, ''));
const memberOf = (id) => { const i = id.lastIndexOf('.'); return CLDR.includes(id.slice(i + 1)) ? { base: id.slice(0, i), category: id.slice(i + 1) } : null; };

function* walk(dir, files) {
  if (!existsSync(dir)) return;
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (entry.isDirectory()) { if (!['obj', 'bin', '.build'].includes(entry.name)) yield* walk(join(dir, entry.name), files); }
    else if (files.test(entry.name)) yield join(dir, entry.name);
  }
}

/** The ids one app's source names: `plain` ids and plural `families` (base ids), each with where it was first seen. */
export function extract(platform, root = ROOT) {
  const { source, files, forms } = PLATFORMS[platform];
  const plain = new Map(), families = new Map(), problems = [];
  for (const file of walk(join(root, source), files)) {
    const text = readFileSync(file, 'utf8');
    const where = (index) => `${relative(root, file).replaceAll('\\', '/')}:${text.slice(0, index).split('\n').length}`;
    for (const form of forms) {
      if (Boolean(form.xaml) !== file.endsWith('.xaml')) continue;
      for (const m of text.matchAll(form.pattern)) {
        let id;
        if (form.xaml) id = m[2].trim().replace(/^'(.*)'$/, '$1');
        else if (m[2] === undefined) continue; // L.T(variable): the id was marked where the value was written
        else if (m[2].startsWith('"') && m[3] === undefined) id = m[2].slice(1, -1); // "a.b" + more is a built id
        if (id === undefined || !ID.test(id)) { problems.push(`${where(m.index)}: ${m[0].trim()} does not name an id`); continue; }
        const into = m[1] === form.family ? families : plain;
        if (!into.has(id)) into.set(id, where(m.index));
      }
    }
  }
  return { plain, families, problems };
}

/** Every catalog under locales/: `catalogs[layer][code]` is `{ file, name, strings }`. */
export function readCatalogs(root = ROOT) {
  const catalogs = { shared: {}, windows: {}, macos: {} }, problems = [];
  for (const layer of Object.keys(catalogs)) {
    const dir = join(root, 'locales', layer);
    if (!existsSync(dir)) continue;
    for (const name of readdirSync(dir).filter((f) => f.endsWith('.json')).sort()) {
      const file = `locales/${layer}/${name}`;
      const code = name.slice(0, -'.json'.length);
      let data;
      try { data = JSON.parse(readFileSync(join(dir, name), 'utf8')); }
      catch (error) { problems.push(`${file}: not valid JSON (${error.message})`); continue; }
      if (data.code !== code) problems.push(`${file}: "code" is ${JSON.stringify(data.code)}, the file name says ${code}`);
      if (layer === 'shared' && !data.name) problems.push(`${file}: a shared catalog needs the language's "name"`);
      const strings = data.strings ?? {};
      const keys = Object.keys(strings);
      if (keys.some((key, i) => i > 0 && keys[i - 1] > key)) problems.push(`${file}: keys are not sorted`);
      for (const [id, text] of Object.entries(strings)) {
        if (!ID.test(id)) problems.push(`${file}: ${JSON.stringify(id)} is not a valid id`);
        if (typeof text !== 'string') problems.push(`${file}: ${id} is not text`);
        else if (strayBraces(text)) problems.push(`${file}: ${id} has braces that are not a {0} placeholder`);
      }
      catalogs[layer][code] = { file, name: data.name, strings };
    }
  }
  return { catalogs, problems };
}

/** The problems (which fail) and, per platform and language, the ids with no translation (which do not). */
export function check(root = ROOT) {
  const { catalogs, problems } = readCatalogs(root);
  const codes = Object.keys(catalogs.shared);
  if (!codes.includes('en')) problems.push('locales/shared/en.json is missing: English is the reference');
  for (const layer of ['windows', 'macos']) for (const code of Object.keys(catalogs[layer])) if (!codes.includes(code)) problems.push(`${catalogs[layer][code].file}: no locales/shared/${code}.json, so no app offers this language`);
  for (const code of codes) if (!CATEGORIES[code]) problems.push(`locales/shared/${code}.json: add the plural categories of ${code} to CATEGORIES in scripts/ui-strings.mjs and to spec/localization.md`);

  const text = (layer, code, id) => { const t = catalogs[layer][code]?.strings[id]; return typeof t === 'string' && t !== '' ? t : undefined; };
  const used = {}, missing = {};
  for (const platform of Object.keys(PLATFORMS)) {
    const { plain, families, problems: found } = extract(platform, root);
    problems.push(...found);
    const english = (id) => text(platform, 'en', id) ?? text('shared', 'en', id);
    const ids = new Set([...Object.keys(catalogs[platform].en?.strings ?? {}), ...Object.keys(catalogs.shared.en?.strings ?? {})].filter((id) => english(id) !== undefined));
    used[platform] = new Set();
    for (const [id, where] of plain) { if (english(id) === undefined) problems.push(`${where}: ${id} has no English text for ${platform}`); used[platform].add(id); }
    for (const [base, where] of families) {
      if (english(`${base}.other`) === undefined) problems.push(`${where}: the plural family ${base} has no English ${base}.other for ${platform}`);
      for (const id of ids) if (memberOf(id)?.base === base) used[platform].add(id);
    }
    for (const id of Object.keys(catalogs[platform].en?.strings ?? {})) if (!used[platform].has(id)) problems.push(`${catalogs[platform].en.file}: ${id} is used by no ${platform} code`);

    // Plural families and placeholders, as this platform sees them.
    missing[platform] = {};
    for (const code of codes) {
      const shown = (id) => text(platform, code, id) ?? text('shared', code, id);
      const allowed = CATEGORIES[code] ?? CLDR;
      // A text has the placeholders of its English text. A plural member other than `other` may leave some of its family's out ("1 file").
      const checkPlaceholders = (code, id, translated) => {
        const member = memberOf(id);
        const want = placeholders(member ? english(`${member.base}.other`) ?? english(id) : english(id));
        const have = placeholders(translated);
        const fits = member && member.category !== 'other' ? have.every((p) => want.includes(p)) : have.join() === want.join();
        if (!fits) problems.push(`${code}: ${id} has placeholders {${have.join('},{')}} where English has {${want.join('},{')}} (${platform})`);
      };
      missing[platform][code] = [];
      for (const id of [...ids].sort()) {
        if (!used[platform].has(id)) continue;
        const member = memberOf(id);
        const translated = shown(id);
        if (translated === undefined) {
          // A member a language leaves out, while it has the family's `other`, shows that `other`.
          if (!(member && member.category !== 'other' && shown(`${member.base}.other`) !== undefined)) missing[platform][code].push(id);
          continue;
        }
        checkPlaceholders(code, id, translated);
      }
      // Members only this language has, such as a `few`: still part of a family, still checked.
      const all = new Set([...Object.keys(catalogs[platform][code]?.strings ?? {}), ...Object.keys(catalogs.shared[code]?.strings ?? {})]);
      for (const id of all) {
        const member = memberOf(id);
        if (shown(id) === undefined) continue;
        if (member && !allowed.includes(member.category)) problems.push(`${code}: ${id} uses the category ${member.category}, which ${code} does not have`);
        if (member && !ids.has(id) && english(`${member.base}.other`) !== undefined) checkPlaceholders(code, id, shown(id));
        if (member && shown(`${member.base}.other`) === undefined) problems.push(`${code}: ${id} is part of a plural family with no ${member.base}.other in ${code} (${platform})`);
        if (!member && english(id) === undefined && catalogs[platform][code]?.strings[id] !== undefined && code !== 'en') problems.push(`${catalogs[platform][code].file}: ${id} has no English text`);
      }
    }
    // A platform file that repeats the shared text says nothing.
    for (const code of Object.keys(catalogs[platform])) for (const [id, t] of Object.entries(catalogs[platform][code].strings)) if (t !== '' && t === catalogs.shared[code]?.strings[id]) problems.push(`${catalogs[platform][code].file}: ${id} repeats the shared text`);
  }
  for (const id of Object.keys(catalogs.shared.en?.strings ?? {})) if (!Object.values(used).some((set) => set.has(id))) problems.push(`locales/shared/en.json: ${id} is used by no code`);
  for (const code of codes) if (code !== 'en') for (const id of Object.keys(catalogs.shared[code].strings)) {
    const known = ['shared', 'windows', 'macos'].some((layer) => text(layer, 'en', id) !== undefined) || (memberOf(id) && ['shared', 'windows', 'macos'].some((layer) => text(layer, 'en', `${memberOf(id).base}.other`) !== undefined));
    if (!known) problems.push(`locales/shared/${code}.json: ${id} has no English text`);
  }
  return { problems: [...new Set(problems)], missing, codes, used };
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const { problems, missing, codes, used } = check();
  for (const problem of problems) console.log(problem);
  for (const platform of Object.keys(PLATFORMS)) {
    if (used[platform].size === 0) continue;
    for (const code of codes.filter((c) => c !== 'en')) {
      const gaps = missing[platform][code];
      console.log(`${platform} ${code}: ${used[platform].size - gaps.length} of ${used[platform].size} translated`);
      if (process.argv.includes('--missing')) for (const id of gaps) console.log(`  ${id}`);
    }
  }
  console.log(`${problems.length} problem(s)`);
  process.exit(problems.length ? 1 : 0);
}
