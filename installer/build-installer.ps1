<#
Builds the Windows installer (Release, self-contained win-x64) with Inno Setup.
Usage (from the repo root):  pwsh installer/build-installer.ps1 [-Version 1.0.0-alpha.1]
Needs the .NET 8 SDK and Inno Setup 6 (winget install JRSoftware.InnoSetup). Output: installer/Output/Jotter-Setup-<version>.exe
#>
param([string]$Version = '1.0.0-alpha.1')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'out-installer'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

dotnet publish (Join-Path $root 'Jotter.App') -c Release -r win-x64 --self-contained true "-p:Version=$Version" -o $out
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

# Keep only the Windows x64 Whisper runtimes (CUDA and CPU fallback), same as the zip packaging.
Get-ChildItem (Join-Path $out 'runtimes') -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -notin @('cuda', 'win-x64') } | Remove-Item -Recurse -Force
$cuda = Join-Path $out 'runtimes\cuda'
if (Test-Path $cuda) { Get-ChildItem $cuda -Directory | Where-Object { $_.Name -ne 'win-x64' } | Remove-Item -Recurse -Force }
Remove-Item (Join-Path $out '*.metal') -ErrorAction SilentlyContinue

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found. Install it with: winget install JRSoftware.InnoSetup' }
& $iscc "/DAppVersion=$Version" "/DSourceDir=$out" (Join-Path $PSScriptRoot 'Jotter.iss')
if ($LASTEXITCODE -ne 0) { throw 'ISCC failed' }
Get-Item (Join-Path $PSScriptRoot "Output\Jotter-Setup-$Version.exe") | Select-Object FullName, @{n='MB';e={[math]::Round($_.Length/1MB,1)}}
