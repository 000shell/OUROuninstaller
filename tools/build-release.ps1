# Builds the release files of OUROuninstaller into bin\release-out:
#   OUROuninstaller-<version>-portable.zip   self-contained, runs without installing .NET
#   OUROuninstaller-<version>-setup.exe      Inno Setup installer (needs ISCC.exe: Inno Setup 6)
#   SHA256SUMS.txt
# Usage: powershell -ExecutionPolicy Bypass -File tools\build-release.ps1 [-SkipInstaller]
# The version comes from source\Directory.Build.props.
param([switch]$SkipInstaller)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'bin\release-out'
$publish = Join-Path $root 'bin\release-publish\OUROuninstaller'

[xml]$props = Get-Content (Join-Path $root 'source\Directory.Build.props')
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { throw 'No <Version> in source\Directory.Build.props' }
Write-Host "OUROuninstaller $version"

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (-not $msbuild) { throw 'MSBuild not found' }

foreach ($dir in $out, (Split-Path $publish -Parent)) {
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
}
New-Item -ItemType Directory -Force $out, $publish | Out-Null

# SteamHelper and StoreAppHelper are referenced without their assembly (ReferenceOutputAssembly=false),
# so publishing the main project alone would leave their .exe without the .dll: publish all three.
$projects = 'BulkCrapUninstaller\BulkCrapUninstaller.csproj', 'SteamHelper\SteamHelper.csproj', 'StoreAppHelper\StoreAppHelper.csproj'
foreach ($p in $projects) {
    & $msbuild (Join-Path $root "source\$p") -restore -t:Publish -v:m -nologo `
        -p:Configuration=Release -p:Platform=x64 -p:SelfContained=true `
        "-p:OutputPath=$root\bin\release-obj\" "-p:PublishDir=$publish\"
    if ($LASTEXITCODE -ne 0) { throw "Publish failed: $p" }
}
foreach ($f in 'OUROuninstaller.exe', 'SteamHelper.dll', 'StoreAppHelper.dll', 'bcu_ffi.dll') {
    if (-not (Test-Path (Join-Path $publish $f))) { throw "Missing from the published app: $f" }
}

# Portable: the zip holds an OUROuninstaller folder
$zip = Join-Path $out "OUROuninstaller-$version-portable.zip"
Compress-Archive -Path $publish -DestinationPath $zip -CompressionLevel Optimal
Write-Host "Portable: $zip"

if (-not $SkipInstaller) {
    $iscc = @($env:ISCC) + (6, 7 | ForEach-Object { "${env:ProgramFiles(x86)}\Inno Setup $_\ISCC.exe", "$env:ProgramFiles\Inno Setup $_\ISCC.exe" }) |
        Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $iscc) { throw 'ISCC.exe not found: install Inno Setup, set $env:ISCC, or pass -SkipInstaller' }
    & $iscc /Q "/DAppVersion=$version" "/DPublishDir=$publish" "/DOutputDir=$out" (Join-Path $root 'installer\OUROuninstaller.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed' }
    Write-Host "Installer: $(Join-Path $out "OUROuninstaller-$version-setup.exe")"
}

Get-ChildItem $out -File | Where-Object Name -ne 'SHA256SUMS.txt' | ForEach-Object {
    '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower(), $_.Name
} | Set-Content (Join-Path $out 'SHA256SUMS.txt') -Encoding ascii
Get-Content (Join-Path $out 'SHA256SUMS.txt')
