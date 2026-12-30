using CommunityToolkit.Mvvm.Input;
using VPTableManager.Models;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

// My Tables → MORE → Convert to VPMU…: a copy of the table that runs the machine's software with VPMU, made by
// vpmu-patcher and added as a new table.
public sealed partial class LibraryViewModel
{
    /// <summary>The names of the copies being made.</summary>
    readonly HashSet<string> _converting = new(StringComparer.OrdinalIgnoreCase);

    // One conversion can wait hours for a download: the others' menu item stays usable.
    [RelayCommand(AllowConcurrentExecutions = true)]
    async Task ConvertToVpmu(InstalledItem item)
    {
        var table = item.Table;
        var game = table.Manifest.GameName;
        if (table.Manifest.VpmuSet is not { } set)
        {
            return;
        }
        var name = game + " (VPMU)";
        if (_allInstalled.Any(i => i.Title.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            App.Status.Text = $"You already have {name}. Remove or rename it to convert the table again.";
            return;
        }
        if (!_converting.Add(name))
        {
            App.Status.Text = $"{name} is being made already. See Downloads.";
            return;
        }
        try
        {
            await ConvertToVpmuAsync(table, name, set);
        }
        finally
        {
            _converting.Remove(name);
        }
    }

    async Task ConvertToVpmuAsync(InstalledTable table, string name, string set)
    {
        var game = table.Manifest.GameName;
        var madeFor = VpmuPatcher.MadeFor(set);
        var machine = Spike2Sets.Find(set);
        if (
            await Ui.ChoiceAsync(
                $"Convert {game} to VPMU",
                $"This makes a copy of the table that runs the software of the real machine with VPMU. The copy is added as {name}. "
                    + "Your table isn't changed.\n\n"
                    + (
                        madeFor != null
                            ? $"The copy should play like {machine?.Machine.Title ?? set}: the machine's rules, music and screen take the place of the table's. "
                                + $"This was made for {madeFor}. With another version of the table, some shots or lights may not work.\n\n"
                                + "It needs the machine's ROM set first. That's the next step."
                            : $"The copy runs the remake of the machine ({set}) in place of the original ROM. You need its ROM set to play it."
                    )
                    + "\n\nThe copy is made with vpmu-patcher, a free program that's downloaded from github.com/stenou/vpmu-patcher.",
                ["CONVERT", "CANCEL"]
            ) != 0
            || !await App.Roms.EnsureVpmuAsync(name)
        )
        {
            return;
        }

        if (madeFor != null && machine != null)
        {
            await App.Roms.GetSetForAsync(
                table,
                machine,
                async (file, got, job) =>
                {
                    var (_, warnings) = await ConvertAsync(table, name, got.Name, file, job);
                    return $"✓ Made {name}. Ready to play." + Describe(warnings);
                }
            );
            return;
        }

        var convert = new JobItem($"Convert {game} to VPMU") { FileNames = [name] };
        App.Downloads.Jobs.Insert(0, convert);
        InstalledTable? made = null;
        try
        {
            (made, var warnings) = await ConvertAsync(table, name, set, null, convert);
            convert.Finish(
                (
                    made.MissingRoms.Count == 0
                        ? $"✓ Made {name}. Ready to play."
                        : $"✓ Made {name}. It needs its ROM set, {set}."
                ) + Describe(warnings)
            );
        }
        catch (OperationCanceledException)
        {
            convert.Finish("Cancelled", error: true);
        }
        catch (Exception e)
        {
            convert.Finish("Failed: " + e.Message, error: true);
        }
        if (made != null && App.Roms.HasRomToGet(made))
        {
            _ = App.Roms.GetRomAsync(made);
        }
    }

    /// <summary>What to add to a job's last line about the patcher's warnings.</summary>
    static string Describe(List<string> warnings) =>
        warnings.Count == 0
            ? ""
            : $" Some parts of the table may not work. vpmu-patcher says: {warnings[0]}"
                + (warnings.Count > 1 ? $" (and {warnings.Count - 1} more)" : "");

    /// <summary>Makes the converted copy and adds it to My Tables, with the ROM set it was made with.</summary>
    async Task<(InstalledTable Made, List<string> Warnings)> ConvertAsync(
        InstalledTable table,
        string name,
        string set,
        string? setFile,
        JobItem job
    )
    {
        // The ROM set can take hours to arrive: the table may have been updated or removed since.
        table =
            CurrentTable(table)
            ?? throw new InvalidOperationException($"{table.Manifest.GameName} isn't there any more.");
        if (!App.Status.TryBeginBusy(table.TablePath))
        {
            throw new InvalidOperationException(
                $"{table.Manifest.GameName} has a job running. Wait for it, then try again."
            );
        }
        var temp = Path.Combine(Path.GetTempPath(), "vptm-vpmu-" + Guid.NewGuid().ToString("N")[..8]);
        InstalledTable made;
        List<string> warnings;
        try
        {
            Directory.CreateDirectory(temp);
            (var vpx, warnings) = await VpmuPatcher.ConvertAsync(
                table.TablePath,
                temp,
                set,
                setFile,
                job.Report,
                job.Cts.Token
            );
            var m = table.Manifest;
            made = await TableInstaller.InstallAsync(
                vpx,
                App.Catalog.CatalogGame(m.GameId)
                    ?? new VpsGame
                    {
                        Id = "",
                        Name = m.MatchName,
                        Manufacturer = m.Manufacturer,
                        Year = m.Year,
                    },
                // No version of the catalog's: an update would put the unconverted table back.
                new VpsTableFile
                {
                    Id = "",
                    TableFormat = "VPX",
                    Version = m.Version,
                    Authors = m.Authors,
                    Features = [.. m.Features.Where(f => f != VpuRemix.Feature)],
                    ImgUrl = m.ImgUrl,
                },
                Settings,
                job.Report,
                job.Cts.Token,
                customName: name
            );
            if (setFile != null)
            {
                RefreshTable(made); // it's there, whatever happens to the ROM set
                job.Report("Installing the ROM set…");
                try
                {
                    await Task.Run(() => VpmuRoms.Install(setFile, made, set));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new InvalidOperationException(
                        $"{name} was made, but its ROM set couldn't be added: {e.Message} Use GET ROM on the new table."
                    );
                }
            }
        }
        finally
        {
            App.Status.EndBusy(table.TablePath);
            await Task.Run(() => VpmuPatcher.TryDelete(temp));
        }
        App.Play.QueueVrPatchCheck(made.TablePath);
        RefreshTable(made);
        return (made, warnings);
    }
}
