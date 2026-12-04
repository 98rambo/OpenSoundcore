<#
.SYNOPSIS
    Builds OpenSoundcore as a single executable.

.PARAMETER FrameworkDependent
    Produce a small exe that needs the .NET 10 Desktop Runtime installed,
    instead of the default self-contained exe that runs anywhere.

.PARAMETER Runtime
    Target runtime identifier (win-x64 or win-arm64). Default: win-x64.

.EXAMPLE
    ./build.ps1
    ./build.ps1 -FrameworkDependent
#>
param(
    [switch]$FrameworkDependent,
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'src\OpenSoundcore\OpenSoundcore.csproj'
$out = Join-Path $root 'dist'

$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }

dotnet publish $project `
    -c Release `
    -r $Runtime `
    --self-contained $selfContained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

$exe = Join-Path $out 'OpenSoundcore.exe'
Get-ChildItem $out -Exclude 'OpenSoundcore.exe' | Remove-Item -Recurse -Force
$size = [math]::Round((Get-Item $exe).Length / 1MB, 1)
Write-Host "Done: $exe ($size MB)"
