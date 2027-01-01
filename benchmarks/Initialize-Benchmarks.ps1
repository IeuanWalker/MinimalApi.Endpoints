[CmdletBinding()]
param(
	[Parameter(Mandatory)] [string] $Framework,
	[Parameter(Mandatory)] [string] $OutputPath
)

$ErrorActionPreference = 'Stop'
$directory = (New-Item -ItemType Directory -Force -Path $OutputPath).FullName
$environment = Join-Path $directory 'environment.txt'
$revisions = if ($env:COMPARE -eq 'false') { 'pr' } else { 'base','pr' }
foreach ($revision in $revisions) {
	Push-Location $revision
	try {
		# Override developer roll-forward policy only in the disposable CI checkouts.
		$config = Get-Content global.json -Raw | ConvertFrom-Json
		$config.sdk.version = $env:BENCHMARK_SDK
		$config.sdk.rollForward = 'disable'
		$config | ConvertTo-Json -Depth 10 | Set-Content global.json
		"$revision $(git rev-parse HEAD)" | Add-Content $environment
		if ((dotnet --version) -ne $env:BENCHMARK_SDK) { throw 'Unexpected SDK version.' }
		dotnet build benchmarks/EndpointBenchmarks.csproj -c Release -f $Framework -m:1 --disable-build-servers
		if ($LASTEXITCODE) { throw "Build failed for $revision." }
		if ($revision -eq 'pr') {
			dotnet --info | Tee-Object -FilePath $environment -Append
			"Runner image $env:ImageOS $env:ImageVersion" | Add-Content $environment
			"CPU $env:PROCESSOR_IDENTIFIER, $([Environment]::ProcessorCount) logical processors" | Add-Content $environment
			Get-CimInstance Win32_Processor | Select-Object Name,NumberOfCores,NumberOfLogicalProcessors | Out-String | Add-Content $environment
			(Get-Content benchmarks/obj/project.assets.json -Raw | ConvertFrom-Json -AsHashtable).libraries.Keys |
				Where-Object { $_ -like 'BenchmarkDotNet/*' } | Add-Content $environment
		}
	}
	finally { Pop-Location }
}
dotnet build-server shutdown
if ($LASTEXITCODE) { throw 'Failed to stop build servers.' }
Start-Sleep -Seconds 5
