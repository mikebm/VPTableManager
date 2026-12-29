using System.IO.Compression;
using System.Text.RegularExpressions;

namespace VPTableManager.Services;

/// <summary>Installing the zip the DOF Config Tool's Generate Config button gives.</summary>
public static partial class DofConfigZip
{
    /// <summary>Named so a backup folder the player made is never taken for one of these.</summary>
    const string BackupPrefix = "vptm-backup-";

    /// <summary>Added to a backed up file's name, so nothing that looks for .ini files reads it.</summary>
    const string BackupSuffix = ".bak";

    [GeneratedRegex(@"^directoutputconfig(\d*)\.ini$", RegexOptions.IgnoreCase)]
    private static partial Regex ConfigIni();

    /// <summary>The files taken from a zip. Cabinet.xml and GlobalConfig*.xml are never replaced.</summary>
    static bool Wanted(string name) =>
        ConfigIni().IsMatch(name)
        || name.StartsWith("tablemappings.", StringComparison.OrdinalIgnoreCase)
        || name.Equals("DirectOutputShapes.xml", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The config numbers in a zip (directoutputconfig51.ini is 51), or null when it isn't a Config Tool zip or
    /// can't be read, as while the browser is still writing it.
    /// </summary>
    public static IReadOnlyList<int>? Numbers(string zip)
    {
        try
        {
            using var archive = ZipFile.OpenRead(zip);
            var numbers = archive
                .Entries.Select(e => ConfigIni().Match(e.Name))
                .Where(m => m.Success)
                .Select(m => int.TryParse(m.Groups[1].Value, out var n) ? n : 0)
                .Order()
                .ToList();
            return numbers.Count == 0 ? null : numbers;
        }
        catch (Exception e)
            when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// A single directoutputconfig*.ini wrapped in a zip, so it installs like a download. Delete it afterwards.
    /// </summary>
    public static string ZipOf(string ini)
    {
        if (!ConfigIni().IsMatch(Path.GetFileName(ini)))
        {
            throw new InvalidDataException(
                "Pick the zip, or a file named like directoutputconfig11.ini."
            );
        }

        var zip = Path.Combine(Path.GetTempPath(), $"vptm-dof-{Guid.NewGuid():N}.zip");
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        archive.CreateEntryFromFile(ini, Path.GetFileName(ini));
        return zip;
    }

    /// <summary>
    /// Installs the zip into each folder, or none of them. What it replaces, and config files the zip no longer has,
    /// are moved to a backup folder inside each first. Files are taken by name alone, wherever they sit in the zip.
    /// </summary>
    public static IReadOnlyList<string> Install(string zip, params IReadOnlyList<string> folders)
    {
        if (Numbers(zip) == null)
        {
            throw new InvalidDataException(
                "That zip has no directoutputconfig*.ini, so it isn't a DOF Config Tool download."
            );
        }

        using var archive = ZipFile.OpenRead(zip);
        var entries = archive
            .Entries.Where(e => Wanted(e.Name))
            .GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
        var names = entries.Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // One name for every folder's backup, so Undo knows which folders one install changed.
        var id = BackupPrefix + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
        var done = new List<string>();
        try
        {
            foreach (var folder in folders)
            {
                // Noted before it's touched, so a failure part way through this folder is rolled back too.
                done.Add(folder);
                InstallInto(folder, id, entries, names);
            }
        }
        catch
        {
            foreach (var folder in done)
            {
                Restore(folder, Path.Combine(folder, id));
            }

            throw;
        }

        return names.Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    const string AddedList = "added.txt";

    static void InstallInto(
        string folder,
        string id,
        IReadOnlyList<ZipArchiveEntry> entries,
        IReadOnlySet<string> names
    )
    {
        // Everything is unpacked first, so a damaged zip leaves the installed config alone.
        Directory.CreateDirectory(folder);
        var staging = Directory.CreateDirectory(Path.Combine(folder, ".incoming")).FullName;
        try
        {
            foreach (var entry in entries)
            {
                entry.ExtractToFile(Path.Combine(staging, entry.Name), overwrite: true);
            }

            var old = Directory
                .EnumerateFiles(folder)
                .Where(f =>
                    names.Contains(Path.GetFileName(f)) || ConfigIni().IsMatch(Path.GetFileName(f))
                )
                .ToList();
            var backup = Directory.CreateDirectory(Path.Combine(folder, id)).FullName;
            // Empty until the new files are in: a rollback before then has nothing of this install's to delete.
            File.WriteAllText(Path.Combine(backup, AddedList), "");
            foreach (var file in old)
            {
                File.Move(file, Path.Combine(backup, Path.GetFileName(file) + BackupSuffix));
            }

            // What this install added is listed, so Undo can take it away again.
            File.WriteAllLines(Path.Combine(backup, AddedList), names);
            foreach (var name in names)
            {
                File.Move(Path.Combine(staging, name), Path.Combine(folder, name), true);
            }
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }

    static string? LastBackup(string folder) =>
        Directory.Exists(folder)
            ? Directory
                .EnumerateDirectories(folder, BackupPrefix + "*")
                .Concat(Directory.EnumerateDirectories(folder, LegacyNames.Old(BackupPrefix) + "*"))
                .Where(d => File.Exists(Path.Combine(d, AddedList)))
                // By the date and time the name ends in, whichever prefix it has.
                .OrderBy(d => Path.GetFileName(d)[BackupPrefix.Length..], StringComparer.Ordinal)
                .LastOrDefault()
            : null;

    public static bool CanUndo(params IReadOnlyList<string> folders) =>
        folders.Any(f => LastBackup(f) != null);

    /// <summary>
    /// Puts back what the last <see cref="Install"/> replaced, in the folders that install changed.
    /// </summary>
    public static void Undo(params IReadOnlyList<string> folders)
    {
        var backups = folders
            .Select(f => (Folder: f, Backup: LastBackup(f)))
            .Where(b => b.Backup != null)
            .ToList();
        static string Stamp(string backup) => Path.GetFileName(backup)[BackupPrefix.Length..];
        var newest = backups.Select(b => Stamp(b.Backup!)).Max(StringComparer.Ordinal);
        foreach (var (folder, backup) in backups)
        {
            if (Stamp(backup!) == newest)
            {
                Restore(folder, backup!);
            }
        }
    }

    /// <summary>Safe to run again after failing part way: nothing already put back is deleted.</summary>
    static void Restore(string folder, string backup)
    {
        var added = Path.Combine(backup, AddedList);
        if (!File.Exists(added))
        {
            return;
        }

        foreach (var name in File.ReadAllLines(added).Where(n => Wanted(n)))
        {
            File.Delete(Path.Combine(folder, Path.GetFileName(name)));
        }

        File.WriteAllText(added, "");
        foreach (var file in Directory.EnumerateFiles(backup, "*" + BackupSuffix).ToList())
        {
            var name = Path.GetFileName(file)[..^BackupSuffix.Length];
            File.Move(file, Path.Combine(folder, name), true);
        }

        File.Delete(added);
        try
        {
            Directory.Delete(backup, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // an empty folder left behind: without its list it isn't a backup any more
        }
    }

    /// <summary>
    /// Waits for a Config Tool zip saved to <paramref name="downloads"/> after <paramref name="since"/>, whatever
    /// it's called.
    /// </summary>
    public static async Task<string> WaitForDownloadAsync(
        string downloads,
        DateTime since,
        CancellationToken ct,
        TimeSpan? poll = null
    )
    {
        while (true)
        {
            var found = Directory.Exists(downloads)
                ? Directory
                    .EnumerateFiles(downloads, "*.zip")
                    .Where(f => File.GetLastWriteTimeUtc(f) >= since)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault(f => Numbers(f) != null)
                : null;
            if (found != null)
            {
                return found;
            }

            await Task.Delay(poll ?? TimeSpan.FromSeconds(1), ct);
        }
    }
}
