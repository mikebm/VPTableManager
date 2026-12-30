using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VPTableManager.Services;

/// <summary>
/// vpmu-patcher (github.com/stenou/vpmu-patcher, MIT) makes a copy of a table that runs with VPMU. The app downloads it
/// the first time a table is converted, and keeps it in its data folder.
/// </summary>
public static partial class VpmuPatcher
{
    const string LatestApi = "https://api.github.com/repos/stenou/vpmu-patcher/releases/latest";
    const string Asset = "vpmu-patcher-windows-x64.zip";
    const string Exe = "vpmu-patcher.exe";

    /// <summary>A table with no ROM that the patcher has a map for: which part is which switch and lamp.</summary>
    /// <param name="Set">The ROM set the map was made with.</param>
    /// <param name="MadeFor">The table and version the map was made for.</param>
    /// <param name="Words">What the script has to contain, as the patcher looks for it.</param>
    /// <param name="Without">What it must not contain.</param>
    sealed record Map(string Set, string MadeFor, string[] Words, params string[] Without);

    /// <summary>The maps in vpmu-patcher 0.2.12.</summary>
    static readonly Map[] Maps =
    [
        new("dpool_116", "JP's Deadpool 6.10 by JPSalas", ["JP's Deadpool", "jpsdeadpool"], "pupflasher3"),
        new("ff_105", "Foo Fighters 7.0.0 by JPSalas", ["JP's Foo Fighters", "jpsalas", "Const myVersion = \"7."]),
        new("godzilla_116", "Nightmare Before Christmas 1.02", ["NIGHTMARE BEFORE CHRISTMAS 2024", "nightmarebc"]),
        new("godzilla_116h", "Godzilla Limited Edition 2.6 by marty02", ["SEGA.VBS", "mMagnaSave2", "magnettimer002"]),
        new("jw_102", "John Wick 3.0 by JPSalas & marty", ["JOHN WICK Script JPSalas & marty"]),
        new("jpark_116h", "Jurassic Park Pro Le 4.02 by JPSalas & marty", ["Jurassic Park Le Script JPSalas & marty"]),
        new("swars_131h", "Star Wars LE 0.8 VR TFC MOD by TreeFarmerCharlie", ["TreeFarmerCharlie", "BigTieInit"]),
        new("bksor_119h", "Black Knight: Sword of Rage LE by Vinch52 & Meakin68", ["Meakin68", "cGameName = \"bksor\""]),
    ];

    /// <summary>A Williams ROM's name, and the set of the remake that takes its place.</summary>
    static readonly (string Prefix, string Set)[] Remakes =
    [
        ("afm_", "afmr_100"),
        ("cc_", "ccr_115"),
        ("mm_", "mmr_300"),
        ("mb_", "mbr_103"),
        ("fh_", "fh2_11"),
    ];

    /// <summary>The set the patcher would convert a table with this script to; null when it can't convert it.</summary>
    public static string? SetFor(string script)
    {
        if (LoadsWpc().IsMatch(script))
        {
            // A script with these subs of its own would load PinMAME again: the patcher refuses it.
            return OwnLoader().IsMatch(script) || RomDetector.FromScript(script) is not { } rom
                ? null
                : Remakes
                    .FirstOrDefault(r => rom.StartsWith(r.Prefix, StringComparison.OrdinalIgnoreCase))
                    .Set;
        }
        bool Has(string word) => script.Contains(word, StringComparison.OrdinalIgnoreCase);
        return Maps.FirstOrDefault(m => m.Words.All(Has) && !m.Without.Any(Has))?.Set;
    }

