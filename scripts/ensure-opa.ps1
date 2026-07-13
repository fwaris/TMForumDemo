[CmdletBinding()]
param(
    [string] $Version = "1.17.0",
    [string] $InstallRoot = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))

if ([string]::IsNullOrWhiteSpace($InstallRoot)) {
    $InstallRoot = Join-Path $repoRoot ".tools\opa"
}

$InstallRoot = [System.IO.Path]::GetFullPath($InstallRoot)
$rootWithSeparator = $repoRoot.TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar) + [System.IO.Path]::DirectorySeparatorChar

if (-not $InstallRoot.StartsWith($rootWithSeparator, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to install OPA outside the repository: $InstallRoot"
}

$opaExe = Join-Path $InstallRoot "opa.exe"
$expectedSha256 = "d319e1abca6b1683e79e4e3ddb840b098c45a9257426ba998917dac8d83b7574"

New-Item -ItemType Directory -Force -Path $InstallRoot | Out-Null

if (-not (Test-Path -LiteralPath $opaExe)) {
    $download = "$opaExe.download"
    $url = "https://github.com/open-policy-agent/opa/releases/download/v$Version/opa_windows_amd64.exe"
    Invoke-WebRequest -Uri $url -OutFile $download
    $actualSha256 = (Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash.ToLowerInvariant()

    if ($actualSha256 -ne $expectedSha256) {
        Remove-Item -LiteralPath $download -Force
        throw "OPA checksum mismatch: expected $expectedSha256, got $actualSha256"
    }

    Move-Item -LiteralPath $download -Destination $opaExe -Force
}

Unblock-File -LiteralPath $opaExe
Write-Host "OPA is ready at $opaExe"
& $opaExe version
