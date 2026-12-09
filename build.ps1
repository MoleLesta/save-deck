# Builds SaveDeck.exe with the C# compiler that ships with Windows.
# No .NET SDK, NuGet packages or runtime install is needed.
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path -LiteralPath $csc)) { throw "C# compiler not found: $csc" }

$src = Join-Path $root 'src'
$outDir = Join-Path $root 'bin'
New-Item -ItemType Directory -Force $outDir | Out-Null
$out = Join-Path $outDir 'SaveDeck.exe'
$icon = Join-Path $root 'assets\app.ico'
$manifest = Join-Path $root 'assets\app.manifest'

$files = @(Get-ChildItem -LiteralPath $src -Filter *.cs | ForEach-Object { $_.FullName })
if ($files.Count -eq 0) { throw "No .cs files in $src" }

& $csc /nologo /target:winexe /optimize+ /platform:anycpu /langversion:5 /out:"$out" `
    /win32icon:"$icon" /win32manifest:"$manifest" `
    /reference:System.dll /reference:System.Core.dll /reference:System.Security.dll `
    /reference:System.IO.Compression.dll `
    /reference:System.Windows.Forms.dll /reference:System.Drawing.dll `
    $files

if ($LASTEXITCODE -ne 0) { throw "Build failed (csc exit $LASTEXITCODE)." }
Write-Host "Built: $out"
