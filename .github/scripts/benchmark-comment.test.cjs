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
  previous.body='<!-- minimalapi-http-benchmarks:12.1 -->';
  await publish(args);
  assert.deepEqual(calls,[]);
});
