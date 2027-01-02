# Makes release\NeuroGuests-Discord-<version>.zip, with the version of the character mod: the bot with its own Node, so nobody has to install that. Nothing is uploaded.
# Run it from anywhere:  powershell -ExecutionPolicy Bypass -File make-release.ps1
$ErrorActionPreference = 'Stop'
$out = Join-Path (Split-Path $PSScriptRoot) 'release'   # ignored by git
$version = 'v26.15.1'
$node = Join-Path $out "node-$version-win-x64"
if (-not (Test-Path $node)) {
    $ProgressPreference = 'SilentlyContinue'   # the progress bar makes downloads very slow
    [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
    Invoke-WebRequest "https://nodejs.org/dist/$version/node-$version-win-x64.zip" -OutFile "$node.zip" -UseBasicParsing
    Expand-Archive "$node.zip" $out
    Remove-Item "$node.zip"
}
# Only the real one, signed by its makers
if ((Get-AuthenticodeSignature "$node\node.exe").Status -ne 'Valid') { throw 'node.exe is not signed' }

# Named one by one, so token.txt and the forms of people can never end up in the zip
$files = [ordered]@{
    'start.bat' = "$PSScriptRoot\start.bat"; 'bot.js' = "$PSScriptRoot\bot.js"; 'setup.js' = "$PSScriptRoot\setup.js"; 'lines.js' = "$PSScriptRoot\lines.js"; 'README.md' = "$PSScriptRoot\README.md"
    'node.exe' = "$node\node.exe"; 'node-LICENSE.txt' = "$node\LICENSE"
}
if ((Get-Content (Join-Path (Split-Path $PSScriptRoot) 'NeuroCharacters\Plugin.cs') -Raw) -notmatch 'BepInPlugin\("[^"]+", "[^"]+", "([^"]+)"\)') { throw 'No version found in Plugin.cs' }
$zip = Join-Path $out "NeuroGuests-Discord-$($Matches[1]).zip"
if (Test-Path $zip) { Remove-Item $zip }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try { foreach ($name in $files.Keys) { [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $files[$name], "NeuroGuests-Discord/$name") | Out-Null } }
finally { $archive.Dispose() }
Write-Host "Made $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
