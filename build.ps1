param(
    [switch]$Run
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $root "src"
$out  = Join-Path $root "dist"
New-Item -ItemType Directory -Force -Path $out | Out-Null

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe not found: $csc" }

$exe = Join-Path $out "TaskbarLite.exe"
$refs = @(
    "/r:System.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/r:System.Management.dll",
    "/r:System.Core.dll",
    "/r:Accessibility.dll"
)

$args = @(
    "/nologo",
    "/target:winexe",
    "/platform:anycpu",
    "/optimize+",
    "/codepage:65001",
    "/debug-",
    "/out:$exe"
) + $refs + @(
    "/win32manifest:$src\app.manifest",
    "/win32icon:$src\icon.ico",
    "$src\TaskbarLite.cs",
    "$src\TempSources.cs"
)

& $csc $args
if ($LASTEXITCODE -ne 0) { throw "compile failed ($LASTEXITCODE)" }

$f = Get-Item $exe
Write-Host ("OK  {0}  {1:N1} KB  {2}" -f $f.Name, ($f.Length / 1KB), $f.LastWriteTime)

if ($Run) {
    Start-Process -FilePath $exe
    Write-Host "launched."
}
