# Endpoint benchmarks

Run from the repository root. Use the same SDK, target framework and machine for comparisons.

```powershell
dotnet run -c Release -f net11.0 --project benchmarks -- --filter '*'
```

Replace `net11.0` with `net10.0` to compare frameworks. Add `--job Dry` for a quick smoke test. The dry job is unsuitable for performance comparisons.

## Generator scenarios

[Scenario benchmarks](ScenarioBenchmarks.cs) add unchanged and unrelated edits, endpoint and validator addition/removal, constructor and keyed DI edits, route groups, duplicate routes and validators, missing verbs, and one or eight imported feature libraries. The single-feature scenario shares [source fixtures](ManifestSources.cs) with the assembly manifest tests. Metadata emission and output checks happen outside the timed operation. Duplicate routes exercise generation with repeated paths. The missing verb and duplicate validator cases check diagnostics.

## Application startup

[Startup benchmarks](StartupBenchmarks.cs) compile the generated host in setup. Each iteration measures a fresh registration, mapping, host start, first TestServer request, optional-constructor or disposable endpoint request, or OpenAPI document request. First requests include the client and JSON response check. Host startup includes registration and mapping. None of these measure process launch or network latency.

The small host has ten endpoints and ten validators. The shared case imports an additional endpoint and validator from a compiled library. Full runs also measure a 1,000-endpoint host. The library supports one automatic validator per request model, so the scale cases use distinct models.

## CI profiles

[PR benchmarks](../.github/workflows/pr-benchmarks.yml) builds both revisions with the same PR fixtures, pins SDK 11.0.101 in the CI checkouts, disables parallel builds, shuts down build servers and records machine details. BenchmarkDotNet 0.16.0-preview.2 runs each case in separate processes on .NET 10 and 11. The preview dependency is limited to benchmark tooling. The reports include runtime and GC details.

| Mode | Launches | Warm-ups | Iterations | Target duration | Generator sizes |
|---|---:|---:|---:|---:|---|
| PR | 2 | 3 | 6 | 150 ms | 10, 100 |
| Full | 5 | 10 | 20 | 500 ms | 10, 100, 500, 1,000 |

Each framework runs three parallel jobs. Generator covers generation and incremental scenarios (22 PR cases), Startup covers registration and host lifecycle (14), and Runtime covers cached delegates (12). Each job measures both revisions sequentially on one runner when comparing commits. Reports and artifacts are separate per framework and suite.

The 1,000-endpoint group edit runs in both modes. Startup benchmarks use fresh hosts and one invocation per iteration, so durations can be shorter than the target. Set `BENCHMARK_FULL=true` to include the extra sizes locally. Run `--job Dry` for a functional check.

Full jobs run nightly, on master pushes and tags, and by manual dispatch. Manual runs on a branch compare against master. Single-revision jobs report the selected commit only. The workflow validates all reports, publishes a job summary and uploads raw measurements. Hosted-runner timings are indicative. No timing threshold blocks a PR.

The [comment workflow](../.github/workflows/benchmark-comment.yml) runs from the default branch after a successful PR benchmarks or HTTP benchmarks run. The first completed workflow posts its results. The other adds its tables to the same comment for that commit. Each section includes .NET 10 and 11, with a link to the corresponding run. A successful rerun replaces the comment and preserves results from the other workflow for that commit. Failed and stale runs leave the report untouched. Code coverage has its own comment.

## Source generator

Each size uses one source file per endpoint, a unique request model and a matching validator. The benchmarks measure elapsed time and allocations for a new driver, a handler-only edit, and a route edit. Each edit starts from the same immutable driver snapshot. Setup checks the generated route count, filter count and expected effect of each edit.

Parsing, reference loading and initial compilation construction happen in setup. Results measure generator work on prepared Roslyn compilations, excluding MSBuild, HTTP requests and OpenAPI document generation.

## HTTP pipeline comparison

[See the measured results for master and the PR](Comparison/Results.md) on .NET 10 and .NET 11.

[Source generator](Comparison/GeneratedApi) uses this checkout's library and analyzer. [Standard](Comparison/StandardApi) maps inline Minimal API handlers without referencing the endpoint library. Both apps compile the same [workload](Comparison/Workload.cs) under distinct namespaces to keep the linked types unambiguous.

| Scenario | What runs |
| --- | --- |
| Plain text | GET without any application services |
| 1 scoped service | GET with a single scoped value |
| 3 mixed services | GET with one scoped, one singleton and one transient argument |
| 5 mixed services | GET with the same three services plus a second scoped and a second transient argument. The scoped instance is reused. |
| Keyed singleton | GET with a string key and `[FromKeyedServices]` |
| Route + query | GET with `[AsParameters]`, an integer route segment and a query value |
| JSON + scoped service | POST with JSON binding, a scoped calculator and a JSON response |
| Async + scoped service | GET with a scoped service and one `Task.Yield()` to exercise a continuation |
| Validation, valid / rejected | POST with the same FluentValidation rule. The generated app uses the library filter and the standard app registers a filter explicitly. Success returns HTTP 200 and failure returns HTTP 400 with a validation problem. |

