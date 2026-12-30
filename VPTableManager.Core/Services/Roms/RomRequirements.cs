using VPTableManager.Models;

namespace VPTableManager.Services;

/// <summary>
/// Works out everything a VPX table's ROM needs, the way PinMAME will see it when the table starts:
/// <list type="bullet">
/// <item>the cGameName the script really uses (not one of the commented-out alternatives);</item>
/// <item>when that name is an alias (Mass Effect runs "afm_113b_me"), the real ROM set behind it,
/// written to the table's pinmame\alias.txt so PinMAME finds it;</item>
/// <item>parent sets a clone takes files from (afm_113b needs afm_113), when the set isn't complete without them.</item>
/// </list>
/// It also moves colorizations and AltSound into the folders VPX 10.8.1 reads (<see cref="AltPacks.FixLayout"/>),
/// an nvram left beside the table into pinmame\nvram, and a music folder left there into music\
/// (<see cref="TableMusic"/>).
/// Uses VPX's own PinMAME for the facts; without it (VPX not installed), only the script is used.
/// </summary>
public static class RomRequirements
{
    /// <summary>Bump when the check learns something new, so installed tables are checked again.</summary>
    public const int Version = 12;

    /// <summary>The Virtual Pinball Spreadsheet's tag for a table file that runs without PinMAME.</summary>
    public const string NoRomFeature = "no ROM";

    /// <summary>
    /// VPS says this table file needs no ROM. Its curators know: originals often keep a ROM table's script
    /// (cGameName, LoadVPM) for high scores and PuP, which reading the script alone takes for a ROM.
    /// </summary>
    /// <remarks>Not for a VPMU table: the tag can mean it needs no PinMAME ROM (The Mandalorian).</remarks>
    public static bool TaggedNoRom(TableManifest m) =>
        !m.UsesVpmu && m.Features.Contains(NoRomFeature, StringComparer.OrdinalIgnoreCase);

    /// <summary>Updates the table's manifest (RomNames, RomParents, RomAlias). Returns true when anything changed.</summary>
    public static bool Update(InstalledTable t, AppSettings s)
    {
        if (!t.IsVpx || !File.Exists(t.TablePath))
        {
            return false;
        }

        var m = t.Manifest;
        // Only counts as checked when PinMAME could be asked; otherwise try again once VPX is installed.
        if (File.Exists(RomAudio.PinmameDll(s)))
        {
            m.RomCheck = Version;
        }

        var before = State();
        AltPacks.FixLayout(t.Folder);
        MoveBundledRoms(t.Folder);
        MoveLooseNvram(t.Folder);
        TableMusic.FixLayout(t.Folder, t.TablePath);

        var info = RomDetector.Inspect(t.TablePath);
        m.ScriptUsesNoPinMame = !info.UsesPinMame && !info.UsesVpmu;
        m.UsesVpmu = info.UsesVpmu;
        m.VpmuSet = info.UsesVpmu ? null : ConvertsTo(t.TablePath);
        if (info.UsesVpmu)
        {
            UpdateVpmu(m, info, Path.Combine(t.Folder, "pinmame"));
            return Changed();
        }
        // A name the script gives, or no ROM at all, takes over from a zip you added.
        m.RomPicked &= info.RomName == null && !info.NoRomNeeded && !TaggedNoRom(m);
        if (info.NoRomNeeded || TaggedNoRom(m))
        {
            m.RomNames = [];
            m.RomParents = [];
            m.RomAlias = null;
            return Changed();
        }
        if (info.RomName is not { } name)
        {
            return Changed();
        }

        var pinmameDir = Path.Combine(t.Folder, "pinmame");
        var dll = RomAudio.PinmameDll(s);
        var known = PinmameInfo.Query(dll, pinmameDir, [name, .. info.AliasTargets]);
        if (known.Count == 0)
        {
            // No PinMAME to ask: trust the script.
            m.RomNames = [name];
            return Changed();
        }

        var game = name;
        m.RomAlias = null;
        if (
            known.TryGetValue(name, out var direct)
            && !direct.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
        )
        {
            // PinMAME already resolves it through alias.txt (written on an earlier check).
            game = direct.Name;
            m.RomAlias = name;
        }
        else if (!known.ContainsKey(name))
        {
            // Not a real ROM set, so an alias. Prefer the target the alias name is built on ("afm_113b" for "afm_113b_me").
            var target = info
                .AliasTargets.Where(known.ContainsKey)
                .OrderByDescending(a =>
                    name.StartsWith(a, StringComparison.OrdinalIgnoreCase) ? a.Length : 0
                )
                .FirstOrDefault();
            if (target != null)
            {
                game = known[target].Name;
                m.RomAlias = name;
                WriteAlias(pinmameDir, name, game);
            }
        }

        m.RomNames = [game];
        m.RomParents = ParentsNeeded(s, pinmameDir, game);
        return Changed();

        bool Changed() => before != State();

        (string, string, string?, bool, bool, bool, string?) State() =>
            (
                string.Join(",", m.RomNames),
                string.Join(",", m.RomParents),
                m.RomAlias,
                m.RomPicked,
                m.ScriptUsesNoPinMame,
                m.UsesVpmu,
                m.VpmuSet
            );
    }

