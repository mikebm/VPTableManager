using System.Diagnostics;
using System.Runtime.InteropServices;
using LegacyLauncher;

// VrTableManager.exe, under the name the app had before. Shortcuts, taskbar pins, front ends such as PinUP Popper,
// scripts and the old version's updater all start it, so it starts VPTableManager.exe, waits, and passes on its
// exit code.
var appDir = AppContext.BaseDirectory;
var start = new ProcessStartInfo(Path.Combine(appDir, Forward.Target)) { UseShellExecute = false };
foreach (var arg in Forward.Arguments(args, appDir))
{
    start.ArgumentList.Add(arg);
}

try
{
    using var app = Process.Start(start)!;
    Native.AllowSetForegroundWindow(app.Id); // so its window can come to the front
    app.WaitForExit();
    return app.ExitCode;
}
catch (System.ComponentModel.Win32Exception e)
{
    Native.MessageBoxW(
        0,
        $"Couldn't start {Forward.Target}: {e.Message}\n\nUnzip the release again.",
        "VP Table Manager",
        0x10 // MB_ICONERROR
    );
    return 1;
}

static class Native
{
    [DllImport("user32.dll")]
    public static extern bool AllowSetForegroundWindow(int processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int MessageBoxW(nint window, string text, string caption, uint type);
}
