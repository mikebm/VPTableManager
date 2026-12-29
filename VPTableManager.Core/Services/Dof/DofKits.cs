namespace VPTableManager.Services;

/// <summary>Cleveland Software's suggested DOF Config Tool setup for one of its solenoid kits.</summary>
/// <param name="Steps">What to enter under Combine Toys and Port Assignments.</param>
public sealed record DofKit(string Id, string Name, string Steps);

/// <summary>
/// The layouts in Cleveland's DOF guide (https://pinball-docs.clevelandsoftwaredesign.com/docs/DOF/configuring),
/// read from its screenshots.
/// </summary>
public static class DofKits
{
    public const string GuideUrl =
        "https://pinball-docs.clevelandsoftwaredesign.com/docs/DOF/configuring";

    const string Combos =
        "Combine Toys, two new combos:\n"
        + "  Left Solenoid = Slingshot Left, 8 Bumper Left, 8 Bumper Center\n"
        + "  Right Solenoid = Slingshot Right, 8 Bumper Right, 8 Bumper Back\n\n";

    /// <summary>The rest of the outputs, the same in each layout.</summary>
    const string Others =
        "  11 Gear, 12 Shaker, 13 Knocker\n"
        + "  16 RGB Flippers, 19 RGB Right Magnasave, 22 RGB Left Magnasave\n"
        + "  25 Extra Ball, 26 Coin, 27 Launch Button, 28 Start Button, 29 RGB Fire Button\n"
        + "  32, 35, 38, 41, 44: 5 Flasher Outside Left, Left, Center, Right, Outside Right\n"
        + "  47 Strobe\n\n"
        + "Leave out what your cabinet doesn't have. An RGB or flasher toy takes three outputs.";

    public static IReadOnlyList<DofKit> All { get; } =
    [
        new(
            "four",
            "Four solenoids, two on each side (VR Builders Kit)",
            Combos
                + "Port Assignments:\n"
                + "  1 Flipper Left, 2 Left Solenoid\n"
                + "  6 Flipper Right, 7 Right Solenoid\n"
                + Others
        ),
        new(
            "two",
            "Two solenoids",
            Combos
                + "Port Assignments:\n"
                + "  1 Left Solenoid, 2 Right Solenoid\n"
                + Others
                + "\n\nTo have DOF work the flippers too, add them to the two combos and remove the flipper triggers in the PinOne tool."
        ),
        new(
            "ten",
            "Ten contactors",
            "Port Assignments:\n"
                + "  1 Flipper Left, 2 Slingshot Left\n"
                + "  3, 4, 5: 10 Bumper Middle Left, Middle Center, Middle Right\n"
                + "  6 Flipper Right, 7 Slingshot Right\n"
                + "  8, 9, 10: 10 Bumper Back Right, Back Center, Back Left\n"
                + Others
        ),
    ];

    public static DofKit? ById(string? id) => All.FirstOrDefault(k => k.Id == id);
}
