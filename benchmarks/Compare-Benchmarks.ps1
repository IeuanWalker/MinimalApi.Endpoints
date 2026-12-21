[CmdletBinding()]
param(
	[Parameter(Mandatory)] [string] $BasePath,
	[Parameter(Mandatory)] [string] $PullRequestPath,
	[Parameter(Mandatory)] [string] $OutputPath,
	[Parameter(Mandatory)] [string] $Framework,
	[Parameter(Mandatory)] [string] $BaseRevision,
	[Parameter(Mandatory)] [string] $PullRequestRevision
)

$ErrorActionPreference = 'Stop'

function Read-BenchmarkResults([string] $Path) {
	$files = @(Get-ChildItem -LiteralPath $Path -Filter '*-report-full-compressed.json')
	if ($files.Count -ne 2) {
		throw "Expected two benchmark reports in $Path, found $($files.Count)."
	}

	$results = @{}
	foreach ($file in $files) {
		$expected = if ($file.Name -like '*GeneratorBenchmarks*') { 12 }
			elseif ($file.Name -like '*RuntimeHandlerBenchmarks*') { 12 }
			else { throw "Unexpected benchmark report $($file.Name)." }

		$report = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json
		if (@($report.Benchmarks).Count -ne $expected) {
			throw "Expected $expected benchmark cases in $($file.Name)."
		}

		foreach ($benchmark in $report.Benchmarks) {
			if ($null -eq $benchmark.Statistics -or $null -eq $benchmark.Memory -or
				[string]::IsNullOrEmpty($benchmark.FullName) -or $results.ContainsKey($benchmark.FullName)) {
				throw "Missing, failed or duplicate benchmark result in $($file.Name)."
			}
			$results.Add($benchmark.FullName, $benchmark)
		}
	}
	return $results
}

$base = Read-BenchmarkResults $BasePath
$head = Read-BenchmarkResults $PullRequestPath
if ($base.Count -ne $head.Count -or @($base.Keys | Where-Object { !$head.ContainsKey($_) }).Count -ne 0) {
	throw 'The base and PR benchmark cases do not match.'
}

$culture = [Globalization.CultureInfo]::InvariantCulture
$lines = [Collections.Generic.List[string]]::new()
$lines.Add("## Benchmark comparison ($Framework)")
$lines.Add('')
$lines.Add(("Base: {0}  |  PR: {1}" -f $BaseRevision, $PullRequestRevision))
$lines.Add('')
$lines.Add('Times are mean nanoseconds per operation. Positive changes are slower or allocate more.')
$lines.Add('Short runs on hosted, in-process runners are indicative. Asynchronous allocation measurements may omit work on other threads.')
$lines.Add('')
$lines.Add('| Benchmark | Parameters | Base (ns) | PR (ns) | Time change | Base (B/op) | PR (B/op) | Allocation change |')
$lines.Add('| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |')

foreach ($key in @($base.Keys | Sort-Object)) {
	$a = $base[$key]
	$b = $head[$key]
	$baseMean = [double] $a.Statistics.Mean
	$headMean = [double] $b.Statistics.Mean
	$timeChange = if ($baseMean -gt 0) { (($headMean / $baseMean - 1) * 100).ToString('+0.0;-0.0;0.0', $culture) + '%' } else { 'n/a' }
	$baseBytes = $a.Memory.BytesAllocatedPerOperation
	$headBytes = $b.Memory.BytesAllocatedPerOperation
	$allocationChange = if ($null -eq $baseBytes -or $null -eq $headBytes) { 'n/a' }
		elseif ([double] $baseBytes -eq 0) { if ([double] $headBytes -eq 0) { '0 B' } else { '+' + $headBytes + ' B' } }
		else { (([double] $headBytes / [double] $baseBytes - 1) * 100).ToString('+0.0;-0.0;0.0', $culture) + '%' }
	$name = "$($a.Type).$($a.Method)"
	$parameters = if ($a.Parameters) { $a.Parameters -replace '\|', '\|' } else { '—' }
	$lines.Add(('| {0} | {1} | {2} | {3} | {4} | {5} | {6} | {7} |' -f
		$name, $parameters, $baseMean.ToString('N2', $culture), $headMean.ToString('N2', $culture),
		$timeChange, $baseBytes, $headBytes, $allocationChange))
}

$lines | Set-Content -LiteralPath $OutputPath -Encoding utf8
