param([switch]$Test)
$ErrorActionPreference = 'Stop'
$savedExtensions = $env:PATHEXT
Push-Location -LiteralPath $PSScriptRoot
try {
  if (($env:PATHEXT -split ';') -notcontains '.EXE') { $env:PATHEXT = '.EXE;' + $savedExtensions }
  $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
  $args0 = @('/nologo','/codepage:65001','/optimize+', '/r:netstandard.dll','/r:System.Web.Extensions.dll','/r:System.Management.dll','/r:System.Xaml.dll','/r:System.Security.dll',"/r:$fx\WPF\WindowsBase.dll", "/r:$fx\WPF\PresentationCore.dll", "/r:$fx\WPF\PresentationFramework.dll", '/r:lib\Tomlyn.dll','/resource:lib\Tomlyn.dll,Tomlyn.dll','/resource:Panel.xaml,Panel.xaml','/resource:lib\License.txt,License.txt','/resource:Brand.png,Brand.png','/win32icon:Switch.ico','Config.cs','App.cs')
  $args0 += @('DesktopApp.cs','Relays.cs','Connection.cs','Capabilities.cs','/r:System.Drawing.dll','Editor.cs','SiteList.cs','Reasoning.cs','Discovery.cs','/r:System.Xml.Linq.dll' ,'/resource:Editor.xaml,Editor.xaml','/r:System.Net.Http.dll','/r:System.Runtime.Serialization.dll')
  & "$fx\csc.exe" /target:winexe /out:CodexSwitchLite.exe @args0
  if ($LASTEXITCODE) {throw 'Build failed'}
  if ($Test) {
    & "$fx\csc.exe" /target:exe /out:Verify.exe /main:Switcher.Verify @args0 Verify.cs
    if ($LASTEXITCODE) {throw 'Test build failed'}
    $verifyPath = Join-Path $PSScriptRoot 'Verify.exe'
    if (-not (Test-Path -LiteralPath $verifyPath -PathType Leaf)) { throw 'Verify.exe missing after compilation' }
    $result = & $verifyPath
    $verifyExit = $LASTEXITCODE
    Write-Output $result
    if (-not ($result -match '^Checks: [1-9][0-9]*')) { throw 'Verification did not finish' }
    if ($verifyExit -ne 0) {throw 'Checks failed'}
    # Compile the simulated desktop and dialogs into a separate test program only.
    & "$fx\csc.exe" /target:exe /out:Workflow.exe /main:Switcher.Workflow @args0 Workflow.cs
    if ($LASTEXITCODE) {throw 'Workflow test build failed'}
  }
} finally {
  $env:PATHEXT = $savedExtensions
  Pop-Location
}
