<#
.SYNOPSIS
  Studio 500 setup for a clean Windows machine.

.DESCRIPTION
  1. Checks for the .NET 10 SDK. If it is missing, asks before installing it (winget, else the official
     Microsoft dotnet-install.ps1 into %LOCALAPPDATA%\Microsoft\dotnet). -Yes answers yes for you.
  2. Creates the per-user folders:
       %APPDATA%\Studio500                 config (settings.json, plc-access.json, studio500-paths.json)
       %LOCALAPPDATA%\Studio500            data (References, Samples, Emulator)
       %USERPROFILE%\Bartlow\Projects      default Projects folder
  3. Writes a default studio500-paths.json if there is none. It never writes plc-access.json, so PLC writes stay
     off until you add your own PLC addresses (see docs\plc-access.md). hmiExecutable defaults to the View build in
     this clone; a value you already set is kept, and STUDIO500_HMI still wins.
  4. Runs dotnet restore and dotnet build -c Release for src\Studio500.sln, emulator\Studio500Emulator.slnx and
     view\src\Studio500.View.slnx (Studio 500 View).
  5. Validates: SDK version, build output, config file readable. Prints PASS or FAIL for each check.

  Works in Windows PowerShell 5.1 and PowerShell 7. Nothing is installed without your yes.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File .\setup.ps1
.EXAMPLE
  .\setup.ps1 -Yes            # install the .NET 10 SDK without asking, if it is missing
.EXAMPLE
  .\setup.ps1 -ValidateOnly   # only run the checks
.EXAMPLE
  .\setup.ps1 -WhatIf         # show what would be done, change nothing
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [switch]$Yes,
    [switch]$SkipBuild,
    [switch]$ValidateOnly
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$script:Failures = 0

function Write-Step([string]$text) { Write-Host ""; Write-Host "== $text" -ForegroundColor Cyan }
function Write-Pass([string]$text) { Write-Host "  PASS  $text" -ForegroundColor Green }
function Write-Fail([string]$text) { Write-Host "  FAIL  $text" -ForegroundColor Red; $script:Failures++ }
function Write-Info([string]$text) { Write-Host "  $text" }

function Get-ConfigDir {
    $app = [Environment]::GetFolderPath('ApplicationData')
    if ([string]::IsNullOrWhiteSpace($app)) { $app = Join-Path $env:USERPROFILE 'AppData\Roaming' }
    return (Join-Path $app 'Studio500')
}

function Get-DataDir {
    if (-not [string]::IsNullOrWhiteSpace($env:STUDIO500_DATA)) { return $env:STUDIO500_DATA }
    $local = [Environment]::GetFolderPath('LocalApplicationData')
    if ([string]::IsNullOrWhiteSpace($local)) { $local = Join-Path $env:USERPROFILE 'AppData\Local' }
    return (Join-Path $local 'Studio500')
}

function Get-ProjectsDir {
    if (-not [string]::IsNullOrWhiteSpace($env:STUDIO500_PROJECTS_DIR)) { return $env:STUDIO500_PROJECTS_DIR }
    return (Join-Path $env:USERPROFILE 'Bartlow\Projects')
}

