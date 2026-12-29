namespace VPTableManager.Services;

/// <summary>
/// The names used when the app was called VR Table Manager, and the move to the new ones. An old name is its new
/// name with the old words in it (<see cref="Old"/>). Files and folders are renamed when they're first needed
/// (<see cref="Adopt"/>); text written inside tables is left as it is, and both forms are read.
/// </summary>
public static class LegacyNames
{
    static readonly (string New, string Old)[] Words =
    [
        ("VPTableManager", "VrTableManager"),
        ("VP Table Manager", "VR Table Manager"),
        ("vptm", "vrtm"),
        ("Vptm", "Vrtm"),
        ("VPTM", "VRTM"),
        ("pinball-lobby", "vr-lobby"),
    ];

    /// <summary>What <paramref name="name"/> (a file name, or a piece of text) was called before.</summary>
    public static string Old(string name) =>
        Words.Aggregate(
            name,
            (text, word) => text.Replace(word.New, word.Old, StringComparison.Ordinal)
        );

    /// <summary>
    /// Renames <paramref name="oldPath"/> (a file or folder) to <paramref name="newPath"/> when there's nothing at
    /// the new one yet, and returns the path to use: the old one only when it couldn't be renamed (in use, read
    /// only), so it's tried again next time. Safe from two programs at once. Never throws.
    /// </summary>
    public static string Adopt(string newPath, string oldPath)
    {
        if (Exists(newPath) || !Exists(oldPath))
        {
            return newPath;
        }

        if (!MayRename(oldPath))
        {
            return oldPath;
        }

        try
        {
            if (Directory.Exists(oldPath))
            {
                Directory.Move(oldPath, newPath);
            }
            else
            {
                File.Move(oldPath, newPath);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Exists(newPath) ? newPath : oldPath;
        }

        return newPath;
    }

    /// <summary>
    /// False for a path outside VPTM_RENAME_ONLY_UNDER, which the tests and the release script set to the temp
    /// folder: they run on PCs where VR Table Manager is still in use, and must leave its files alone.
    /// </summary>
    public static bool MayRename(string path) =>
        Environment.GetEnvironmentVariable("VPTM_RENAME_ONLY_UNDER") is not { Length: > 0 } root
        || Path.GetFullPath(path)
            .StartsWith(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))
                    + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase
            );

    /// <summary><see cref="Adopt"/> for <paramref name="name"/> in <paramref name="folder"/>.</summary>
    public static string In(string folder, string name) =>
        Adopt(Path.Combine(folder, name), Path.Combine(folder, Old(name)));

    /// <summary><see cref="Adopt"/> for a file kept beside another one, named after it plus <paramref name="suffix"/>.</summary>
    public static string Beside(string file, string suffix) =>
        Adopt(file + suffix, file + Old(suffix));

    /// <summary><see cref="Old"/> the other way round: a text written before the rename, as it's written now.</summary>
    public static string New(string text) =>
        Words.Aggregate(
            text,
            (result, word) => result.Replace(word.Old, word.New, StringComparison.Ordinal)
        );

    /// <summary>
    /// A path that was saved while <paramref name="oldFolder"/> had that name, as it is now that it's
    /// <paramref name="newFolder"/>. Any other path is returned as it is, and so is one while the old folder is there.
    /// </summary>
    public static string Moved(string path, string oldFolder, string newFolder)
    {
        if (
            !path.StartsWith(
                oldFolder + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase
            )
            || Directory.Exists(oldFolder)
            || !Directory.Exists(newFolder)
        )
        {
            return path;
        }

        return newFolder + path[oldFolder.Length..];
    }

    static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
}
