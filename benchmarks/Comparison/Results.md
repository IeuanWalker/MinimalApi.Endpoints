# HTTP benchmark results

**The largest allocation savings came from route and query binding.** Compared with the master source generator, the PR saved 1,193 bytes per request on .NET 10 and 1,189 on .NET 11. Plain text saved 496 and 523 bytes respectively.

- **Dependency injection** showed smaller gains. A single scoped service saved 25 and 10 bytes, while a keyed singleton saved 207 and 169 bytes. With five service arguments the PR allocated 3 bytes more on .NET 10 and 75 fewer on .NET 11.
- **Compared with Standard**, the PR source generator was within 59 bytes per request across all 20 scenario and runtime combinations.
- **Timings varied in both directions.** The five-argument case took 16.7% longer than master on .NET 10 and 5.3% less time on .NET 11. Even the unchanged .NET 11 Standard scoped case moved from 15.17 to 20.59 µs. These measurements do not establish a consistent speedup.

**Source generator** uses class-based endpoints. **Standard** uses inline Minimal APIs without the endpoint library. Both use the same workload, service registrations and validation rules. The five-argument case reuses a scoped instance and resolves two transients. The standard app registers its own FluentValidation filter.

The same benchmark harness ran against master (`32acf4c`) and the PR (`19e32c8`) on Windows 11 x64 with SDK 11.0.101, .NET 10.0.16 and 11.0.1. Each framework ran master first, then the PR. BenchmarkDotNet 0.15.8 ran in-process in Release with one launch, 8 warm-ups and 12 measured iterations of 8,192 sequential requests per case.

Each request includes HttpClient and TestServer. Startup, network traffic, database calls and concurrent load are excluded. Several iterations were shorter than BenchmarkDotNet recommends. The standard implementation is identical across revisions, so shifts in its timing give an indication of run-to-run variation. Small differences of a few bytes should also be treated cautiously.

[Reproduce the comparison](../README.md#http-pipeline-comparison)

## .NET 10

### Managed allocations (bytes/request)

| Scenario | Master Source generator | Master Standard | PR Source generator | PR Standard |
|---|---:|---:|---:|---:|
| GET plain text | 8,593 | 8,096 | 8,097 | 8,096 |
| GET 1 scoped service | 8,778 | 8,753 | 8,753 | 8,754 |
| GET 3 mixed services | 8,809 | 8,770 | 8,809 | 8,770 |
| GET 5 mixed services | 8,833 | 8,777 | 8,836 | 8,777 |
| GET keyed singleton | 8,745 | 8,537 | 8,538 | 8,538 |
| GET route + query | 10,066 | 8,873 | 8,873 | 8,874 |
| POST JSON + scoped service | 11,589 | 11,557 | 11,557 | 11,560 |
| GET async + scoped service | 9,068 | 9,043 | 9,043 | 9,043 |
| POST validation, valid | 12,300 | 12,066 | 12,086 | 12,083 |
| POST validation, rejected | 14,637 | 14,418 | 14,419 | 14,418 |

### Mean time (µs/request ± 99.9% confidence interval half-width)

| Scenario | Master Source generator | Master Standard | PR Source generator | PR Standard |
|---|---:|---:|---:|---:|
| GET plain text | 7.84 ± 0.71 | 7.14 ± 0.70 | 7.04 ± 0.44 | 8.43 ± 2.33 |
| GET 1 scoped service | 7.59 ± 0.27 | 8.32 ± 0.90 | 7.85 ± 0.57 | 9.43 ± 2.27 |
| GET 3 mixed services | 7.62 ± 0.27 | 7.81 ± 0.25 | 7.70 ± 0.41 | 8.86 ± 1.21 |
| GET 5 mixed services | 7.64 ± 0.26 | 7.80 ± 0.34 | 8.91 ± 1.48 | 7.68 ± 0.25 |
| GET keyed singleton | 7.63 ± 0.39 | 7.55 ± 0.19 | 8.09 ± 0.28 | 7.71 ± 0.23 |
| GET route + query | 8.98 ± 0.42 | 7.92 ± 0.25 | 8.00 ± 0.20 | 8.13 ± 0.42 |
| POST JSON + scoped service | 22.66 ± 2.97 | 19.66 ± 2.46 | 25.00 ± 4.27 | 20.96 ± 1.58 |
| GET async + scoped service | 9.75 ± 0.82 | 8.81 ± 0.65 | 9.29 ± 1.19 | 8.53 ± 0.42 |
| POST validation, valid | 28.92 ± 2.96 | 25.35 ± 2.38 | 33.13 ± 5.61 | 35.42 ± 6.32 |
| POST validation, rejected | 42.16 ± 5.09 | 41.80 ± 3.62 | 41.34 ± 1.65 | 45.87 ± 5.37 |

## .NET 11

### Managed allocations (bytes/request)

| Scenario | Master Source generator | Master Standard | PR Source generator | PR Standard |
|---|---:|---:|---:|---:|
| GET plain text | 10,141 | 9,619 | 9,618 | 9,617 |
| GET 1 scoped service | 10,360 | 10,302 | 10,350 | 10,330 |
| GET 3 mixed services | 10,370 | 10,344 | 10,343 | 10,331 |
| GET 5 mixed services | 10,425 | 10,341 | 10,350 | 10,331 |
| GET keyed singleton | 10,300 | 10,083 | 10,131 | 10,087 |
| GET route + query | 11,686 | 10,478 | 10,497 | 10,466 |
| POST JSON + scoped service | 13,249 | 13,223 | 13,238 | 13,207 |
| GET async + scoped service | 10,633 | 10,606 | 10,625 | 10,625 |
| POST validation, valid | 13,950 | 13,699 | 13,778 | 13,754 |
| POST validation, rejected | 16,343 | 16,102 | 16,183 | 16,161 |

### Mean time (µs/request ± 99.9% confidence interval half-width)

| Scenario | Master Source generator | Master Standard | PR Source generator | PR Standard |
|---|---:|---:|---:|---:|
| GET plain text | 14.96 ± 1.14 | 16.05 ± 3.19 | 13.87 ± 1.59 | 17.94 ± 7.50 |
| GET 1 scoped service | 16.57 ± 1.47 | 15.17 ± 2.28 | 14.59 ± 1.29 | 20.59 ± 2.47 |
| GET 3 mixed services | 16.64 ± 1.07 | 16.09 ± 2.14 | 15.30 ± 1.63 | 15.17 ± 1.22 |
| GET 5 mixed services | 16.18 ± 1.56 | 18.00 ± 2.94 | 15.32 ± 1.76 | 14.02 ± 0.43 |
| GET keyed singleton | 16.71 ± 2.32 | 14.52 ± 1.27 | 14.51 ± 1.65 | 13.40 ± 0.56 |
| GET route + query | 16.06 ± 0.67 | 16.55 ± 3.36 | 16.93 ± 1.58 | 15.61 ± 2.07 |
| POST JSON + scoped service | 24.42 ± 0.99 | 25.00 ± 2.95 | 24.46 ± 2.97 | 23.17 ± 0.88 |
| GET async + scoped service | 16.25 ± 0.42 | 16.44 ± 0.89 | 15.87 ± 0.45 | 16.36 ± 0.85 |
| POST validation, valid | 28.03 ± 1.21 | 28.69 ± 2.48 | 25.68 ± 1.05 | 25.05 ± 0.93 |
| POST validation, rejected | 34.99 ± 0.67 | 35.23 ± 1.06 | 32.20 ± 1.14 | 31.53 ± 0.91 |