    /// <summary>The set VPMU could run this table with. A script saved beside the table is the one VPX runs.</summary>
    static string? ConvertsTo(string vpx)
    {
        try
        {
            var beside = Path.ChangeExtension(vpx, ".vbs");
            return VpmuPatcher.SetFor(
                File.Exists(beside) ? File.ReadAllText(beside) : RomAudio.Script(vpx)
            );
        }
        catch (Exception) // damaged, or not a table VPX could open
        {
            return null;
        }
    }

    /// <summary>
    /// A VPMU table's ROM is the one its script names. PinMAME doesn't know these sets, so it isn't asked. The script
    /// decides even when the catalog says "no ROM". Another version chosen for the table
    /// (<see cref="VpmuRoms.UseOtherVersion"/>) stays while the script asks for the same ROM.
    /// </summary>
    static void UpdateVpmu(TableManifest m, VpxRomInfo info, string pinmameDir)
    {
        m.RomCheck = Version;
        m.RomParents = [];
        if (info.RomName is not { } name)
        {
            return;
        }
        m.RomPicked = false;
        if (
            m.RomNames.Count == 1
            && name.Equals(m.RomAlias, StringComparison.OrdinalIgnoreCase)
        )
        {
            WriteAlias(pinmameDir, name, m.RomNames[0]);
            return;
        }
        // alias.txt already sends it to a set that's here (set up by hand, or by an earlier manifest): VPMU runs that.
        if (ReadAlias(pinmameDir, name) is { } other && RomZip(pinmameDir, other))
        {
            m.RomNames = [other];
            m.RomAlias = name;
            return;
        }
        m.RomNames = [name];
        m.RomAlias = null;
    }

    /// <summary>
    /// After ROM files were added: is the set complete now, or does it still need a parent? Asks PinMAME
    /// only (milliseconds); the script was already read when the table was installed or checked.
    /// </summary>
    public static void RefreshParents(InstalledTable t, AppSettings s)
    {
        if (!t.IsVpx || t.Manifest.RomNames.Count != 1 || t.Manifest.UsesVpmu)
        {
            return;
        }

        var pinmameDir = Path.Combine(t.Folder, "pinmame");
        if (
            RomZip(pinmameDir, t.Manifest.RomNames[0])
            && PinmameInfo.Family(s, pinmameDir, t.Manifest.RomNames[0]).Count == 0
        )
        {
            return; // no PinMAME to ask: keep what's known
        }

        t.Manifest.RomParents = ParentsNeeded(s, pinmameDir, t.Manifest.RomNames[0]);
    }

    /// <summary>
    /// The parent sets a clone still needs. Only known once the clone's own zip is there: before that PinMAME
    /// can't find its files and reports it incomplete, which used to mark the parent (afm_113 for afm_113b) as
    /// needed for good, even after a complete afm_113b.zip was copied in by hand.
    /// </summary>
    static List<string> ParentsNeeded(AppSettings s, string pinmameDir, string game)
    {
        if (!RomZip(pinmameDir, game))
        {
            return [];
        }

        var family = PinmameInfo.Family(s, pinmameDir, game);
        return family.Count > 0 && !family[0].Found
            ? family.Skip(1).Select(g => g.Name).ToList()
            : [];
    }

