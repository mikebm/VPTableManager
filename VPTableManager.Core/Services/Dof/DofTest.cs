using System.Diagnostics;
using System.Text.RegularExpressions;
using VPTableManager.Lobby;

namespace VPTableManager.Services;

/// <summary>One effect of the Config Tool's test table (dof_test).</summary>
public sealed record DofEffect(int Element, string Name, TimeSpan Length);

/// <summary>What one effect test did.</summary>
/// <param name="Problem">Why it didn't run, or ran badly; null when DOF ran it.</param>
/// <param name="BoardFound">DOF said it found a board. Only libdof says so through the bridge.</param>
public sealed record DofTestResult(string? Problem, bool BoardFound, IReadOnlyList<string> Log);

/// <summary>Fires one effect at a time through DofBridge, the way the lobby fires its effects.</summary>
public static partial class DofTest
{
    static readonly TimeSpan ShortestRun = TimeSpan.FromMilliseconds(700),
        LongestRun = TimeSpan.FromSeconds(5);

    public const string OutputMayBeOn =
        "An output may still be on. Switch off the cabinet's power.";

    static string? Name(int element) =>
        element switch
        {
            101 => "Left flipper",
            102 => "Right flipper",
            103 => "Left slingshot",
            104 => "Right slingshot",
            >= 105 and <= 110 => "Bumper " + (element - 104),
            112 => "Shaker",
            119 => "Strobe",
            _ => null,
        };

    [GeneratedRegex(@"(?<![A-Za-z0-9])E(\d{3})(?!\d)([^,/|]*)", RegexOptions.IgnoreCase)]
    private static partial Regex Element();

    /// <summary>A number on its own is how long the effect lasts, in ms; I40 and the like aren't.</summary>
    [GeneratedRegex(@"(?<![A-Za-z0-9])(\d{2,5})(?![A-Za-z0-9])")]
    private static partial Regex Duration();

    /// <summary>The effects the dof_test row has set up, each with how long to leave DOF running for it.</summary>
    public static IReadOnlyList<DofEffect> Effects(string? row)
    {
        if (row == null)
        {
            return [];
        }

        return Element()
            .Matches(row)
            .Select(m =>
            {
                var element = int.Parse(m.Groups[1].Value);
                var set = Duration()
                    .Matches(m.Groups[2].Value)
                    .Select(d => TimeSpan.FromMilliseconds(int.Parse(d.Groups[1].Value)))
                    .DefaultIfEmpty(TimeSpan.Zero)
                    .Max();
                // A little over the effect, since letting go of DOF turns everything off.
                var length = set + TimeSpan.FromMilliseconds(300);
                length =
                    length < ShortestRun ? ShortestRun
                    : length > LongestRun ? LongestRun
                    : length;
                return Name(element) is { } name ? new DofEffect(element, name, length) : null;
            })
            .OfType<DofEffect>()
            // Several toys can share an element: wait for the longest.
            .GroupBy(e => e.Element)
            .Select(g => g.MaxBy(e => e.Length)!)
            .OrderBy(e => e.Element)
            .ToList();
    }

    /// <summary>
    /// DofBridge for this bitness: beside the exported lobby (dof\x64 or dof\x86), else the build output of the
    /// project next to the lobby's when running from source. Null when the lobby isn't there.
    /// </summary>
    public static string? BridgeExe(bool is64, string? exportedLobbyDir, string? lobbyProjectDir)
    {
        var candidates = new List<string>();
        if (exportedLobbyDir != null)
        {
            candidates.Add(
                Path.Combine(exportedLobbyDir, "dof", is64 ? "x64" : "x86", "DofBridge.exe")
            );
        }

        if (lobbyProjectDir != null)
        {
            var bin = Path.GetFullPath(Path.Combine(lobbyProjectDir, "..", "DofBridge", "bin"));
            foreach (var config in new[] { "Release", "Debug" })
            {
                candidates.Add(
                    Path.Combine(bin, is64 ? "" : "x86", config, "net48", "DofBridge.exe")
                );
            }
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    public static ProcessStartInfo StartInfo(string exe, LobbyDof.Install dof)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            WorkingDirectory = dof.Folder,
        };
        if (dof.ConfigBase is { } configBase)
        {
            if (Directory.Exists(configBase))
            {
                psi.WorkingDirectory = configBase;
            }

            psi.ArgumentList.Add("--libdof");
            psi.ArgumentList.Add(dof.Folder);
            psi.ArgumentList.Add("--base");
            psi.ArgumentList.Add(configBase);
        }
        else
        {
            psi.ArgumentList.Add("--dof");
            psi.ArgumentList.Add(dof.Folder);
        }

        psi.ArgumentList.Add("--rom");
        psi.ArgumentList.Add(LobbyDof.BasicRom);
        return psi;
    }

