[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string] $GameDirectory = (Get-Location).Path,
    [Parameter(Position = 1)]
    [int] $WaitForProcessId
)

$ErrorActionPreference = 'Stop'
$BepInExUrl = 'https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip'
$BepInExSha256 = '5b63d7d0e92a2448ccd13b738ff95ff1cc1026c6d718555d4df8e6c824953ac4'
$LoaderReleaseUrl = 'https://raw.githubusercontent.com/NyxefTheRealOne/Geareo_Modding/main/GeareoModLoader/bin/GeareoModLoader.dll'
$LoaderSha256 = 'f04c3272fbb77065f1972ff5700d2030a4db8657f18776580d92336b098bc60b'

$GameDirectory = [IO.Path]::GetFullPath($GameDirectory)
$GameExecutable = Join-Path $GameDirectory 'geareo.exe'
if (!(Test-Path -LiteralPath $GameExecutable -PathType Leaf) -or
    !(Test-Path -LiteralPath (Join-Path $GameDirectory 'geareo_Data') -PathType Container)) {
    throw 'Run this script from the Geareo folder, or pass its path as the first argument.'
}

if ($WaitForProcessId) {
    $updating = Get-Process -Id $WaitForProcessId -ErrorAction SilentlyContinue
    if ($updating) {
        $updating | Wait-Process -Timeout 60 -ErrorAction SilentlyContinue
        if (Get-Process -Id $WaitForProcessId -ErrorAction SilentlyContinue) {
            throw 'Geareo is still running. Close it and run setup again.'
        }
    }
}
if (Get-Process -Name geareo -ErrorAction SilentlyContinue) {
    throw 'Close Geareo before running setup.'
}

$PluginDirectory = Join-Path $GameDirectory 'BepInEx/plugins/GeareoModLoader'
$LoaderPath = Join-Path $PluginDirectory 'GeareoModLoader.dll'
$NeedsBepInEx = !(Test-Path -LiteralPath (Join-Path $GameDirectory 'BepInEx/core/BepInEx.Unity.IL2CPP.dll') -PathType Leaf)
$staging = Join-Path ([IO.Path]::GetTempPath()) ('GeareoSetup-' + [guid]::NewGuid().ToString('N'))
$created = [Collections.Generic.List[string]]::new()
New-Item -ItemType Directory -Path $staging | Out-Null

try {
    if ($NeedsBepInEx) {
        $archive = Join-Path $staging 'bepinex.zip'
        $extracted = Join-Path $staging 'bepinex'
        Invoke-WebRequest -Uri $BepInExUrl -OutFile $archive
        $actual = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actual -ne $BepInExSha256) {
            throw 'BepInEx archive SHA-256 verification failed.'
        }
        Expand-Archive -LiteralPath $archive -DestinationPath $extracted
        $files = Get-ChildItem -LiteralPath $extracted -File -Recurse
        foreach ($file in $files) {
            $relative = [IO.Path]::GetRelativePath($extracted, $file.FullName)
            $destination = Join-Path $GameDirectory $relative
            if (Test-Path -LiteralPath $destination) {
                throw "An existing file blocks BepInEx installation: $destination"
            }
        }
        foreach ($file in $files) {
            $relative = [IO.Path]::GetRelativePath($extracted, $file.FullName)
            $destination = Join-Path $GameDirectory $relative
            $parent = Split-Path -Parent $destination
            New-Item -ItemType Directory -Force -Path $parent | Out-Null
            Copy-Item -LiteralPath $file.FullName -Destination $destination
            $created.Add($destination)
        }
    }

    New-Item -ItemType Directory -Force -Path $PluginDirectory | Out-Null
    $newLoader = Join-Path $staging 'GeareoModLoader.dll'
    Invoke-WebRequest -Uri $LoaderReleaseUrl -OutFile $newLoader
    $actual = (Get-FileHash -LiteralPath $newLoader -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $LoaderSha256) {
        throw 'Loader DLL SHA-256 verification failed.'
    }
    $temporary = $LoaderPath + '.tmp'
    Copy-Item -LiteralPath $newLoader -Destination $temporary -Force
    if (Test-Path -LiteralPath $LoaderPath) {
        [IO.File]::Replace($temporary, $LoaderPath, $null)
    } else {
        Move-Item -LiteralPath $temporary -Destination $LoaderPath
        $created.Add($LoaderPath)
    }
    Write-Host 'Geareo Mod Loader installed. Start Geareo and select Mods.'
} catch {
    foreach ($path in $created) {
        Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
    }
    throw
} finally {
    Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
}
