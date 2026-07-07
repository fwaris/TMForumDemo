[CmdletBinding()]
param(
    [string] $Version = "2025.12.15",
    [string] $Z3Version = "4.13.3",
    [string] $Z3InstallRoot = "",
    [string] $InstallRoot = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
$toolsRoot = [System.IO.Path]::GetFullPath((Join-Path $repoRoot ".tools"))

if ([string]::IsNullOrWhiteSpace($InstallRoot)) {
    $InstallRoot = Join-Path $toolsRoot "fstar"
}
elseif (-not [System.IO.Path]::IsPathRooted($InstallRoot)) {
    $InstallRoot = Join-Path $repoRoot $InstallRoot
}

$InstallRoot = [System.IO.Path]::GetFullPath($InstallRoot)

if ([string]::IsNullOrWhiteSpace($Z3InstallRoot)) {
    $Z3InstallRoot = Join-Path $toolsRoot "z3"
}
elseif (-not [System.IO.Path]::IsPathRooted($Z3InstallRoot)) {
    $Z3InstallRoot = Join-Path $repoRoot $Z3InstallRoot
}

$Z3InstallRoot = [System.IO.Path]::GetFullPath($Z3InstallRoot)

function Assert-UnderRepo {
    param([Parameter(Mandatory = $true)][string] $Path)

    $fullPath = [System.IO.Path]::GetFullPath($Path)
    $rootWithSeparator = $repoRoot.TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar) + [System.IO.Path]::DirectorySeparatorChar

    if ($fullPath -ne $repoRoot -and -not $fullPath.StartsWith($rootWithSeparator, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to modify a path outside the repository: $fullPath"
    }

    $fullPath
}

$toolsRoot = Assert-UnderRepo $toolsRoot
$InstallRoot = Assert-UnderRepo $InstallRoot
$Z3InstallRoot = Assert-UnderRepo $Z3InstallRoot
$fstarExe = Join-Path $InstallRoot "bin\fstar.exe"
$z3Exe = Join-Path $Z3InstallRoot "bin\z3.exe"

function Ensure-Archive {
    param(
        [Parameter(Mandatory = $true)][string] $Path,
        [Parameter(Mandatory = $true)][string] $Url,
        [Parameter(Mandatory = $true)][long] $ExpectedBytes,
        [Parameter(Mandatory = $true)][string] $Description
    )

    if (Test-Path -LiteralPath $Path) {
        $actualBytes = (Get-Item -LiteralPath $Path).Length
        if ($actualBytes -eq $ExpectedBytes) {
            Write-Host "Using cached $Description archive at $Path"
            return
        }

        Write-Host "Removing incomplete $Description archive at $Path"
        Remove-Item -LiteralPath $Path -Force
    }

    Write-Host "Downloading $Description..."
    Invoke-WebRequest -Uri $Url -OutFile $Path
}

New-Item -ItemType Directory -Force -Path $toolsRoot | Out-Null

if (Test-Path -LiteralPath $fstarExe) {
    Write-Host "F* is already installed at $fstarExe"
}
else {
    $assetName = "fstar-v$Version-Windows_NT-x86_64.zip"
    $downloadUrl = "https://github.com/FStarLang/FStar/releases/download/v$Version/$assetName"
    $archivePath = Assert-UnderRepo (Join-Path $toolsRoot $assetName)
    $extractRoot = Assert-UnderRepo (Join-Path $toolsRoot "fstar-extract-$Version")

    if (Test-Path -LiteralPath $extractRoot) {
        Remove-Item -LiteralPath $extractRoot -Recurse -Force
    }

    Ensure-Archive -Path $archivePath -Url $downloadUrl -ExpectedBytes 171122021 -Description "F* $Version for Windows"

    New-Item -ItemType Directory -Force -Path $extractRoot | Out-Null
    Expand-Archive -LiteralPath $archivePath -DestinationPath $extractRoot -Force

    $archiveFStarExe = Get-ChildItem -LiteralPath $extractRoot -Recurse -Filter "fstar.exe" -File |
        Select-Object -First 1

    if ($null -eq $archiveFStarExe) {
        throw "The F* archive did not contain fstar.exe."
    }

    $binDir = $archiveFStarExe.Directory
    if ($binDir.Name -ne "bin") {
        throw "Could not identify the F* package root from $($archiveFStarExe.FullName)."
    }

    $packageRoot = $binDir.Parent.FullName

    if (Test-Path -LiteralPath $InstallRoot) {
        Remove-Item -LiteralPath $InstallRoot -Recurse -Force
    }

    New-Item -ItemType Directory -Force -Path $InstallRoot | Out-Null
    Get-ChildItem -LiteralPath $packageRoot | Copy-Item -Destination $InstallRoot -Recurse -Force
    Remove-Item -LiteralPath $extractRoot -Recurse -Force
}

if (Test-Path -LiteralPath $z3Exe) {
    Write-Host "Z3 is already installed at $z3Exe"
}
else {
    $z3AssetName = "z3-$Z3Version-x64-win.zip"
    $z3DownloadUrl = "https://github.com/Z3Prover/z3/releases/download/z3-$Z3Version/$z3AssetName"
    $z3ArchivePath = Assert-UnderRepo (Join-Path $toolsRoot $z3AssetName)
    $z3ExtractRoot = Assert-UnderRepo (Join-Path $toolsRoot "z3-extract-$Z3Version")

    if (Test-Path -LiteralPath $z3ExtractRoot) {
        Remove-Item -LiteralPath $z3ExtractRoot -Recurse -Force
    }

    Ensure-Archive -Path $z3ArchivePath -Url $z3DownloadUrl -ExpectedBytes 59844037 -Description "Z3 $Z3Version for Windows"

    New-Item -ItemType Directory -Force -Path $z3ExtractRoot | Out-Null
    Expand-Archive -LiteralPath $z3ArchivePath -DestinationPath $z3ExtractRoot -Force

    $archiveZ3Exe = Get-ChildItem -LiteralPath $z3ExtractRoot -Recurse -Filter "z3.exe" -File |
        Select-Object -First 1

    if ($null -eq $archiveZ3Exe) {
        throw "The Z3 archive did not contain z3.exe."
    }

    $z3BinDir = $archiveZ3Exe.Directory
    if ($z3BinDir.Name -ne "bin") {
        throw "Could not identify the Z3 package root from $($archiveZ3Exe.FullName)."
    }

    $z3PackageRoot = $z3BinDir.Parent.FullName

    if (Test-Path -LiteralPath $Z3InstallRoot) {
        Remove-Item -LiteralPath $Z3InstallRoot -Recurse -Force
    }

    New-Item -ItemType Directory -Force -Path $Z3InstallRoot | Out-Null
    Get-ChildItem -LiteralPath $z3PackageRoot | Copy-Item -Destination $Z3InstallRoot -Recurse -Force
    Remove-Item -LiteralPath $z3ExtractRoot -Recurse -Force
}

Get-ChildItem -LiteralPath $InstallRoot, $Z3InstallRoot -Recurse -File | Unblock-File

Write-Host "F* is ready at $fstarExe"
& $fstarExe --version
Write-Host "Z3 is ready at $z3Exe"
& $z3Exe --version