### Paired HTTP comparison

Build both checkouts with the same SDK and the PR's `benchmarks/` directory, as in the [HTTP workflow](../.github/workflows/http-benchmarks.yml). Use a separate checkout for master, here named `../master`. Run from the PR root. Repeat with `net10.0` after the first comparison finishes.

```powershell
$f = 'net11.0'
$out = "BenchmarkDotNet.Artifacts/paired-$f"
foreach ($r in '../master', '.') {
    dotnet build "$r/benchmarks/EndpointBenchmarks.csproj" -c Release -f $f
    if ($LASTEXITCODE) { throw "Build failed for $r" }
}
./benchmarks/Run-HttpBenchmarks.ps1 -BasePath ../master -PullRequestPath . -Framework $f -OutputPath $out
./benchmarks/Compare-HttpBenchmarks.ps1 -BasePath "$out/base" -PullRequestPath "$out/pr" -Framework $f -BaseRevision (git -C ../master rev-parse HEAD) -HeadRevision (git rev-parse HEAD) -OutputPath "$out/comparison.md"
```

The paired runner reuses the HTTP fixtures from BenchmarkDotNet. It controls request order and timing directly so both apps can be measured back to back.

- Each revision runs in four fresh processes. Master runs first for launches 1 and 4. The PR runs first for launches 2 and 3. Even launches also reverse the HTTP scenario order.
- Each process primes GET for five seconds and JSON POST for three seconds. Each scenario then runs four warm-up pairs and eight measured pairs. Each pair measures both implementations in alternating order. Batches run for at least 125 ms, checking elapsed time every 64 operations.
- The runner records elapsed time and process-wide managed allocations per batch. Dividing by completed operations gives time and bytes per request. Each launch contributes its median, and the tables report the median of those four values. Background allocations can affect small byte differences.
- For generator vs Standard, compute the percentage difference within each pair before taking medians. For comparisons across revisions, compare corresponding launch medians. The report shows the minimum and maximum of the four launch differences. A range spanning zero means the direction was inconclusive. A range on one side of zero alone does not establish statistical significance. Check the unchanged Standard control for drift.

Setup verifies status, media type and the expected response body or validation error. Timed HTTP calls check status and include HttpClient, TestServer, routing, binding, DI, filters, response buffering and disposal. Startup, Kestrel, sockets, TLS, external I/O and concurrent traffic are excluded.

Two additional measurements use the one-scoped-service GET to help locate overhead.

- **Activation model** creates a DI scope, resolves the service or registered endpoint, and calls the handler or equivalent standard operation. It models the constructor strategy based on endpoint registration. It bypasses ASP.NET Core binding and response writing.
- **Request delegate** invokes the mapped route's actual `RequestDelegate` with a fresh scope, `DefaultHttpContext` and memory stream. This includes binding and response writing and bypasses route matching, TestServer and HttpClient.

### HTTP automation

[HTTP benchmarks](../.github/workflows/http-benchmarks.yml) compares both revisions for PRs targeting master and manual branch runs. Each framework records a job summary and raw samples. The first two percentages compare each PR implementation with its own master median. The last compares Standard on the PR with the source generator on the PR. Each percentage uses the second value as its baseline. Use the paired timing ranges to interpret them. The workflow exports numeric summaries for the default-branch comment publisher.

A separate throughput check runs outside PRs on manual dispatch, nightly, on master pushes and tags. It uses 100 and 1,000 concurrent TestServer workers for each HTTP scenario. After warming each app it reports the median of four one-second runs in alternating order. These are in-memory requests per second. Worker count describes requested concurrency and does not guarantee simultaneous execution.

```powershell
dotnet run -c Release -f net11.0 --project benchmarks -- --concurrent load.md
```

## Handler delegates

The runtime benchmarks compare an async wrapper, direct task forwarding and the handler generated by the source generator in the current checkout. They invoke cached delegates using endpoint instances, a request and a cancellation token, with and without a response. The generated handler is obtained from mapped endpoint metadata during setup. Each case measures synchronously completed tasks and tasks whose handlers use `Task.Yield()`.

These results isolate delegate and task overhead. They don't include routing, dependency injection, serialization, filters, networking or a real I/O operation. Scheduled continuations can complete before the calling delegate returns. Asynchronous continuations can also run on other threads, so the memory diagnoser's allocations do not necessarily include all work on those threads.

## Pull requests

The [PR benchmarks workflow](../.github/workflows/pr-benchmarks.yml) uses the PR fixtures on both checkouts. It compares the generator and cached delegates on .NET 10 and 11 and uploads raw reports and a Markdown summary. Hosted-runner timings vary. Timing thresholds do not block a PR.
