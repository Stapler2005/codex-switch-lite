param([Parameter(Mandatory=$true)][string]$PackageDirectory)
$ErrorActionPreference = 'Stop'
$package = (Resolve-Path -LiteralPath $PackageDirectory).Path
$zipName = 'CodexSwitchLite-Windows.zip'
$zip = Join-Path $package $zipName
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
if ((Get-Content -LiteralPath (Join-Path $package 'SHA256.txt') -Raw).Trim() -ne "$hash  $zipName") { throw 'ZIP checksum mismatch' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$expected = @('CodexSwitchLite.exe','QuickStart.txt','LICENSE','Tomlyn-License.txt')
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    if (Compare-Object $expected @($archive.Entries.FullName) -CaseSensitive) { throw 'Unexpected files in release ZIP' }
} finally { $archive.Dispose() }
$testRoot = Join-Path ([IO.Path]::GetTempPath()) ('csl-test-' + [guid]::NewGuid().ToString('N'))
$testApp = Join-Path $testRoot 'portable'
$isolatedConfig = Join-Path $testRoot 'empty'
[void][IO.Directory]::CreateDirectory($isolatedConfig)
[IO.Compression.ZipFile]::ExtractToDirectory($zip,$testApp)
$exe = Join-Path $testApp 'CodexSwitchLite.exe'
$tag = 'v' + [Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString(3)
if (!('CslWindowClass' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class CslWindowClass {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);
    public static string Of(IntPtr handle) {
        var name = new StringBuilder(256);
        GetClassName(handle, name, name.Capacity);
        return name.ToString();
    }
}
'@
}
$start = New-Object Diagnostics.ProcessStartInfo
$start.FileName = $exe
$start.WorkingDirectory = $testApp
$start.UseShellExecute = $false
$start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Minimized
$start.EnvironmentVariables['CODEX_HOME'] = $isolatedConfig
$child = [Diagnostics.Process]::Start($start)
try {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        Start-Sleep -Milliseconds 150
        $child.Refresh()
        if ($child.HasExited) { throw 'App quit before showing the main window' }
        if ($timer.Elapsed.TotalSeconds -gt 18) { throw 'No main window. Close other copies of the switcher first.' }
    } until ($child.MainWindowHandle -ne [IntPtr]::Zero -and $child.MainWindowTitle -eq "Codex Switch Lite  $tag")
    if (![CslWindowClass]::Of($child.MainWindowHandle).StartsWith('HwndWrapper[')) {
        throw 'A dialog appeared instead of the WPF main window. Close older switcher windows first.'
    }
    Start-Sleep -Milliseconds 3800
    $child.Refresh()
    if ($child.HasExited -or !$child.Responding -or !$child.CloseMainWindow() -or !$child.WaitForExit(7000) -or $child.ExitCode -ne 0) {
        throw 'The portable app did not refresh or exit cleanly'
    }
    if (Get-ChildItem -LiteralPath $isolatedConfig -Force) { throw 'Opening the main window changed clean configuration' }
    Write-Output "PASS $tag / $([Environment]::OSVersion.VersionString): ZIP checksum, contents, isolated first launch, refresh and normal exit."
} finally {
    # Only the child just created by this smoke test can be terminated.
    if (!$child.HasExited) { $child.Kill(); [void]$child.WaitForExit(5000) }
    $child.Dispose()
    foreach ($name in $expected) { [IO.File]::Delete((Join-Path $testApp $name)) }
    foreach ($dir in @($testApp,$isolatedConfig,$testRoot)) {
        if (!(Get-ChildItem -LiteralPath $dir -Force)) { [IO.Directory]::Delete($dir) }
    }
}
