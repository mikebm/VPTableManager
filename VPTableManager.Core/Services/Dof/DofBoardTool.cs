using System.Text.Json;
using System.Text.RegularExpressions;

namespace VPTableManager.Services;

/// <summary>A board's settings tool as its latest GitHub release has it.</summary>
public sealed record DofToolRelease(string Version, string File, string Url, long Size);

/// <summary>Getting the latest settings tool for a board from its maker's GitHub releases.</summary>
public static class DofBoardTool
{
    /// <summary>Where downloaded tools are kept.</summary>
    public static string Folder => Path.Combine(AppSettings.LocalDataDir, "board-tools");

    /// <summary>The Windows program in a "latest release" answer; null when it has none.</summary>
    public static DofToolRelease? Parse(string json)
    {
        using var release = JsonDocument.Parse(json);
        var version = release.RootElement.GetProperty("tag_name").GetString() ?? "";
        foreach (var asset in release.RootElement.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            if (Regex.IsMatch(name, @"^pinone-config-tool[\w.\-]*\.exe$"))
            {
                return new(
                    version,
                    name,
                    asset.GetProperty("browser_download_url").GetString()!,
                    asset.GetProperty("size").GetInt64()
                );
            }
        }

        return null;
    }

    static string BoardFolder(DofBoard board) =>
        Path.Combine(Folder, board.ToolRepo!.Replace('/', '-'));

    /// <summary>The newest copy already downloaded for this board, or null.</summary>
    public static string? Installed(DofBoard board, string? folder = null)
    {
        if (board.ToolRepo == null)
        {
            return null;
        }

        var dir = folder ?? BoardFolder(board);
        return Directory.Exists(dir)
            ? Directory
                .EnumerateFiles(dir, "*.exe", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault()
            : null;
    }

    /// <summary>Downloads the latest release's tool, unless it's already here. Returns where it is.</summary>
    public static async Task<string> DownloadAsync(
        DofBoard board,
        IProgress<double>? progress,
        CancellationToken ct
    )
    {
        var repo = board.ToolRepo ?? throw new InvalidOperationException("No tool to download.");
        var json = await GitHubApi.GetStringAsync(
            $"https://api.github.com/repos/{repo}/releases/latest",
            ct
        );
        var release =
            Parse(json)
            ?? throw new InvalidOperationException("The latest release has no Windows program.");

        var target = Path.Combine(
            BoardFolder(board),
            Path.GetFileName(release.Version),
            Path.GetFileName(release.File)
        );
        if (File.Exists(target))
        {
            return target;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var partial = target + ".part";
        await Http.DownloadFileAsync(release.Url, partial, progress, ct);
        if (new FileInfo(partial).Length != release.Size)
        {
            File.Delete(partial);
            throw new InvalidDataException("The download was cut short. Try again.");
        }

        File.Move(partial, target, true);
        return target;
    }
}
