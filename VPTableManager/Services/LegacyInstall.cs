namespace VPTableManager.Services;

/// <summary>
/// What an update from VR Table Manager leaves in the install folder. The updater copies the new files over the old
/// ones and deletes none, so the old lobby and program files are removed here, by name.
/// </summary>
public static class LegacyInstall
{
    const string OldLobby = "VrLobby";

    static readonly string[] LobbyFiles =
    [
        $@"bin\{OldLobby}.exe",
        $@"{OldLobby}.exe",
        $"{OldLobby}.console.exe",
        $"{OldLobby}.pck",
    ];

    // The exe in bin goes first: while the old lobby runs, Windows won't delete it, and nothing else is touched.
    static readonly string[] LobbyDirs = ["bin", $"data_{OldLobby}_windows_x86_64", "dof"];

    /// <summary>
    /// Removes the old files once the new lobby is in place. Never throws; what's in use goes at a later start.
    /// Returns what it removed.
    /// </summary>
    public static List<string> RemoveOldFiles(string? appDir = null)
    {
        var app = appDir ?? AppContext.BaseDirectory;
        var removed = new List<string>();
        try
        {
            if (LobbyRunner.FindExported(app) == null)
            {
                return removed;
            }

            var lobby = Path.Combine(app, OldLobby);
            foreach (var name in LobbyFiles)
            {
                Delete(Path.Combine(lobby, name));
            }

            foreach (var name in LobbyDirs)
            {
                var dir = Path.Combine(lobby, name);
                if (Directory.Exists(dir))
                {
                    // A link (none of ours were) goes alone, without what it points to.
                    var link = new DirectoryInfo(dir).Attributes.HasFlag(
                        FileAttributes.ReparsePoint
                    );
                    Directory.Delete(dir, recursive: !link);
                    removed.Add(dir);
                }
            }

            if (Directory.Exists(lobby) && !Directory.EnumerateFileSystemEntries(lobby).Any())
            {
                Directory.Delete(lobby);
                removed.Add(lobby);
            }

            // The old exe and its .dll are now the forwarder's (LegacyLauncher), so only these are left over.
            var program = LegacyNames.Old("VPTableManager");
            Delete(Path.Combine(app, program + ".Core.dll"));
            Delete(Path.Combine(app, program + ".Core.pdb"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // In use or read-only (Program Files without admin rights): the next start tries again.
        }

        return removed;

        void Delete(string file)
        {
            if (File.Exists(file))
            {
                File.Delete(file);
                removed.Add(file);
            }
        }
    }
}
