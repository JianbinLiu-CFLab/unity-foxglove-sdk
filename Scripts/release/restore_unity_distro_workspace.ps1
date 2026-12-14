param(
    [Parameter(Mandatory = $true)]
    [string]$Workspace
)

$ErrorActionPreference = 'Stop'

$workspacePath = [IO.Path]::GetFullPath($Workspace)
$projectPath = Join-Path $workspacePath 'Unity2Foxglove'
$stateRoot = Join-Path $projectPath '.u2f-distro-swap'
$legacyRoot = Join-Path $workspacePath 'build'

function Read-StateFile {
    param([IO.FileInfo]$File)
    $state = Get-Content -LiteralPath $File.FullName -Raw | ConvertFrom-Json
    $distro = [string]$state.distro
    if ($distro -notin @('humble', 'lyrical')) {
        throw "Invalid distro swap state in $($File.FullName)."
    }
    $phase = [string]$state.phase
    if ([string]::IsNullOrWhiteSpace($phase)) { $phase = 'legacy' }
    [PSCustomObject]@{ File = $File; Distro = $distro; Phase = $phase; IsLegacy = $File.DirectoryName -eq $legacyRoot }
}

function Move-DirectoryToTarget {
    param([string]$Source, [string]$Target)
    if (-not (Test-Path -LiteralPath $Source -PathType Container)) { return }
    if (Test-Path -LiteralPath $Target) {
        $prior = "$Target-recovery-$([guid]::NewGuid().ToString('N'))"
        Move-Item -LiteralPath $Target -Destination $prior
    }
    Move-Item -LiteralPath $Source -Destination $Target
}

function Restore-State {
    param($Record)
    $distro = $Record.Distro
    if ($Record.IsLegacy) {
        $manifestBackup = Join-Path $legacyRoot "phase195-manifest-$distro.json"
        $lockBackup = Join-Path $legacyRoot "phase195-lock-$distro.json"
    } else {
        $manifestBackup = Join-Path $stateRoot "$distro-manifest.json"
        $lockBackup = Join-Path $stateRoot "$distro-lock.json"
    }
    if (-not (Test-Path -LiteralPath $manifestBackup -PathType Leaf)) {
        throw "Distro swap manifest backup is missing: $manifestBackup"
    }

    $manifest = Join-Path $projectPath 'Packages/manifest.json'
    $lock = Join-Path $projectPath 'Packages/packages-lock.json'
    Copy-Item -LiteralPath $manifestBackup -Destination $manifest -Force
    if (Test-Path -LiteralPath $lockBackup -PathType Leaf) {
        Copy-Item -LiteralPath $lockBackup -Destination $lock -Force
    } else {
        Remove-Item -LiteralPath $lock -Force -ErrorAction SilentlyContinue
    }

    $library = Join-Path $projectPath 'Library'
    $jazzy = Join-Path $projectPath 'Library-jazzy'
    $target = Join-Path $projectPath "Library-$distro"
    $priorJazzy = Get-ChildItem -LiteralPath $projectPath -Directory -Filter 'Library-jazzy-prior-*' |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1

    if ($Record.IsLegacy) {
        if (-not (Test-Path -LiteralPath $library) -and (Test-Path -LiteralPath $jazzy)) {
            Move-Item -LiteralPath $jazzy -Destination $library
        } elseif (-not (Test-Path -LiteralPath $library) -and (Test-Path -LiteralPath $target)) {
            Move-Item -LiteralPath $target -Destination $library
        }
        if ((Test-Path -LiteralPath $library -PathType Container) -and (Test-Path -LiteralPath $target)) {
            Move-DirectoryToTarget -Source $library -Target $target
        }
        if (Test-Path -LiteralPath $jazzy -PathType Container) {
            Move-Item -LiteralPath $jazzy -Destination $library
        }
    } elseif ($Record.Phase -eq 'distro_active') {
        Move-DirectoryToTarget -Source $library -Target $target
        if (Test-Path -LiteralPath $jazzy -PathType Container) {
            Move-Item -LiteralPath $jazzy -Destination $library
        }
    } elseif ($Record.Phase -eq 'library_saved') {
        if (-not (Test-Path -LiteralPath $library) -and (Test-Path -LiteralPath $jazzy)) {
            Move-Item -LiteralPath $jazzy -Destination $library
        } elseif ((Test-Path -LiteralPath $library) -and (Test-Path -LiteralPath $jazzy)) {
            Move-DirectoryToTarget -Source $library -Target $target
            Move-Item -LiteralPath $jazzy -Destination $library
        }
    } elseif ($Record.Phase -eq 'jazzy_saved') {
        if (-not (Test-Path -LiteralPath $library) -and (Test-Path -LiteralPath $jazzy)) {
            Move-Item -LiteralPath $jazzy -Destination $library
        }
    } elseif ($Record.Phase -eq 'prepared') {
        if (-not (Test-Path -LiteralPath $library) -and (Test-Path -LiteralPath $jazzy)) {
            Move-Item -LiteralPath $jazzy -Destination $library
        }
    } else {
        throw "Unknown distro swap phase '$($Record.Phase)' in $($Record.File.FullName)."
    }

    if ($priorJazzy -and -not (Test-Path -LiteralPath $jazzy)) {
        Move-Item -LiteralPath $priorJazzy.FullName -Destination $jazzy
    }
    Remove-Item -LiteralPath $Record.File.FullName -Force
    if (-not $Record.IsLegacy) {
        Remove-Item -LiteralPath $manifestBackup -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $lockBackup -Force -ErrorAction SilentlyContinue
    } else {
        Remove-Item -LiteralPath $manifestBackup -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $lockBackup -Force -ErrorAction SilentlyContinue
    }
}

$records = @()
if (Test-Path -LiteralPath $stateRoot -PathType Container) {
    $records += @(Get-ChildItem -LiteralPath $stateRoot -File -Filter '*.state.json' | ForEach-Object { Read-StateFile $_ })
}
if (Test-Path -LiteralPath $legacyRoot -PathType Container) {
    $records += @(Get-ChildItem -LiteralPath $legacyRoot -File -Filter 'phase195-distro-swap-*.json' | ForEach-Object { Read-StateFile $_ })
}
foreach ($record in $records) { Restore-State $record }

if ((Test-Path -LiteralPath $stateRoot -PathType Container) -and -not (Get-ChildItem -LiteralPath $stateRoot -Force)) {
    Remove-Item -LiteralPath $stateRoot -Force
}
