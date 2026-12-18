$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'CodexSwitchLite.exe'
$tag = 'v' + [Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString(3)
$releaseDir = Join-Path $root 'release'
[void][IO.Directory]::CreateDirectory($releaseDir)
$zipName = 'CodexSwitchLite-Windows.zip'
$destination = Join-Path $releaseDir $zipName
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$files = [ordered]@{
    'CodexSwitchLite.exe' = 'CodexSwitchLite.exe'
    'QuickStart.txt' = 'docs/QuickStart.txt'
    'LICENSE' = 'LICENSE'
    'Tomlyn-License.txt' = 'lib/License.txt'
}
# Package only the portable binary, startup notes and licenses. Never include test output.
$temporary = Join-Path $releaseDir ([IO.Path]::GetRandomFileName())
try {
    $archive = [IO.Compression.ZipFile]::Open($temporary, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in $files.GetEnumerator()) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,(Join-Path $root $file.Value),$file.Key)
        }
    } finally { $archive.Dispose() }
    if (Test-Path -LiteralPath $destination) { [IO.File]::Replace($temporary, $destination, $null) }
    else { [IO.File]::Move($temporary, $destination) }
} finally {
    if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
}
$hash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $releaseDir 'SHA256.txt'), "$hash  $zipName" + [char]10, [Text.Encoding]::ASCII)
Write-Output $tag
