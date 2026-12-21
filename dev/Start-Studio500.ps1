<#
.SYNOPSIS
  Start Studio 500 from this clone (Windows PowerShell 5.1 or PowerShell 7).

.DESCRIPTION
  Starts the Launcher (the Studio 500 start window) from the Release build. If the Launcher is not there it falls
  back to Logic. If the build output is missing it builds that app first. Run setup.ps1 once before this.

.PARAMETER App
  Launcher (default), Logic, Emulator, Server or View.
.PARAMETER NoBuild
  Do not build when the output is missing; just report it.

.EXAMPLE
  .\Start-Studio500.ps1
.EXAMPLE
  .\Start-Studio500.ps1 -App Logic
.EXAMPLE
  .\Start-Studio500.ps1 -App View
#>
param(
    [ValidateSet('Launcher', 'Logic', 'Emulator', 'Server', 'View')]
    [string]$App = 'Launcher',
    [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)

$apps = @{
    Launcher = @{ Project = 'src\Studio500.Launcher\Studio500.Launcher.csproj'; Out = 'src\Studio500.Launcher\bin\Release\net10.0'; Name = 'Studio500.Launcher' }
    Logic    = @{ Project = 'src\Studio500.Desktop\Studio500.Desktop.csproj'; Out = 'src\Studio500.Desktop\bin\Release\net10.0'; Name = 'Studio500.Desktop' }
    Emulator = @{ Project = 'emulator\src\Studio500Emulator.Ui\Studio500Emulator.Ui.csproj'; Out = 'emulator\src\Studio500Emulator.Ui\bin\Release\net10.0'; Name = 'Studio500Emulator.Ui' }
    Server   = @{ Project = 'src\Studio500.Server.Tray\Studio500.Server.Tray.csproj'; Out = 'src\Studio500.Server.Tray\bin\Release\net10.0'; Name = 'Studio500.Server.Tray' }
    View     = @{ Project = 'view\src\Studio500.View\Studio500.View.csproj'; Out = 'view\src\Studio500.View\bin\Release\net10.0'; Name = 'Studio500.View' }
}

function Find-Dotnet {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    foreach ($c in @((Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'), (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'))) {
        if (Test-Path -LiteralPath $c) { return $c }
    }
    return $null
}

function Stop-WithHelp([string]$text) {
    Write-Host $text -ForegroundColor Red
    Write-Host "Run setup first:  setup.cmd   (or: powershell -ExecutionPolicy Bypass -File .\setup.ps1)" -ForegroundColor Yellow
    exit 1
}

$dotnet = Find-Dotnet
if (-not $dotnet) { Stop-WithHelp "The .NET 10 SDK or runtime was not found." }

$order = @($App)
if ($App -eq 'Launcher') { $order += 'Logic' }

foreach ($name in $order) {
    $a = $apps[$name]
    $outDir = Join-Path $RepoRoot $a.Out
    $dll = Join-Path $outDir ($a.Name + '.dll')
    if (-not (Test-Path -LiteralPath $dll)) {
        if ($NoBuild) { Write-Host "$name is not built: $dll" -ForegroundColor Yellow; continue }
        $proj = Join-Path $RepoRoot $a.Project
        if (-not (Test-Path -LiteralPath $proj)) { Write-Host "$name project not found: $proj" -ForegroundColor Yellow; continue }
        Write-Host "$name is not built yet. Building it (Release)..."
        & $dotnet build $proj -c Release -nologo -v minimal
        if ($LASTEXITCODE -ne 0) { Stop-WithHelp "Building $name failed (exit $LASTEXITCODE)." }
    }
    if (-not (Test-Path -LiteralPath $dll)) { continue }
    $exe = Join-Path $outDir ($a.Name + '.exe')
    if (Test-Path -LiteralPath $exe) {
        $p = Start-Process -FilePath $exe -WorkingDirectory $outDir -PassThru
    } else {
        $p = Start-Process -FilePath $dotnet -ArgumentList ('"' + $dll + '"') -WorkingDirectory $outDir -PassThru
    }
    Write-Host "Started Studio 500 $name (pid $($p.Id))."
    exit 0
}
Stop-WithHelp "Could not find or build Studio 500 $App."
