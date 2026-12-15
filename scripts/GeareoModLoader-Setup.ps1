[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string] $GameDirectory,
    [Parameter(Position = 1)]
    [int] $WaitForProcessId,
    [switch] $Elevated,
    [switch] $UpdatePackage
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$BepInExUrl = 'https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip'
$BepInExSha256 = '5b63d7d0e92a2448ccd13b738ff95ff1cc1026c6d718555d4df8e6c824953ac4'
$utilityModule = Join-Path $PSHOME 'Modules\Microsoft.PowerShell.Utility\Microsoft.PowerShell.Utility.psd1'
Import-Module -Name $utilityModule

function Test-GeareoFolder([string] $Path) {
    return [IO.File]::Exists((Join-Path $Path 'geareo.exe')) -and
           [IO.Directory]::Exists((Join-Path $Path 'geareo_Data'))
}

function Find-GeareoFolder {
    $steamRoots = @(
        (Get-ItemProperty -LiteralPath 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
        (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam' -ErrorAction SilentlyContinue).InstallPath
        (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Valve\Steam' -ErrorAction SilentlyContinue).InstallPath
        (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Steam')
        (Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Steam')
    ) | Where-Object { [IO.Directory]::Exists($_) } | Select-Object -Unique

    $libraries = foreach ($root in $steamRoots) {
        $root
        $foldersFile = Join-Path $root 'steamapps\libraryfolders.vdf'
        if (Test-Path -LiteralPath $foldersFile -PathType Leaf) {
            $contents = Get-Content -LiteralPath $foldersFile -Raw -Encoding UTF8
            foreach ($entry in [regex]::Matches($contents, '(?m)^\s*"(?:path|\d+)"[ \t]+"((?:[A-Za-z]:|\\)[^"\n]+)"')) {
                $entry.Groups[1].Value.Replace('\\', '\')
            }
        }
    }

    $fallback = $null
    foreach ($library in ($libraries | Select-Object -Unique)) {
        if (![IO.Directory]::Exists($library)) { continue }
        $steamApps = Join-Path $library 'steamapps'
        $common = Join-Path $steamApps 'common'
        $manifest = Join-Path $steamApps 'appmanifest_4411580.acf'
        if (Test-Path -LiteralPath $manifest -PathType Leaf) {
            $contents = Get-Content -LiteralPath $manifest -Raw -Encoding UTF8
            if ($contents -match '(?m)^\s*"installdir"[ \t]+"([^"\\/:]+)"') {
                $candidate = Join-Path $common $Matches[1]
                if (Test-GeareoFolder $candidate) { return $candidate }
            }
        }
        $candidate = Join-Path $common 'Geareo'
        if (!$fallback -and (Test-GeareoFolder $candidate)) { $fallback = $candidate }
    }
    return $fallback
}

function Confirm-Sha256([string] $Path, [string] $Expected, [string] $Name) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Expected) {
        throw "$Name failed its SHA-256 integrity check. Download a fresh copy of the installer."
    }
}

$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$lock = $null
$staging = $null
$temporaryLoader = $null
$created = [Collections.Generic.List[string]]::new()

try {
    if ($GameDirectory) {
        $GameDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($GameDirectory)
    } elseif (Test-GeareoFolder (Get-Location).Path) {
        $GameDirectory = (Get-Location).Path
    } else {
        $GameDirectory = Find-GeareoFolder
    }
    if (!$GameDirectory -or !(Test-GeareoFolder $GameDirectory)) {
        throw 'Geareo could not be found. Install Geareo through Steam, then run Install.cmd again.'
    }
    Write-Host "Found Geareo at $GameDirectory"

    if ($WaitForProcessId) {
        Get-Process -Id $WaitForProcessId -ErrorAction SilentlyContinue |
            Wait-Process -Timeout 60 -ErrorAction SilentlyContinue
        if (Get-Process -Id $WaitForProcessId -ErrorAction SilentlyContinue) {
            throw 'Geareo is still running. Close it and run setup again.'
        }
    }
    if (Get-Process -Name geareo -ErrorAction SilentlyContinue) {
        throw 'Close Geareo, then run Install.cmd again.'
    }

    try {
        $lockPath = Join-Path $GameDirectory '.geareo-mod-loader-setup.lock'
        $lock = [IO.FileStream]::new($lockPath, 'OpenOrCreate', 'ReadWrite', 'None', 1, 'DeleteOnClose')
    } catch [UnauthorizedAccessException] {
        if ($Elevated) { throw }
        Write-Host 'Windows requires administrator approval to write to the game folder.'
        $arguments = '-NoLogo -NoProfile -ExecutionPolicy Bypass -File "{0}" -Elevated -GameDirectory "{1}"' -f $PSCommandPath, $GameDirectory.TrimEnd('\')
        $process = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe') -ArgumentList $arguments -Verb RunAs -Wait -PassThru
        if ($process.ExitCode -ne 0) { exit $process.ExitCode }
        Write-Host 'Geareo Mod Loader installed. Start Geareo and select Mods.'
        exit 0
    }

    $loader = Join-Path $PSScriptRoot 'GeareoModLoader.dll'
    if (!(Test-Path -LiteralPath $loader -PathType Leaf)) {
        throw 'GeareoModLoader.dll is missing. Extract the whole ZIP before running Install.cmd.'
    }

    $core = Join-Path $GameDirectory 'BepInEx\core\BepInEx.Unity.IL2CPP.dll'
    $doorstop = Join-Path $GameDirectory 'winhttp.dll'
    $config = Join-Path $GameDirectory 'doorstop_config.ini'
    if (!(Test-Path -LiteralPath $core -PathType Leaf) -or
        !(Test-Path -LiteralPath $doorstop -PathType Leaf) -or
        !(Test-Path -LiteralPath $config -PathType Leaf)) {
        $staging = Join-Path $tempRoot ('GeareoSetup-' + [guid]::NewGuid().ToString('N'))
        [IO.Directory]::CreateDirectory($staging) | Out-Null
        Write-Host 'Downloading BepInEx...'
        $archive = Join-Path $staging 'bepinex.zip'
        Invoke-WebRequest -UseBasicParsing -Uri $BepInExUrl -OutFile $archive
        Confirm-Sha256 $archive $BepInExSha256 'BepInEx'

        Write-Host 'Installing BepInEx...'
        $extracted = Join-Path $staging 'bepinex'
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::ExtractToDirectory($archive, $extracted)
        $pending = foreach ($file in (Get-ChildItem -LiteralPath $extracted -File -Recurse -Force)) {
            $destination = Join-Path $GameDirectory $file.FullName.Substring($extracted.Length + 1)
            if (Test-Path -LiteralPath $destination) {
                if (!(Test-Path -LiteralPath $destination -PathType Leaf) -or
                    (Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $destination).Hash) {
                    throw "An existing file differs from the required BepInEx file at $destination"
                }
            } else {
                [pscustomobject]@{ Source = $file.FullName; Destination = $destination }
            }
        }
        foreach ($file in $pending) {
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file.Destination)) | Out-Null
            $created.Add($file.Destination)
            [IO.File]::Copy($file.Source, $file.Destination)
        }
    }

    $pluginDirectory = Join-Path $GameDirectory 'BepInEx\plugins\GeareoModLoader'
    [IO.Directory]::CreateDirectory($pluginDirectory) | Out-Null
    $loaderPath = Join-Path $pluginDirectory 'GeareoModLoader.dll'
    $temporaryLoader = Join-Path $pluginDirectory ([guid]::NewGuid().ToString('N') + '.tmp')
    [IO.File]::Copy($loader, $temporaryLoader)
    if ([IO.File]::Exists($loaderPath)) {
        [IO.File]::Replace($temporaryLoader, $loaderPath, [NullString]::Value)
    } else {
        [IO.File]::Move($temporaryLoader, $loaderPath)
    }
    Write-Host 'Geareo Mod Loader installed. Start Geareo and select Mods.'
} catch {
    foreach ($path in $created) {
        Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
    }
    Write-Host "Setup failed. $($_.Exception.Message)" -ForegroundColor Red
    if ($Elevated -or $UpdatePackage) { Read-Host 'Press Enter to close' | Out-Null }
    exit 1
} finally {
    if ($temporaryLoader) { Remove-Item -LiteralPath $temporaryLoader -Force -ErrorAction SilentlyContinue }
    if ($staging -and [IO.Path]::GetDirectoryName($staging) -ieq $tempRoot.TrimEnd('\') -and
        [IO.Path]::GetFileName($staging) -match '^GeareoSetup-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
    }
    if ($lock) { $lock.Dispose() }
    if ($UpdatePackage -and [IO.Path]::GetDirectoryName($PSScriptRoot) -ieq $tempRoot -and
        [IO.Path]::GetFileName($PSScriptRoot) -match '^GeareoUpdate-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $PSScriptRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
