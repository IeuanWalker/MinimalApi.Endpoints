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
    metric === 'Time' ? '#### Time (µs/request)' : '#### Managed allocations (bytes/request)',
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

const marker = '<!-- minimalapi-http-benchmarks:';
async function publish({github, context, reports}) {
  const run = context.payload.workflow_run;
  const repo = context.repo;
  if (run.path !== '.github/workflows/http-benchmarks.yml' || run.event !== 'pull_request' ||
      run.conclusion !== 'success' || !run.head_repository) return;
  // Fork workflow_run events can have an empty pull_requests array.
  const {data: pulls} = await github.rest.pulls.list({...repo, state: 'open', base: 'master',
    head: run.head_repository.owner.login + ':' + run.head_branch});
  const pr = pulls.find(p => p.head.sha === run.head_sha && p.head.repo?.id === run.head_repository.id);
  if (!pr || (run.pull_requests.length && !run.pull_requests.some(p => p.number === pr.number))) return;

  const issue = {...repo, issue_number: pr.number};
  const comments = await github.paginate(github.rest.issues.listComments, {...issue, per_page: 100});
  const previous = comments.filter(c => c.user?.login === 'github-actions[bot]' && c.body?.startsWith(marker));
  const id = run.run_number + '.' + run.run_attempt;
  for (const comment of previous) {
    const [number, attempt] = comment.body.slice(marker.length).split(' ')[0].split('.').map(Number);
    if (number > run.run_number || (number === run.run_number && attempt >= run.run_attempt)) return;
  }

  const body = [
    marker + id + ' -->', '## Benchmark results', '### Source generator vs standard Minimal APIs',
    'Commit `' + run.head_sha.slice(0, 7) + '` · [Run and raw reports](' + run.html_url + ')',
    'Percentages compare displayed medians. Positive means the first implementation in the heading took longer or allocated more. Mixed means the paired time range spans zero.',
    'The last two rows isolate the scoped case. See the run summary for timing ranges.',
    ...[10, 11].flatMap(version => {
      const rows = reports(version);
      return ['### .NET ' + version, table(rows, 'Time'), table(rows, 'Bytes')];
    })
  ].join('\n\n');
  await github.rest.issues.createComment({...issue, body});
  for (const comment of previous)
    await github.rest.issues.deleteComment({...repo, comment_id: comment.id});
}

module.exports = { table, publish, read: version => JSON.parse(fs.readFileSync(
  'reports/http-summary-net' + version + '.0/comment.json', 'utf8')) };
