/* The demo's notepad calculator: a small, safe evaluator for one line at a time (no eval). It knows numbers, + - * / ^ ( ),
   percentages, `name = …` variables, a few units with `in`, fixed demo currency rates and day counts on dates. A line it can't
   read gets no answer, never an error, as in the app. */

type Dim = 'len' | 'mass' | 'temp' | 'cur' | 'time';
/** A value in this unit is `n * f + o` in the dimension's base unit (m, kg, °C, EUR, days). */
interface Unit { dim: Dim; f: number; o?: number; sym: string }
/** A number, maybe with a unit; or a percentage; or a date (local midnight, in ms). */
interface Val { n: number; u?: Unit; pct?: boolean; date?: number }
type Tok = { t: 'num'; v: number } | { t: 'id'; v: string } | { t: 'op'; v: string };

/** Fixed rates for the demo, per euro. The app fetches real ones. */
export const DEMO_RATES = { USD: 1.08, GBP: 0.85 };

const UNITS: Record<string, Unit> = Object.create(null);
const def = (names: string[], u: Unit) => names.forEach(n => (UNITS[n] = u));
def(['m', 'meter', 'meters', 'metre', 'metres'], { dim: 'len', f: 1, sym: 'm' });
def(['km', 'kilometer', 'kilometers', 'kilometre', 'kilometres'], { dim: 'len', f: 1000, sym: 'km' });
def(['cm', 'centimeter', 'centimeters', 'centimetre', 'centimetres'], { dim: 'len', f: 0.01, sym: 'cm' });
def(['mi', 'mile', 'miles'], { dim: 'len', f: 1609.344, sym: 'mi' });
def(['ft', 'foot', 'feet'], { dim: 'len', f: 0.3048, sym: 'ft' });
def(['kg', 'kilo', 'kilos', 'kilogram', 'kilograms'], { dim: 'mass', f: 1, sym: 'kg' });
def(['g', 'gram', 'grams'], { dim: 'mass', f: 0.001, sym: 'g' });
def(['lb', 'lbs', 'pound', 'pounds'], { dim: 'mass', f: 0.45359237, sym: 'lb' });
def(['°c', 'c', 'celsius'], { dim: 'temp', f: 1, sym: '°C' });
def(['°f', 'f', 'fahrenheit'], { dim: 'temp', f: 5 / 9, o: -160 / 9, sym: '°F' });
def(['eur', '€', 'euro', 'euros'], { dim: 'cur', f: 1, sym: 'EUR' });
def(['usd', '$', 'dollar', 'dollars'], { dim: 'cur', f: 1 / DEMO_RATES.USD, sym: 'USD' });
def(['gbp', '£'], { dim: 'cur', f: 1 / DEMO_RATES.GBP, sym: 'GBP' });
def(['min', 'mins', 'minute', 'minutes'], { dim: 'time', f: 1 / 1440, sym: 'min' });
def(['h', 'hr', 'hrs', 'hour', 'hours'], { dim: 'time', f: 1 / 24, sym: 'h' });
def(['d', 'day', 'days'], { dim: 'time', f: 1, sym: 'day' });
def(['wk', 'week', 'weeks'], { dim: 'time', f: 7, sym: 'week' });

const MONTHS = ['january', 'february', 'march', 'april', 'may', 'june', 'july', 'august', 'september', 'october', 'november', 'december'];
const month = (id: string) => (id.length >= 3 ? MONTHS.findIndex(m => m.startsWith(id)) : -1);
const KEYWORDS = new Set(['in', 'to', 'as', 'of']);

class NoAnswer extends Error {}
const fail = (): never => { throw new NoAnswer(); };

function lex(src: string): Tok[] {
  const out: Tok[] = [];
  let i = 0;
  while (i < src.length) {
    const rest = src.slice(i);
    const ws = /^\s+/.exec(rest);
    if (ws) { i += ws[0].length; continue; }
    const num = /^(\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?|\.\d+)/.exec(rest);
    if (num) { out.push({ t: 'num', v: Number(num[0].replace(/,/g, '')) }); i += num[0].length; continue; }
    const id = /^(°[cf]|[a-z_][a-z0-9_]*)/i.exec(rest);
    if (id) { out.push({ t: 'id', v: id[0] }); i += id[0].length; continue; }
    const c = rest[0];
    if ('€$£'.includes(c)) out.push({ t: 'id', v: c });
    else if ('+-*/^()%=×÷−'.includes(c)) out.push({ t: 'op', v: c === '×' ? '*' : c === '÷' ? '/' : c === '−' ? '-' : c });
    else fail();
    i++;
  }
  return out;
}