function Find-Dotnet {
    $candidates = @()
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { $candidates += $cmd.Source }
    if ($env:DOTNET_ROOT) { $candidates += (Join-Path $env:DOTNET_ROOT 'dotnet.exe') }
    $candidates += (Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe')
    if ($env:ProgramFiles) { $candidates += (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe') }
    foreach ($c in $candidates) {
        if ($c -and (Test-Path -LiteralPath $c)) { return $c }
    }
    return $null
}

function Get-Sdk10Version([string]$dotnet) {
    if (-not $dotnet) { return $null }
    $v = $null
    try {
        $sdks = & $dotnet --list-sdks 2>$null
        foreach ($line in $sdks) {
            if ($line -match '^(10\.\d+\.\d+)') { $v = $Matches[1] }
        }
        return $v
    } catch { return $null }
}

function Confirm-Install([string]$what) {
    if ($Yes) { return $true }
    $answer = Read-Host "$what is not installed. Install it now? [y/N]"
    return ($answer -match '^(y|yes)$')
}

function Install-DotnetSdk {
    $winget = Get-Command winget -ErrorAction SilentlyContinue
    if ($winget) {
        Write-Info "Installing the .NET 10 SDK with winget (Microsoft.DotNet.SDK.10). Windows may ask for admin rights."
        if ($PSCmdlet.ShouldProcess('Microsoft.DotNet.SDK.10', 'winget install')) {
            & $winget.Source install --id Microsoft.DotNet.SDK.10 --exact --accept-source-agreements --accept-package-agreements
            if ($LASTEXITCODE -ne 0) { Write-Info "winget exited with code $LASTEXITCODE; trying dotnet-install.ps1 instead." } else { return }
        } else { return }
    }
    $installDir = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
    $script = Join-Path $env:TEMP 'dotnet-install.ps1'
    Write-Info "Installing the .NET 10 SDK for this user into $installDir with Microsoft's dotnet-install.ps1."
    if ($PSCmdlet.ShouldProcess($installDir, 'dotnet-install.ps1 -Channel 10.0')) {
        [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -UseBasicParsing -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $script
        & $script -Channel 10.0 -InstallDir $installDir
        $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
        if (-not $userPath) { $userPath = '' }
        if (($userPath -split ';') -notcontains $installDir) {
            [Environment]::SetEnvironmentVariable('Path', ($installDir + ';' + $userPath).TrimEnd(';'), 'User')
            Write-Info "Added $installDir to your user PATH (new windows pick it up)."
        }
        $env:Path = $installDir + ';' + $env:Path
        $env:DOTNET_ROOT = $installDir
    }
}

function Get-DefaultPathsJson {
    $o = [ordered]@{
        dataDir             = ''
        referencesDir       = 'References'
        docsDir             = ''
        sampleSlcFile       = 'Samples\sample.SLC'
        slotsSlcFile        = 'Samples\SLOTS.SLC'
        uploadImageDir      = 'Samples\upload-image'
        emulatorTemplateDir = 'Emulator\ml1100-rss-template'
        hmiExecutable       = ''
    }
    return ($o | ConvertTo-Json)
}

function Invoke-Dotnet([string]$dotnet, [string[]]$arguments) {
    Write-Info ("dotnet " + ($arguments -join ' '))
    & $dotnet @arguments
    return $LASTEXITCODE
}

Write-Host "Studio 500 setup ($RepoRoot)"
if (-not (Test-Path -LiteralPath (Join-Path $RepoRoot 'src\Studio500.sln'))) {
    Write-Fail "src\Studio500.sln not found. Run dev\setup.ps1 from the studio-500 clone."
    exit 1
}

$configDir = Get-ConfigDir
$dataDir = Get-DataDir
$projectsDir = Get-ProjectsDir
$pathsFile = if ($env:STUDIO500_PATHS) { $env:STUDIO500_PATHS } else { Join-Path $configDir 'studio500-paths.json' }

# 1. .NET 10 SDK
Write-Step ".NET 10 SDK"
$dotnet = Find-Dotnet
$sdk = Get-Sdk10Version $dotnet
if (-not $sdk -and -not $ValidateOnly) {
    if (Confirm-Install 'The .NET 10 SDK') {
        Install-DotnetSdk
        $dotnet = Find-Dotnet
        $sdk = Get-Sdk10Version $dotnet
    } else {
        Write-Info "Skipped. Install it yourself: winget install --id Microsoft.DotNet.SDK.10 --exact (or https://dotnet.microsoft.com/download/dotnet/10.0), then run setup.ps1 again."
    }
}
if ($sdk) { Write-Pass ".NET SDK $sdk ($dotnet)" } else { Write-Fail ".NET 10 SDK not found" }

# 2. Folders
if (-not $ValidateOnly) {
    Write-Step "Folders"
    foreach ($d in @($configDir, $dataDir, (Join-Path $dataDir 'References'), (Join-Path $dataDir 'Samples'), (Join-Path $dataDir 'Emulator'), $projectsDir)) {
        if (Test-Path -LiteralPath $d) { Write-Info "exists   $d" }
        elseif ($PSCmdlet.ShouldProcess($d, 'Create folder')) { New-Item -ItemType Directory -Force -Path $d | Out-Null; Write-Info "created  $d" }
    }

    # 3. Default config
    Write-Step "Config"
    if (Test-Path -LiteralPath $pathsFile) { Write-Info "kept existing $pathsFile" }
    elseif ($PSCmdlet.ShouldProcess($pathsFile, 'Write default studio500-paths.json')) {
        $parent = Split-Path -Parent $pathsFile
        if (-not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
        [IO.File]::WriteAllText($pathsFile, (Get-DefaultPathsJson) + [Environment]::NewLine, (New-Object Text.UTF8Encoding($false)))
        Write-Info "wrote $pathsFile"
    }
    # View: hmiExecutable defaults to this clone's View build (a value you set is kept; STUDIO500_HMI still wins).
    $viewExe = Join-Path $RepoRoot 'view\src\Studio500.View\bin\Release\net10.0\Studio500.View.exe'
    if (Test-Path -LiteralPath $pathsFile) {
        try {
            $cfg = Get-Content -Raw -LiteralPath $pathsFile | ConvertFrom-Json
            $cur = if ($cfg.PSObject.Properties.Name -contains 'hmiExecutable') { [string]$cfg.hmiExecutable } else { '' }
            if (-not [string]::IsNullOrWhiteSpace($cur)) { Write-Info "hmiExecutable kept: $cur" }
            elseif ($PSCmdlet.ShouldProcess($pathsFile, "Set hmiExecutable to $viewExe")) {
                if ($cfg.PSObject.Properties.Name -contains 'hmiExecutable') { $cfg.hmiExecutable = $viewExe }
                else { $cfg | Add-Member -NotePropertyName hmiExecutable -NotePropertyValue $viewExe }
                [IO.File]::WriteAllText($pathsFile, ($cfg | ConvertTo-Json) + [Environment]::NewLine, (New-Object Text.UTF8Encoding($false)))
                Write-Info "hmiExecutable set to this clone's View build: $viewExe"
            }
        } catch { Write-Info "studio500-paths.json is not valid JSON; hmiExecutable not set ($($_.Exception.Message))" }
    }
    $plcAccess = Join-Path $configDir 'plc-access.json'
    if (Test-Path -LiteralPath $plcAccess) { Write-Info "plc-access.json present (not changed): $plcAccess" }
    else { Write-Info "No plc-access.json: PLC writes are off (the safe default). See docs\plc-access.md to allow your own PLC." }
}

# 4. Restore and build
if (-not $ValidateOnly -and -not $SkipBuild) {
    Write-Step "Restore and build (Release)"
    if (-not $sdk) {
        Write-Fail "Build skipped: no .NET 10 SDK."
    } else {
        foreach ($sln in @('src\Studio500.sln', 'emulator\Studio500Emulator.slnx', 'view\src\Studio500.View.slnx')) {
            $full = Join-Path $RepoRoot $sln
            if ($PSCmdlet.ShouldProcess($sln, 'dotnet restore and build -c Release')) {
                $rc = Invoke-Dotnet $dotnet @('restore', $full)
                if ($rc -ne 0) { Write-Fail "dotnet restore $sln (exit $rc). Check the internet connection (packages come from nuget.org)."; continue }
                $rc = Invoke-Dotnet $dotnet @('build', $full, '-c', 'Release', '--no-restore', '-nologo', '-v', 'minimal')
                if ($rc -ne 0) { Write-Fail "dotnet build $sln (exit $rc)" } else { Write-Pass "built $sln" }
            }
        }
    }
}

# 5. Validate
Write-Step "Validate"
$outputs = @(
    'src\Studio500.Launcher\bin\Release\net10.0\Studio500.Launcher.dll',
    'src\Studio500.Desktop\bin\Release\net10.0\Studio500.Desktop.dll',
    'src\Studio500.Server\bin\Release\net10.0\Studio500.Server.dll',
    'src\Studio500.Ladder.Verify\bin\Release\net10.0\Studio500.Ladder.Verify.dll',
    'emulator\src\Studio500Emulator.Ui\bin\Release\net10.0\Studio500Emulator.Ui.dll',
    'view\src\Studio500.View\bin\Release\net10.0\Studio500.View.dll'
)
foreach ($o in $outputs) {
    if (Test-Path -LiteralPath (Join-Path $RepoRoot $o)) { Write-Pass "build output $o" }
    elseif ($WhatIfPreference) { Write-Info "not built yet (WhatIf): $o" }
    else { Write-Fail "missing build output $o (run setup.ps1 without -SkipBuild)" }
}
if (Test-Path -LiteralPath $pathsFile) {
    try { Get-Content -Raw -LiteralPath $pathsFile | ConvertFrom-Json | Out-Null; Write-Pass "config readable: $pathsFile" }
    catch { Write-Fail "config is not valid JSON: $pathsFile ($($_.Exception.Message))" }
} elseif ($WhatIfPreference) { Write-Info "config not written yet (WhatIf): $pathsFile" }
else { Write-Fail "config missing: $pathsFile (run setup.ps1 without -ValidateOnly)" }
if (Test-Path -LiteralPath $projectsDir) { Write-Pass "Projects folder $projectsDir" }
elseif ($WhatIfPreference) { Write-Info "Projects folder not created yet (WhatIf): $projectsDir" }
else { Write-Fail "Projects folder missing: $projectsDir" }

Write-Host ""
if ($script:Failures -eq 0) {
    Write-Host "Setup PASSED. Start Studio 500 with Start-Studio500.cmd (or .\Start-Studio500.ps1)." -ForegroundColor Green
    exit 0
} else {
    Write-Host "Setup FAILED: $script:Failures check(s) failed. See the FAIL lines above and README.md, Troubleshooting." -ForegroundColor Red
    exit 1
}
