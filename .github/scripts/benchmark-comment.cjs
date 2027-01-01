const fs = require('node:fs');

const labels = {
  PlainText: 'GET plain text, no DI', Scoped: 'GET 1 scoped service',
  ThreeServices: 'GET 3 mixed services', FiveServices: 'GET 5 mixed services',
  Keyed: 'GET keyed singleton', RouteQuery: 'GET route + query',
  JsonPost: 'POST JSON + scoped service', AsyncScoped: 'GET async + scoped service',
  ValidationPass: 'POST validation, valid', ValidationFail: 'POST validation, rejected',
  Activation: 'Scoped activation model', RequestDelegate: 'Scoped request delegate'
};

function table(rows, metric) {
  if (!Array.isArray(rows) || rows.length !== Object.keys(labels).length) throw Error('Incomplete report');
  const digits = metric === 'Time' ? 3 : 0;
  const lines = [
    metric === 'Time' ? '##### Time (µs/request)' : '##### Managed allocations (bytes/request)',
    '',
    '| Scenario | Source generator (master) | Standard Minimal (master) | Source generator (PR) | Standard Minimal (PR) | Source generator PR vs master | Standard PR vs master | Standard PR vs Source generator PR |',
    '|---|---:|---:|---:|---:|---:|---:|---:|'
  ];
  // Build Markdown from trusted labels and numeric values only. Never post artifact text.
  for (const [key, label] of Object.entries(labels)) {
    const row = rows.find(r => r.Case === key);
    const values = row?.[metric];
    if (!Array.isArray(values) || values.length !== 4 || typeof row.Mixed !== 'boolean' ||
        !values.every(v => Number.isFinite(v) && v > 0 && v < 1e12)) throw Error('Invalid measurement for ' + key);
    const cells = values.map(n => n.toFixed(digits));
    const delta = (current, baseline) => {
      if (+cells[baseline] === 0) return 'n/a';
      const percent = (100 * (cells[current] / cells[baseline] - 1)).toFixed(1);
      if (+percent === 0) return '0.0%';
      return (+percent > 0 ? '+' : '') + percent + '%';
    };
    const mixed = metric === 'Time' && row.Mixed ? ' (mixed)' : '';
    lines.push('| ' + [label, ...cells, delta(2, 0), delta(3, 1), delta(3, 2) + mixed].join(' | ') + ' |');
  }
  return lines.join('\n');
}

const suites = {Generator:22, Startup:14, Runtime:12};
const marker = '<!-- minimalapi-benchmarks:';
const legacy = '<!-- minimalapi-http-benchmarks:';

function comparison(rows, suite) {
  if (!Array.isArray(rows) || rows.length !== suites[suite]) throw Error('Incomplete ' + suite + ' report');
  const lines = [
    '| Method | Parameters | Master (ns) | PR (ns) | Time change | Master (B) | PR (B) | Allocation change |',
    '|---|---|---:|---:|---:|---:|---:|---:|'
  ];
  const seen = new Set();
  for (const {Method, Parameters, Time, Bytes} of rows) {
    // Only allow simple benchmark identifiers. PR artifacts are untrusted.
    if (typeof Method !== 'string' || !/^[A-Za-z0-9_]{1,80}$/.test(Method) ||
        typeof Parameters !== 'string' || !/^[A-Za-z0-9_]{1,40}=[A-Za-z0-9_]{1,60}$/.test(Parameters) ||
        seen.has(Method + ':' + Parameters)) throw Error('Invalid benchmark label');
    seen.add(Method + ':' + Parameters);
    function cells(pair, digits) {
      if (!Array.isArray(pair) || pair.length !== 2 ||
          !pair.every(x => Number.isFinite(x) && x >= 0 && x < 1e15)) throw Error('Invalid benchmark measurement');
      const [base, head] = pair;
      const change = base ? (100 * (head / base - 1)).toFixed(1) + '%' : (head ? '+' + head + ' B' : '0 B');
      return [base.toFixed(digits), head.toFixed(digits), change];
    }
    if (!Array.isArray(Time) || !Time.every(n => n > 0)) throw Error('Invalid time');
    const memory = Array.isArray(Bytes) && Bytes.length === 2 && Bytes.includes(null)
      ? ['n/a','n/a','n/a'] : cells(Bytes, 0);
    lines.push('| ' + [Method, Parameters, ...cells(Time, 2), ...memory].join(' | ') + ' |');
  }
  return lines.join('\n');
}