    [GeneratedRegex(@"^[^'\r\n]*\bLoadVPM(ALT)?\s*\(?\s*""[^""]*""\s*,\s*""WPC\.VBS""", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex LoadsWpc();

    [GeneratedRegex(@"^\s*(Private\s+|Public\s+)?Sub\s+(LoadVPMALT|LoadController)\b", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex OwnLoader();

    /// <summary>
    /// The table the map for this set was made for. Null for a remake of a Williams machine: that needs no map, and the
    /// table is converted before its ROM set is there.
    /// </summary>
    public static string? MadeFor(string set) => Maps.FirstOrDefault(m => m.Set == set)?.MadeFor;

    public sealed record Release(string Version, string Url, string Sha256);

    public static Release? ParseLatest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            if (
                a.GetProperty("name").GetString() == Asset
                && a.TryGetProperty("digest", out var d)
                && d.GetString() is { } digest
                && digest.StartsWith("sha256:", StringComparison.Ordinal)
            )
            {
                return new(
                    doc.RootElement.GetProperty("tag_name").GetString()!.TrimStart('v'),
                    a.GetProperty("browser_download_url").GetString()!,
                    digest["sha256:".Length..]
                );
            }
        }
        return null;
    }

    static string Root => Path.Combine(AppSettings.DataDir, "vpmu-patcher");

    static string? ExeIn(string dir) =>
        Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, Exe, SearchOption.AllDirectories).FirstOrDefault()
            : null;

    /// <summary>One conversion at a time: a new version replaces the patcher, which can't be running then.</summary>
    static readonly SemaphoreSlim OneAtATime = new(1);
    static volatile Process? _running;

    /// <summary>The app is closing: stops the patcher, which wouldn't end with it.</summary>
    public static void Stop() => VpmuRoms.Stop(_running);

    /// <summary>The newest patcher, downloaded if it isn't here. Without a connection, the one that is.</summary>
    static async Task<string> GetExeAsync(Action<string> status, CancellationToken ct)
    {
        Release latest;
        try
        {
            latest =
                ParseLatest(await GitHubApi.GetStringAsync(LatestApi, ct))
                ?? throw new InvalidDataException("vpmu-patcher's latest release has no Windows download.");
        }
        catch (Exception e) when (e is HttpRequestException or InvalidDataException && ExeIn(Root) != null)
        {
            return ExeIn(Root)!;
        }
        var dir = Path.Combine(Root, TableInstaller.SafeName(latest.Version));
        if (ExeIn(dir) is { } have)
        {
            return have;
        }

        status($"Downloading vpmu-patcher {latest.Version}…");
        var temp = Path.Combine(Path.GetTempPath(), "vptm-patcher-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(temp);
        try
        {
            var zip = Path.Combine(temp, Asset);
            await Http.DownloadFileAsync(latest.Url, zip, null, ct);
            await using (var f = File.OpenRead(zip))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(f, ct));
                if (!actual.Equals(latest.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        "The vpmu-patcher download doesn't match its checksum, so it wasn't used. Try again."
                    );
                }
            }
            // Unpacked beside its place, then moved: a cut-off unpack is never taken for a whole one.
            var unpacked = Root + ".new";
            TryDelete(unpacked);
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, unpacked), ct);
            if (ExeIn(unpacked) == null)
            {
                TryDelete(unpacked);
                throw new InvalidDataException($"The vpmu-patcher download has no {Exe}.");
            }
            TryDelete(Root); // an older version
            Directory.CreateDirectory(Root);
            Directory.Move(unpacked, dir);
        }
        finally
        {
            TryDelete(temp);
        }
        return ExeIn(dir)!;
    }

    /// <summary>The files VPX finds by the table's name, which the copy takes with it.</summary>
    static readonly string[] Companions = [".directb2s", ".ini", ".nix", ".pov", ".vbs"];

    /// <summary>
    /// Makes the converted copy in <paramref name="folder"/>, from a copy of the table: the table itself is only read.
    /// Returns the new .vpx, and what the patcher found that doesn't match.
    /// </summary>
    /// <param name="setFile">The ROM set, which a table with a map is matched to. A remake needs none here.</param>
    public static async Task<(string File, List<string> Warnings)> ConvertAsync(
        string vpx,
        string folder,
        string set,
        string? setFile,
        Action<string> status,
        CancellationToken ct
    )
    {
        await OneAtATime.WaitAsync(ct);
        try
        {
            return await ConvertOneAsync(vpx, folder, set, setFile, status, ct);
        }
        finally
        {
            _running = null;
            OneAtATime.Release();
        }
    }

    static async Task<(string File, List<string> Warnings)> ConvertOneAsync(
        string vpx,
        string folder,
        string set,
        string? setFile,
        Action<string> status,
        CancellationToken ct
    )
    {
        var exe = await GetExeAsync(status, ct);
        status("Converting the table…");
        var from = Path.Combine(folder, "from");
        var to = Path.Combine(folder, "to");
        Directory.CreateDirectory(from);
        Directory.CreateDirectory(to);
        var name = Path.GetFileNameWithoutExtension(vpx);
        var source = Path.Combine(from, name + ".vpx");
        await Task.Run(
            () =>
            {
                // From before the VR patch or the PINemHi panel: the app adds those to the new table itself.
                File.Copy(VpuRemix.PatchSource(vpx), source);
                TableInstaller.Writable(source); // else the copy can't be deleted
                foreach (var ext in Companions)
                {
                    var beside = Path.ChangeExtension(vpx, ext);
                    if (File.Exists(beside))
                    {
                        File.Copy(beside, Path.Combine(from, name + ext));
                        TableInstaller.Writable(Path.Combine(from, name + ext));
                    }
                }
            },
            ct
        );

        var output = Path.Combine(to, name + " (VPMU).vpx");
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = folder,
        };
        foreach (var arg in (string[])[source, "--output", output, "--set", set])
        {
            psi.ArgumentList.Add(arg);
        }
        if (setFile != null)
        {
            psi.ArgumentList.Add("--rom");
            psi.ArgumentList.Add(setFile);
        }
        using var process =
            Process.Start(psi) ?? throw new InvalidOperationException("vpmu-patcher didn't start.");
        _running = process;
        process.StandardInput.Close();
        var said = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        var warnings = Warnings(await said);
        var error = (await errors).Trim();
        if (process.ExitCode != 0 || !File.Exists(output))
        {
            throw new InvalidOperationException(
                "vpmu-patcher couldn't convert this table."
                    + (error == "" ? "" : " It says: " + error.Replace("error: ", ""))
            );
        }
        return (output, warnings);
    }

    /// <summary>
    /// The patcher's warnings, "  ! the table has no object named …": signs that the table or the ROM set is another
    /// version than the map was made for. Where to put the ROM set isn't one: the app does that.
    /// </summary>
    public static List<string> Warnings(string said) =>
        [
            .. said.Split('\n', StringSplitOptions.TrimEntries)
                .Where(l => l.StartsWith("! ", StringComparison.Ordinal))
                .Select(l => l[2..])
                .Where(l => !l.StartsWith("to play, VPMU needs", StringComparison.Ordinal)),
        ];

    public static void TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