    /// <summary>
    /// Starts DOF, fires the effect, waits for it to finish and lets go of the board. Cancelling stops the effect:
    /// DOF is told to quit, which turns every output off.
    /// </summary>
    public static async Task<DofTestResult> RunAsync(
        ProcessStartInfo start,
        DofEffect effect,
        CancellationToken ct
    )
    {
        var log = new List<string>();
        var ready = new TaskCompletionSource<string?>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        using var bridge = new Process { StartInfo = start };
        bridge.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null)
            {
                ready.TrySetResult("DOF stopped before it was ready.");
                return;
            }

            lock (log)
            {
                log.Add(e.Data);
            }

            if (e.Data.StartsWith("ready ", StringComparison.Ordinal))
            {
                ready.TrySetResult(null);
            }
            else if (e.Data.StartsWith("error ", StringComparison.Ordinal))
            {
                ready.TrySetResult(e.Data["error ".Length..]);
            }
        };

        bool Finished()
        {
            lock (log)
            {
                return log.Contains("log DOF finished");
            }
        }

        string? problem = null;
        var fired = false;
        bool closed;
        bridge.Start();
        bridge.BeginOutputReadLine();
        try
        {
            try
            {
                problem = await ready.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
                if (problem == null)
                {
                    // Checked here, and flushed without the token: a command left in the buffer would still be
                    // sent with "quit".
                    ct.ThrowIfCancellationRequested();
                    fired = true;
                    await bridge.StandardInput.WriteLineAsync("E " + effect.Element);
                    await bridge.StandardInput.FlushAsync(CancellationToken.None);
                    // No use waiting out the effect if DOF has gone.
                    await await Task.WhenAny(
                        Task.Delay(effect.Length, ct),
                        bridge.WaitForExitAsync(ct)
                    );
                }
            }
            catch (TimeoutException)
            {
                problem = "DOF didn't start within 30 seconds.";
            }
            catch (IOException) when (fired)
            {
                // it died as it was told what to fire: reported below
            }
        }
        finally
        {
            closed = await QuitAsync(bridge);
            if (!closed)
            {
                throw new InvalidOperationException(
                    "DOF didn't close and had to be ended. " + OutputMayBeOn
                );
            }

            // Only DOF finishing properly turns the outputs off. Checked here so a stopped test is checked too.
            if (fired && (bridge.ExitCode != 0 || !Finished()))
            {
                throw new InvalidOperationException(
                    "DOF stopped without finishing. " + OutputMayBeOn
                );
            }
        }

        lock (log)
        {
            problem ??= log.FirstOrDefault(l =>
                l.StartsWith("log E", StringComparison.Ordinal) && l.Contains(" failed: ")
            );
            return new DofTestResult(
                problem,
                log.Any(l => l.Contains("Detected and added", StringComparison.OrdinalIgnoreCase)),
                [.. log]
            );
        }
    }

    /// <summary>False when it had to be killed, which skips turning the outputs off.</summary>
    static async Task<bool> QuitAsync(Process bridge)
    {
        try
        {
            bridge.StandardInput.WriteLine("quit");
            bridge.StandardInput.Close();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            // already gone
        }

        try
        {
            await bridge.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            bridge.WaitForExit();
            return true;
        }
        catch (TimeoutException)
        {
            bridge.Kill(entireProcessTree: true);
            return false;
        }
    }
}
