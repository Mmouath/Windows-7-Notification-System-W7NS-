Run `..\scripts\Build.ps1` to publish and create the locally signed x64 MSIX.

For local testing, run `..\scripts\Trust-Certificate-Admin.ps1` as administrator once. It adds only the public W7NS signing certificate to Local Machine > Trusted People and verifies its pinned thumbprint. Then run `Install.ps1` as the current user.

To uninstall, run `Uninstall.ps1` as the current user. To remove the machine-level test trust certificate after uninstalling, run `..\scripts\Remove-Certificate-Admin.ps1` as administrator.

The MSIX uses a local development signature, not a trusted commercial publisher.
