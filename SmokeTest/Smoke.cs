using System.Runtime.CompilerServices;
using VPTableManager.Models;
using VPTableManager.Services;

[assembly: CollectionBehavior(DisableTestParallelization = true)]
[assembly: AssemblyFixture(typeof(SmokeTest.SmokeCleanup))]

namespace SmokeTest;

/// <summary>
/// Shared state for the whole test run: the environment switches, the GitHub cache redirect and the catalog.
/// The tests change static global state, so they never run in parallel.
/// </summary>
public static class Smoke
{
    static readonly List<string> Roots = [];
    static readonly Lazy<IReadOnlyList<VpsGame>> catalog = new(LoadCatalog);

    /// <summary>
    /// Live checks call GitHub's API, which allows 60 unauthenticated calls an hour per address: they run only with
    /// VPTM_LIVE=1, and GitHub being unreachable or rate-limited skips them. The parsing they rely on is checked offline.
    /// </summary>
    public static bool Live { get; } = Environment.GetEnvironmentVariable("VPTM_LIVE") == "1";

    /// <summary>Folder of real tables for the optional checks (VPTM_TEST_TABLES_DIR), or null.</summary>
    public static string? TestTablesRoot { get; } = FindTestTables();

    /// <summary>Why the optional table checks are off, for the skip message.</summary>
    public static string TablesNote { get; private set; } = "";

    public static IReadOnlyList<VpsGame> Games => catalog.Value;

    [ModuleInitializer]
    internal static void Init()
    {
        // First, before anything reads the app's folders: nothing of the player's is renamed, and the run (and the
        // programs tests start) has a data folder of its own. Tests that need another one set it themselves.
        Environment.SetEnvironmentVariable("VPTM_RENAME_ONLY_UNDER", Path.GetTempPath());
        if (Environment.GetEnvironmentVariable("VPTM_DATA_DIR") is null or "")
        {
            var data = NewRoot();
            CopyPlayerFiles(data);
            Environment.SetEnvironmentVariable("VPTM_DATA_DIR", data);
        }

        // Live checks ask GitHub itself, not the answers the app kept (and never write into the app's cache).
        GitHubApi.CacheDir = Path.Combine(
            Path.GetTempPath(),
            "vptm-smoke-github-" + Environment.ProcessId
        );
        GitHubApi.FreshFor = TimeSpan.Zero;
    }

