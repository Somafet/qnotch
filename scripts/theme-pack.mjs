// Makes a theme collection (.qnotchpack) out of folders (spec/picture-themes.md, Making one).
// Usage: node scripts/theme-pack.mjs --name "Examples" --out Examples.qnotchpack <folder>...
// A folder holds theme.json, which is the theme as in the collection but with file names in "pictures", and those PNG files.
// Only the pictures are put in here. The app's reader has the rules: run the Windows tests with --check-theme <file> to see what it says.
import { readFileSync, statSync, writeFileSync } from 'node:fs';
import { join, win32 } from 'node:path';
import { pathToFileURL } from 'node:url';

export const MAX_BYTES = 8 * 1024 * 1024;
const PNG = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);

/** One folder as an entry of the collection. */
export function readTheme(folder) {
  const file = join(folder, 'theme.json');
  let theme;
  try { theme = JSON.parse(readFileSync(file, 'utf8')); }
  catch (error) { throw new Error(`${file}: ${error.message}`); }
  if (theme === null || typeof theme !== 'object' || Array.isArray(theme)) throw new Error(`${file}: not an object`);
  if (theme.pictures === undefined) return theme;
  const pictures = {};
  for (const [name, picture] of Object.entries(theme.pictures)) {
    // Only files of this folder: a theme never takes anything else of the computer with it. win32 knows / and \ on every system.
    if (typeof picture !== 'string' || win32.basename(picture) !== picture || !/\.png$/i.test(picture)) throw new Error(`${file}: "${name}" is not the name of a PNG file in the folder`);
    const bytes = readFileSync(join(folder, picture));
    if (!bytes.subarray(0, PNG.length).equals(PNG)) throw new Error(`${join(folder, picture)}: not a PNG`);
    pictures[name] = bytes.toString('base64');
  }
  return { ...theme, pictures };
}

/** The file's text. Keys stay in the order of each theme.json. */
export function pack(name, folders) {
  if (folders.length < 1 || folders.length > 8) throw new Error('a collection has 1 to 8 themes');
  const text = JSON.stringify({ version: 2, name, themes: folders.map(readTheme) }, null, 2) + '\n';
  if (Buffer.byteLength(text) > MAX_BYTES) throw new Error(`the collection has ${Buffer.byteLength(text)} bytes, more than ${MAX_BYTES}`);
  return text;
}

function main(args) {
  const folders = [];
  let name, out;
  for (let i = 0; i < args.length; i++) {
    if (args[i] === '--name') name = args[++i];
    else if (args[i] === '--out') out = args[++i];
    else folders.push(args[i]);
  }
  if (!name || !out || folders.length === 0) {
    console.error('Usage: node scripts/theme-pack.mjs --name "Examples" --out Examples.qnotchpack <folder>...');
    return 2;
  }
  try { writeFileSync(out, pack(name, folders)); }
  catch (error) { console.error(error.message); return 1; }
  console.log(`${out}: ${folders.length} ${folders.length === 1 ? 'theme' : 'themes'}, ${statSync(out).size} bytes`);
  return 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) process.exitCode = main(process.argv.slice(2));