const midnight = (d: Date) => (d.setHours(0, 0, 0, 0), d.getTime());
const addDays = (ms: number, days: number) => { const d = new Date(ms); d.setDate(d.getDate() + Math.round(days)); return d.getTime(); };
const toBase = (v: Val) => v.n * v.u!.f + (v.u!.o ?? 0);
function convert(v: Val, u: Unit): Val {
  if (!v.u || v.u.dim !== u.dim || v.pct || v.date !== undefined) fail();
  return { n: (toBase(v) - (u.o ?? 0)) / u.f, u };
}
const plain = (v: Val) => !v.u && !v.pct && v.date === undefined;

function add(a: Val, b: Val, sign: 1 | -1): Val {
  if (a.date !== undefined) {
    if (b.date !== undefined && sign < 0) return { n: Math.round((a.date - b.date) / 864e5), u: UNITS.days };
    if (b.u?.dim === 'time') return { n: 0, date: addDays(a.date, sign * toBase(b)) };
    return fail();
  }
  if (b.date !== undefined) fail();
  // 120 + 15% is 138.
  if (b.pct && !a.pct) return { ...a, n: a.n * (1 + sign * b.n) };
  if (!!a.pct !== !!b.pct) fail();
  if (a.u && b.u) return { n: a.n + sign * convert(b, a.u).n, u: a.u };
  return { n: a.n + sign * b.n, u: a.u ?? b.u, pct: a.pct };
}
function mul(a: Val, b: Val): Val {
  if (a.date !== undefined || b.date !== undefined || (a.u && b.u)) fail();
  if (a.pct && b.pct) return { n: a.n * b.n, pct: true };
  return { n: a.n * b.n, u: a.u ?? b.u };
}
function div(a: Val, b: Val): Val {
  if (a.date !== undefined || b.date !== undefined || b.n === 0) fail();
  if (a.u && b.u) { if (a.u.dim !== b.u.dim) fail(); return { n: toBase(a) / toBase(b) }; }
  if (b.u) fail();
  return { n: a.n / b.n, u: a.u, pct: a.pct && !b.pct };
}

function parse(toks: Tok[], vars: Record<string, Val>): Val {
  let p = 0;
  const peek = () => toks[p];
  const isOp = (v: string) => peek()?.t === 'op' && peek().v === v;
  const isId = (v: string) => peek()?.t === 'id' && peek().v.toLowerCase() === v;
  const unitAt = (): Unit | undefined => {
    const t = peek();
    if (t?.t !== 'id' || Object.hasOwn(vars, t.v) || KEYWORDS.has(t.v.toLowerCase())) return undefined;
    return UNITS[t.v.toLowerCase()];
  };

  function primary(): Val {
    const t = toks[p++];
    if (!t) return fail();
    if (t.t === 'num') {
      // 1 Mar 2027, or 1 Mar for this year.
      const m = peek()?.t === 'id' ? month(peek().v.toLowerCase()) : -1;
      if (m >= 0) {
        p++;
        const yy = peek()?.t === 'num' ? (toks[p++] as { v: number }).v : new Date().getFullYear();
        const d = new Date(yy < 100 ? 2000 + yy : yy, m, t.v);
        if (d.getMonth() !== m) fail();
        return { n: 0, date: midnight(d) };
      }
      return { n: t.v };
    }
    if (t.t === 'op') {
      if (t.v !== '(') fail();
      const v = expr();
      if (!isOp(')')) fail();
      p++;
      return v;
    }
    if (Object.hasOwn(vars, t.v)) return vars[t.v];
    const id = t.v.toLowerCase();
    if (id === 'today' || id === 'now') return { n: 0, date: midnight(new Date()) };
    if (id === 'tomorrow' || id === 'yesterday') return { n: 0, date: addDays(midnight(new Date()), id === 'tomorrow' ? 1 : -1) };
    if (id === 'pi') return { n: Math.PI };
    // A currency sign before the amount: €89, $30.
    if ('€$£'.includes(id)) { const v = postfix(); if (!plain(v)) fail(); return { n: v.n, u: UNITS[id] }; }
    return fail();
  }
  function postfix(): Val {
    let v = primary();
    for (;;) {
      if (isOp('%')) { if (!plain(v)) fail(); p++; v = { n: v.n / 100, pct: true }; continue; }
      const u = unitAt();
      if (u && plain(v)) { p++; v = { n: v.n, u }; continue; }
      return v;
    }
  }
  // -2^2 is -(2^2), as in the apps: the minus binds looser than ^, and an exponent may carry its own sign.
  function unary(): Val {
    if (isOp('-')) { p++; const v = unary(); return v.date !== undefined ? fail() : { ...v, n: -v.n }; }
    if (isOp('+')) { p++; return unary(); }
    return power();
  }
  function power(): Val {
    const a = postfix();
    if (!isOp('^')) return a;
    p++;
    const b = unary();
    if (!plain(a) || !plain(b)) fail();
    return { n: a.n ** b.n };
  }
  function term(): Val {
    let a = unary();
    for (;;) {
      if (isOp('*')) { p++; a = mul(a, unary()); }
      else if (isOp('/')) { p++; a = div(a, unary()); }
      // 15% of 2400
      else if (isId('of')) { if (!a.pct) fail(); p++; const b = unary(); a = { ...b, n: a.n * b.n }; }
      else return a;
    }
  }
  function expr(): Val {
    let a = term();
    for (;;) {
      if (isOp('+')) { p++; a = add(a, term(), 1); }
      else if (isOp('-')) { p++; a = add(a, term(), -1); }
      else return a;
    }
  }

  let v = expr();
  // 250 km in miles
  if (isId('in') || isId('to') || isId('as')) {
    p++;
    const t = toks[p++];
    const u = t?.t === 'id' ? UNITS[t.v.toLowerCase()] : undefined;
    v = u ? convert(v, u) : fail();
  }
  if (p !== toks.length) fail();
  return v;
}

