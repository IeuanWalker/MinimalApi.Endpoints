# HTTP benchmark results

The source generator and standard Minimal APIs traded places across launches in 17 of 20 HTTP comparisons. The measurements show no consistent speed advantage. Median managed allocations differed by at most 56 bytes per request on .NET 10 and 8 bytes on .NET 11.

- **Route and query binding** saved 1,192 bytes per request on .NET 10 and 1,206 bytes on .NET 11 compared with master. The median paired timing gap against Standard went from +11.2% to −1.2% and from +10.3% to −0.8% respectively.
- **Scoped activation** fell from 432 to 408 bytes in the isolated model and from 2,632 to 2,608 bytes in the actual request delegate on both runtimes. Both now match Standard for these allocations. The model's median time fell from 185 to 138 ns on .NET 10 and from 167 to 128 ns on .NET 11. The actual delegate's time differences were mixed.
- **Timing drift** remains visible across processes. For example, the unchanged .NET 11 scoped Standard handler varied from −7.2% to +42.5% between revisions. Within the PR, the paired comparison for that case ranged from −4.0% to +1.8%. Prefer the paired comparisons when assessing overhead.

The same harness ran against master (`32acf4c`) and the PR (`ca91856`) in Release on Windows 11 x64, SDK 11.0.101. Each revision ran in four fresh processes per framework. The runner balanced which revision ran first, reversed scenario order on even launches and alternated which implementation ran first in each pair.

Each process primed GET and JSON traffic for eight seconds in total. Each scenario had four warm-up pairs followed by eight measured pairs, with at least 125 ms per batch. Every batch average uses completed operations. The tables report the median of the four process medians. Timing differences use paired ratios within each process, so comparing the displayed times directly can give a different result. The unchanged Standard control shows run-to-run drift.

The ten HTTP scenarios include HttpClient and TestServer. The two scoped checks measure a model of activation and the actual mapped request delegate separately. The model includes DI scope creation, resolution and a handler-equivalent call. The delegate includes a fresh context, scope and response stream. Neither isolated check includes TestServer. The tests exclude network and concurrent traffic. Process-wide managed allocations can include background activity.

