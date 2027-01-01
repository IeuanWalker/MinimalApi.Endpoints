; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
MINAPI011 | Map group | Error | Missing endpoint group metadata
MINAPI012 | Endpoint discovery | Error | Unsupported endpoint manifest version
MINAPI013 | Validation | Error | Referenced endpoint loses request validation
MINAPI014 | Endpoint discovery | Error | Conflicting type names across assemblies
MINAPI015 | Endpoint discovery | Warning | Library endpoint excluded from registration
MINAPI016 | Endpoint discovery | Error | Included assembly has no endpoint manifest
MINAPI017 | MinimalApiEndpoints | Error | Non-constant endpoint configuration
MINAPI018 | Endpoint discovery | Error | Multiple public endpoint constructors
MINAPI019 | Endpoint discovery | Error | No public endpoint constructor
MINAPI020 | Endpoint discovery | Error | Unsupported endpoint construction
MINAPI021 | Endpoint discovery | Error | Endpoint dependency unavailable in host
