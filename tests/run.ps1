# From the source folder: powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\tests\run.ps1
# In a PowerShell session allowing local scripts: .\tests\run.ps1 -Verbose
# No production executable is started. All files are staged under a private temp folder.
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$src = Split-Path -Parent $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) { throw 'Requires the .NET Framework 4.x C# compiler on Windows.' }

function New-ClickTimerPickerStubs {
    # Replace every Win32 call with a deterministic fake or an exception.
    # Fail the build if the production surface changes in an unexpected way.
    $native = Get-Content -LiteralPath (Join-Path $src 'Native.cs') -Raw -Encoding utf8
    $stubs = @{
       SendInput='Sim.Sent.Add(pInputs[0].mi.dwFlags);return Sim.Reject ? 0u : 1u;'
       GetSystemMetrics='return Sim.Swap?1:0;'
       GetAsyncKeyState='return (short)(virtualKey==Sim.Pressed?-32768:0);'
       EnumWindows='foreach (IntPtr h in Sim.Order) if (!visit(h, data)) return false;return true;'
       IsWindowVisible='return hwnd!=Sim.Hidden;'
       IsWindowEnabled='return hwnd!=Sim.Disabled;'
       IsIconic='return hwnd==Sim.Minimized;'
       GetWindowRect='rect=new RECT {Left=Sim.Left,Top=0,Right=960,Bottom=768};return true;'
       WindowFromPoint='return Sim.Top;'
       GetAncestor='return hwnd;'
       GetWindowThreadProcessId='pid=(hwnd==Sim.Me)?17u:Sim.Pid;return Sim.Tid;'
       GetWindowText='text.Append("Simulation");return 10;'
       GetClassName='text.Append(Sim.ClassName);return text.Length;'
       GetWindowLong='return hwnd==Sim.Transparent ? 0x80020 : 0;'
       GetCurrentProcessId='return 17u;'
       GetCloaked='data=(hwnd==Sim.Cloaked)?1:0;return 0;'
       GetFrame='return GetWindowRect(hwnd,out data)?0:1;'
       MonitorFromPoint='return (IntPtr)1;'
       GetDpiForMonitor='dx=dy=Sim.Dpi;return 0;'
    }
    $pattern='\[DllImport\([^\r\n]*?\)\]\s*(?:\[return:[^\r\n]*\]\s*)?((?:private|public) static) extern (\w+) (\w+)(\([^;]*?\));'
    $shim=[regex]::Replace($native, $pattern, {
        param($m)
        $n=$m.Groups[3].Value
        $body=if($stubs.ContainsKey($n)){$stubs[$n]}else{'throw new NotImplementedException();'}
        $m.Groups[1].Value+' '+$m.Groups[2].Value+' '+$n+$m.Groups[4].Value+'{ '+$body+' }'
    })
    if($shim -match 'DllImport|\bextern\b'){throw 'Unstubbed native API'}
    $shim | Set-Content -LiteralPath (Join-Path $outDir 'Native.fake.cs') -Encoding utf8
    $pick=Get-Content -LiteralPath (Join-Path $src 'Picker.cs') -Raw -Encoding utf8
    $pick=$pick.Replace('Cursor.Position','Sim.Position').Replace('MouseButtons == MouseButtons.None','true').Replace('o.Show();','throw new InvalidOperationException("no desktop");').Replace('ActiveOverlay().Activate();','Sim.NoShow();').Replace('m.Show();','Sim.NoShow();').Replace('g.CopyFromScreen(r.Location, Point.Empty, r.Size, CopyPixelOperation.SourceCopy);','Sim.NoShow();')
    if($pick -match 'Cursor\s*\.\s*Position|\.\s*(?:Show|Activate)\s*\(|CopyFromScreen|DllImport|\bextern\b'){throw 'Not isolated'}
    $pick | Set-Content -LiteralPath (Join-Path $outDir 'Picker.fake.cs') -Encoding utf8
}

function Invoke-ClickTimerSuite([string] $Name, [string] $Entry, [string[]] $Sources, [string] $SummaryPattern) {
    $exe = Join-Path $outDir ($Name + 'Tests.exe')
    $test = Join-Path $PSScriptRoot ($Name + 'Tests.cs')
    $files = @($Sources | ForEach-Object { Join-Path $src $_ })
    if ($Name -eq 'Picker') {
        $files += (Join-Path $outDir 'Picker.fake.cs'), (Join-Path $outDir 'Native.fake.cs')
    }
    Write-Host "Compiling $Name tests..."
    # The isolated UI test builds omit MainForm and leave a style flag at its default.
    $compile = & $csc /nologo /codepage:65001 /target:exe /optimize+ /nowarn:0649 "/main:ClickTimer.$Entry" "/out:$exe" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll @files $test
    if ($compile) { Write-Host ($compile -join [Environment]::NewLine) }
    if ($LASTEXITCODE -ne 0) { throw "$Name test compilation failed." }
    $result = @(& $exe)
    if ($LASTEXITCODE -ne 0) { throw "$Name tests failed. Exit code $LASTEXITCODE." }
    foreach ($line in $result) { Write-Verbose $line }
    if (!$result.Count -or $result[-1] -notmatch $SummaryPattern) { throw "$Name suite did not complete." }
    $count = [int] $Matches[1]
    Write-Host "$Name passed $count checks."
    return $count
}

$parent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$leaf = 'ClickTimer-tests-' + [Guid]::NewGuid().ToString('N')
$outDir = Join-Path $parent $leaf
[void] (New-Item -Path $outDir -ItemType Directory)
try {
    Push-Location -LiteralPath $outDir
    try {
        New-ClickTimerPickerStubs
        $total = Invoke-ClickTimerSuite 'Settings' 'Tests' @('Program.cs','Profiles.cs','Theme.cs') '^PASS (\d+)$'
        $total += Invoke-ClickTimerSuite 'Picker' 'Sim' @('Theme.cs') '^TESTS (\d+) done\.'
        $total += Invoke-ClickTimerSuite 'Engine' 'Suite' @('Engine.cs') '^PASS: (\d+) checks'
        Write-Host "PASS  $total checks in 3 isolated suites."
    }
    finally { Pop-Location }
}
finally {
    # Only remove files in the specific fresh directory created above. Never recurse.
    $folder = Get-Item -LiteralPath $outDir -Force
    if ($folder.FullName -ne [IO.Path]::GetFullPath((Join-Path $parent $leaf)) -or
        $folder.Name -ne $leaf -or ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Temporary directory changed; cleanup skipped."
    }
    foreach ($item in Get-ChildItem -LiteralPath $folder.FullName -File -Force) {
        if ($item.DirectoryName -ne $folder.FullName -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected temporary file; cleanup skipped."
        }
        Remove-Item -LiteralPath $item.FullName -Force
    }
    [IO.Directory]::Delete($folder.FullName, $false)
}
