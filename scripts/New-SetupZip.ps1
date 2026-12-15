[CmdletBinding()]
param(
    [string] $OutputPath = (Join-Path (Get-Location).Path 'GeareoModLoader-Setup.zip')
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$files = @(
    (Join-Path $PSScriptRoot 'Install.cmd')
    (Join-Path $PSScriptRoot 'GeareoModLoader-Setup.ps1')
    (Join-Path $root 'GeareoModLoader\bin\GeareoModLoader.dll')
    (Join-Path $root 'LICENSE')
)
Compress-Archive -LiteralPath $files -DestinationPath $OutputPath -Force
Write-Host "Created $OutputPath"
