import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import test from 'node:test';
import { MB, TARGETS, reviewReport, summarize } from '../../scripts/idle-targets.mjs';

const root = resolve(import.meta.dirname, '../..');
const script = join(root, 'scripts/idle-targets.mjs');

const windows = (cpu, startMB, endMB = startMB, extra = {}) => ({
  platform: 'Windows', state: 'collapsed', interval_seconds: 30, cpu_percent_one_core: cpu,
  resident_bytes_start: startMB * MB, resident_bytes_end: endMB * MB,
  limits: [{ name: 'idle_cpu_percent_one_core', limit: 0.1, measured: cpu, ok: cpu <= 0.1 }], ...extra,
});
const statuses = report => Object.fromEntries(reviewReport(report).figures.map(f => [f.name, f.status]));

function run(reports) {
  const dir = mkdtempSync(join(tmpdir(), 'qnotch-idle-'));
  try {
    const files = reports.map((report, i) => {
      const file = join(dir, `${i}.json`);
      writeFileSync(file, typeof report === 'string' ? report : JSON.stringify(report));
      return file;
    });
    return spawnSync(process.execPath, [script, ...files], { encoding: 'utf8' });
  } finally {
    rmSync(dir, { recursive: true });
  }
}

test('Windows reports are judged at the advertised figures, in percent of one core and 1024-based MB', () => {
  assert.deepEqual(statuses(windows(0.08, 42)), { cpu: 'within', memory: 'within' });
  assert.deepEqual(statuses(windows(0.081, 42)), { cpu: 'above', memory: 'within' });
  // 43.9 decimal MB is 41.9 MB; 42.1 MB is over.
  assert.equal(statuses({ ...windows(0.05, 30), resident_bytes_end: 43_900_000 }).memory, 'within');
  assert.equal(statuses(windows(0.05, 30, 42.1)).memory, 'above');
  assert.equal(statuses(windows(0.05, 42.1, 30)).memory, 'above', 'the larger end counts, as in the hard limit');
});

test('a Windows report of another state, or without the figures, is not judged', () => {
  for (const state of ['open', 'collapsed then open', 'collapsed; Terminal on; all other modules off']) {
    assert.deepEqual(statuses(windows(0.5, 90, 90, { state })), { cpu: 'not comparable', memory: 'not comparable' });
  }
  const { cpu_percent_one_core: _, ...noCpu } = windows(0.05, 30);
  assert.deepEqual(statuses(noCpu), { cpu: 'not comparable', memory: 'within' });
});

test('Mac reports are never judged against a Windows figure or by resident size', () => {
  const samples = JSON.parse(readFileSync(join(root, 'docs/macos/performance-2026-11-30-limits.json'), 'utf8'));
  for (const sample of samples) {
    const { figures } = reviewReport(sample);
    assert.deepEqual(figures.map(f => f.status), ['not comparable', 'not comparable']);
    assert.equal(figures[1].measured, sample.phys_footprint_bytes_end / MB);
  }
});

test('several runs are summarized by mean CPU and the largest memory', () => {
  const [cpu, memory] = summarize([windows(0.06, 30), windows(0.09, 40), windows(0.5, 90, 90, { state: 'open' })].map(reviewReport));
  assert.equal(cpu.runs, 2);
  assert.ok(Math.abs(cpu.measured - 0.075) < 1e-12);
  assert.equal(cpu.status, 'within');
  assert.equal(memory.measured, 40);
});

test('a missed target, even a failed hard limit, is reported without failing; an unusable file fails', () => {
  const missed = run([windows(0.09, 50)]);
  assert.equal(missed.status, 0, missed.stderr);
  assert.match(missed.stdout, /cpu: 0\.090% of one core, ABOVE the advertised 0\.08%/);
  assert.match(missed.stdout, /memory: 50\.0 MB, ABOVE the advertised 42 MB/);
  assert.doesNotMatch(missed.stdout, /HARD LIMIT/);

  const failed = run([windows(0.2, 50)]);
  assert.equal(failed.status, 0);
  assert.match(failed.stdout, /HARD LIMIT FAILED: idle_cpu_percent_one_core 0\.2, limit 0\.1/);

  for (const bad of ['not json', '{}', '[]']) assert.equal(run([bad, windows(0.05, 30)]).status, 2, bad);
  assert.equal(run([]).status, 2);
});

test('the advertised targets stay inside the hard limits both platforms enforce', () => {
  const measure = readFileSync(join(root, 'src/QNotch/Shell/Diagnostics/Measure.cs'), 'utf8');
  assert.match(measure, /const double CpuLimit = 0\.1;/);
  assert.match(measure, /const long ResidentLimit = 80L \* 1024 \* 1024;/);
  assert.match(measure, /code = limits\.All\(l => l\.Ok\) \? 0 : 1;/);
  const mac = readFileSync(join(root, 'src/QNotch.Mac/Sources/QNotchMacCore/PerformanceLimits.swift'), 'utf8');
  assert.match(mac, /cpuPercentOneCore = 0\.1\r?\n/);
  assert.match(mac, /statsWingsCPUPercentOneCore = 0\.15\r?\n/);
  assert.match(mac, /residentBytes = 80\.0 \* 1024 \* 1024\r?\n/);
  assert.ok(TARGETS.Windows.cpuPercentOneCore < 0.1 && TARGETS.Windows.memoryMB < 80 && TARGETS.macOS.memoryMB < 80);
});

test('the README and the website advertise exactly these figures', () => {
  const guides = 'website/src/pages/guides';
  const pages = ['README.md', 'website/src/pages/[...platform].astro', 'website/src/pages/llms.txt.ts', 'website/src/components/OpenSource.astro',
    ...readdirSync(join(root, guides)).filter(name => name.endsWith('.astro')).map(name => `${guides}/${name}`)];
  const memory = new Set();
  const cpu = new Set();
  for (const page of pages) {
    for (const line of readFileSync(join(root, page), 'utf8').split('\n').filter(line => /\bidl(e|es)\b/i.test(line))) {
      for (const [, value] of line.matchAll(/(\d+(?:\.\d+)?) MB/g)) memory.add(Number(value));
      if (line.includes('of one core')) for (const [, value] of line.matchAll(/(\d+(?:\.\d+)?)%/g)) cpu.add(Number(value));
    }
  }
  assert.deepEqual([...cpu], [TARGETS.Windows.cpuPercentOneCore]);
  assert.deepEqual([...memory].sort(), [TARGETS.macOS.memoryMB, TARGETS.Windows.memoryMB]);
});
