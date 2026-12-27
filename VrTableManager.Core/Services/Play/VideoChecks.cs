using System.Text.Json;

namespace VrTableManager.Services;

/// <summary>
/// Which lobby and loading video folders were found complete, kept on disk by the modified time of their
/// <see cref="LobbyVideo.InfoFile"/>. The table scan then looks at one date per video, instead of reading that file
/// and looking for the frames. Frames deleted by hand aren't noticed until RESCAN; playing a video always checks.
/// </summary>
public static class VideoChecks
{
    static string FilePath => Path.Combine(AppSettings.DataDir, "video-checks.json");

    static readonly Lock Gate = new();
    static Dictionary<string, DateTime>? complete;
    static bool changed;

    /// <summary>True when <paramref name="folder"/> holds a complete video.</summary>
    /// <param name="recheck">Look at the files even when the date is the one saved.</param>
    public static bool HasVideo(string folder, bool recheck)
    {
        DateTime stamp;
        try
        {
            var info = new FileInfo(Path.Combine(folder, LobbyVideo.InfoFile));
            if (!info.Exists)
            {
                return false;
            }

            stamp = info.LastWriteTimeUtc;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        lock (Gate)
        {
            if (!recheck && Load().TryGetValue(folder, out var saved) && saved == stamp)
            {
                return true;
            }
        }

        var found = LobbyVideo.ExistingIn(folder) != null;
        lock (Gate)
        {
            var all = Load();
            if (!found)
            {
                changed |= all.Remove(folder);
            }
            else if (!all.TryGetValue(folder, out var saved) || saved != stamp)
            {
                all[folder] = stamp;
                changed = true;
            }
        }

        return found;
    }

    /// <summary>Saves what changed, for the next start.</summary>
    public static void Save()
    {
        lock (Gate)
        {
            if (!changed)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(AppSettings.DataDir);
                SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(complete));
                changed = false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { /* tried again after the next scan */
            }
        }
    }

    static Dictionary<string, DateTime> Load()
    {
        if (complete != null)
        {
            return complete;
        }

        complete = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (
                File.Exists(FilePath)
                && JsonSerializer.Deserialize<Dictionary<string, DateTime>>(
                    File.ReadAllText(FilePath)
                )
                    is { } saved
            )
            {
                foreach (var (folder, stamp) in saved)
                {
                    complete[folder] = stamp;
                }
            }
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or JsonException)
        { /* the videos are looked at again */
        }
        return complete;
    }
}
