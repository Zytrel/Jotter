<#
Builds the Windows installer (self-contained win-x64) with Inno Setup, for the Debug or Release configuration.
Usage (from the repo root):  pwsh installer/build-installer.ps1 [-Configuration Release|Debug] [-Version <default: versionName in version.properties>]
Needs the .NET 10 SDK and Inno Setup 6 (winget install JRSoftware.InnoSetup). Output: installer/Output/Jotter-Setup-v<version>-<Configuration>.exe
#>
param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Release', [string]$Version = ((Select-String -Path (Join-Path (Split-Path $PSScriptRoot -Parent) 'version.properties') -Pattern '^versionName=(.+)$').Matches[0].Groups[1].Value.Trim()))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root "out-installer-$Configuration"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

dotnet publish (Join-Path $root 'Jotter.App') -c $Configuration -r win-x64 --self-contained true "-p:Version=$Version" -o $out
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

# Guard: the staged files must really be the requested configuration. Read from the file's metadata without loading it, so it
# works in every PowerShell, also one whose .NET is older than Jotter's (loading the file only gave a warning there).
$dll = Join-Path $out 'Jotter.App.dll'
if (-not (Test-Path $dll)) { throw "Jotter.App.dll missing in $out - $Configuration binaries were not produced" }
$optimizerOff = $null
try {
  Add-Type -AssemblyName System.Reflection.Metadata
  $pe = [System.Reflection.PortableExecutable.PEReader]::new([System.IO.File]::OpenRead($dll))
  try {
    $md = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    $optimizerOff = $false
    foreach ($handle in $md.GetAssemblyDefinition().GetCustomAttributes()) {
      $attribute = $md.GetCustomAttribute($handle)
      if ($attribute.Constructor.Kind -ne 'MemberReference') { continue }
      $type = $md.GetMemberReference([System.Reflection.Metadata.MemberReferenceHandle]$attribute.Constructor).Parent
      if ($type.Kind -ne 'TypeReference' -or $md.GetString($md.GetTypeReference([System.Reflection.Metadata.TypeReferenceHandle]$type).Name) -ne 'DebuggableAttribute') { continue }
      # The value: two bytes in front, then the DebuggingModes as a number; 256 = DisableOptimizations, which only Debug builds set.
      $optimizerOff = ([System.BitConverter]::ToInt32($md.GetBlobBytes($attribute.Value), 2) -band 256) -ne 0
    }
  } finally { $pe.Dispose() }
} catch { Write-Warning "Could not inspect Jotter.App.dll: $($_.Exception.Message)" }
if ($null -ne $optimizerOff) {
  if ($Configuration -eq 'Release' -and $optimizerOff) { throw 'Release installer requested, but the staged binaries are Debug builds' }
  if ($Configuration -eq 'Debug' -and -not $optimizerOff) { throw 'Debug installer requested, but the staged binaries are Release builds' }
}

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found. Install it with: winget install JRSoftware.InnoSetup' }
& $iscc "/DAppVersion=$Version" "/DConfiguration=$Configuration" "/DSourceDir=$out" (Join-Path $PSScriptRoot 'Jotter.iss')
if ($LASTEXITCODE -ne 0) { throw 'ISCC failed' }
Get-Item (Join-Path $PSScriptRoot "Output\Jotter-Setup-v$Version-$Configuration.exe") | Select-Object FullName, @{n='MB';e={[math]::Round($_.Length/1MB,1)}}
