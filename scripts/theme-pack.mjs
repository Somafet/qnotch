// Makes a theme collection (.qnotchpack) out of folders (spec/picture-themes.md, Making one).
// Usage: node scripts/theme-pack.mjs --name "Examples" --out Examples.qnotchpack <folder>...
// A folder holds theme.json or, for a pet (spec/pets.md), pet.json: the entry as in the collection but with file names in "pictures", and those PNG files.
// Without --name, one pet's folder makes the file of a built-in pet, such as pets/notch-cat.json: only its entry.
// Only the pictures are put in here. The app's reader has the rules: run the Windows tests with --check-theme <file> to see what it says.
import { existsSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { join, win32 } from 'node:path';
import { pathToFileURL } from 'node:url';

export const MAX_BYTES = 8 * 1024 * 1024;
const PNG = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]);

/** Whether a folder holds a pet. */
const isPet = folder => existsSync(join(folder, 'pet.json'));

/** One folder as an entry of the collection. */
export function readEntry(folder) {
  const file = join(folder, isPet(folder) ? 'pet.json' : 'theme.json');
  let entry;
  try { entry = JSON.parse(readFileSync(file, 'utf8')); }
  catch (error) { throw new Error(`${file}: ${error.message}`); }
  if (entry === null || typeof entry !== 'object' || Array.isArray(entry)) throw new Error(`${file}: not an object`);
  if (entry.pictures === undefined) return entry;
  const pictures = {};
  for (const [name, picture] of Object.entries(entry.pictures)) {
    // Only files of this folder: an entry never takes anything else of the computer with it. win32 knows / and \ on every system.
    if (typeof picture !== 'string' || win32.basename(picture) !== picture || !/\.png$/i.test(picture)) throw new Error(`${file}: "${name}" is not the name of a PNG file in the folder`);
    const bytes = readFileSync(join(folder, picture));
    if (!bytes.subarray(0, PNG.length).equals(PNG)) throw new Error(`${join(folder, picture)}: not a PNG`);
    pictures[name] = bytes.toString('base64');
  }
  return { ...entry, pictures };
}

/** The file's text. Keys stay in the order of each theme.json and pet.json. */
export function pack(name, folders) {
  const themes = folders.filter(folder => !isPet(folder)), pets = folders.filter(isPet);
  if (themes.length < 1 || themes.length > 8) throw new Error('a collection has 1 to 8 themes');
  if (pets.length > 8) throw new Error('a collection has at most 8 pets');
  const collection = { version: 2, name, themes: themes.map(readEntry), ...(pets.length > 0 && { pets: pets.map(readEntry) }) };
  const text = JSON.stringify(collection, null, 2) + '\n';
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
  const builtIn = !name && folders.length === 1 && isPet(folders[0]);
  if (!(name || builtIn) || !out || folders.length === 0) {
    console.error('Usage: node scripts/theme-pack.mjs --name "Examples" --out Examples.qnotchpack <folder>...\n       node scripts/theme-pack.mjs --out pets/<id>.json <pet folder>');
    return 2;
  }
  try { writeFileSync(out, builtIn ? JSON.stringify(readEntry(folders[0]), null, 2) + '\n' : pack(name, folders)); }
  catch (error) { console.error(error.message); return 1; }
  console.log(`${out}: ${folders.length} ${folders.length === 1 ? 'entry' : 'entries'}, ${statSync(out).size} bytes`);
  return 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) process.exitCode = main(process.argv.slice(2));
