param([string]$Destination = (Join-Path ([IO.Path]::GetTempPath()) ("ClickTimer-UI-" + [Guid]::NewGuid().ToString('N'))))
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if(-not (Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$files = 'MainForm.cs','MainForm.Layout.cs','MainForm.Motion.cs','Engine.cs','Program.cs','Theme.cs','Profiles.cs' | ForEach-Object {Join-Path $root $_}
if(Test-Path -LiteralPath $Destination){ throw 'Use a new directory to isolate UI tests.' }
$dir=(New-Item -ItemType Directory -Path $Destination).FullName
& $csc /nologo /utf8output /codepage:65001 /target:exe /main:ClickTimer.MainForm "/out:$dir\UITests.exe" "/win32icon:$root\app.ico" /r:System.Drawing.dll /r:System.Windows.Forms.dll $files "$PSScriptRoot\MainTests.cs"
if($LASTEXITCODE -ne 0){ throw 'UI test build failed' }
& "$dir\UITests.exe" $dir
if($LASTEXITCODE -ne 0){ throw 'UI tests failed' }
Write-Output "Offscreen renders in $dir"
