param()
$ErrorActionPreference='Stop'
$package=Get-AppxPackage -Name 'W7NS.Local.Test' -ErrorAction SilentlyContinue
if($package){Remove-AppxPackage -Package $package.PackageFullName}
Write-Host 'W7NS was removed for the current user. To remove the machine-level development trust certificate, run scripts/Remove-Certificate-Admin.ps1 as administrator.'
