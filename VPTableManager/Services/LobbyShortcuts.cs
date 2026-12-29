namespace VPTableManager.Services;

/// <summary>Desktop shortcuts that start the lobby (<see cref="LobbyCommand"/>) without the manager's window.</summary>
public static class LobbyShortcuts
{
    static readonly (string Name, string Mode)[] Shortcuts =
    [
        ("cabinet", "--cabinet"),
        ("VR", "--vr"),
    ];

    /// <summary>
    /// Points this folder's shortcuts from before the rename at the app's new exe. They'd work as they are, through
    /// VrTableManager.exe, but this way they don't go through it. Never throws.
    /// </summary>
    public static void Repoint()
    {
        try
        {
            if (
                Environment.ProcessPath is not { } exe
                || !OperatingSystem.IsWindows()
                || Type.GetTypeFromProgID("WScript.Shell") is not { } shellType
            )
            {
                return;
            }

            var old = Path.Combine(
                Path.GetDirectoryName(exe)!,
                LegacyNames.Old("VPTableManager.exe")
            );
            dynamic shell = Activator.CreateInstance(shellType)!;
            foreach (var (name, _) in Shortcuts)
            {
                var path = PathFor(name);
                if (!File.Exists(path))
                {
                    continue;
                }

                dynamic link = shell.CreateShortcut(path);
                if (string.Equals((string)link.TargetPath, old, StringComparison.OrdinalIgnoreCase))
                {
                    link.TargetPath = exe;
                    link.Save();
                }
            }
        }
        catch (Exception)
        {
            // The old target still works.
        }
    }

    static string PathFor(string name) =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            $"Pinball Lobby ({name}).lnk"
        );

    public static void Create()
    {
        var exe =
            Environment.ProcessPath
            ?? throw new InvalidOperationException("This app's own path isn't known.");
        var shellType =
            (OperatingSystem.IsWindows() ? Type.GetTypeFromProgID("WScript.Shell") : null)
            ?? throw new PlatformNotSupportedException("Windows Script Host isn't available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        foreach (var (name, mode) in Shortcuts)
        {
            dynamic link = shell.CreateShortcut(PathFor(name));
            link.TargetPath = exe;
            link.Arguments = $"{LobbyCommand.Flag} {mode}";
            link.WorkingDirectory = Path.GetDirectoryName(exe);
            link.Save();
        }
    }
}
