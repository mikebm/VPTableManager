using System.Text.RegularExpressions;

namespace VPTableManager.Services;

/// <summary>
/// What the cabinet script found when it checked each Pinball FX table ("VPTM check:" in UEVR's log). The latest line
/// for each table is kept in a file in the game's UEVR profile, as the logs themselves are only kept for a few launches.
/// </summary>
public static partial class CabinetChecks
{
    public const string FileName = "vptm-table-checks.txt";

    /// <summary>The last result for each table in a log, by table id: its name and what was found.</summary>
    public static Dictionary<int, (string Name, string Result)> FromLog(string log) =>
        CheckLine()
            .Matches(log)
            .GroupBy(m => int.Parse(m.Groups[1].Value))
            .ToDictionary(
                g => g.Key,
                g => (g.Last().Groups[2].Value, g.Last().Groups[3].Value.Trim())
            );

    /// <summary>Adds a log's results to the file, in place of older ones for the same tables.</summary>
    public static void Keep(string path, string log, DateTime when)
    {
        var found = FromLog(log);
        if (found.Count == 0)
        {
            return;
        }

        var lines = new SortedDictionary<int, string>();
        foreach (var line in File.Exists(path) ? File.ReadAllLines(path) : [])
        {
            if (int.TryParse(line.Split(' ')[0], out var id))
            {
                lines[id] = line;
            }
        }

        foreach (var (id, (name, result)) in found)
        {
            lines[id] = $"{id} {name} | {when:yyyy-MM-dd} | {result}";
        }

        File.WriteAllLines(path, lines.Values);
    }

    [GeneratedRegex(@"V[PR]TM check: (\d+) (\S+) \| ([^\r\n]+)")]
    private static partial Regex CheckLine();
}