// Like the apps on automatic decimals: an answer that ends shows in full (up to 10 decimals); one that doesn't shows
// "≈" and 4 decimals, or 10 when 4 would all be zeros (250 km in miles ≈ 155.3428 mi, 1/30000 ≈ 0.0000333333).
const fmt = (x: number, digits: number) => {
  const r = Math.round(x * 10 ** digits) / 10 ** digits;
  return (r === 0 ? 0 : r).toLocaleString('en-US', { maximumFractionDigits: digits });
};
const num = (n: number) => {
  const x = Math.abs(n) < 1e-12 ? 0 : n;
  const ends = Math.abs(x - Math.round(x * 1e10) / 1e10) <= 2.5 * Number.EPSILON * Math.max(1, Math.abs(x)); // a couple of floating-point steps at this size
  if (ends) return fmt(x, 10);
  const short = fmt(x, 4);
  return `≈ ${short === '0' || short === '-0' ? fmt(x, 10) : short}`;
};
const pad = (n: number) => String(n).padStart(2, '0');
function show(v: Val) {
  // Dates read as ISO, as in the apps: 2027-01-03.
  if (v.date !== undefined) { const d = new Date(v.date); if (!(d.getFullYear() >= 1 && d.getFullYear() <= 9999)) fail(); return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`; }
  if (!Number.isFinite(v.n) || Math.abs(v.n) >= 1e15) return fail();
  if (v.pct) return `${num(v.n * 100)}%`;
  if (!v.u) return num(v.n);
  if (v.u.dim === 'cur') {
    const whole = Math.abs(v.n - Math.round(v.n)) < 0.005;
    return `${(Math.abs(v.n) < 0.005 ? 0 : v.n).toLocaleString('en-US', { minimumFractionDigits: whole ? 0 : 2, maximumFractionDigits: whole ? 0 : 2 })} ${v.u.sym}`;
  }
  return `${num(v.n)} ${v.u.sym}`;
}

/** One line's answer, or null. `vars` gains the line's variable. A line that is only a number has nothing to answer. */
export function calcLine(raw: string, vars: Record<string, Val>): string | null {
  const line = raw.trim();
  if (!line || line.startsWith('#') || line.startsWith('//')) return null;
  const tryLine = (text: string) => {
    try {
      const assign = /^([a-z_][a-z0-9_]*)\s*=(?!=)(.*)$/i.exec(text);
      if (assign && KEYWORDS.has(assign[1].toLowerCase())) return null;
      const toks = lex(assign ? assign[2] : text);
      if (!toks.length || (!assign && toks.length === 1 && toks[0].t === 'num')) return null;
      const v = parse(toks, vars);
      const answer = show(v);
      if (assign) vars[assign[1]] = v;
      return answer;
    } catch {
      // Not a calculation, or one too deep to evaluate (thousands of nested brackets): no answer either way.
      return null;
    }
  };
  // "Per person: total / 4" reads the part after the label.
  const label = /^[^:=#]+:\s*(.+)$/.exec(line);
  return tryLine(line) ?? (label ? tryLine(label[1]) : null);
}

export type CalcVars = Record<string, Val>;

/** Every line's answer in order, and the variables the sheet ends with. */
export function calcSheet(text: string) {
  const vars: CalcVars = Object.create(null);
  const answers = text.split('\n').map(l => calcLine(l, vars));
  return { answers, vars };
}
