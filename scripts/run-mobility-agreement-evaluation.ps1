$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$manifest = Join-Path $repoRoot "docs\csci2026_rtsc\evaluation\mobility_agreement_manifest.json"

dotnet test (Join-Path $repoRoot "Tmf921.IntentManagement.Api.Tests\Tmf921.IntentManagement.Api.Tests.fsproj") --no-restore
if ($LASTEXITCODE -ne 0) { throw "The test suite failed." }

dotnet run --project (Join-Path $repoRoot "Tmf921.IntentManagement.Api\Tmf921.IntentManagement.Api.fsproj") --no-restore -- --run-mobility-evaluation --mobility-evaluation-output $manifest
if ($LASTEXITCODE -ne 0) { throw "The mobility evaluation failed." }

Write-Host "Mobility evaluation manifest: $manifest"
