param([switch]$SelfContained)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot; $content=Join-Path $root 'obj/package-content'; $dist=Join-Path $root 'dist'
$project=Join-Path $root 'src/W7NS.App/W7NS.App.csproj'; $startupProject=Join-Path $root 'src/W7NS.Startup/W7NS.Startup.csproj'; $manifest=Join-Path $root 'src/W7NS.Package/AppxManifest.xml'; $assets=Join-Path $root 'src/W7NS.Package/Assets'
$makeappx='C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\makeappx.exe'; $signtool='C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe'
$resolvedRoot = [System.IO.Path]::GetFullPath($root).TrimEnd('\') + '\'
$resolvedContent = [System.IO.Path]::GetFullPath($content)
if (-not $resolvedContent.StartsWith((Join-Path $resolvedRoot 'obj\'), [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to clean staging outside the W7NS obj directory: $resolvedContent"
}
if (Test-Path -LiteralPath $resolvedContent) { Remove-Item -LiteralPath $resolvedContent -Recurse -Force }
New-Item -ItemType Directory -Force -Path $content,$dist | Out-Null
$sc=([string]$SelfContained).ToLowerInvariant(); & dotnet publish $project -c Release -r win-x64 --self-contained $sc -o $content
if($LASTEXITCODE -ne 0){throw 'dotnet publish failed'}
$startupOutput=Join-Path $root 'obj/startup-publish'; if(Test-Path -LiteralPath $startupOutput){Remove-Item -LiteralPath $startupOutput -Recurse -Force}
& dotnet publish $startupProject -c Release -r win-x64 --self-contained $sc -o $startupOutput
if($LASTEXITCODE -ne 0){throw 'startup helper publish failed'}
Copy-Item (Join-Path $startupOutput 'W7NS.Startup*') $content -Force
Copy-Item $manifest (Join-Path $content 'AppxManifest.xml') -Force
New-Item -ItemType Directory -Force -Path (Join-Path $content 'Assets') | Out-Null
Copy-Item (Join-Path $assets '*') (Join-Path $content 'Assets') -Recurse -Force
$msix=Join-Path $dist 'W7NS-x64.msix'; & $makeappx pack /d $content /p $msix /o
if($LASTEXITCODE -ne 0){throw 'makeappx failed'}
$cert=Get-ChildItem Cert:\CurrentUser\My | Where-Object FriendlyName -eq 'W7NS Local Development Signing' | Select-Object -First 1
if(-not $cert){$cert=New-SelfSignedCertificate -Type Custom -Subject 'CN=W7NS Local Test' -FriendlyName 'W7NS Local Development Signing' -CertStoreLocation Cert:\CurrentUser\My -KeyUsage DigitalSignature -KeyAlgorithm RSA -KeyLength 2048 -HashAlgorithm SHA256 -NotAfter (Get-Date).AddYears(3) -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3')}
Export-Certificate -Cert $cert -FilePath (Join-Path $dist 'W7NS-LocalTest.cer') -Force | Out-Null
& $signtool sign /fd SHA256 /s My /sha1 $cert.Thumbprint $msix
if($LASTEXITCODE -ne 0){throw 'signtool failed'}
Write-Host "Locally signed test package: $msix"; Write-Host 'This development certificate is not a trusted commercial publisher.'
