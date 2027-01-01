[CmdletBinding()]
param(
	[string] $BasePath,
	[Parameter(Mandatory)] [string] $PullRequestPath,
	[Parameter(Mandatory)] [string] $OutputPath,
	[Parameter(Mandatory)] [string] $Framework,
	[string] $BaseRevision,
	[Parameter(Mandatory)] [string] $PullRequestRevision
)

$ErrorActionPreference = 'Stop'

function Read-BenchmarkResults([string] $Path) {
	$files = @(Get-ChildItem -LiteralPath $Path -Filter '*-report-full-compressed.json')
	if ($files.Count -ne 4) {
		throw "Expected four benchmark reports in $Path, found $($files.Count)."
	}

	$results = @{}
	foreach ($file in $files) {
		$expected = if ($file.Name -like '*GeneratorBenchmarks*') { if ($env:BENCHMARK_FULL -eq 'true') { 12 } else { 6 } }
			elseif ($file.Name -like '*ScenarioBenchmarks*') { 16 }
			elseif ($file.Name -like '*StartupBenchmarks*') { if ($env:BENCHMARK_FULL -eq 'true') { 21 } else { 14 } }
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

$head = Read-BenchmarkResults $PullRequestPath
if (!$BasePath) {
	$lines = @(
		"## Full benchmark results ($Framework)"
		"Revision $PullRequestRevision"
		''
		'| Method | Parameters | Time (ns) | Bytes/op |'
		'|---|---|---:|---:|'
		foreach ($key in @($head.Keys | Sort-Object)) {
			$b = $head[$key]
			"| $($b.Type).$($b.Method) | $($b.Parameters) | $([math]::Round($b.Statistics.Mean,2)) | $($b.Memory.BytesAllocatedPerOperation) |"
		}
	)
	$lines | Set-Content -LiteralPath $OutputPath -Encoding utf8
	return
}

$base = Read-BenchmarkResults $BasePath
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
$lines.Add('BenchmarkDotNet uses separate processes. Runner load can affect timing. Asynchronous allocation measurements may omit work on other threads.')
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
