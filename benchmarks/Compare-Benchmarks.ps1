[CmdletBinding()]
param(
	[string] $BasePath,
	[ValidateSet('Generator', 'Startup', 'Runtime', 'All')] [string] $Suite = 'All',
	[Parameter(Mandatory)] [string] $PullRequestPath,
	[Parameter(Mandatory)] [string] $OutputPath,
	[Parameter(Mandatory)] [string] $Framework,
	[string] $BaseRevision,
	[Parameter(Mandatory)] [string] $PullRequestRevision
)

$ErrorActionPreference = 'Stop'

$full = $env:BENCHMARK_FULL -eq 'true'
$expectedCases = @{}
if ($Suite -in 'Generator', 'All') {
	$expectedCases.GeneratorBenchmarks = if ($full) { 12 } else { 6 }
	$expectedCases.ScenarioBenchmarks = 16
}
if ($Suite -in 'Startup', 'All') {
	$expectedCases.StartupBenchmarks = if ($full) { 21 } else { 14 }
}
if ($Suite -in 'Runtime', 'All') {
	$expectedCases.RuntimeHandlerBenchmarks = 12
}

function Read-BenchmarkResults([string] $Path) {
	$files = @(Get-ChildItem -LiteralPath $Path -Filter '*-report-full-compressed.json')
	if ($files.Count -ne $expectedCases.Count) {
		throw "Expected $($expectedCases.Count) reports for $Suite in $Path, found $($files.Count)."
	}

	$results = @{}
	foreach ($type in $expectedCases.Keys) {
		$matchesForType = @($files | Where-Object Name -like "*.$type-report-full-compressed.json")
		if ($matchesForType.Count -ne 1) { throw "Expected one $type report in $Path." }
		$file = $matchesForType[0]
		$expected = $expectedCases[$type]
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
		"## Full benchmark results ($Suite, $Framework)"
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
$lines.Add("## Benchmark comparison ($Suite, $Framework)")
$lines.Add('')
$lines.Add(("Base: {0}  |  PR: {1}" -f $BaseRevision, $PullRequestRevision))
$lines.Add('')
$lines.Add('Times are mean nanoseconds per operation. Positive changes are slower or allocate more.')
$lines.Add('BenchmarkDotNet uses separate processes. Runner load can affect timing. Asynchronous allocation measurements may omit work on other threads.')
$lines.Add('')
$lines.Add('| Benchmark | Parameters | Base (ns) | PR (ns) | Time change | Base (B/op) | PR (B/op) | Allocation change |')
$lines.Add('| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |')

$rows = foreach ($key in @($base.Keys | Sort-Object)) {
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
	[pscustomobject]@{
		Method = $a.Method
		Parameters = $a.Parameters
		Time = @($baseMean, $headMean)
		Bytes = @($baseBytes, $headBytes)
	}
	$name = "$($a.Type).$($a.Method)"
	$parameters = if ($a.Parameters) { $a.Parameters -replace '\|', '\|' } else { '—' }
	$lines.Add(('| {0} | {1} | {2} | {3} | {4} | {5} | {6} | {7} |' -f
		$name, $parameters, $baseMean.ToString('N2', $culture), $headMean.ToString('N2', $culture),
		$timeChange, $baseBytes, $headBytes, $allocationChange))
}

$lines | Set-Content -LiteralPath $OutputPath -Encoding utf8
if ($Suite -ne 'All' -and !$full) {
	$summaryPath = [IO.Path]::ChangeExtension($OutputPath, 'json')
	ConvertTo-Json -InputObject $rows -Depth 4 | Set-Content -LiteralPath $summaryPath -Encoding utf8
}
