// Compares --measure reports with the idle figures QNotch advertises (README.md and website/), on either platform.
// Usage: node scripts/idle-targets.mjs <performance.json | measure dir>...
// A review, not a gate: a missed target exits 0. The hard limits stay with --measure, which exits 1 when one fails (spec/diagnostics.md, Measure).
// Exits 2 only when there is nothing to review: no argument, or a file that is not a performance report.
import { readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';

/** Task Manager, Activity Monitor and our documents all write MB for 1024 * 1024 bytes. */
export const MB = 1024 * 1024;

/**
 * The advertised figures. tests/repository/idle-targets.test.mjs fails when the README or the website says something else.
 * Windows memory is the working set. Mac memory is the physical footprint (Memory in Activity Monitor), not the resident size, and no Mac CPU figure is advertised.
 */
export const TARGETS = {
  Windows: { cpuPercentOneCore: 0.08, memoryMB: 42 },
  macOS: { memoryMB: 20 },
};

const number = value => typeof value === 'number' && Number.isFinite(value) && value >= 0;
const judge = (measured, target) => (measured <= target ? 'within' : 'above');

/** Reviews one report: its advertised figures, and the hard limits the report itself says failed. */
export function reviewReport(report) {
  if (!report || typeof report !== 'object' || !number(report.interval_seconds) || typeof report.state !== 'string') {
    throw new Error('not a performance report (no interval_seconds and state)');
  }
  const { platform } = report;
  const failedLimits = (Array.isArray(report.limits) ? report.limits : []).filter(limit => limit.ok !== true);
  const result = { platform, figures: [], failedLimits };
  const skip = (name, note, measured) => result.figures.push({ name, status: 'not comparable', note, measured });

  if (platform === 'Windows') {
    const targets = TARGETS.Windows;
    // Reports from before --measure, and ones taken with some modules off, describe another state in words.
    const other = report.state === 'collapsed' ? null : `state is "${report.state}", not "collapsed"`;
    const memory = [report.resident_bytes_start, report.resident_bytes_end];
    if (other || !number(report.cpu_percent_one_core)) skip('cpu', other ?? 'no cpu_percent_one_core');
    else result.figures.push({ name: 'cpu', target: targets.cpuPercentOneCore, measured: report.cpu_percent_one_core, status: judge(report.cpu_percent_one_core, targets.cpuPercentOneCore) });
    if (other || !memory.every(number)) skip('memory', other ?? 'no resident_bytes_start and resident_bytes_end');
    else {
      // The larger end, as the hard limit does.
      const measured = Math.max(...memory) / MB;
      result.figures.push({ name: 'memory', target: targets.memoryMB, measured, status: judge(measured, targets.memoryMB) });
    }
  } else if (platform === 'macOS') {
    skip('cpu', 'no Mac CPU figure is advertised');
    const footprint = report.phys_footprint_bytes_end;
    skip('memory', `${TARGETS.macOS.memoryMB} MB is the footprint of a settled app; --measure opens the panel at launch, so read Activity Monitor instead (docs/macos/performance.md)`,
      number(footprint) ? footprint / MB : undefined);
  } else {
    skip('cpu', `unknown platform ${JSON.stringify(platform)}`);
    skip('memory', `unknown platform ${JSON.stringify(platform)}`);
  }
  return result;
}

/** Combines several comparable runs the way the documented figures were made: mean CPU; for memory, the largest run. */
export function summarize(results) {
  return ['cpu', 'memory'].flatMap(name => {
    const runs = results.flatMap(r => r.figures).filter(f => f.name === name && f.target !== undefined);
    if (runs.length < 2) return [];
    const values = runs.map(f => f.measured);
    const measured = name === 'cpu' ? values.reduce((a, b) => a + b, 0) / values.length : Math.max(...values);
    return [{ name, target: runs[0].target, measured, runs: runs.length, status: judge(measured, runs[0].target) }];
  });
}

const show = (name, value) => (name === 'cpu' ? `${value.toFixed(3)}% of one core` : `${value.toFixed(1)} MB`);

export function formatFigure({ name, target, measured, status, note, runs }) {
  const label = runs ? `${name}, ${name === 'cpu' ? 'mean' : 'largest'} of ${runs} runs` : name;
  if (target === undefined) return `  ${label}: ${status}${measured === undefined ? '' : ` (${show(name, measured)})`}: ${note}`;
  return `  ${label}: ${show(name, measured)}, ${status === 'within' ? 'within' : 'ABOVE'} the advertised ${name === 'cpu' ? `${target}%` : `${target} MB`}`;
}

/** Reads a performance.json, or the one in a --measure directory. The Mac's recorded samples hold an array of reports. */
export function readReports(path) {
  const file = statSync(path).isDirectory() ? join(path, 'performance.json') : path;
  const json = JSON.parse(readFileSync(file, 'utf8').replace(/^\uFEFF/, ''));
  return Array.isArray(json) ? json : [json];
}

/** Reviews every path and prints the result; returns the exit code. */
export function main(paths, log = console.log, error = console.error) {
  if (!paths.length) {
    error('Usage: node scripts/idle-targets.mjs <performance.json | measure dir>...');
    return 2;
  }
  const results = [];
  let unreadable = false;
  for (const path of paths) {
    try {
      const reviewed = readReports(path).map(reviewReport);
      if (!reviewed.length) throw new Error('no reports');
      reviewed.forEach((result, i) => {
        log(`${path}${reviewed.length > 1 ? ` [${i + 1}]` : ''} (${result.platform ?? 'unknown platform'})`);
        result.figures.forEach(figure => log(formatFigure(figure)));
        for (const limit of result.failedLimits) log(`  HARD LIMIT FAILED: ${limit.name} ${limit.measured}, limit ${limit.limit}`);
      });
      results.push(...reviewed);
    } catch (e) {
      error(`${path}: ${e.message}`);
      unreadable = true;
    }
  }
  const summary = summarize(results);
  if (summary.length) {
    log('All comparable runs');
    summary.forEach(figure => log(formatFigure(figure)));
  }
  // One short run is noisy: several runs decide.
  const verdict = summary.length ? summary : results.flatMap(r => r.figures);
  if (verdict.some(f => f.status === 'above')) {
    log('Above an advertised figure. Repeat the run on a quiet machine; if several runs agree, find the cause or correct the claim. Does not fail the check.');
  }
  return unreadable ? 2 : 0;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) process.exitCode = main(process.argv.slice(2));
