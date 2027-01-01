const test = require('node:test');
const assert = require('node:assert/strict');
const {publish, table} = require('./benchmark-comment.cjs');

const rows = ['PlainText','Scoped','ThreeServices','FiveServices','Keyed','RouteQuery','JsonPost',
  'AsyncScoped','ValidationPass','ValidationFail','Activation','RequestDelegate'].map(Case =>
  ({Case, Time: [10,10,9,8], Bytes: [500,400,400,400], Mixed:true}));

function fixture() {
  const calls = [];
  const run = {path:'.github/workflows/http-benchmarks.yml', event:'pull_request', conclusion:'success',
    run_number:11, run_attempt:1, head_repository:{id:100,owner:{login:'owner'}}, head_sha:'abc',
    pull_requests:[], head_branch:'feature', html_url:'https://github.com/example/run'};
  const previous = {id:1,user:{login:'github-actions[bot]'},body:'<!-- minimalapi-http-benchmarks:10.1 -->'};
  const github = {
    rest:{
      pulls:{list:async () => ({data:[{number:3,head:{sha:'abc',repo:{id:100}}}]})},
      issues:{
        createComment: async ({body}) => calls.push(body),
        deleteComment: async ({comment_id}) => calls.push(comment_id)
      }
    },
    paginate:async () => [previous,{...previous,id:2,user:{login:'user'}},{...previous,id:3,body:'other report'}]
  };
  const args = {github,context:{payload:{workflow_run:run},repo:{}},reports:() => rows};
  return {calls,run,args,previous};
}

test('seven measurements plus row label, with distinct percentage baselines', () => {
  const text = table(rows,'Time');
  assert.ok(text.includes('Source generator PR vs master | Standard PR vs master | Standard PR vs Source generator PR'));
  assert.match(text,/10.000 \| 10.000 \| 9.000 \| 8.000 \| -10.0% \| -20.0% \| -11.1% \(mixed\)/);
  assert.match(table(rows,'Bytes'),/-20.0% \| 0.0% \| 0.0%/);
  assert.throws(() => table(rows.slice(1),'Time'));
  assert.throws(() => table([{...rows[0],Time:['@user',2,3,4]},...rows.slice(1)],'Time'));
});

test('creates both framework reports before deleting only the previous bot report', async () => {
  const {args,calls} = fixture();
  await publish(args);
  assert.equal(calls.length,2);
  assert.match(calls[0],/\.NET 10/);
  assert.match(calls[0],/\.NET 11/);
  assert.equal(calls[1],1);
});

test('ignores comments missing an author or body when replacing a report', async () => {
  const {args,calls,previous} = fixture();
  args.github.paginate = async () => [
    {...previous,id:2,user:null}, {...previous,id:3,body:null}, previous
  ];
  await publish(args);
  assert.equal(calls.length,2);
  assert.equal(calls[1],previous.id);
});

test('failed publication keeps existing comment', async () => {
  const {args,calls} = fixture();
  args.github.rest.issues.createComment = async () => { throw Error('failed'); };
  await assert.rejects(publish(args));
  assert.deepEqual(calls,[]);
});

test('skips stale commits, already published runs and failed runs', async () => {
  const {args,calls,run,previous} = fixture();
  run.head_sha='old';
  await publish(args);
  run.head_sha='abc';
  run.conclusion='failure';
  await publish(args);
  run.conclusion='success';
  previous.body='<!-- minimalapi-benchmarks:abc -->\n\n<!-- suite:http:12.1 -->';
  await publish(args);
  assert.deepEqual(calls,[]);
});

function samples(version, suite) {
  if (suite === 'HTTP') return rows;
  return Array.from({length:{Generator:22,Startup:14,Runtime:12}[suite]}, (_,i) => ({
    Method:'Generate', Parameters:'Count=' + i, Time:[100,110], Bytes:[0,8]
  }));
}

for (const first of ['http','pr']) {
  test('collates both workflows when ' + first + ' finishes first and replaces a rerun', async () => {
    const {args,calls,run,previous} = fixture();
    args.reports = samples;
    const other = first === 'http' ? 'pr' : 'http';
    run.path = '.github/workflows/' + first + '-benchmarks.yml';
    args.github.rest.issues.updateComment = async ({comment_id,body}) => {
      assert.equal(comment_id,previous.id);
      calls.push(body);
    };
    await publish(args);
    previous.body = calls[0];
    assert.ok(previous.body.includes('suite:' + first));
    assert.ok(!previous.body.includes('suite:' + other));
    calls.length=0;
    run.path = '.github/workflows/' + other + '-benchmarks.yml';
    run.run_number = 2;
    await publish(args);
    assert.equal(calls.length,1);
    assert.match(calls[0],/Source generator vs standard Minimal APIs/);
    assert.match(calls[0],/Generator, startup and runtime/);
    assert.equal(calls[0].match(/<details>/g).length,4);
    assert.match(calls[0],/110.00 \| 10.0% \| 0 \| 8 \| \+8 B/);
    previous.body = calls[0];
    calls.length=0;
    await publish(args);
    assert.equal(calls.length,0);
    run.run_attempt++;
    await publish(args);
    assert.equal(calls[1],previous.id);
    assert.ok(calls[0].includes('suite:' + first + ':11.1'));
    assert.ok(calls[0].includes('suite:' + other + ':2.2'));
  });
}

test('never carries results from a different commit or deletes a coverage comment', async () => {
  const {args,calls,previous} = fixture();
  previous.body='<!-- minimalapi-benchmarks:older -->\n\n<!-- suite:pr:4.1 -->\nold result';
  args.github.paginate = async () => [previous,{...previous,id:5,body:'# Summary'}];
  await publish(args);
  assert.doesNotMatch(calls[0],/old result/);
  assert.deepEqual(calls.slice(1),[1]);
});

test('rejects malformed benchmark data before modifying any comments', async () => {
  const {args,run,calls} = fixture();
  run.path = '.github/workflows/pr-benchmarks.yml';
  for (const bad of [{Method:'@someone'}, {Parameters:'<html>'}, {Time:[0,1]}, {Bytes:[1,-1]}]) {
    args.reports = (version,suite) => {
      const data = samples(version,suite);
      Object.assign(data[0],bad);
      return data;
    };
    await assert.rejects(publish(args));
  }
  assert.deepEqual(calls,[]);
});