function section(kind, run, reports) {
  const http = kind === 'http';
  const lines = [
    '<!-- suite:' + kind + ':' + run.run_number + '.' + run.run_attempt + ' -->',
    http ? '### Source generator vs standard Minimal APIs' : '### Generator, startup and runtime',
    '[Run and raw reports](' + run.html_url + ')',
    http ? 'Percentages compare displayed medians. Mixed means the paired time range spans zero. The last two rows isolate the scoped case.'
      : 'Mean time and managed allocations per operation. Changes compare the PR with master.'
  ];
  for (const suite of http ? ['HTTP'] : Object.keys(suites)) {
    lines.push('<details><summary>' + suite + ' · .NET 10 and 11</summary>');
    for (const version of [10,11]) {
      const rows = reports(version, suite);
      lines.push('#### .NET ' + version);
      if (http) lines.push(table(rows, 'Time'), table(rows, 'Bytes'));
      else lines.push(comparison(rows, suite));
    }
    lines.push('</details>');
  }
  return lines.join('\n\n');
}

async function publish({github, context, reports}) {
  const run = context.payload.workflow_run;
  const repo = context.repo;
  const kind = {'.github/workflows/http-benchmarks.yml':'http', '.github/workflows/pr-benchmarks.yml':'pr'}[run.path];
  if (!kind || run.event !== 'pull_request' || run.conclusion !== 'success' || !run.head_repository) return;
  const {data: pulls} = await github.rest.pulls.list({...repo, state:'open', base:'master',
    head: run.head_repository.owner.login + ':' + run.head_branch});
  const pr = pulls.find(p => p.head.sha === run.head_sha && p.head.repo?.id === run.head_repository.id);
  if (!pr || (run.pull_requests.length && !run.pull_requests.some(p => p.number === pr.number))) return;

  const issue = {...repo, issue_number:pr.number};
  const comments = await github.paginate(github.rest.issues.listComments, {...issue, per_page:100});
  const previous = comments.filter(c => c.user?.login === 'github-actions[bot]' &&
    (c.body?.startsWith(marker) || c.body?.startsWith(legacy)));
  const header = marker + run.head_sha + ' -->';
  const current = previous.findLast(c => c.body.startsWith(header));
  const sections = {};
  // Keep only sections from the same commit. Run numbers are local to each workflow.
  for (const part of current?.body.split(/(?=<!-- suite:)/) ?? []) {
    const match = part.match(/^<!-- suite:(http|pr):(\d+)\.(\d+) -->/);
    if (!match) continue;
    const [, key, number, attempt] = match;
    if (key === kind && (+number > run.run_number ||
        (+number === run.run_number && +attempt >= run.run_attempt))) return;
    sections[key] = part.trim();
  }

  const replace = !current || Boolean(sections[kind]);
  sections[kind] = section(kind, run, reports);
  const body = [header, '## Benchmark results', 'Commit `' + run.head_sha.slice(0,7) +
    '` · Positive changes mean more time or allocation.', sections.http, sections.pr].filter(Boolean).join('\n\n');
  if (body.length > 65536) throw Error('Benchmark report exceeds the GitHub comment limit');
  if (replace) await github.rest.issues.createComment({...issue, body});
  else await github.rest.issues.updateComment({...repo, comment_id:current.id, body});
  for (const comment of previous) {
    if (replace || comment.id !== current.id)
      await github.rest.issues.deleteComment({...repo, comment_id:comment.id});
  }
}

function read(version, suite) {
  const path = suite === 'HTTP' ? 'http-summary-net' + version + '.0/comment.json'
    : 'pr-summary-net' + version + '.0-' + suite + '/comparison.json';
  return JSON.parse(fs.readFileSync('reports/' + path, 'utf8'));
}

module.exports = {table, comparison, publish, read};
