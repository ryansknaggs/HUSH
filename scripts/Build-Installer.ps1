param(
    [string]$SourceDir = (Join-Path $PSScriptRoot '..\dist\Hush'),
    [string]$Wix = 'wix.exe'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$source = (Resolve-Path -LiteralPath $SourceDir).Path
$exe = Get-Item -LiteralPath (Join-Path $source 'Hush.exe')
$version = [version]$exe.VersionInfo.FileVersion
$appVersion = $version.ToString(3)
$name = "Hush-Setup-$appVersion-x64.msi"
$work = Join-Path $root 'work\installer'
$dist = Join-Path $root 'dist'
$null = New-Item -Path $work,$dist -ItemType Directory -Force
$pending = Join-Path $work $name
$destination = Join-Path $dist $name
& $Wix build (Join-Path $PSScriptRoot 'Hush.wxs') -arch x64 -d "SourceDir=$source" -d "AppVersion=$appVersion" -pdbtype none -intermediatefolder (Join-Path $work 'obj') -o $pending
if ($LASTEXITCODE -ne 0) { throw "WiX failed to package Hush $appVersion" }
Move-Item -LiteralPath $pending -Destination $destination -Force
Get-Item -LiteralPath $destination | Select-Object FullName,Length
