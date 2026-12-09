# Builds the app if needed and runs the import UI smoke test in a sandbox.
# Optional: pass a save source path to test a real folder, e.g.
#   .\test-ui.ps1 "$env:LOCALAPPDATA\victory\data\7952987A"
param([string]$Source)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $csc)) { throw "C# compiler not found: $csc" }

$exe = Join-Path $root 'bin\SaveDeck.exe'
if (-not (Test-Path -LiteralPath $exe)) {
    & (Join-Path $root 'build.ps1')
    if ($LASTEXITCODE -ne 0) { throw "Build failed (exit $LASTEXITCODE)." }
}

$work = Join-Path $env:TEMP 'cnf-ui-smoke-run'
if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
New-Item -ItemType Directory -Path $work | Out-Null

$out = Join-Path $work 'UiSmoke.exe'
& $csc /nologo /target:exe /langversion:5 /out:"$out" `
    /reference:System.dll /reference:System.Core.dll `
    /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
    /reference:"$exe" `
    (Join-Path $root 'tests\UiSmoke.cs')
if ($LASTEXITCODE -ne 0) { throw "Smoke test build failed (csc exit $LASTEXITCODE)." }

# The smoke exe probes for SaveDeck.dll/exe next to itself.
Copy-Item -LiteralPath $exe -Destination (Join-Path $work 'SaveDeck.exe') -Force

$argList = @()
if ($Source) {
    if (-not (Test-Path -LiteralPath $Source -PathType Container)) {
        throw "Source folder not found: $Source"
    }
    $argList += (Resolve-Path -LiteralPath $Source).Path
}

& $out @argList
if ($LASTEXITCODE -ne 0) { throw "UI smoke test failed (exit $LASTEXITCODE)." }
