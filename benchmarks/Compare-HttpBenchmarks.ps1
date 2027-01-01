[CmdletBinding()]
param(
	[Parameter(Mandatory)] [string] $BasePath,
	[Parameter(Mandatory)] [string] $PullRequestPath,
	[Parameter(Mandatory)] [string] $Framework,
	[Parameter(Mandatory)] [string] $BaseRevision,
	[Parameter(Mandatory)] [string] $HeadRevision,
	[Parameter(Mandatory)] [string] $OutputPath
)

$ErrorActionPreference = 'Stop'
$cases = [ordered]@{
	PlainText = 'GET plain text, no DI'
	Scoped = 'GET 1 scoped service'
	ThreeServices = 'GET 3 mixed services'
	FiveServices = 'GET 5 mixed services'
	Keyed = 'GET keyed singleton'
	RouteQuery = 'GET route + query'
	JsonPost = 'POST JSON + scoped service'
	AsyncScoped = 'GET async + scoped service'
	ValidationPass = 'POST validation, valid'
	ValidationFail = 'POST validation, rejected'
	Activation = 'Scoped activation model'
	RequestDelegate = 'Scoped request delegate'
}

function Get-Median([double[]] $Values) {
	$sorted = @($Values | Sort-Object)
	$mid = $sorted.Count -shr 1
	if ($sorted.Count % 2) { return $sorted[$mid] }
	return ($sorted[$mid - 1] + $sorted[$mid]) / 2
}

function Read-HttpResults([string] $Path) {
	$files = @(Get-ChildItem -LiteralPath $Path -Filter 'launch-*.json')
	if ($files.Count -ne 4) { throw "Expected four launches in $Path." }
	$results = @{}
	foreach ($launch in 1..4) {
		$file = Join-Path $Path "launch-$launch.json"
		$report = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
		if ($report.Launch -ne $launch -or $report.Warmups -ne 4 -or $report.Pairs -ne 8 -or
			$report.MinimumMs -ne 125 -or $report.Runtime -notlike "$($Framework.Substring(3)).*" -or
			$report.Samples.Count -ne 16 * $cases.Count) {
			throw "Incomplete or unexpected launch in $file."
		}
		if ($launch -eq 1) { $results.Runtime = $report.Runtime }
		if ($results.Runtime -ne $report.Runtime) { throw "Mixed runtimes in $Path." }
		$index = @{}
		foreach ($sample in $report.Samples) {
			$key = "$($sample.Case)/$($sample.Pair)/$($sample.Method)"
			if ($index.ContainsKey($key) -or $sample.ElapsedMs -lt 125 -or $sample.Operations -le 0 -or
				$sample.Bytes -le 0 -or $sample.First -isnot [bool]) {
				throw "Invalid or duplicate measurement $key in $file."
			}
			$index.Add($key, $sample)
		}
		foreach ($case in $cases.Keys) {
			$paired = foreach ($pair in 0..7) {
				$gen = $index["$case/$pair/SourceGenerator"]
				$std = $index["$case/$pair/Standard"]
				if (!$gen -or !$std -or $gen.First -eq $std.First -or $std.First -ne (($launch + $pair) % 2 -eq 0)) {
					throw "Missing or unbalanced pair $case/$pair in $file."
				}
				$g = 1000 * $gen.ElapsedMs / $gen.Operations
				$s = 1000 * $std.ElapsedMs / $std.Operations
				[pscustomobject]@{
					GeneratorTime = $g
					StandardTime = $s
					GeneratorBytes = $gen.Bytes / $gen.Operations
					StandardBytes = $std.Bytes / $std.Operations
					Delta = 100 * ($g / $s - 1)
				}
			}
			$results[$case] += @([pscustomobject]@{
				GeneratorTime = Get-Median $paired.GeneratorTime
				StandardTime = Get-Median $paired.StandardTime
				GeneratorBytes = Get-Median $paired.GeneratorBytes
				StandardBytes = Get-Median $paired.StandardBytes
				Delta = Get-Median $paired.Delta
			})
		}
	}
	return $results
}

$base = Read-HttpResults $BasePath
$head = Read-HttpResults $PullRequestPath
if ($base.Runtime -ne $head.Runtime) { throw 'Runtimes must match.' }
$culture = [Globalization.CultureInfo]::InvariantCulture

