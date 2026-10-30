# W7NS: Windows 7 Notification System

W7NS is a local WPF feasibility prototype for rendering supported Windows Toast notifications in a Windows 7 inspired style.

## Build and run

Prerequisites: Windows x64, .NET SDK 9, Windows SDK 10.0.26100, and NuGet access for the Windows SDK projection reference.

```powershell
dotnet restore .\W7NS.sln
dotnet build .\W7NS.sln -c Release
.\src\W7NS.App\bin\Release\net9.0-windows10.0.26100.0\W7NS.App.exe
```

The device has .NET 8 and 9 SDKs but no .NET 10 SDK. .NET 9 is used only for this prototype so no system upgrade is required. Microsoft lists .NET 9 support through November 10, 2026; move the project to .NET 10 LTS before treating it as a long-term release. The .NET 10 SDK/runtime was not installed.

The x64 MSIX is in `dist/`. Follow `dist/README.txt` to trust its development certificate and install it. The package is framework-dependent, not self-contained.

## Current scope

The feasibility UI has working navigation, Aero/Classic live preview, a local test toast, close button, fade-in/fade-out, duration setting, Always on Top, Arabic/English mixed text, and in-memory history. The listener uses the official `UserNotificationListener` API, asks for permission, tracks toast identities to avoid replaying existing notifications, and extracts app/title/body/time. The app must be installed with package identity and the listener capability before the API can start.

Preferences persistence, tray lifecycle, startup integration, app-specific filters, full multi-monitor placement, full animation options, source-notification removal, and background task registration remain unimplemented.
