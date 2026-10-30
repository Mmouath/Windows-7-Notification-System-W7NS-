# Build notes

Environment audit (2026-10-30): Windows 11 Pro 25H2, build 26200.9711 (Windows CurrentVersion registry `ProductName` says Windows 10 Pro); Visual Studio Community 2022 17.14.37827.9 and Community 2026 18.10.12217.157; .NET SDKs 8.0.427 and 9.0.320; Windows SDK 10.0.26100.0; Git 2.56.0.windows.2. .NET 10 SDK is absent. `makeappx.exe` and `signtool.exe` are present. Visual Studio packaging workload was not verified. `Get-CimInstance Win32_OperatingSystem` was blocked, so build/version came from the Windows CurrentVersion registry key.

.NET 9 is a prototype target only. Microsoft's support policy lists .NET 9 support through November 10, 2026. Move to .NET 10 LTS before long-term use; no SDK installation or system upgrade was performed.

To build and install the MSIX: run `scripts/Build.ps1`, run `scripts/Trust-Certificate-Admin.ps1` as administrator to place the pinned public signer in Local Machine > Trusted People, then run `dist/Install.ps1` as the current user. Remove the app with `dist/Uninstall.ps1`; remove its test certificate with `scripts/Remove-Certificate-Admin.ps1` as administrator.

The listener capability and user permission are both required. Permission can be revoked. Current listener implementation uses a foreground change event only; background task registration is not implemented.
