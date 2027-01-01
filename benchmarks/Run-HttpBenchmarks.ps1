[CmdletBinding()]
param(
	[Parameter(Mandatory)] [string] $BasePath,
	[Parameter(Mandatory)] [string] $PullRequestPath,
	[Parameter(Mandatory)] [ValidateSet('net10.0', 'net11.0')] [string] $Framework,
	[Parameter(Mandatory)] [string] $OutputPath
)

$ErrorActionPreference = 'Stop'
$root = (New-Item -ItemType Directory -Path $OutputPath -Force).FullName
$paths = @{ base = $BasePath; pr = $PullRequestPath }
foreach ($launch in 1..4) {
	# Balance early and late runs across revisions. Each process also switches
	# implementation order between paired batches.
	$order = if ($launch -in 1,4) { 'base','pr' } else { 'pr','base' }
	foreach ($revision in $order) {
		$folder = (New-Item -ItemType Directory -Path "$root/$revision" -Force).FullName
		Push-Location $paths[$revision]
		try {
			dotnet "benchmarks/bin/Release/$Framework/EndpointBenchmarks.dll" --paired "$folder/launch-$launch.json" $launch
			if ($LASTEXITCODE -ne 0) { throw "HTTP launch $launch failed for $revision." }
		}
		finally { Pop-Location }
	}
}
