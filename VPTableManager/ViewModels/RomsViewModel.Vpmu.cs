using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.Input;
using VPTableManager.Models;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

// ROMs for tables that run with VPMU. Stern SPIKE 2 sets are made here, from the SD card images on Stern's site. So
// are other makers' whose download is known (VpmuUpdate). For the rest, the player picks the file.
public sealed partial class RomsViewModel
{
    /// <summary>The SPIKE 2 set the table's script asks for; null when the table isn't one.</summary>
    static Spike2Set? AskedSet(InstalledTable t) =>
        t.Manifest.UsesVpmu
            ? Spike2Sets.Find(t.Manifest.RomAlias ?? t.Manifest.RomNames.FirstOrDefault())
            : null;

    /// <summary>GET ROM has something to offer after an install: a catalog download, or a set to make with VPMU.</summary>
    internal bool HasRomToGet(InstalledTable t) =>
        t.MissingRoms.Count > 0 && (t.Manifest.UsesVpmu || FindRomSource(t) != null);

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

    /// <summary>What to do with a set instead of adding it to the table that asked. Returns what the job says at the end.</summary>
    internal delegate Task<string> UseSet(string file, Spike2Set set, JobItem job);

    /// <summary>Gets a set to convert a table with, the same way GET ROM does.</summary>
    internal async Task GetSetForAsync(InstalledTable table, Spike2Set asked, UseSet use)
    {
        Func<Task>? next;
        await _vpmuAsking.WaitAsync();
        try
        {
            next = await AskSpike2RomAsync(table, asked, use);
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

    Task<Func<Task>?> AskVpmuRomAsync(InstalledTable table) =>
        AskedSet(table) is { } asked
            ? AskSpike2RomAsync(table, asked, null)
            : AskOtherVpmuRomAsync(table);

    /// <summary>Works out where the set can come from, and asks the player. Returns what to do next, if anything.</summary>
    async Task<Func<Task>?> AskSpike2RomAsync(InstalledTable table, Spike2Set asked, UseSet? use)
    {
        var game = table.Manifest.GameName;
        if (!await EnsureVpmuAsync(game))
        {
            return null;
        }
        if (use != null && FindSet(asked) is { } mine)
        {
            return () => RunVpmuJobAsync(table, asked, asked, null, mine, use);
        }
        if (use == null && await ShareInstalledSetAsync(table, asked))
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
                && await VpmuRoms.KnownSetsAsync(Settings) is { Count: > 0 } known
                && !known.ContainsKey(offer.Set.BuiltName)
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
            return only == 0 ? await PickVpmuRomAsync(table, asked, use) : null;
        }

        var downloads = App.Downloads.Assisted.DownloadsDir;
        // The other version may be in a table's folder already.
        var there = FindSet(offer.Set) ?? ImageIn(downloads, offer.Set, size);
        var pick = await Ui.ChoiceAsync(
            $"ROM for {game}",
            Describe(
                table,
                asked,
                offer,
                size,
                downloads,
                there,
                use == null ? table.Folder : Settings.TablesDir,
                converting: use != null
            ),
            [there != null ? "USE IT" : "OPEN STERN'S PAGE", "I HAVE THE FILE…", "CANCEL"]
        );
        return pick switch
        {
            0 => () => RunVpmuJobAsync(table, asked, offer.Set, image, there, use),
            1 => await PickVpmuRomAsync(table, asked, use),
            _ => null,
        };
    }

    /// <summary>
    /// A set for another maker's machine: downloaded and made as Stern's are when the app knows the file, else made
    /// from a file the player picks. Returns what to do next, if anything.
    /// </summary>
    async Task<Func<Task>?> AskOtherVpmuRomAsync(InstalledTable table)
    {
        var game = table.Manifest.GameName;
        if (table.MissingRoms.FirstOrDefault() is not { } rom || !await EnsureVpmuAsync(game))
        {
            return null;
        }
        var there = App
            .Library.AllInstalled.Where(i => i.Table.IsVpx)
            .Select(i => VpmuRoms.PathIn(i.Table, rom))
            .FirstOrDefault(File.Exists);
        if (there != null)
        {
            try
            {
                await Task.Run(() => VpmuRoms.Install(there, table, rom));
                App.Status.Text = $"{game}: added {rom}, which another of your tables has.";
                await AddMissingPartsAsync(table, rom);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                App.Status.Text = $"Couldn't add {rom} from another table: {e.Message}";
            }
            App.Library.RefreshTable(table);
            return null;
        }

        var known = await VpmuRoms.KnownSetsAsync(Settings);
        if (VpmuUpdate.Find(rom) is { } update && (known.Count == 0 || known.ContainsKey(rom)))
        {
            var have = UpdateIn(App.Downloads.Assisted.DownloadsDir, update);
            (string Name, long? Size)? latest = null;
            if (have == null)
            {
                App.Status.Text = "Looking at the maker's page…";
                latest = await update.OfferedAsync(CancellationToken.None);
                App.Status.Text = "";
            }
            var sure = have != null && update.HasVersion(Path.GetFileName(have)) == true;
            var choice = await Ui.ChoiceAsync(
                $"ROM for {game}",
                $"{game} needs {rom}"
                    + (known.TryGetValue(rom, out var name) ? $" ({name})" : "")
                    + ". VPMU makes it from the machine's software.\n\n"
                    + (
                        have != null
                            ? $"The file is already in your downloads folder: {Path.GetFileName(have)}."
                                + (sure ? "" : " Its name doesn't say which version it is.")
                        : latest is { } file
                            ? (
                                update.HasVersion(file.Name) == false
                                    ? $"The maker's page has {file.Name}, which looks like another version. The table can't use another version."
                                    : $"Download this file from the maker's page:\n{file.Name}\nThe app picks it up when it's saved."
                            )
                                + (
                                    file.Size is { } size
                                        ? $" The download is {DiskUsage.Format(size)}, and the ROM set is about as big."
                                        : ""
                                )
                        : $"Download the file from the maker's page. Its name is like this, where * is the version:\n{update.Files}\n"
                            + "Take the version named above. The page may have others, which the table can't use. "
                            + "The app picks the file up when it's saved. It can be several gigabytes, and the ROM set is about as big."
                    )
                    + (
                        update.Locked
                            ? $"\n\nThe file is locked with a {update.KeyWord}. You have to get the {update.KeyWord} yourself. The app asks for it when it has the file."
                            : ""
                    )
                    + (
                        update.PartsMb > 0
                            ? $"\n\nVPMU may also download what the game runs on, such as Python or a game engine's player, from its maker (up to about {DiskUsage.Format(update.PartsMb * 1024L * 1024)})."
                            : ""
                    )
                    + "\n\nThe software belongs to the machine's maker, and the maker's terms apply to it.",
                have == null ? ["OPEN MAKER'S PAGE", "I HAVE THE FILE…", "CANCEL"]
                    : sure ? ["USE IT", "I HAVE THE FILE…", "CANCEL"]
                    : ["USE IT", "I HAVE THE FILE…", "CANCEL", "OPEN MAKER'S PAGE"]
            );
            if (choice == 3)
            {
                have = null; // that file may be another version
                choice = 0;
            }
            if (choice == 1)
            {
                have = await Ui.PickFileAsync(
                    $"Choose the machine's software ({update.Files}), or the ROM set {rom}.zip",
                    $"*{Path.GetExtension(update.Files)};*.zip",
                    startFolder: App.Downloads.Assisted.DownloadsDir
                );
            }
            return choice == 0 || (choice == 1 && have != null)
                ? () => RunVpmuUpdateJobAsync(table, update, have)
                : null;
        }
        var page = VpmuUpdate.PageFor(rom);
        var text =
            $"{game} needs {rom}"
            + (known.TryGetValue(rom, out var title) ? $" ({title})" : "")
            + ". VPMU makes it from the machine's software, which you get from its maker. The version has to match.\n\n"
            + (
                known.Count > 0 && title == null
                    ? "The VPMU you have doesn't list this set. A newer VPMU may.\n\n"
                : rom.StartsWith("ccr_", StringComparison.OrdinalIgnoreCase)
                    ? "Chicago Gaming's site has no download for Cactus Canyon.\n\n"
                : page != null
                    ? "The maker's page has it. This game needs more than one file, or more than one key, so make the ROM set in the VPMU app.\n\n"
                : ""
            )
            + (
                page != null
                    ? $"VPMU's list says which files it needs. When the set is finished, pick {rom}.zip here."
                    : $"If you have the file, or the finished ROM set {rom}.zip, pick it here. "
                        + "If the game needs more than one file, or a key, make the set in the VPMU app first. VPMU's list says what each game needs."
            );
        List<string> choices = [page != null ? "I HAVE THE ROM SET…" : "I HAVE THE FILE…", "VPMU'S LIST", "CANCEL"];
        if (page != null)
        {
            choices.Add("OPEN MAKER'S PAGE");
        }
        while (true)
        {
            var pick = await Ui.ChoiceAsync(
                $"ROM for {game}",
                text,
                [.. choices]
            );
            if (pick is 1 or 3)
            {
                Ui.OpenExternal(pick == 1 ? VpmuRoms.HelpUrl : page!);
                continue; // the question stays up
            }
            var file =
                pick == 0
                    ? await Ui.PickFileAsync(
                        $"Choose the machine's software, or the ROM set {rom}.zip",
                        "*.zip;*.7z;*.img;*.iso;*.raw;*.bin;*.pkg;*.gz",
                        startFolder: App.Downloads.Assisted.DownloadsDir
                    )
                    : null;
            return file != null
                ? () => RunVpmuUpdateJobAsync(table, new VpmuUpdate(rom, "*", ""), file)
                : null;
        }
    }

    /// <summary>
    /// The download and the build for another maker's set, as a job. With <paramref name="have"/>, that file is used
    /// and nothing is downloaded.
    /// </summary>
    async Task RunVpmuUpdateJobAsync(InstalledTable table, VpmuUpdate update, string? have)
    {
        var game = table.Manifest.GameName;
        var job = new JobItem($"ROM for {game}")
        {
            FileNames = [update.Rom],
            FileTypes = [Path.GetExtension(update.Files).ToLowerInvariant()],
            TakesFile = update.IsFile,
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
        string? set = null;
        try
        {
            var file =
                have
                ?? await App.Downloads.WithBrowserPageSlotAsync(
                    job,
                    () => App.Downloads.Assisted.WaitForFileAsync(update.Page, job, update.Files)
                );
            // A finished set is named after its ROM. Anything else is the machine's software.
            var finished = Regex.IsMatch(
                Path.GetFileName(file),
                $@"^{Regex.Escape(update.Rom)}( \(\d+\))?\.zip$",
                RegexOptions.IgnoreCase
            );
            if (finished)
            {
                set = file;
            }
            else
            {
                string? key = null;
                if (update.Locked)
                {
                    job.Report($"{Path.GetFileName(file)} is locked. Waiting for its {update.KeyWord}…");
                    key = await Ui.AskTextAsync(
                        $"The {update.KeyWord} for {Path.GetFileName(file)}",
                        $"This file is locked. Type or paste its {update.KeyWord}{(update.Lock == VpmuUpdate.LockKind.Key ? ": 32 characters, or 64 hex digits" : "")}. It goes to VPMU for this ROM set only, and isn't saved.",
                        "",
                        "MAKE THE ROM SET"
                    );
                    if (string.IsNullOrWhiteSpace(key))
                    {
                        throw new InvalidOperationException(
                            $"no {update.KeyWord} was given. {Path.GetFileName(file)} was kept: use GET ROM again when you have it."
                        );
                    }
                }
                set = await VpmuRoms.BuildAsync(
                    Settings,
                    file,
                    Path.Combine(table.Folder, "pinmame"),
                    job.Report,
                    job.ProgressReporter,
                    job.Cts.Token,
                    key,
                    VpmuSetup.PluginDir(Settings)
                );
            }
            var made = Regex.Replace(Path.GetFileNameWithoutExtension(set), @" \(\d+\)$", "");
            if (!made.Equals(update.Rom, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"that's {made}, and this table needs {update.Rom}. Nothing was installed."
                );
            }

            job.Report("Installing the ROM set…");
            await Task.Run(() => VpmuRoms.Install(set, table, update.Rom));
            App.Library.RefreshTable(TableInstaller.Fresh(table));
            if (finished)
            {
                job.Report("Checking what the game runs on…");
                if (await AddMissingPartsAsync(table, update.Rom) is { } problem)
                {
                    throw new InvalidOperationException(problem);
                }
            }
            job.Finish($"✓ Installed {update.Rom}. Ready to play.");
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
            if (set != null)
            {
                await Task.Run(() => VpmuRoms.Discard(set));
            }
            App.Downloads.FinishPending(job);
        }
    }

    /// <summary>
    /// A set VPMU didn't make here may lack what its game runs on, such as Python: the table then starts, but nothing
    /// works. Has VPMU check, and download what's missing if the player agrees.
    /// </summary>
    /// <returns>What's wrong; null when the game has what it needs.</returns>
    async Task<string?> AddMissingPartsAsync(InstalledTable table, string rom)
    {
        var set = VpmuRoms.PathIn(table, rom);
        if (VpmuSetup.PluginDir(Settings) is not { } plugin || !File.Exists(set))
        {
            return null;
        }
        var game = table.Manifest.GameName;
        string? problem = null;
        try
        {
            var (parts, _) = await VpmuRoms.CheckPartsAsync(Settings, set, plugin, fetch: false, default);
            if (parts != VpmuRoms.Parts.Missing)
            {
                return null; // ready, or a set VPMU doesn't check this way
            }
            if (
                await Ui.ConfirmAsync(
                    $"What {game} runs on",
                    $"{game} also needs a program it runs on, such as Python or Unity's player. The table won't work without it. "
                        + "VPMU can download it from its maker (usually under 50 MB) and install it in its plugin folder.",
                    "Download it"
                )
            )
            {
                App.Status.Text = $"VPMU is downloading what {game} runs on…";
                (parts, var reason) = await VpmuRoms.CheckPartsAsync(Settings, set, plugin, fetch: true, default);
                problem =
                    parts == VpmuRoms.Parts.Ready
                        ? null
                        : $"{rom} is installed, but VPMU couldn't install what {game} runs on. {reason}";
            }
            else
            {
                problem = $"{rom} is installed, but {game} won't work until you add what it runs on. Use Add ROM again.";
            }
        }
        catch (Exception e)
            when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            problem = $"{rom} is installed, but VPMU couldn't check it: {e.Message}";
        }
        App.Status.Text = problem ?? $"{game} is ready to play.";
        return problem;
    }

    /// <summary>What the player is told before anything is downloaded.</summary>
    static string Describe(
        InstalledTable table,
        Spike2Set asked,
        Spike2Offer offer,
        long? size,
        string downloads,
        string? there,
        string target,
        bool converting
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
                converting
                    ? $"Stern's page doesn't have {asked.Version}. It has {offer.Set.Version} of the same edition. The copy is made for "
                        + "that one, and should run with it, but some lamps, coils or modes may be wrong."
                : $"Stern's page doesn't have {asked.Version}. It has {offer.Set.Version} of the same edition. The table should run with "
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
            var tableDrive = TableImport.FreeSpace(target);
            var sameDrive = string.Equals(
                Path.GetPathRoot(Path.GetFullPath(downloads)),
                Path.GetPathRoot(Path.GetFullPath(target)),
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

    /// <summary>The newest file in this folder that this set can be made from, going by its name; or null.</summary>
    static string? UpdateIn(string folder, VpmuUpdate update)
    {
        try
        {
            return !Directory.Exists(folder)
                ? null
                : Directory
                    .EnumerateFiles(folder)
                    .Where(f =>
                        update.IsFile(Path.GetFileName(f))
                        && update.HasVersion(Path.GetFileName(f)) != false
                        && IsWhole(f)
                    )
                    .MaxBy(File.GetLastWriteTimeUtc);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>No browser is still writing it. Firefox keeps an empty file, and the data in a .part beside it.</summary>
    static bool IsWhole(string file)
    {
        if (new FileInfo(file).Length == 0 || File.Exists(file + ".part"))
        {
            return false;
        }
        try
        {
            using var _ = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            return true;
        }
        catch (IOException)
        {
            return false; // open for writing
        }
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
    async Task<Func<Task>?> PickVpmuRomAsync(
        InstalledTable table,
        Spike2Set asked,
        UseSet? use = null
    )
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
        return () => RunVpmuJobAsync(table, asked, asked, null, file, use);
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
    /// <param name="use">What to do with the set; null adds it to the table.</param>
    async Task RunVpmuJobAsync(
        InstalledTable table,
        Spike2Set asked,
        Spike2Set agreed,
        SternCard? image,
        string? have,
        UseSet? use = null
    )
    {
        var job = new JobItem(
            use == null
                ? $"ROM for {table.Manifest.GameName}"
                : $"Convert {table.Manifest.GameName} to VPMU"
        )
        {
            FileNames = [agreed.Name],
            FileTypes = [".zip"],
            TakesFile = name => SternCards.IsImageOf(name, agreed),
        };
        App.Downloads.Jobs.Insert(0, job);
        // A conversion isn't resumed after a restart: started again, it finds the image in the downloads folder.
        if (use == null)
        {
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
        }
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
                if (use != null && !File.Exists(table.TablePath))
                {
                    throw new InvalidOperationException(
                        $"{table.Manifest.GameName} isn't there any more. {Path.GetFileName(file)} was kept."
                    );
                }
                source = await VpmuRoms.BuildAsync(
                    Settings,
                    file,
                    // A converted copy goes in the tables folder. The table it's made from isn't touched.
                    use == null ? Path.Combine(table.Folder, "pinmame") : Settings.TablesDir,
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
                        + "it, but lamps, coils or modes may be wrong."
                        + (use == null ? " You can undo this in the table's ⋯ menu." : ""),
                    "Use it"
                )
            )
            {
                throw new OperationCanceledException();
            }

            if (use != null)
            {
                job.Finish(await use(source, set, job));
                return;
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
