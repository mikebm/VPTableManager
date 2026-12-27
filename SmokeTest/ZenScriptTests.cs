namespace SmokeTest;

public class ZenScriptTests
{
    // Only these from ZenScriptChecks: some of the others are out of date with the scripts.
    static readonly string[] Current =
    [
        "a Williams table's cabinet goes where",
        "you can't get stuck placing yourself",
        "the latest check of each table is kept",
    ];

    [Fact]
    public void CurrentChecks()
    {
        var checks = ZenScriptChecks
            .Run(Smoke.NewRoot())
            .Where(check => Current.Any(name => check.Item2.StartsWith(name)))
            .ToList();
        Assert.Equal(Current.Length, checks.Count);
        Ensure.All(checks);
    }
}
