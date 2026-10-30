param()
$ErrorActionPreference='Stop'
$msix=Join-Path $PSScriptRoot 'W7NS-x64.msix'
if(-not(Test-Path $msix)){throw 'Build.ps1 must create W7NS-x64.msix first.'}
Add-AppxPackage -Path $msix
Get-AppxPackage -Name 'W7NS.Local.Test' | Select-Object Name,PackageFullName,Status,InstallLocation
