namespace LegacyLauncher;

/// <summary>What VrTableManager.exe passes on to VPTableManager.exe.</summary>
public static class Forward
{
    public const string Target = "VPTableManager.exe";

    /// <summary>
    /// The arguments as they are, except a <c>--return</c> to the old VR lobby (see docs\command-line.md), which
    /// points at the lobby in <paramref name="appDir"/> under its new name.
    /// </summary>
    public static List<string> Arguments(IReadOnlyList<string> args, string appDir)
    {
        var result = args.ToList();
        for (var i = 1; i < result.Count; i++)
        {
            if (
                result[i - 1] == "--return"
                && Path.GetFileName(result[i])
                    .Equals("VrLobby.exe", StringComparison.OrdinalIgnoreCase)
                && !File.Exists(result[i])
            )
            {
                result[i] = Path.Combine(appDir, "PinballLobby", "bin", "PinballLobby.exe");
            }
        }

        return result;
    }
}