    /// <summary>
    /// The player's settings (where their tables and VPX are, for the optional checks) and saved catalog, copied so
    /// a run has them without touching the originals.
    /// </summary>
    static void CopyPlayerFiles(string to)
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        const string Name = "VPTableManager";
        foreach (var file in new[] { "settings.json", "vpsdb.json" })
        {
            foreach (var folder in new[] { Name, LegacyNames.Old(Name) })
            {
                var from = Path.Combine(roaming, folder, file);
                if (File.Exists(from))
                {
                    File.Copy(from, Path.Combine(to, file)); // keeps its date
                    break;
                }
            }
        }
    }

    /// <summary>A new empty temp folder for one test; removed when the run ends.</summary>
    public static string NewRoot()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "vptm-smoke-" + Guid.NewGuid().ToString("N")[..6]
        );
        Directory.CreateDirectory(root);
        lock (Roots)
        {
            Roots.Add(root);
        }
        return root;
    }

    internal static void Cleanup()
    {
        lock (Roots)
        {
            foreach (var r in Roots)
            {
                try
                {
                    Directory.Delete(r, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            Roots.Clear();
        }
        try
        {
            Directory.Delete(GitHubApi.CacheDir, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static string? FindTestTables()
    {
        var dir = Environment.GetEnvironmentVariable("VPTM_TEST_TABLES_DIR");
        if (string.IsNullOrWhiteSpace(dir))
        {
            return null;
        }
        if (!Directory.Exists(dir))
        {
            Console.WriteLine($"local table checks: directory not found: {dir}");
            return null;
        }
        return dir;
    }

    // The spreadsheet lives on GitHub Pages: outside a live run (releases), use the copy the app saved,
    // and download it only when there's none yet.
    static IReadOnlyList<VpsGame> LoadCatalog() =>
        (
            Live
                ? VpsCatalog.LoadAsync(forceRefresh: false).GetAwaiter().GetResult()
                : VpsCatalog.LoadCached()
                    ?? VpsCatalog.LoadAsync(forceRefresh: false).GetAwaiter().GetResult()
        );
}

/// <summary>Removes the temp folders the tests made, once all of them have run.</summary>
public sealed class SmokeCleanup : IDisposable
{
    public void Dispose() => Smoke.Cleanup();
}

/// <summary>Assertions that keep the check's description as the failure message.</summary>
public static class Ensure
{
    public static void That(bool ok, string what) => Assert.True(ok, what);

    /// <summary>Runs every check in the group and reports all that failed together.</summary>
    public static void All(IEnumerable<(bool ok, string name)> results)
    {
        var failed = results.Where(r => !r.ok).Select(r => r.name).ToList();
        Assert.True(failed.Count == 0, "FAILED:\n  " + string.Join("\n  ", failed));
    }
}

/// <summary>Base for tests written as a run of checks.</summary>
public abstract partial class SmokeBase
{
    protected static void Check(bool ok, string what) => Ensure.That(ok, what);

    protected static string JsonEsc(string s) => System.Text.Json.JsonSerializer.Serialize(s);

    /// <summary>Skips unless VPTM_LIVE=1; also skips when GitHub is unreachable or rate-limited.</summary>
    protected static async Task Live(string what, Func<Task> check)
    {
        Assert.SkipUnless(Smoke.Live, $"{what} (live GitHub check; set VPTM_LIVE=1 to run it)");
        try
        {
            await check();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            Assert.Skip($"{what} (GitHub unavailable: {e.Message})");
        }
    }

    /// <summary>The first .vpx under VPTM_TEST_TABLES_DIR whose path contains the text, or null.</summary>
    protected static string? Installed(string fragment) =>
        Smoke.TestTablesRoot is { } dir
            ? Directory
                .GetFiles(dir, "*.vpx", SearchOption.AllDirectories)
                .FirstOrDefault(f => f.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            : null;

    protected static Dictionary<string, VpxCabinetPart>? PartsOf(string vpx) =>
        VpxCabinet
            .Load(vpx)
            ?.Parts.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

    static int tablesRan;

    /// <summary>Starts an optional real-table test: skips unless VPTM_TEST_TABLES_DIR is set.</summary>
    protected static void RequireTables(string what)
    {
        tablesRan = 0;
        Assert.SkipWhen(
            Smoke.TestTablesRoot == null,
            $"{what} (set VPTM_TEST_TABLES_DIR to run local table checks)"
        );
    }

    /// <summary>Runs the check on the table matching the text; the test skips when no table matches.</summary>
    protected static void WithTable(string fragment, string what, Func<string, bool> ok)
    {
        if (Installed(fragment) is { } vpx)
        {
            tablesRan++;
            Check(ok(vpx), what);
        }
        else if (Smoke.TestTablesRoot != null)
        {
            missing.Add($"{what} (no table matching \"{fragment}\" in VPTM_TEST_TABLES_DIR)");
        }
    }

    static readonly List<string> missing = [];

    /// <summary>Ends an optional real-table test: skips when none of its tables were found.</summary>
    protected static void SkipIfNoTables(string what)
    {
        var none = tablesRan == 0;
        var note = missing.Count > 0 ? string.Join("; ", missing) : what;
        missing.Clear();
        Assert.SkipWhen(
            none,
            Smoke.TestTablesRoot == null
                ? $"{what} (set VPTM_TEST_TABLES_DIR to run local table checks)"
                : note
        );
    }
}