[Reproduce the comparison](../README.md#paired-http-comparison)

## HTTP comparison (net10.0)

Master 32acf4c / PR ca91856 on .NET 10.0.16

Standard Minimal uses inline Minimal APIs. Percentages compare the displayed medians. Positive means more time or allocation. The last two rows isolate the scoped case. See paired ranges below for variation.

### Time (µs/request)

| Scenario | Source generator (master) | Standard Minimal (master) | Source generator (PR) | Standard Minimal (PR) | Source generator PR vs master | Standard PR vs master | Standard PR vs Source generator PR |
|---|---:|---:|---:|---:|---:|---:|---:|
| GET plain text, no DI | 7.672 | 6.836 | 7.068 | 7.048 | -7.9% | +3.1% | -0.3% |
| GET 1 scoped service | 7.999 | 7.971 | 7.949 | 8.146 | -0.6% | +2.2% | +2.5% |
| GET 3 mixed services | 7.966 | 7.825 | 8.134 | 8.022 | +2.1% | +2.5% | -1.4% |
| GET 5 mixed services | 7.881 | 8.123 | 8.123 | 8.015 | +3.1% | -1.3% | -1.3% |
| GET keyed singleton | 7.657 | 7.654 | 7.885 | 7.900 | +3.0% | +3.2% | +0.2% |
| GET route + query | 9.163 | 8.183 | 8.554 | 8.605 | -6.6% | +5.2% | +0.6% |
| POST JSON + scoped service | 15.881 | 15.864 | 15.806 | 15.959 | -0.5% | +0.6% | +1.0% |
| GET async + scoped service | 8.744 | 8.661 | 8.776 | 8.751 | +0.4% | +1.0% | -0.3% |
| POST validation, valid | 17.599 | 17.689 | 17.690 | 18.083 | +0.5% | +2.2% | +2.2% |
| POST validation, rejected | 22.600 | 22.335 | 24.385 | 25.647 | +7.9% | +14.8% | +5.2% |
| Scoped activation model | 0.185 | 0.148 | 0.138 | 0.133 | -25.4% | -10.1% | -3.6% |
| Scoped request delegate | 1.078 | 1.049 | 1.054 | 1.042 | -2.2% | -0.7% | -1.1% |

### Managed allocations (bytes/request)

| Scenario | Source generator (master) | Standard Minimal (master) | Source generator (PR) | Standard Minimal (PR) | Source generator PR vs master | Standard PR vs master | Standard PR vs Source generator PR |
|---|---:|---:|---:|---:|---:|---:|---:|
| GET plain text, no DI | 8,592 | 8,096 | 8,096 | 8,096 | -5.8% | 0.0% | 0.0% |
| GET 1 scoped service | 8,776 | 8,752 | 8,752 | 8,752 | -0.3% | 0.0% | 0.0% |
| GET 3 mixed services | 8,808 | 8,768 | 8,768 | 8,768 | -0.5% | 0.0% | 0.0% |
| GET 5 mixed services | 8,832 | 8,776 | 8,832 | 8,776 | 0.0% | 0.0% | -0.6% |
| GET keyed singleton | 8,744 | 8,536 | 8,536 | 8,536 | -2.4% | 0.0% | 0.0% |
| GET route + query | 10,064 | 8,872 | 8,872 | 8,872 | -11.8% | 0.0% | 0.0% |
| POST JSON + scoped service | 11,562 | 11,538 | 11,539 | 11,539 | -0.2% | 0.0% | 0.0% |
| GET async + scoped service | 9,065 | 9,041 | 9,041 | 9,041 | -0.3% | 0.0% | 0.0% |
| POST validation, valid | 12,257 | 12,041 | 12,044 | 12,044 | -1.7% | 0.0% | 0.0% |
| POST validation, rejected | 14,571 | 14,356 | 14,357 | 14,357 | -1.5% | 0.0% | 0.0% |
| Scoped activation model | 432 | 408 | 408 | 408 | -5.6% | 0.0% | 0.0% |
| Scoped request delegate | 2,632 | 2,608 | 2,608 | 2,608 | -0.9% | 0.0% | 0.0% |

### Timing variation

Generator vs Standard uses paired batches. Each cell shows the median and range of four launch differences. Mixed means the range includes zero. Positive means slower. The unchanged Standard control helps identify drift between revisions.

| Scenario | Master generator vs Standard | PR generator vs Standard | Source generator PR vs master | Standard PR vs master |
|---|---:|---:|---:|---:|
| GET plain text, no DI | +10.2% (+10.0% to +13.8%) | +0.6% (+0.4% to +2.2%) | -6.9% (-15.7% to -4.4%) | +3.8% (-4.4% to +5.8%) mixed |
| GET 1 scoped service | +0.2% (-0.1% to +1.0%) mixed | -2.3% (-2.9% to -0.1%) | +3.2% (-4.1% to +6.7%) mixed | +6.3% (-3.8% to +11.5%) mixed |
| GET 3 mixed services | +1.1% (-0.1% to +2.0%) mixed | +1.5% (+0.2% to +2.7%) | +3.2% (-0.9% to +7.0%) mixed | +3.0% (+0.2% to +5.6%) |
| GET 5 mixed services | -2.6% (-3.1% to -0.1%) | +2.0% (-0.6% to +2.9%) mixed | +2.8% (-8.0% to +3.7%) mixed | -0.8% (-13.5% to +0.4%) mixed |
| GET keyed singleton | +0.9% (-2.0% to +3.0%) mixed | -0.7% (-2.8% to +0.6%) mixed | +2.4% (-4.2% to +5.6%) mixed | +3.7% (-4.4% to +6.3%) mixed |
| GET route + query | +11.2% (+10.4% to +12.9%) | -1.2% (-2.6% to +0.3%) mixed | -8.0% (-9.3% to -6.0%) | +3.2% (+1.3% to +5.3%) |
| POST JSON + scoped service | -0.3% (-1.5% to +0.3%) mixed | -0.1% (-1.2% to +1.7%) mixed | -0.1% (-1.3% to +3.0%) mixed | +0.4% (-2.2% to +2.1%) mixed |
| GET async + scoped service | +1.5% (0.0% to +2.8%) | -0.4% (-1.2% to +1.1%) mixed | -0.9% (-7.4% to +3.5%) mixed | +1.8% (-6.2% to +2.6%) mixed |
| POST validation, valid | +2.3% (-1.2% to +6.2%) mixed | +0.2% (-1.6% to +3.4%) mixed | +2.0% (-2.9% to +3.5%) mixed | +3.9% (-0.4% to +6.2%) mixed |
| POST validation, rejected | +1.7% (-2.3% to +4.9%) mixed | +1.4% (-3.1% to +7.3%) mixed | +8.5% (+3.2% to +16.5%) | +12.0% (+3.1% to +16.8%) |
| Scoped activation model | +25.5% (+14.3% to +30.8%) | +2.6% (+0.8% to +5.1%) | -26.3% (-27.4% to -24.4%) | -9.7% (-14.9% to -7.1%) |
| Scoped request delegate | +4.9% (-2.3% to +8.7%) mixed | +0.1% (-1.8% to +2.6%) mixed | -4.5% (-6.7% to +2.6%) mixed | -0.4% (-2.5% to +1.2%) mixed |

Ranges are descriptive, not confidence intervals. TestServer includes client overhead. Process-wide allocation counts include background work.

## HTTP comparison (net11.0)

Master 32acf4c / PR ca91856 on .NET 11.0.1

Standard Minimal uses inline Minimal APIs. Percentages compare the displayed medians. Positive means more time or allocation. The last two rows isolate the scoped case. See paired ranges below for variation.

### Time (µs/request)

| Scenario | Source generator (master) | Standard Minimal (master) | Source generator (PR) | Standard Minimal (PR) | Source generator PR vs master | Standard PR vs master | Standard PR vs Source generator PR |
|---|---:|---:|---:|---:|---:|---:|---:|
| GET plain text, no DI | 8.746 | 7.688 | 8.361 | 8.174 | -4.4% | +6.3% | -2.2% |
| GET 1 scoped service | 8.738 | 8.964 | 9.470 | 9.722 | +8.4% | +8.5% | +2.7% |
| GET 3 mixed services | 9.409 | 9.243 | 9.376 | 9.477 | -0.4% | +2.5% | +1.1% |
| GET 5 mixed services | 8.912 | 9.015 | 9.514 | 9.606 | +6.8% | +6.6% | +1.0% |
| GET keyed singleton | 9.007 | 8.881 | 9.419 | 9.224 | +4.6% | +3.9% | -2.1% |
| GET route + query | 10.982 | 9.484 | 9.758 | 9.905 | -11.1% | +4.4% | +1.5% |
| POST JSON + scoped service | 19.771 | 19.512 | 19.967 | 20.176 | +1.0% | +3.4% | +1.0% |
| GET async + scoped service | 9.736 | 9.568 | 9.995 | 9.968 | +2.7% | +4.2% | -0.3% |
| POST validation, valid | 22.434 | 22.588 | 22.194 | 21.798 | -1.1% | -3.5% | -1.8% |
| POST validation, rejected | 27.061 | 27.093 | 27.832 | 27.328 | +2.8% | +0.9% | -1.8% |
| Scoped activation model | 0.167 | 0.126 | 0.128 | 0.129 | -23.4% | +2.4% | +0.8% |
| Scoped request delegate | 1.037 | 1.021 | 1.001 | 1.010 | -3.5% | -1.1% | +0.9% |

### Managed allocations (bytes/request)

| Scenario | Source generator (master) | Standard Minimal (master) | Source generator (PR) | Standard Minimal (PR) | Source generator PR vs master | Standard PR vs master | Standard PR vs Source generator PR |
|---|---:|---:|---:|---:|---:|---:|---:|
| GET plain text, no DI | 9,975 | 9,479 | 9,480 | 9,480 | -5.0% | 0.0% | 0.0% |
| GET 1 scoped service | 10,162 | 10,136 | 10,143 | 10,142 | -0.2% | +0.1% | 0.0% |
| GET 3 mixed services | 10,201 | 10,163 | 10,160 | 10,162 | -0.4% | 0.0% | 0.0% |
| GET 5 mixed services | 10,220 | 10,165 | 10,170 | 10,172 | -0.5% | +0.1% | 0.0% |
| GET keyed singleton | 10,128 | 9,922 | 9,925 | 9,923 | -2.0% | 0.0% | 0.0% |
| GET route + query | 11,492 | 10,280 | 10,286 | 10,288 | -10.5% | +0.1% | 0.0% |
| POST JSON + scoped service | 13,136 | 13,113 | 13,152 | 13,150 | +0.1% | +0.3% | 0.0% |
| GET async + scoped service | 10,564 | 10,542 | 10,541 | 10,541 | -0.2% | 0.0% | 0.0% |
| POST validation, valid | 13,982 | 13,727 | 13,810 | 13,802 | -1.2% | +0.5% | -0.1% |
| POST validation, rejected | 16,477 | 16,241 | 16,318 | 16,326 | -1.0% | +0.5% | 0.0% |
| Scoped activation model | 432 | 408 | 408 | 408 | -5.6% | 0.0% | 0.0% |
| Scoped request delegate | 2,632 | 2,608 | 2,608 | 2,608 | -0.9% | 0.0% | 0.0% |

### Timing variation

Generator vs Standard uses paired batches. Each cell shows the median and range of four launch differences. Mixed means the range includes zero. Positive means slower. The unchanged Standard control helps identify drift between revisions.

| Scenario | Master generator vs Standard | PR generator vs Standard | Source generator PR vs master | Standard PR vs master |
|---|---:|---:|---:|---:|
| GET plain text, no DI | +11.3% (+9.2% to +11.9%) | +0.3% (-3.7% to +2.1%) mixed | -5.9% (-30.1% to +19.4%) mixed | +7.2% (-20.5% to +23.2%) mixed |
| GET 1 scoped service | -0.5% (-3.2% to +1.5%) mixed | -0.4% (-4.0% to +1.8%) mixed | +9.3% (-3.8% to +42.7%) mixed | +9.1% (-7.2% to +42.5%) mixed |
| GET 3 mixed services | -1.0% (-7.2% to +3.8%) mixed | +1.6% (-2.1% to +4.0%) mixed | +0.6% (-1.8% to +25.0%) mixed | +0.3% (-5.9% to +25.5%) mixed |
| GET 5 mixed services | -0.7% (-1.8% to +1.4%) mixed | -0.5% (-2.8% to +0.5%) mixed | +7.3% (-35.8% to +20.0%) mixed | +6.9% (-35.3% to +21.5%) mixed |
| GET keyed singleton | +1.3% (-1.4% to +2.8%) mixed | +4.1% (-1.9% to +7.8%) mixed | +8.4% (-15.5% to +27.9%) mixed | +4.0% (-11.5% to +22.2%) mixed |
| GET route + query | +10.3% (+8.1% to +12.0%) | -0.8% (-2.1% to +1.5%) mixed | -8.4% (-26.4% to +11.0%) mixed | +6.3% (-28.5% to +22.8%) mixed |
| POST JSON + scoped service | -0.2% (-1.0% to +2.5%) mixed | 0.0% (-0.2% to +1.1%) mixed | +5.6% (-14.3% to +14.9%) mixed | +5.8% (-14.1% to +15.9%) mixed |
| GET async + scoped service | +2.4% (-0.3% to +8.2%) mixed | +1.5% (-2.3% to +14.2%) mixed | +2.3% (-18.8% to +38.5%) mixed | +4.3% (-20.5% to +25.9%) mixed |
| POST validation, valid | +1.5% (-1.0% to +5.6%) mixed | +2.6% (-2.4% to +4.2%) mixed | +1.9% (-16.5% to +8.0%) mixed | +1.1% (-14.5% to +8.1%) mixed |
| POST validation, rejected | +1.2% (-0.9% to +3.3%) mixed | +1.8% (-2.4% to +4.6%) mixed | +1.6% (-7.3% to +9.2%) mixed | +2.3% (-9.3% to +6.0%) mixed |
| Scoped activation model | +30.7% (+29.8% to +35.0%) | -0.1% (-1.9% to +1.0%) mixed | -22.4% (-25.7% to -16.2%) | +3.2% (-2.7% to +12.1%) mixed |
| Scoped request delegate | +2.7% (-0.4% to +5.2%) mixed | +0.4% (-3.6% to +2.2%) mixed | -4.6% (-9.9% to +5.3%) mixed | -1.9% (-8.2% to +8.8%) mixed |

Ranges are descriptive, not confidence intervals. TestServer includes client overhead. Process-wide allocation counts include background work.
