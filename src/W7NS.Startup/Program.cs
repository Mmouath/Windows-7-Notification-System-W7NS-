using System.Diagnostics;

var appPath = Path.Combine(AppContext.BaseDirectory, "W7NS.App.exe");
if (!File.Exists(appPath)) return;

Process.Start(new ProcessStartInfo(appPath, "--background")
{
    UseShellExecute = false,
    WorkingDirectory = AppContext.BaseDirectory,
    CreateNoWindow = true
});
