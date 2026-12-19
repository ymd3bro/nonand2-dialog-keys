# Builds Nonand2DialogKeys.dll into .\build.
#
# Needs the .NET SDK (8 or newer) for its C# compiler; nothing is restored from the internet.
# The plugin is compiled against the game's own files, so the game folder must have
# BepInEx 6 (IL2CPP) installed and must have been started once (that creates BepInEx\interop):
#
#   .\build.ps1 -GameDir 'D:\SteamLibrary\steamapps\common\nonand2'
#   .\build.ps1 -GameDir '...' -Dotnet 'C:\path\to\dotnet.exe'      # SDK that is not on PATH
param(
  [string]$GameDir = 'C:\Program Files (x86)\Steam\steamapps\common\nonand2',
  [string]$Dotnet = ''
)
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
$out = Join-Path $src 'build'
New-Item -ItemType Directory -Force $out | Out-Null

# ---- the compiler (Roslyn inside the SDK)
if (-not $Dotnet) {
  $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
  if ($cmd) { $Dotnet = $cmd.Source }
}
if (-not $Dotnet -or -not (Test-Path $Dotnet)) { throw 'dotnet.exe not found. Install the .NET SDK or pass -Dotnet.' }
$sdkRoot = Join-Path (Split-Path $Dotnet) 'sdk'
$csc = $null
if (Test-Path $sdkRoot) {
  $csc = Get-ChildItem $sdkRoot -Directory | Sort-Object { try { [version]($_.Name -replace '-.*$', '') } catch { [version]'0.0' } } -Descending |
    ForEach-Object { Join-Path $_.FullName 'Roslyn\bincore\csc.dll' } | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $csc) { throw "No .NET SDK next to $Dotnet (only a runtime?). Install the .NET SDK or pass -Dotnet." }

# ---- references: the game's .NET runtime, BepInEx and the generated interop assemblies
$net = Join-Path $GameDir 'dotnet'
$core = Join-Path $GameDir 'BepInEx\core'
$interop = Join-Path $GameDir 'BepInEx\interop'
if (-not (Test-Path (Join-Path $core 'BepInEx.Core.dll'))) { throw "BepInEx not found under $GameDir (pass -GameDir)." }
if (-not (Test-Path (Join-Path $interop 'Assembly-CSharp.dll'))) { throw "BepInEx\interop is missing: start the game once with BepInEx installed." }

$refs = @()
foreach ($f in Get-ChildItem $net -Filter *.dll) {
  # the folder also holds native libraries; only managed assemblies can be referenced
  try { [void][Reflection.AssemblyName]::GetAssemblyName($f.FullName); $refs += $f.FullName } catch { }
}
$refs += 'BepInEx.Core.dll', 'BepInEx.Unity.Common.dll', 'BepInEx.Unity.IL2CPP.dll', 'Il2CppInterop.Runtime.dll', '0Harmony.dll' |
  ForEach-Object { Join-Path $core $_ }
$refs += (Get-ChildItem $interop -Filter *.dll).FullName

# a response file keeps the command line short (there are a few hundred references)
$rsp = Join-Path $out 'build.rsp'
$lines = @('/nologo', '/target:library', '/optimize+', '/debug-', '/deterministic+', '/nostdlib', '/codepage:65001',
  '/langversion:latest', '/nowarn:1701,1702,CS0436,CS1685', "/out:`"$out\Nonand2DialogKeys.dll`"")
$lines += $refs | ForEach-Object { "/r:`"$_`"" }
$lines += Get-ChildItem $src -Filter *.cs | ForEach-Object { "`"$($_.FullName)`"" }
[IO.File]::WriteAllLines($rsp, $lines, (New-Object Text.UTF8Encoding($false)))

& $Dotnet $csc /noconfig "@$rsp"
$code = $LASTEXITCODE
Remove-Item $rsp -ErrorAction SilentlyContinue
if ($code -ne 0) { exit $code }
Write-Host "Done: $out\Nonand2DialogKeys.dll"
