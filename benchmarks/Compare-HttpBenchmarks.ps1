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
}

function Read-HttpResults([string] $Path) {
	$files = @(Get-ChildItem -LiteralPath $Path -Filter '*HttpPipelineBenchmarks-report-full-compressed.json')
	if ($files.Count -ne 1) { throw "Expected one HTTP report in $Path." }
	$report = Get-Content -LiteralPath $files[0].FullName -Raw | ConvertFrom-Json
	$results = @{}
	foreach ($benchmark in $report.Benchmarks) {
		$key = "$($benchmark.Parameters)/$($benchmark.Method)"
		if ($results.ContainsKey($key) -or $benchmark.Statistics.Mean -le 0 -or
			$null -eq $benchmark.Memory.BytesAllocatedPerOperation) {
			throw "Duplicate or failed measurement for $key in $Path."
		}
		$results.Add($key, $benchmark)
	}
	if ($results.Count -ne 2 * $cases.Count) { throw "Incomplete or unexpected HTTP report in $Path." }
	foreach ($case in $cases.Keys) {
		foreach ($method in 'SourceGenerator', 'Standard') {
			if (!$results.ContainsKey("Case=$case/$method")) { throw "Missing $case/$method in $Path." }
		}
	}
	return $results
}

$base = Read-HttpResults $BasePath
$head = Read-HttpResults $PullRequestPath
$culture = [Globalization.CultureInfo]::InvariantCulture

function Format-HttpTable([string] $Metric) {
	"| Scenario | Master Source generator | Master Standard | PR Source generator | PR Standard | Generator vs master | Generator vs PR standard |"
	'|---|---:|---:|---:|---:|---:|---:|'
	foreach ($case in $cases.Keys) {
		$values = foreach ($revision in $base, $head) {
			foreach ($method in 'SourceGenerator', 'Standard') {
				$measurement = $revision["Case=$case/$method"]
				if ($Metric -eq 'Time') { $measurement.Statistics.Mean / 1000 }
				else { $measurement.Memory.BytesAllocatedPerOperation }
			}
		}
		if ($Metric -eq 'Time') {
			$change = (($values[2] / $values[0] - 1) * 100).ToString('+0.0;-0.0;0.0', $culture) + '%'
			$delta = (($values[2] / $values[3] - 1) * 100).ToString('+0.0;-0.0;0.0', $culture) + '%'
			$cells = $values | ForEach-Object { $_.ToString('F2', $culture) }
		}
		else {
			$change = ($values[2] - $values[0]).ToString('+0;-0;0', $culture) + ' B'
			$delta = ($values[2] - $values[3]).ToString('+0;-0;0', $culture) + ' B'
			$cells = $values | ForEach-Object { $_.ToString('N0', $culture) }
		}
		"| $($cases[$case]) | $($cells -join ' | ') | $change | $delta |"
	}
}

$summary = @(
	"## HTTP comparison ($Framework)"
	''
	"Master $BaseRevision · PR $HeadRevision"
	''
	'Standard uses inline Minimal APIs. The last two columns compare the PR source generator with the master source generator and the PR standard implementation, respectively. Positive values indicate more time or allocation.'
	''
	'### Mean time (µs/request)'
	''
	Format-HttpTable 'Time'
	''
	'### Managed allocations (bytes/request)'
	''
	Format-HttpTable 'Memory'
	''
	'Sequential in-process TestServer requests include client overhead. Timing varies with runner load. See the full reports for uncertainty and individual measurements.'
)
$summary | Set-Content -LiteralPath $OutputPath -Encoding utf8
