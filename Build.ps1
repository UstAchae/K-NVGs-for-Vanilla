# Builds the client and packs it for the SPT folder. (_build/bundle/knvgsvanilla.bundle comes from the Unity project:
# BuildShaders.Build, Unity 2022.3.)
param([string]$Game = 'D:\games\SPT-5.0.0', [string]$Dotnet = 'dotnet')
$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot '_build'
$bundle = Join-Path $build 'bundle/knvgsvanilla.bundle'
if (-not (Test-Path $bundle)) { throw 'No _build/bundle/knvgsvanilla.bundle: build the shaders in Unity first.' }
& $Dotnet build (Join-Path $PSScriptRoot 'KNvgsVanilla.csproj') -c Release -nologo "-p:Game=$Game"
if ($LASTEXITCODE -ne 0) { throw 'It did not build.' }
$version = [regex]::Match([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Plugin.cs')), 'PluginVersion = "([^"]+)"').Groups[1].Value
$zip = Join-Path $build "K-NVGs-for-Vanilla-$version.zip"
if (Test-Path $zip) { Remove-Item $zip }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$folder = 'BepInEx/plugins/UstAchae-K-NVGs-for-Vanilla'
$files = [ordered]@{
    "$folder/KNvgsVanilla.dll" = Join-Path $build 'bin/KNvgsVanilla.dll'
    "$folder/knvgsvanilla.bundle" = $bundle
    "$folder/LICENSE" = Join-Path $PSScriptRoot 'LICENSE'
}
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try { foreach ($entry in $files.GetEnumerator()) { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $entry.Value, $entry.Key) } }
finally { $archive.Dispose() }
Get-FileHash $zip -Algorithm SHA256
