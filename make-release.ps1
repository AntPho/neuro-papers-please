# Makes the zip for GitHub Releases: BepInEx + the mod, ready to extract into the game folder.
# Run it from anywhere:  powershell -ExecutionPolicy Bypass -File make-release.ps1
# The result is release\NeuroPapers-<version>.zip. Nothing is uploaded.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root 'release'      # ignored by git
$stage = Join-Path $out 'stage'       # what goes into the zip
$bepInEx = Join-Path $out 'BepInEx-be.788.zip'
# The BepInEx build this mod was tested with
$url = 'https://builds.bepinex.dev/projects/bepinex_be/788/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.788%2B5b766a3.zip'

# The version comes from the [BepInPlugin(...)] line in Plugin.cs
$plugin = Get-Content (Join-Path $root 'NeuroPapers\Plugin.cs') -Raw
if ($plugin -notmatch 'BepInPlugin\("[^"]+", "[^"]+", "([^"]+)"\)') { throw 'No version found in Plugin.cs' }
$zip = Join-Path $out "NeuroPapers-$($Matches[1]).zip"

# Build without copying to the game folder
dotnet build (Join-Path $root 'NeuroPapers\NeuroPapers.csproj') -c Release -p:CopyToGame=false --nologo
if ($LASTEXITCODE -ne 0) { throw 'The build failed' }

New-Item -ItemType Directory -Force $out | Out-Null
if (-not (Test-Path $bepInEx)) {
    $ProgressPreference = 'SilentlyContinue'   # the progress bar makes downloads very slow
    [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
    Invoke-WebRequest $url -OutFile $bepInEx -UseBasicParsing
}
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
Expand-Archive $bepInEx $stage
New-Item -ItemType Directory -Force (Join-Path $stage 'BepInEx\plugins') | Out-Null
Copy-Item (Join-Path $root 'NeuroPapers\bin\Release\net6.0\NeuroPapers.dll') (Join-Path $stage 'BepInEx\plugins')
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $stage 'NeuroPapers-LICENSE.txt')

if (Test-Path $zip) { Remove-Item $zip }
# File by file, because Windows PowerShell's own zip functions write "\" in the names, which other
# unzip programs don't understand
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    foreach ($file in Get-ChildItem $stage -Recurse -File -Force) {
        $name = $file.FullName.Substring($stage.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $name) | Out-Null
    }
}
finally { $archive.Dispose() }
Remove-Item $stage -Recurse -Force
Write-Host "Made $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
