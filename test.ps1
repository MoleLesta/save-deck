# Compiles and runs the sandbox self-test for SaveDeck.
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $csc)) { throw "C# compiler not found: $csc" }

$out = Join-Path $env:TEMP 'SaveDeck.SelfTest.exe'
& $csc /nologo /target:exe /langversion:5 /out:"$out" `
    /reference:System.dll /reference:System.Core.dll /reference:System.Security.dll `
    /reference:System.IO.Compression.dll `
    (Join-Path $root 'src\Core.cs') `
    (Join-Path $root 'src\RunnerUpdates.cs') `
    (Join-Path $root 'src\PortWatch.cs') `
    (Join-Path $root 'src\RunnerInstaller.cs') `
    (Join-Path $root 'src\Backups.cs') `
    (Join-Path $root 'src\CloudSync.cs') `
    (Join-Path $root 'src\CacheCare.cs') `
    (Join-Path $root 'src\Manager.cs') `
    (Join-Path $root 'tests\SelfTest.cs')

if ($LASTEXITCODE -ne 0) { throw "Test build failed (csc exit $LASTEXITCODE)." }
& $out
if ($LASTEXITCODE -ne 0) { throw "Self-test failed (exit $LASTEXITCODE)." }
