using System.Diagnostics;
using VPTableManager.Services;

/// <summary>Firing a test effect (DofTest.RunAsync), with a script standing in for DofBridge.</summary>
public class DofTestRunTests
{
    static ProcessStartInfo Bridge(string afterEffect)
    {
        var script = Path.Combine(Smoke.NewRoot(), "bridge.ps1");
        Directory.CreateDirectory(Path.GetDirectoryName(script)!);
        File.WriteAllText(
            script,
            "[Console]::Out.WriteLine('ready fake')\n$null = [Console]::In.ReadLine()\n"
                + afterEffect
        );
        var start = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        foreach (var arg in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script })
        {
            start.ArgumentList.Add(arg);
        }

        return start;
    }

    static readonly DofEffect Flipper = new(101, "Left flipper", TimeSpan.FromMilliseconds(100));

    static Task<DofTestResult> Run(string afterEffect) =>
        DofTest.RunAsync(Bridge(afterEffect), Flipper, CancellationToken.None);

    const string Finishes =
        "$null = [Console]::In.ReadLine()\n[Console]::Out.WriteLine('log DOF finished')\n";

    [Fact]
    public async Task ACleanRunHasNoProblem() => Assert.Null((await Run(Finishes)).Problem);

    [Fact]
    public async Task ACrashMidEffectWarnsThatAnOutputMayBeOn()
    {
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => Run("exit 5\n"));
        Assert.EndsWith(DofTest.OutputMayBeOn, e.Message);
    }

    [Fact]
    public async Task AnElementThatFailsIsReported() =>
        Assert.Equal(
            "log E101=1 failed: boom",
            (await Run("[Console]::Out.WriteLine('log E101=1 failed: boom')\n" + Finishes)).Problem
        );
}
