$ErrorActionPreference = 'Stop'
$logPath = Join-Path $PSScriptRoot '..\dist\Trust-Certificate.log'
Start-Transcript -Path $logPath -Force | Out-Null
try {
  $certPath = Join-Path $PSScriptRoot '..\dist\W7NS-LocalTest.cer'
  $expectedThumbprint = 'B9DDCA739D40990728AD21E7DC13DF1C6B85D753'
  $cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($certPath)
  if ($cert.Thumbprint -ne $expectedThumbprint) { throw 'W7NS test certificate thumbprint did not match the approved signer.' }
  & certutil.exe -addstore TrustedPeople $certPath
  if ($LASTEXITCODE -ne 0) { throw "certutil failed with exit code $LASTEXITCODE" }
  & certutil.exe -store TrustedPeople $expectedThumbprint
  if ($LASTEXITCODE -ne 0) { throw 'Could not verify the W7NS certificate in LocalMachine TrustedPeople.' }
  'MACHINE TRUST INSTALLED' | Set-Content -LiteralPath (Join-Path $PSScriptRoot '..\dist\Trust-Certificate.result')
} catch {
  $_ | Out-String | Add-Content -LiteralPath $logPath
  exit 1
} finally {
  Stop-Transcript | Out-Null
}
