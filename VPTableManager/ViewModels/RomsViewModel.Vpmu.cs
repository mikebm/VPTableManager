using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.Input;
using VPTableManager.Models;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

// ROMs for tables that run with VPMU: Stern SPIKE 2 machines, made from the SD card images on Stern's site.
public sealed partial class RomsViewModel
{
    /// <summary>The SPIKE 2 set the table's script asks for; null when the table isn't one.</summary>
    static Spike2Set? AskedSet(InstalledTable t) =>
        t.Manifest.UsesVpmu
            ? Spike2Sets.Find(t.Manifest.RomAlias ?? t.Manifest.RomNames.FirstOrDefault())
            : null;

    /// <summary>GET ROM has something to offer after an install: a catalog download, or Stern's SD card image.</summary>
    internal bool HasRomToGet(InstalledTable t) =>
        t.MissingRoms.Count > 0 && (AskedSet(t) != null || FindRomSource(t) != null);

    /// <summary>
    /// VPMU is there for the app's VPX, or the player had it installed just now. The table can't run without it.
    /// </summary>
    internal async Task<bool> EnsureVpmuAsync(string game)
    {
        if (VpmuSetup.IsInstalled(Settings))
        {
            return true;
        }
        if (VpmuSetup.WhyNot(Settings) is { } why)
        {
            await Ui.ChoiceAsync("This table needs VPMU", $"{game} runs with VPMU. {why}", ["OK"]);
            return false;
        }
        return await Ui.ConfirmAsync(
                "This table needs VPMU",
                $"{game} runs with VPMU, a free plugin for Visual Pinball X that plays Stern SPIKE 2 machines and others.\n\n"
                    + "Install it now? It's downloaded from github.com/VPMUnleashed/vpmu and set up for the VPX this app uses. "
                    + "You can remove it in Windows Settings → Apps.",
                "Install"
            ) && await App.Updates.InstallVpmuAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    async Task InstallVpmuForTable(InstalledItem item) => await EnsureVpmuAsync(item.Title);

    /// <summary>
    /// Gets a SPIKE 2 table's ROM set: from another table that has it, else the player downloads Stern's SD card image
    /// in the browser and VPMU makes the set from it.
    /// </summary>
    async Task GetVpmuRomAsync(InstalledTable table)
    {
        // One table's questions at a time: several can be resumed at once when the app starts.
        Func<Task>? next;
        await _vpmuAsking.WaitAsync();
        try
        {
            next = await AskVpmuRomAsync(table);
        }
        finally
        {
            _vpmuAsking.Release();
        }
        if (next != null)
        {
            await next();
        }
    }

    readonly SemaphoreSlim _vpmuAsking = new(1);

    /// <summary>Downloads that are running, by the set they make: another table that needs it waits for that one.</summary>
    readonly Dictionary<string, Task> _vpmuDownloads = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Works out where the set can come from, and asks the player. Returns what to do next, if anything.</summary>
    async Task<Func<Task>?> AskVpmuRomAsync(InstalledTable table)
    {
        var game = table.Manifest.GameName;
        if (AskedSet(table) is not { } asked)
        {
            App.Status.Text =
                $"The app can't get the ROM for {game}. Make it with VPMU, then use Add ROM.";
            return null;
        }
        if (!await EnsureVpmuAsync(game))
        {
            return null;
        }
        if (await ShareInstalledSetAsync(table, asked))
        {
            return null;
        }

        // What Stern's page has now.
        Spike2Offer? offer = null;
        long? size = null;
        string? problem = null;
        App.Status.Text = "Looking at Stern's SD card images page…";
        try
        {
            var cards = await SternCards.ListAsync(CancellationToken.None);
            offer = SternCards.OfferFor(asked, cards);
            if (offer?.Card is { } card)
            {
                size = await SternCards.SizeAsync(card, CancellationToken.None);
            }
            problem =
                offer == null
                    ? $"{asked.Name} is a mod made by players, so Stern has no SD card image of it."
                : offer.Card == null
                    ? $"Stern's page has no SD card image for {asked.Machine.Title} at the moment."
                : offer.IsOtherVersion
                && await VpmuRoms.KnownSetsAsync() is { Count: > 0 } known
                && !known.Contains(offer.Set.BuiltName)
                    ? $"The table needs version {asked.Version}. Stern's page only has {offer.Set.Version}, which this version of VPMU doesn't run yet. A newer VPMU may."
                : null;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            problem = "Couldn't read Stern's page: " + e.Message;
        }
        App.Status.Text = "";

        if (offer is not { Card: { } image } || problem != null)
        {
            var only = await Ui.ChoiceAsync(
                $"ROM for {game}",
                $"{game} needs {asked.Name} ({asked.Title}).\n\n{problem}\n\n"
                    + "If you have the SD card image, or the finished ROM set, you can pick it.",
                ["I HAVE THE FILE…", "CANCEL"]
            );
            return only == 0 ? await PickVpmuRomAsync(table, asked) : null;
        }

        var downloads = App.Downloads.Assisted.DownloadsDir;
        // The other version may be in a table's folder already.
        var there = FindSet(offer.Set) ?? ImageIn(downloads, offer.Set, size);
        var pick = await Ui.ChoiceAsync(
            $"ROM for {game}",
            Describe(table, asked, offer, size, downloads, there),
            [there != null ? "USE IT" : "OPEN STERN'S PAGE", "I HAVE THE FILE…", "CANCEL"]
        );
        return pick switch
        {
            0 => () => RunVpmuJobAsync(table, asked, offer.Set, image, there),
            1 => await PickVpmuRomAsync(table, asked),
            _ => null,
        };
    }

    /// <summary>What the player is told before anything is downloaded.</summary>
    static string Describe(
        InstalledTable table,
        Spike2Set asked,
        Spike2Offer offer,
        long? size,
        string downloads,
        string? there
    )
    {
        var installed = there != null && VpmuRoms.IsSet(there);
        var parts = new List<string>
        {
            $"{table.Manifest.GameName} needs {asked.Name} ({asked.Title}). VPMU makes it from the machine's SD card image.",
        };
        if (offer.IsOtherVersion)
        {
            parts.Add(
                $"Stern's page doesn't have {asked.Version}. It has {offer.Set.Version} of the same edition. The table should run with "
                    + $"that one, but it was made for {asked.Version}, so lamps, coils or modes may be wrong. You can undo this in the "
                    + "table's ⋯ menu."
            );
        }
        parts.Add(
            installed ? $"One of your tables already has {offer.Set.Name}, so there's nothing to download."
            : there != null
                ? $"The image is already in your downloads folder: {Path.GetFileName(there)}."
                : $"Download this file from Stern's page, under {offer.Set.Machine.Title}:\n{offer.Card!.FileName}\n"
                    + "The app picks it up when it's saved."
        );

        if (installed)
        {
            return string.Join("\n\n", parts);
        }
        if (size is { } download)
        {
            var set = VpmuRoms.SetSize(download);
            var tableDrive = TableImport.FreeSpace(table.Folder);
            var sameDrive = string.Equals(
                Path.GetPathRoot(Path.GetFullPath(downloads)),
                Path.GetPathRoot(Path.GetFullPath(table.Folder)),
                StringComparison.OrdinalIgnoreCase
            );
            var needed = sameDrive && there == null ? download + set : set;
            parts.Add(
                (there == null ? $"The download is {DiskUsage.Format(download)}. " : "")
                    + $"The ROM set takes about {DiskUsage.Format(set)}."
                    + (
                        tableDrive is { } free
                            ? $" The table's drive has {DiskUsage.Format(free)} free."
                                + (
                                    free < needed
                                        ? $" That isn't enough: it needs about {DiskUsage.Format(needed)}."
                                        : ""
                                )
                            : ""
                    )
            );
        }
        parts.Add(
            "The software belongs to Stern, and Stern's license agreement applies to it. Read it on the page before you download."
        );
        return string.Join("\n\n", parts);
    }

    /// <summary>The set's image, whole, in this folder; or null.</summary>
    static string? ImageIn(string folder, Spike2Set set, long? size)
    {
        try
        {
            return size == null || !Directory.Exists(folder)
                ? null
                : Directory
                    .EnumerateFiles(folder, "*.zip")
                    .FirstOrDefault(f =>
                        SternCards.IsImageOf(Path.GetFileName(f), set)
                        && new FileInfo(f).Length == size
                    );
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Another table has this set: this one shares it, which takes no space on the same drive.</summary>
    /// <returns>False when no table has it.</returns>
    async Task<bool> ShareInstalledSetAsync(InstalledTable table, Spike2Set asked)
    {
        if (FindSet(asked) is not { } set)
        {
            return false;
        }
        try
        {
            App.Status.Text = $"Adding {asked.Name} from another table…";
            await Task.Run(() => VpmuRoms.Install(set, table, asked.Name));
            FinishVpmuRom(table, asked, asked);
            App.Status.Text =
                $"{table.Manifest.GameName}: added {asked.Name}, which was already on this PC.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            App.Status.Text = $"Couldn't add {asked.Name} from another table: {e.Message}";
        }
        return true;
    }

    /// <summary>This set in a table's folder, or null.</summary>
    string? FindSet(Spike2Set set) =>
        VpmuRoms.FindInstalled(set, App.Library.AllInstalled.Select(i => i.Table));

    /// <summary>Asks for an SD card image or a finished ROM set. Returns the job that installs it.</summary>
    async Task<Func<Task>?> PickVpmuRomAsync(InstalledTable table, Spike2Set asked)
    {
        var file = await Ui.PickFileAsync(
            $"Choose the ROM set {asked.Name}.zip, or the SD card image",
            "*.zip;*.raw",
            startFolder: App.Downloads.Assisted.DownloadsDir
        );
        // An image needs VPMU to make the set.
        if (
            file == null
            || (SetNamed(file) == null && !await EnsureVpmuAsync(table.Manifest.GameName))
        )
        {
            return null;
        }
        return () => RunVpmuJobAsync(table, asked, asked, null, file);
    }

    /// <summary>The set a finished ROM set's file name says it is, with or without a browser's " (1)"; null for an image.</summary>
    static Spike2Set? SetNamed(string file) =>
        Spike2Sets.Find(
            Regex.Replace(Path.GetFileNameWithoutExtension(file), @" \(\d+\)$", "")
        );

    /// <summary>
    /// The download and the build, as a job. With <paramref name="have"/>, a file the player already has is used and
    /// nothing is downloaded.
    /// </summary>
    /// <param name="agreed">The set the player agreed to: the one asked for, or another version of it.</param>
    async Task RunVpmuJobAsync(
        InstalledTable table,
        Spike2Set asked,
        Spike2Set agreed,
        SternCard? image,
        string? have
    )
    {
        var job = new JobItem($"ROM for {table.Manifest.GameName}")
        {
            FileNames = [agreed.Name],
            FileTypes = [".zip"],
            TakesFile = name => SternCards.IsImageOf(name, agreed),
        };
        App.Downloads.Jobs.Insert(0, job);
        App.Downloads.Pending.Add(
            new PendingDownload
            {
                Id = job.Id,
                Kind = PendingDownload.RomKind,
                Title = job.Title,
                GameId = table.Manifest.GameId,
                TablePath = table.TablePath,
            }
        );
        var key = agreed.BuiltName;
        TaskCompletionSource? mine = null;
        string? source = null;
        try
        {
            // Another table is getting the same set: wait for it and share it, instead of a second download.
            while (have == null && _vpmuDownloads.TryGetValue(key, out var other))
            {
                job.Report($"Waiting for {agreed.Name}, which another table is getting…");
                await other.WaitAsync(job.Cts.Token);
                have = FindSet(agreed);
            }
            if (have == null)
            {
                mine = new TaskCompletionSource();
                _vpmuDownloads[key] = mine.Task;
            }

            var file =
                have
                ?? await App.Downloads.WithBrowserPageSlotAsync(
                    job,
                    () =>
                        App.Downloads.Assisted.WaitForFileAsync(
                            SternCards.PageUrl,
                            job,
                            image!.FileName
                        )
                );

            // A finished set is named after its ROM. Anything else is an image for VPMU.
            var set = SetNamed(file);
            source = file;
            if (set == null)
            {
                source = await VpmuRoms.BuildAsync(
                    file,
                    table,
                    job.Report,
                    job.ProgressReporter,
                    job.Cts.Token
                );
                set = Spike2Sets.Find(Path.GetFileNameWithoutExtension(source));
            }

            if (set?.Name == asked.BuiltName)
            {
                set = asked; // the same files under another name
            }
            else if (set?.Name == agreed.BuiltName)
            {
                set = agreed;
            }
            if (set == null || (set.Name != asked.Name && !set.SameEdition(asked)))
            {
                throw new InvalidOperationException(
                    $"That's {set?.Title ?? Path.GetFileName(source)}, and this table needs {asked.Title}. Nothing was installed."
                );
            }
            if (
                set.Name != asked.Name
                && set.Name != agreed.Name
                && !await Ui.ConfirmAsync(
                    "Another version of the ROM",
                    $"That's version {set.Version}, and {table.Manifest.GameName} was made for {asked.Version}. The table should run with "
                        + "it, but lamps, coils or modes may be wrong. You can undo this in the table's ⋯ menu.",
                    "Use it"
                )
            )
            {
                throw new OperationCanceledException();
            }

            job.Report("Installing the ROM set…");
            await Task.Run(() => VpmuRoms.Install(source, table, set.Name));
            FinishVpmuRom(table, asked, set);
            job.Finish(
                set.Name == asked.Name
                    ? $"✓ Installed {set.Name}. Ready to play."
                    : $"✓ Installed {set.Name}. The table asks for {asked.Name}, so VPMU is set to run {set.Name} in its place."
            );
        }
        catch (OperationCanceledException)
        {
            job.Finish("Cancelled", error: true);
        }
        catch (Exception e)
        {
            job.Finish("Failed: " + e.Message, error: true);
        }
        finally
        {
            if (source != null)
            {
                await Task.Run(() => VpmuRoms.Discard(source));
            }
            if (mine != null)
            {
                _vpmuDownloads.Remove(key);
                mine.SetResult();
            }
            App.Downloads.FinishPending(job);
        }
    }

    /// <summary>Records which set the table runs, and shows it on the card.</summary>
    void FinishVpmuRom(InstalledTable table, Spike2Set asked, Spike2Set installed)
    {
        // The download can take hours: start from what's saved now.
        table = TableInstaller.Fresh(table);
        if (installed.Name == asked.Name)
        {
            VpmuRoms.UndoOtherVersion(table, asked.Name);
        }
        else
        {
            VpmuRoms.UseOtherVersion(table, asked.Name, installed.Name);
        }
        TableInstaller.SaveManifest(table);
        App.Library.RefreshTable(table);
    }

    /// <summary>Goes back to the ROM version the table's script asks for.</summary>
    [RelayCommand]
    void UndoOtherRomVersion(InstalledItem item)
    {
        if (item.Table.Manifest.RomAlias is not { } asked)
        {
            return;
        }
        var other = item.Table.Manifest.RomNames.FirstOrDefault();
        try
        {
            VpmuRoms.UndoOtherVersion(item.Table, asked);
            TableInstaller.SaveManifest(item.Table);
            App.Status.Text =
                $"{item.Title} asks for {asked} again. {other}.zip is still in its ROM folder.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            App.Status.Text = "Couldn't change the ROM version: " + e.Message;
        }
        App.Library.RefreshTable(item.Table);
    }
}
