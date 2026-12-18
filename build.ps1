# Builds Nonand2DialogKeys.dll into .\build with the C# compiler that ships with Windows
# (.NET Framework 4, C# 5). No SDK needed.
# It is compiled against the game's bundled .NET 6 runtime and BepInEx, so the game folder
# must have BepInEx 6 (IL2CPP) installed:
#   .\build.ps1 -GameDir 'D:\SteamLibrary\steamapps\common\nonand2'
param([string]$GameDir = 'C:\Program Files (x86)\Steam\steamapps\common\nonand2')
$ErrorActionPreference = 'Stop'
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src = $PSScriptRoot
$out = Join-Path $src 'build'
New-Item -ItemType Directory -Force $out | Out-Null

$net6 = Join-Path $GameDir 'dotnet'
$core = Join-Path $GameDir 'BepInEx\core'
if (-not (Test-Path (Join-Path $core 'BepInEx.Core.dll'))) { throw "BepInEx not found under $GameDir (pass -GameDir)." }

$refs = 'System.Private.CoreLib.dll', 'System.Runtime.dll', 'System.Runtime.InteropServices.dll', 'netstandard.dll',
  'System.Collections.dll', 'System.Runtime.Extensions.dll', 'System.ComponentModel.Primitives.dll' | ForEach-Object { "/r:$net6\$_" }
$refs += 'BepInEx.Core.dll', 'BepInEx.Unity.Common.dll', 'BepInEx.Unity.IL2CPP.dll', 'Il2CppInterop.Runtime.dll', '0Harmony.dll' |
  ForEach-Object { "/r:$core\$_" }

& $csc /nologo /optimize /nostdlib /noconfig /nowarn:1701,1702 /target:library $refs `
  "/out:$out\Nonand2DialogKeys.dll" "$src\Nonand2DialogKeys.cs"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Done: $out\Nonand2DialogKeys.dll"