function Format-Comparison([string] $Metric) {
	'| Scenario | Source generator (master) | Standard Minimal (master) | Source generator (PR) | Standard Minimal (PR) | Source generator PR vs master | Standard PR vs master | Standard PR vs Source generator PR |'
	'|---|---:|---:|---:|---:|---:|---:|---:|'
	foreach ($case in $cases.Keys) {
		$digits = if ($Metric -eq 'Time') { 3 } else { 0 }
		$values = foreach ($revision in $base, $head) {
			foreach ($method in 'Generator', 'Standard') {
				$property = "$method$Metric"
				[Math]::Round((Get-Median $revision[$case].$property), $digits)
			}
		}
		$cells = $values | ForEach-Object { $_.ToString("N$digits", $culture) }
		$masterGenerator, $masterStandard, $prGenerator, $prStandard = $values
		$cells += Format-Change $prGenerator $masterGenerator
		$cells += Format-Change $prStandard $masterStandard
		$cells += Format-Change $prStandard $prGenerator
		"| $($cases[$case]) | $($cells -join ' | ') |"
	}
}

function Format-Change([double] $Current, [double] $Baseline) {
	if ($Baseline -eq 0) { return 'n/a' }
	Format-Percent (100 * ($Current / $Baseline - 1))
}

function Format-Percent([double] $Value) {
	$Value.ToString('+0.0;-0.0;0.0', $culture) + '%'
}

function Format-Spread([double[]] $Values) {
	$range = $Values | Measure-Object -Minimum -Maximum
	$flag = if ($range.Minimum -le 0 -and $range.Maximum -ge 0) { ' mixed' } else { '' }
	"$(Format-Percent (Get-Median $Values)) ($(Format-Percent $range.Minimum) to $(Format-Percent $range.Maximum))$flag"
}

$summary = @(
	"## HTTP comparison ($Framework)"
	''
	"Master $BaseRevision / PR $HeadRevision on .NET $($base.Runtime)"
	''
	'Standard Minimal uses inline Minimal APIs. Percentages compare the displayed medians. Positive means more time or allocation. The last two rows isolate the scoped case. See paired ranges below for variation.'
	''
	'### Time (µs/request)'
	''
	Format-Comparison 'Time'
	''
	'### Managed allocations (bytes/request)'
	''
	Format-Comparison 'Bytes'
	''
	'### Timing variation'
	''
	'Generator vs Standard uses paired batches. Each cell shows the median and range of four launch differences. Mixed means the range includes zero. Positive means slower. The unchanged Standard control helps identify drift between revisions.'
	''
	'| Scenario | Master generator vs Standard | PR generator vs Standard | Source generator PR vs master | Standard PR vs master |'
	'|---|---:|---:|---:|---:|'
	foreach ($case in $cases.Keys) {
		$changes = foreach ($property in 'GeneratorTime','StandardTime') {
			$deltas = foreach ($i in 0..3) {
				100 * ($head[$case][$i].$property / $base[$case][$i].$property - 1)
			}
			Format-Spread $deltas
		}
		"| $($cases[$case]) | $(Format-Spread $base[$case].Delta) | $(Format-Spread $head[$case].Delta) | $($changes -join ' | ') |"
	}
	''
	'Ranges are descriptive, not confidence intervals. TestServer includes client overhead. Process-wide allocation counts include background work.'
)
if ($env:BENCHMARK_COMMENT_PATH) {
	# Only pass numeric medians across the trust boundary. The publisher builds its own Markdown.
	$rows = foreach ($case in $cases.Keys) {
		$row = @{}
		foreach ($metric in 'Time','Bytes') {
			$row[$metric] = @(foreach ($revision in $base,$head) {
				foreach ($method in 'Generator','Standard') {
					$property = "$method$metric"
					Get-Median $revision[$case].$property
				}
			})
		}
		$row.Case = $case
		$row.Mixed = ($head[$case].Delta | Measure-Object -Minimum).Minimum -le 0 -and
			($head[$case].Delta | Measure-Object -Maximum).Maximum -ge 0
		$row
	}
	ConvertTo-Json -InputObject @($rows) -Depth 4 | Set-Content $env:BENCHMARK_COMMENT_PATH -Encoding utf8
}
$summary | Set-Content -LiteralPath $OutputPath -Encoding utf8
