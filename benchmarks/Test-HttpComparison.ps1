# Deterministic checks for aggregation and malformed reports. No benchmark run needed.
$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $root | Out-Null
$cases = 'PlainText','Scoped','ThreeServices','FiveServices','Keyed','RouteQuery','JsonPost',
	'AsyncScoped','ValidationPass','ValidationFail','Activation','RequestDelegate'

function Invoke-Comparison {
	& "$PSScriptRoot/Compare-HttpBenchmarks.ps1" -BasePath $root -PullRequestPath $root -Framework net10.0 -BaseRevision base -HeadRevision head -OutputPath "$root/results.md"
}

function Assert-Rejected($Report, [string] $Pattern) {
	$Report | ConvertTo-Json -Depth 5 | Set-Content "$root/launch-4.json"
	try { Invoke-Comparison }
	catch {
		if ($_.Exception.Message -match $Pattern) { return }
		throw
	}
	throw "Expected failure matching $Pattern"
}

try {
	foreach ($launch in 1..4) {
		$samples = foreach ($case in $cases) {
			foreach ($pair in 0..7) {
				foreach ($method in 'Standard','SourceGenerator') {
					$standard = $method -eq 'Standard'
					# One extreme outlier per launch should leave medians unchanged.
					$ms = if ($pair -eq 7) { 5000 } elseif ($standard) { 200 } else { 150 + 20 * $launch }
					@{
						Case = $case; Pair = $pair; Method = $method
						First = $standard -eq (($launch + $pair) % 2 -eq 0)
						Operations = 100000; ElapsedMs = $ms; Bytes = 4200000
					}
				}
			}
		}
		$report = @{ Runtime = '10.0.16'; Launch = $launch; Warmups = 4; Pairs = 8; MinimumMs = 125; Samples = $samples }
		$report | ConvertTo-Json -Depth 5 | Set-Content "$root/launch-$launch.json"
	}

	Invoke-Comparison
	$result = Get-Content "$root/results.md" -Raw
	foreach ($expected in '2.000 | 2.000 | 2.000 | 2.000','42 | 42 | 42 | 42 | 0.0% | 0.0%', 'Source generator PR vs Master % difference | Source generator PR vs Standard Minimal PR % difference','0.0% (-15.0% to +15.0%) mixed') {
		if (!$result.Contains($expected)) { throw "Missing $expected" }
	}

	$report.Samples[0].First = !$report.Samples[0].First
	Assert-Rejected $report 'unbalanced'
	$report.Samples[0].First = !$report.Samples[0].First
	$report.Samples[0].ElapsedMs = 124
	Assert-Rejected $report 'Invalid'
	$report.Samples[0] = $report.Samples[1]
	Assert-Rejected $report 'duplicate'
	$report.Samples = $report.Samples[1..191]
	Assert-Rejected $report 'Incomplete'
	Write-Output 'HTTP comparison checks passed.'
}
finally {
	Remove-Item -LiteralPath $root -Recurse -Force
}
