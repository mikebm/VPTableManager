using VrTableManager.Models;

namespace VrTableManager.Services;

public enum OriginalBackupKind
{
    VrPatch,
    Pinemhi,
    Remix,
}

/// <summary>A copy of a table from before it was patched, shown on the Setup tab's Storage panel.</summary>
public sealed record OriginalBackup(
    InstalledTable Table,
    OriginalBackupKind Kind,
    string Path,
    long Bytes
)
{
    public string Name => Table.Manifest.GameName;
    public string SizeText => DiskUsage.Format(Bytes);

    public string Description =>
        Kind switch
        {
            OriginalBackupKind.VrPatch => "Original table, saved before the VR patch.",
            OriginalBackupKind.Pinemhi =>
                "Original table, saved before the PINemHi leaderboard panel was added.",
            _ => "The table a VPU Remix replaced.",
        };

    /// <summary>What can't be done any more once it's deleted.</summary>
    public string Consequence =>
        Kind switch
        {
            OriginalBackupKind.VrPatch =>
                "The table stays patched and the VR patch can't be undone. A VPU Remix may not fit it until the "
                    + "table is installed again.",
            OriginalBackupKind.Pinemhi =>
                "The table keeps the panel. Turning PINemHi off still removes it. A VPU Remix may not fit it until "
                    + "the table is installed again.",
            _ => "The remix stays. Put the original back will no longer be available, and updating "
                + "the remix needs the original table installed again.",
        };
}

public static class OriginalBackups
{
    /// <summary>The copies kept beside installed VPX tables, biggest first.</summary>
    public static List<OriginalBackup> List(AppSettings s)
    {
        var found = new List<OriginalBackup>();
        foreach (var t in TableInstaller.Scan(s).Where(t => t.IsVpx))
        {
            void Add(OriginalBackupKind kind, string? path, long bytes)
            {
                if (path != null && File.Exists(path))
                {
                    found.Add(new(t, kind, path, bytes));
                }
            }

            var fix = VrDmdFix.BackupPath(t.TablePath);
            Add(OriginalBackupKind.VrPatch, fix, DiskUsage.SizeOf(fix));
            var pinemhi = PinemhiTable.BackupPath(t.TablePath);
            Add(OriginalBackupKind.Pinemhi, pinemhi, DiskUsage.SizeOf(pinemhi));
            if (VpuRemix.KeptOriginal(t) is { } kept)
            {
                // The kept table can have copies of its own, which go with it.
                Add(
                    OriginalBackupKind.Remix,
                    kept,
                    DiskUsage.SizeOf(kept)
                        + DiskUsage.SizeOf(VrDmdFix.BackupPath(kept))
                        + DiskUsage.SizeOf(PinemhiTable.BackupPath(kept))
                );
            }
        }
        return [.. found.OrderByDescending(b => b.Bytes)];
    }

    public static void Delete(OriginalBackup backup)
    {
        var table = backup.Table;
        switch (backup.Kind)
        {
            case OriginalBackupKind.VrPatch:
                VrDmdFix.Purge(table.TablePath);
                break;
            case OriginalBackupKind.Pinemhi:
                // The note beside it stays: removing the panel uses it.
                var fix = VrDmdFix.BackupPath(table.TablePath);
                if (
                    File.Exists(fix)
                    && PinemhiTable.HasPanel(fix)
                    && PinemhiTable.HasPanel(table.TablePath)
                )
                {
                    // A VR patch made over the panel kept a copy with the panel in it. The one from before the panel
                    // takes its place, so undoing the patch doesn't bring the panel back.
                    File.Move(backup.Path, fix, overwrite: true);
                }
                else
                {
                    File.Delete(backup.Path);
                }
                break;
            default:
                File.Delete(backup.Path);
                VrDmdFix.Forget(backup.Path);
                PinemhiTable.Forget(backup.Path);
                table.Manifest.RemixOriginal = null;
                TableInstaller.SaveManifest(table);
                break;
        }
    }
}