    /// <summary>
    /// ROM zips a table download ships in a ROM\ or roms\ folder beside the .vpx (Fallout Vault Edition's
    /// ROM\swrds_l2.zip) go where PinMAME looks, pinmame\roms. A zip already there is kept.
    /// </summary>
    public static void MoveBundledRoms(string folder)
    {
        var dest = Path.Combine(folder, "pinmame", "roms");
        foreach (var name in (string[])["ROM", "roms"])
        {
            var dir = Path.Combine(folder, name);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var zip in Directory.EnumerateFiles(dir, "*.zip").ToList())
            {
                var target = Path.Combine(dest, Path.GetFileName(zip));
                if (File.Exists(target))
                {
                    continue;
                }

                try
                {
                    Directory.CreateDirectory(dest);
                    File.Move(zip, target);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            try
            {
                if (!Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    Directory.Delete(dir);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// An nvram a table download ships right beside the .vpx (Hankin's Empire Strikes Back brings empsback.nv)
    /// goes where PinMAME reads it, pinmame\nvram; beside the table it was never used, and PinMAME started the
    /// machine from blank memory instead. One already in pinmame\nvram is your machine's own and is kept.
    /// </summary>
    public static void MoveLooseNvram(string folder)
    {
        var dest = Path.Combine(folder, "pinmame", "nvram");
        try
        {
            foreach (var nv in Directory.EnumerateFiles(folder, "*.nv").ToList())
            {
                var target = Path.Combine(dest, Path.GetFileName(nv));
                if (File.Exists(target))
                {
                    continue;
                }

                Directory.CreateDirectory(dest);
                File.Move(nv, target);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static bool RomZip(string pinmameDir, string rom) =>
        File.Exists(Path.Combine(pinmameDir, "roms", rom + ".zip"));

    /// <summary>The ROM pinmame\alias.txt gives for this name, or null.</summary>
    static string? ReadAlias(string pinmameDir, string alias)
    {
        var file = Path.Combine(pinmameDir, "alias.txt");
        return File.Exists(file)
            ? File.ReadAllLines(file)
                .Select(l => l.Split(','))
                .FirstOrDefault(p =>
                    p.Length > 1 && p[0].Trim().Equals(alias, StringComparison.OrdinalIgnoreCase)
                )
                ?[1]
                .Trim()
            : null;
    }

    /// <summary>Takes a name's line out of pinmame\alias.txt.</summary>
    public static void RemoveAlias(string pinmameDir, string alias)
    {
        if (ReadAlias(pinmameDir, alias) == null)
        {
            return;
        }
        var file = Path.Combine(pinmameDir, "alias.txt");
        File.WriteAllLines(
            file,
            File.ReadAllLines(file)
                .Where(l =>
                    !l.Split(',')[0].Trim().Equals(alias, StringComparison.OrdinalIgnoreCase)
                )
        );
    }

    /// <summary>Adds "alias,rom" to pinmame\alias.txt (VPX 10.8.1's PinMAME reads it from the table's pinmame folder).</summary>
    public static void WriteAlias(string pinmameDir, string alias, string rom)
    {
        var file = Path.Combine(pinmameDir, "alias.txt");
        var lines = File.Exists(file) ? File.ReadAllLines(file).ToList() : [];
        var line = $"{alias},{rom}";
        var existing = lines.FindIndex(l =>
            l.Split(',', 2)[0].Trim().Equals(alias, StringComparison.OrdinalIgnoreCase)
        );
        if (
            existing >= 0
            && lines[existing].Trim().Equals(line, StringComparison.OrdinalIgnoreCase)
        )
        {
            return;
        }

        if (existing >= 0)
        {
            lines[existing] = line;
        }
        else
        {
            lines.Add(line);
        }

        Directory.CreateDirectory(pinmameDir);
        File.WriteAllLines(file, lines);
    }
}
