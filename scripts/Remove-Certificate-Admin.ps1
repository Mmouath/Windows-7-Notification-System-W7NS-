$ErrorActionPreference='Stop'
$thumb='B9DDCA739D40990728AD21E7DC13DF1C6B85D753'
if(-not([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Run this script as administrator.'}
& certutil.exe -delstore TrustedPeople $thumb
if($LASTEXITCODE -ne 0){throw 'Could not remove the W7NS development certificate from LocalMachine TrustedPeople.'}
