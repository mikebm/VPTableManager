using CommunityToolkit.Mvvm.Input;
using VPTableManager.Models;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

// My Tables → ADD A TABLE FILE…, files dragged onto the window, and Manually update table… in a card's ⋯ menu: install a table zip
// (or .vpx / .fpt) you already downloaded yourself.
// Which table it is comes from the catalog (guessed from the file name, you confirm), so it gets its ROM,
// add-ons, art and updates like a table installed from Get Tables.
public sealed partial class LibraryViewModel
{
    /// <summary>
    /// At startup, waits for the list of tables and then the catalog, for a job that needs them. The status line says
    /// that <paramref name="what"/> is next.
    /// </summary>
    internal async Task WaitForCatalogAsync(string what)
    {
        if (IsLoaded && App.Catalog.AllGames.Count > 0)
        {
            await App.Catalog.FreshenAsync();
            return;
        }

        var waiting = $"{what} is next, once your tables have been checked…";
        App.Status.Text = waiting;
        await Ready;
        if (App.Catalog.AllGames.Count == 0) // else a saved catalog is in, and a newer one may be downloading
        {
            await App.Catalog.LoadingDoneAsync();
        }
        if (App.Status.Text == waiting)
        {
            App.Status.Text = "";
        }
    }

    [RelayCommand]
    async Task AddTableFileAsync()
    {
        var downloads = App.Downloads.Assisted.DownloadsDir;
        if (
            await Ui.PickFileAsync(
                "Choose the table you downloaded",
                string.Join(";", TableFileMatch.Extensions.Select(e => "*" + e)),
                startFolder: downloads
            )
            is not { } file
        )
        {
            return;
        }

        await ImportFilesAsync([file]);
    }

    /// <summary>
    /// The questions for a table zip (or .fpt, or remix patch). Returns the install to start, given the one
    /// before it; null when nothing is to be installed.
    /// </summary>
    async Task<Func<Task, Task>?> AskAboutArchiveAsync(string file)
    {
        var fp = TableFileMatch.IsFuturePinball(file);
        if (fp && string.IsNullOrWhiteSpace(Settings.FpDir))
        {
            await Ui.ChoiceAsync(
                "Future Pinball isn't set up",
                "Set the Future Pinball folder on the Setup tab first.",
                ["OK"]
            );
            return null;
        }

        await WaitForCatalogAsync(Path.GetFileName(file));

        // Which table is it?
        var name = Path.GetFileName(file);
        if (await AskWhichTableAsync(file) is not { } which)
        {
            return null;
        }

        var (game, tf) = which;

        // A VPU Remix (.dif) is made by patching a table you have: it may replace that table or go in beside it.
        // A remix already made into a .vpx (with the VPURemix tool) installs like any table.
        var remix =
            !fp && (await Task.Run(() => VpuRemix.IsPatchOnly(file)) ?? VpuRemix.IsRemix(tf));
        var bases = fp
            ? []
            // The entry the file was matched to comes first: for a .dif named after its original, that's the base.
            : App
                .Catalog.RemixBases(game, tf)
                .OrderByDescending(b => b.Exact)
                .ThenByDescending(b => b.Table.Manifest.TableFileId == tf.Id)
                .ToList();
        if (
            remix
            && await App.Catalog.PickRemixBaseAsync($"{game.Name}: VPU Remix", bases) is { } ordered
        )
        {
            bases = ordered;
        }
        else if (remix && bases.Count > 0)
        {
            return null; // cancelled
        }
        InstalledTable? replacing;
        var installed = false; // a new table beside one you have
        if (remix)
        {
            if (bases.Count == 0)
            {
                await Ui.ChoiceAsync(
                    $"{game.Name}: VPU Remix",
                    "This remix is a patch for another table, not a table. Install the table it patches first "
                        + "(the exact version it was made from; the remix's ReadMe links it), then add this file again.",
                    ["OK"]
                );
                return null;
            }

            var pick = await App.Catalog.AskNewOrReplaceAsync(
                $"{game.Name}: VPU Remix",
                $"The remix is made by patching your {bases[0].Table.Manifest.GameName} "
                    + $"({Path.GetFileName(bases[0].Table.TablePath)}).",
                bases[0].Table,
                "\n\nIf the patch doesn't fit your copy, nothing is installed."
            );
            if (pick < 0)
            {
                return null;
            }

            replacing = pick == 1 ? bases[0].Table : null;
            // Replacing a table puts the remix made from that table in its place, never one made from another.
            if (replacing != null)
            {
                bases = [bases[0]];
            }

            // A .dif matched to a catalog entry that isn't a remix (likely the base: patches are named after it)
            // mustn't take that entry's id: it would install into the base's folder and be "updated" back to it.
            if (!VpuRemix.IsRemix(tf))
            {
                tf = new VpsTableFile
                {
                    Id = "",
                    TableFormat = "VPX",
                    Features = [VpuRemix.Feature],
                    ImgUrl = tf.ImgUrl,
                };
            }
        }
        else
        {
            await Ready; // the tables already installed, and their names
            var engine = fp ? TableManifest.FuturePinball : TableManifest.Vpx;
            if (await AskReplaceOrNewAsync(game, engine) is not { } choice)
            {
                return null;
            }

            replacing = choice.Replacing;
            installed = choice.Installed;
        }

        if (replacing != null && _replacingWaiting.Contains(replacing.TablePath))
        {
            await Ui.ChoiceAsync(
                "Not added",
                $"{Path.GetFileName(file)}\n\nAn earlier file is already replacing {replacing.Manifest.GameName}. "
                    + "Add this one again once that's installed.",
                ["OK"]
            );
            return null;
        }

        // A new table beside one you have, or one still waiting to be installed, needs a name of its own.
        string? newName = null;
        if (replacing == null && (installed || _gamesWaiting.Contains(GameKey(game))))
        {
            newName = await AskNewNameAsync(file, game.Name);
            if (newName == null)
            {
                return null;
            }
        }

        return Queued(
            file,
            game,
            tf,
            replacing,
            newName,
            bases.Select(b => b.SourcePath).ToList(),
            remix
        );
    }

    /// <summary>
    /// The install the questions led to, to be started once they're all answered. The new name, or the table to
    /// be replaced, is held from now until it's done.
    /// </summary>
    Func<Task, Task> Queued(
        string file,
        VpsGame game,
        VpsTableFile tf,
        InstalledTable? replacing,
        string? newName,
        IReadOnlyList<string> bases,
        bool remix,
        bool byHand = false
    )
    {
        var held = replacing == null ? _namesWaiting : _replacingWaiting;
        var key = replacing?.TablePath ?? newName ?? game.Name;
        held.Add(key);
        var newGame = replacing == null ? GameKey(game) : null;
        if (newGame != null)
        {
            _gamesWaiting.Add(newGame);
        }

        return async after =>
        {
            try
            {
                await InstallFileAsync(
                    file,
                    game,
                    tf,
                    replacing,
                    bases,
                    remix,
                    customName: newName,
                    after: after,
                    byHand: byHand
                );
            }
            finally
            {
                held.Remove(key);
                if (newGame != null)
                {
                    _gamesWaiting.Remove(newGame);
                }
            }
        };
    }

    static string GameKey(VpsGame game) => string.IsNullOrEmpty(game.Id) ? game.Name : game.Id;

    void Start(Func<Task, Task> install) => _imports = Task.WhenAll(_imports, install(_imports));

    /// <summary>The table as it's installed now, or null when it's gone.</summary>
    InstalledTable? CurrentTable(InstalledTable table) =>
        _allInstalled
            .Select(i => i.Table)
            .FirstOrDefault(t => TableInstaller.SameTable(t, table) && File.Exists(t.TablePath))
        ?? (table.IsIncomplete ? table : null);

    /// <summary>
    /// When the game is already installed, asks whether the file replaces one of those tables or goes in as a new one.
    /// Replacing is null for a new table; Installed says whether there was one to ask about. Null when cancelled.
    /// </summary>
    async Task<(InstalledTable? Replacing, bool Installed)?> AskReplaceOrNewAsync(
        VpsGame game,
        string engine
    )
    {
        var matches = _allInstalled
            .Select(i => i.Table)
            .Where(t =>
                t.Manifest.Engine == engine
                // Not in the catalog: the name is all there is to go by.
                && (
                    string.IsNullOrEmpty(game.Id)
                        ? string.Equals(
                            t.Manifest.GameName,
                            game.Name,
                            StringComparison.OrdinalIgnoreCase
                        )
                        : t.Manifest.GameId == game.Id
                )
            )
            .ToList();
        if (matches.Count == 0)
        {
            return (null, false);
        }

        // One an earlier import is about to replace can't be picked again, but it's still installed.
        var open = matches.Where(t => !_replacingWaiting.Contains(t.TablePath)).ToList();

        string Button(InstalledTable t) =>
            "REPLACE "
            + (
                matches.Count(o => o.Manifest.GameName == t.Manifest.GameName) > 1
                    ? Path.GetFileName(t.TablePath)
                    : t.Manifest.GameName
            ).ToUpperInvariant();

        var have = string.Join(
            "\n",
            matches.Select(t => $"{t.Manifest.GameName}  ({Path.GetFileName(t.TablePath)})")
        );
        var message =
            $"You have:\n{have}\n\nAdd this file as a new table, or replace? Replacing keeps the table's name, ROMs, "
            + "high scores and settings.";
        if (matches.Any(t => t.Manifest.RemixOriginal != null))
        {
            message += " Replacing a remix also removes the original kept beside it.";
        }

        var pick = await Ui.ChoiceAsync(
            $"{game.Name} is already installed",
            message,
            ["NEW TABLE", .. open.Select(Button), "CANCEL"]
        );
        if (pick == 0)
        {
            return (null, true);
        }

        return pick > 0 && pick <= open.Count ? (open[pick - 1], true) : null;
    }

    /// <summary>
    /// Installs a table file you picked as a Downloads job: a new table, or in place of <paramref name="replacing"/>
    /// (an update, or a remix put in its place). <paramref name="bases"/>: the files a remix's patch is applied to.
    /// </summary>
    async Task InstallFileAsync(
        string file,
        VpsGame game,
        VpsTableFile tf,
        InstalledTable? replacing,
        IReadOnlyList<string> bases,
        bool remix,
        string? customName = null,
        Task? after = null,
        bool byHand = false
    )
    {
        var name = Path.GetFileName(file);
        var title = customName ?? game.Name;
        // An update may have renamed the table's file while the questions were open.
        if (replacing != null && CurrentTable(replacing) is var current)
        {
            if (current == null)
            {
                App.Status.Text =
                    $"{replacing.Manifest.GameName} has changed or is gone: add the file again.";
                return;
            }

            replacing = current;
        }
        // Replacing: an update, ROM fetch or add-on running for the table would be writing into the same folder.
        if (replacing != null && !App.Status.TryBeginBusy(replacing.TablePath))
        {
            App.Status.Text =
                $"{game.Name} has a job running (see Downloads): wait for it, then add the file again.";
            return;
        }

        var verb =
            replacing == null ? ""
            : remix ? "Replace with remix: "
            : "Replace: ";
        var job = new JobItem($"{verb}{title} — from {name}") { FileNames = [title] };
        App.Downloads.Jobs.Insert(0, job);
        try
        {
            if (after is { IsCompleted: false })
            {
                job.Report("Waiting for the import before it…");
                await after.WaitAsync(job.Cts.Token);
            }

            job.Report("Installing files…");
            var installed = await TableInstaller.InstallAsync(
                file,
                game,
                tf,
                Settings,
                job.Report,
                job.Cts.Token,
                replacing,
                bases,
                customName,
                byHand
            );
            App.Play.QueueVrPatchCheck(installed.TablePath);
            var getRom = App.Roms.HasRomToGet(installed);
            job.Finish(
                (
                    installed.MissingRoms.Count == 0 ? "✓ Installed. Ready to play."
                    : getRom ? "✓ Installed. Getting its ROM next (see below)."
                    : "✓ Installed. Its ROM isn't in the catalog; use Add ROM in My Tables."
                ) + installed.InstallNote
            );
            RefreshTable(replacing, installed);
            App.Catalog.ApplyFilter(preserveSelection: true);
            if (getRom)
            {
                // Its ROM fetch marks the table busy itself.
                ReleaseReplacing();
                _ = App.Roms.GetRomAsync(installed);
            }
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
            ReleaseReplacing();
        }

        void ReleaseReplacing()
        {
            if (replacing != null)
            {
                App.Status.EndBusy(replacing.TablePath);
                replacing = null;
            }
        }
    }

    readonly Queue<string> _picked = new();
    bool _askingAboutPicked;

    /// <summary>Names given to tables that are still waiting to be copied.</summary>
    readonly HashSet<string> _namesWaiting = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The games of new tables still waiting to be installed.</summary>
    readonly List<string> _gamesWaiting = [];

    /// <summary>The paths of tables that imports still waiting to be copied will replace.</summary>
    readonly HashSet<string> _replacingWaiting = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The imports started so far: each one waits for those before it.</summary>
    Task _imports = Task.CompletedTask;

    static readonly string[] DroppedExtensions = [".vpx", ".zip", ".rar", ".7z"];

    /// <summary>Whether a file or folder dragged onto the window can be installed from.</summary>
    internal static bool CanDrop(string path) =>
        DroppedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)
        || Directory.Exists(path);

    /// <summary>More .vpx files than this in the folders under a dragged one is a library, not a table.</summary>
    const int MostUnderOneFolder = 10;

    /// <summary>Files and folders dragged onto the window.</summary>
    internal async Task ImportDroppedAsync(IReadOnlyList<string> paths)
    {
        List<string> files = [];
        List<string> problems = [];
        foreach (var path in paths)
        {
            if (!Directory.Exists(path))
            {
                if (CanDrop(path) && File.Exists(path))
                {
                    files.Add(path);
                }

                continue;
            }

            var found = await Task.Run(() => TableInstaller.VpxIn(path, MostUnderOneFolder + 1));
            var folder = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
            if (found.Count == 0)
            {
                problems.Add($"{folder}: there's no .vpx file in it.");
            }
            else if (
                found.Count > MostUnderOneFolder
                && !string.Equals(
                    Path.GetDirectoryName(found[0]),
                    Path.TrimEndingDirectorySeparator(path),
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                problems.Add(
                    $"{folder}: it holds too many tables. Drag in one table's folder at a time."
                );
            }
            else
            {
                files.AddRange(found);
            }
        }

        if (problems.Count > 0)
        {
            await Ui.ChoiceAsync("Not imported", string.Join("\n\n", problems), ["OK"]);
        }

        await ImportFilesAsync(files);
    }

    /// <summary>
    /// Table files dragged onto the window or picked with ADD A TABLE FILE. You pick which catalog table each is and
    /// its version; then whether it replaces one you have, or else what to call it. All the questions come first, so
    /// none waits for a copy; the tables are then installed one at a time.
    /// </summary>
    internal async Task ImportFilesAsync(IEnumerable<string> files)
    {
        foreach (var f in files)
        {
            _picked.Enqueue(f);
        }
        if (_askingAboutPicked)
        {
            return; // the loop below, already running, gets to them
        }

        _askingAboutPicked = true;
        List<Func<Task, Task>> answered = [];
        try
        {
            while (_picked.TryDequeue(out var file))
            {
                var install = file.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase)
                    ? await AskAboutVpxAsync(file)
                    : await AskAboutArchiveAsync(file);
                if (install != null)
                {
                    answered.Add(install);
                }
            }
        }
        finally
        {
            _askingAboutPicked = false;
            answered.ForEach(Start);
        }
    }

    /// <summary>The questions for a .vpx. Returns the install to start, or null when cancelled.</summary>
    async Task<Func<Task, Task>?> AskAboutVpxAsync(string file)
    {
        await WaitForCatalogAsync(Path.GetFileName(file));
        await Ready; // the names already taken
        if (
            await AskWhichTableAsync(file, dropped: true) is not { } which
            || await AskReplaceOrNewAsync(which.Game, TableManifest.Vpx) is not { } choice
        )
        {
            return null;
        }

        // A replaced table keeps its name.
        var newName =
            choice.Replacing?.Manifest.GameName ?? await AskNewNameAsync(file, which.Game.Name);
        return newName == null
            ? null
            : Queued(file, which.Game, which.TableFile, choice.Replacing, newName, [], false);
    }

    /// <summary>
    /// ⋯ → Manually update table…, for a table with no update checks: installs a file you downloaded in its place. It
    /// keeps its name and catalog link, so there's nothing to ask but which file.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    async Task UpdateFromFileAsync(InstalledItem item)
    {
        var table = item.Table;
        var m = table.Manifest;
        string[] extensions = [table.IsVpx ? ".vpx" : ".fpt", ".zip", ".rar", ".7z"];
        if (
            await Ui.PickFileAsync(
                $"Choose the new version of {m.GameName}",
                string.Join(";", extensions.Select(e => "*" + e)),
                startFolder: App.Downloads.Assisted.DownloadsDir
            )
            is not { } file
        )
        {
            return;
        }

        var name = Path.GetFileName(file);
        if (
            string.Equals(
                Path.GetFullPath(file),
                Path.GetFullPath(table.TablePath),
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            await Ui.ChoiceAsync(
                "That's the installed table",
                $"{name} is the file this table already uses. Choose the new version.",
                ["OK"]
            );
            return;
        }

        var message =
            $"Replace {Path.GetFileName(table.TablePath)} with {name}?\n\nThe table keeps its name, ROMs, high "
            + "scores and settings.";
        if (
            await Ui.ChoiceAsync($"Update {m.GameName}", message, ["UPDATE TABLE", "CANCEL"]) != 0
            || _replacingWaiting.Contains(table.TablePath)
        )
        {
            return;
        }

        var game =
            App.Catalog.CatalogGame(m.GameId)
            ?? new VpsGame
            {
                Id = m.GameId,
                Name = m.OriginalName ?? m.GameName,
                Manufacturer = m.Manufacturer,
                Year = m.Year,
            };
        // None of the catalog's versions, so no update checks. What it's tagged with (VR, Hybrid) still applies.
        var tf = new VpsTableFile
        {
            Id = "",
            TableFormat = table.IsVpx ? "VPX" : "FP",
            Features = m.Features,
            ImgUrl = m.ImgUrl,
        };
        var vpx = file.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase);
        Start(Queued(file, game, tf, table, vpx ? m.GameName : null, [], false, byHand: true));
    }

    /// <summary>What to call a dropped table: a name no other table has. Null when cancelled.</summary>
    async Task<string?> AskNewNameAsync(string file, string suggested)
    {
        bool Taken(string n) =>
            _namesWaiting.Contains(n)
            || _allInstalled.Any(i =>
                string.Equals(i.Table.Manifest.GameName, n, StringComparison.OrdinalIgnoreCase)
            );

        var start = suggested;
        for (var n = 2; Taken(start); n++)
        {
            start = $"{suggested} ({n})";
        }

        var message = $"{Path.GetFileName(file)}\n\nWhat should this table be called?";
        while (true)
        {
            var typed = await Ui.AskTextAsync("Name the table", message, start, "IMPORT");
            if (typed == null)
            {
                return null;
            }

            var clean = string.Join(
                ' ',
                typed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            );
            if (clean != "" && !Taken(clean))
            {
                return clean;
            }

            message =
                clean == ""
                    ? "Type a name for the table."
                    : $"You already have a table called “{clean}”. Choose another name.";
            start = clean == "" ? start : clean;
        }
    }

    const string SearchButton = "SEARCH THE CATALOG…";
    const string NotInCatalogButton = "NOT IN THE CATALOG";

    /// <summary>
    /// The catalog game and table file (version) the file is: one of the guesses from its name, or one found by
    /// searching the catalog as in Get Tables; or a stand-in entry when it isn't in the catalog. Null when cancelled.
    /// </summary>
    async Task<(VpsGame Game, VpsTableFile TableFile)?> AskWhichTableAsync(
        string file,
        bool dropped = false
    )
    {
        var name = Path.GetFileName(file);
        var games = App.Catalog.AllGames;
        var guesses = TableFileMatch.Guess(file, games);
        // A dragged table with a vptm.json already says which game it is: offer that first.
        if (
            dropped
            && TableInstaller.ManifestBeside(file) is { GameId: not "" } beside
            && games.FirstOrDefault(g => g.Id == beside.GameId) is { } known
        )
        {
            guesses = [known, .. guesses.Where(g => g != known)];
        }
        List<string> buttons =
        [
            .. guesses.Select(g => g.DisplayTitle),
            .. (games.Count > 0 ? new[] { SearchButton } : []),
            NotInCatalogButton,
            "CANCEL",
        ];
        var message =
            dropped ? DroppedQuestion(name, games.Count, guesses.Count)
            : games.Count == 0
                ? $"{name}\n\nThe catalog hasn't loaded, so this table can't be matched to it. Install it under its file name? It won't get ROM downloads, add-ons or update checks from the catalog."
            : guesses.Count == 0
                ? $"{name}\n\nNo catalog table matches this file name. Search the catalog for it, so it gets its ROM, add-ons and updates. "
                    + "Not in the catalog? It's installed under its file name, without ROM downloads, add-ons or update checks."
            : $"{name}\n\nPick the table it is, so it gets its ROM, add-ons and updates from the catalog. "
                + "Not listed? Search the catalog for it.";
        while (true)
        {
            var pick = await Ui.ChoiceAsync("Which table is this?", message, [.. buttons]);
            if (pick < 0 || buttons[pick] == "CANCEL")
            {
                return null;
            }

            if (buttons[pick] == NotInCatalogButton)
            {
                return TableFileMatch.NotInCatalog(file);
            }

            var game =
                buttons[pick] == SearchButton
                    ? await SearchCatalogAsync(
                        file,
                        name,
                        // Start from the likeliest name: its game shows up with the others that share it.
                        guesses.FirstOrDefault()?.Name
                            ?? ""
                    )
                    : guesses[pick];
            if (game == null)
            {
                continue; // back to the guesses
            }

            var version = dropped
                ? AskVersionOrCustomAsync(game, file, customFirst: true)
                : AskWhichVersionAsync(game, file);
            if (await version is { } tf)
            {
                return (game, tf);
            }
        }
    }

    /// <summary>"Which table is this?" for a dragged table.</summary>
    static string DroppedQuestion(string name, int games, int guesses) =>
        $"{name}\n\n"
        + (
            games == 0
                ? "The catalog hasn't loaded, so this table can't be matched to it. Install it anyway? It won't get ROM downloads or add-ons from the catalog."
            : guesses == 0
                ? "No catalog table matches this file name. Search the catalog for it, so it gets its ROM and add-ons."
            : "Pick the table it is, so it gets its ROM and add-ons from the catalog. Not listed? Search the catalog for it."
        );

    /// <summary>
    /// Which of the game's table files a VPX table is, or Custom version: none of them, so no update checks. Null when
    /// cancelled.
    /// </summary>
    async Task<VpsTableFile?> AskVersionOrCustomAsync(
        VpsGame game,
        string file,
        bool customFirst,
        string? current = null
    )
    {
        var files = TableFileMatch
            .TableFiles(game, file)
            .OrderByDescending(t => current != null && t.Id == current)
            .ToList();
        var custom = AnyVersion(game, file);
        if (files.Count == 0)
        {
            return custom;
        }

        var yours = await Task.Run(() => TableFileGuess.Likely(game, file));
        files.Insert(customFirst ? 0 : files.Count, custom);
        return await Ui.PickAsync(
            "Which table is it?",
            $"{Path.GetFileName(file)}\n\nPick which {game.DisplayTitle} table it is, so it's checked for updates. "
                + "Each one is a separate table, shown with its latest version: go by the author, even if yours is an "
                + "older version. An update replaces the table file. Changed it, or not sure? Pick Custom version.",
            _ =>
                files
                    .Select(t =>
                        (
                            t,
                            t.Id == ""
                                ? "Custom version  ·  no update checks"
                                : PickLabel(t, yours)
                        )
                    )
                    .ToList(),
            "THIS ONE"
        );
    }

    /// <summary>A table file that is none of the game's versions, with one of their pictures for the card.</summary>
    static VpsTableFile AnyVersion(VpsGame game, string file) =>
        new()
        {
            Id = "",
            TableFormat = "VPX",
            ImgUrl = TableFileMatch
                .TableFiles(game, file)
                .Select(t => t.ImgUrl)
                .FirstOrDefault(u => !string.IsNullOrWhiteSpace(u)),
        };

    /// <summary>Search the catalog for the table, as in Get Tables (games with a table of the file's kind). Null when cancelled.</summary>
    Task<VpsGame?> SearchCatalogAsync(string file, string heading, string query) =>
        Ui.PickAsync(
            "Find the table in the catalog",
            $"{heading}\n\nSearch by name, maker, year or author, as in Get Tables.",
            q =>
                TableFileMatch
                    .Search(q, file, App.Catalog.AllGames)
                    .Select(g => (g, $"{g.DisplayTitle}  ·  {TablesLabel(g, file)}"))
                    .ToList(),
            "THIS ONE",
            query
        );

    /// <summary>
    /// ⋯ → Fix table match…: link a table to the catalog game and version it really is, when Add a table file
    /// matched it to the wrong one or it went in as Not in the catalog. Its files stay as they are.
    /// </summary>
    [RelayCommand]
    async Task FixTableMatchAsync(InstalledItem item)
    {
        if (App.Catalog.AllGames.Count == 0)
        {
            await Ui.ChoiceAsync(
                "The catalog hasn't loaded",
                "Fix table match needs the catalog. Try again once Get Tables has loaded it.",
                ["OK"]
            );
            return;
        }

        await App.Catalog.FreshenAsync();
        await MatchOneAsync(item, null);
    }

    /// <summary>
    /// Fix table match for one table. <paramref name="progress"/> ("Table 3 of 40") heads the dialogs when it's
    /// one of several (<see cref="FixUnlinkedNowAsync"/>). False when the search was closed: skipped.
    /// </summary>
    async Task<bool> MatchOneAsync(InstalledItem item, string? progress)
    {
        var games = App.Catalog.AllGames;
        if (!item.CanRename)
        {
            return false;
        }

        var table = item.Table;
        var m = table.Manifest;
        var current = string.IsNullOrEmpty(m.GameId)
            ? null
            : games.FirstOrDefault(g => g.Id == m.GameId);
        var heading =
            current == null
                ? $"“{m.GameName}” isn't linked to the catalog, so it gets no ROM downloads, add-ons or update checks."
                : $"“{m.GameName}” is linked to {current.DisplayTitle}"
                    + (
                        current.TableFiles?.FirstOrDefault(f => f.Id == m.TableFileId) is { } now
                            ? $", {VersionLabel(now)}."
                            : "."
                    );
        if (progress != null)
        {
            heading = $"{progress} · close this window to skip it.\n\n{heading}";
        }
        // Start from the game it's linked to, else the likeliest from its file and folder names.
        var start =
            current?.Name
            ?? TableFileMatch.Guess(table.TablePath, games, 1).FirstOrDefault()?.Name
            ?? TableFileMatch
                .Guess(
                    Path.GetFileName(table.Folder) + Path.GetExtension(table.TablePath),
                    games,
                    1
                )
                .FirstOrDefault()
                ?.Name
            ?? "";
        VpsGame? game;
        VpsTableFile? tf;
        do
        {
            game = await SearchCatalogAsync(table.TablePath, heading, start);
            if (game == null)
            {
                return false;
            }
            start = game.Name;
            // Always asked here (when there's a choice): the version guessed from the file name may be what
            // linked it wrongly. The one it's linked to now comes first.
            var linkedTo = game.Id == m.GameId ? m.TableFileId : null;
            tf = table.IsVpx
                ? await AskVersionOrCustomAsync(game, table.TablePath, m.CustomVersion, linkedTo)
                : await AskWhichVersionAsync(game, table.TablePath, always: true, linkedTo);
        } while (tf == null);

        string? older = null;
        var updateNow = false;
        var linking = item.Table;
        // Picked a mod, but the file looks like an older version of the table it was made from.
        var picked = tf;
        if (
            await Task.Run(() => TableUpdates.OlderOriginal(linking, game, picked))
            is var (original, originalVersion)
        )
        {
            static string By(IEnumerable<string>? authors) =>
                string.Join(", ", (authors ?? []).Take(3));
            var modders = (picked.Authors ?? []).Except(
                original.Authors ?? [],
                StringComparer.OrdinalIgnoreCase
            );
            var modBy = By(modders.Any() ? modders : picked.Authors);
            var choice = await Ui.ChoiceAsync(
                "Is it the original or the mod?",
                $"You picked the mod by {modBy}, but {Path.GetFileName(linking.TablePath)} looks like "
                    + $"v{originalVersion.TrimStart('v', 'V')} of the original by {By(original.Authors)}. Which one is it?",
                ["THE ORIGINAL", "THE MOD"]
            );
            if (choice == 0)
            {
                // Saved as the version it is, so its update shows; offered below.
                (tf, older) = (original, originalVersion);
            }
        }

        // An older version than the catalog's: offer the update. Not when going through several tables.
        if (progress == null)
        {
            var chosen = tf;
            older = await Task.Run(() => TableUpdates.OlderVersion(linking, chosen));
            if (older != null)
            {
                var mine = older.TrimStart('v', 'V');
                var latest = tf.Version!.Trim().TrimStart('v', 'V');
                var choice = await Ui.ChoiceAsync(
                    "There's a newer version",
                    $"{Path.GetFileName(linking.TablePath)} looks like v{mine} of {game.DisplayTitle}. The catalog has "
                        + $"v{latest}.\n\nUpdating replaces the table file. The table's name, ROMs, high scores, settings "
                        + $"and art are kept. Already have v{latest}? The last button saves that, so the update isn't shown.",
                    ["UPDATE NOW", "NOT NOW", $"I HAVE V{latest.ToUpperInvariant()}"]
                );
                updateNow = choice == 0;
                if (choice == 2)
                {
                    older = null;
                }
            }
        }

        // A rescan while the dialogs were open replaces the item's table (a job may have saved add-ons or ROMs
        // to vptm.json meanwhile): link the current one, not the one read before.
        table = item.Table;
        var old = table.Manifest.GameName;
        // The outcome goes in the Downloads tray, where it can be cleared like any other job.
        var job = new JobItem($"Fix table match: {old}") { FileNames = [old] };
        App.Downloads.Jobs.Insert(0, job);
        if (!item.CanRename)
        {
            job.Finish(
                "Its table file or vptm.json is gone, so the link can't be saved. Rescan My Tables and try again.",
                error: true
            );
            return true;
        }

        // An update, add-on or ROM job on this table rewrites its vptm.json from what it read at the start.
        if (!App.Status.TryBeginBusy(table.TablePath))
        {
            job.Finish(
                "This table has a job running (see above): fix its match once that's done.",
                error: true
            );
            return true;
        }

        bool changed;
        try
        {
            // Which ROM the script loads decides whether the new game's ROM list applies (tables run to
            // hundreds of MB: read off the UI thread). Unreadable: link it anyway and leave its ROMs alone.
            VpxRomInfo? script = null;
            if (table.IsVpx)
            {
                job.Report("Reading the table's script…");
                try
                {
                    script = await Task.Run(() => RomDetector.Inspect(table.TablePath));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    script = null;
                }
            }

            changed = TableInstaller.Relink(table, game, tf, script, older);
        }
        catch (Exception e)
        {
            job.Finish("Failed: " + e.Message, error: true);
            return true;
        }
        finally
        {
            App.Status.EndBusy(table.TablePath);
        }

        if (changed)
        {
            item.Relinked(); // name, picture and everything else the card reads from the manifest
            ShowInstalled(); // its ROM, add-ons, rules and update check now go by the new game
            App.Catalog.ApplyFilter(preserveSelection: true); // Get Tables marks it installed
        }
        var linkedAs = tf.Id == "" ? "" : $", v{(older ?? tf.Version)?.TrimStart('v', 'V') ?? "?"}";
        job.Finish(
            $"✓ {(changed ? "Linked" : "Already linked")} to {game.DisplayTitle}{linkedAs}."
        );
        if (updateNow)
        {
            // Not awaited: Fix table match stays available for other tables during the download, which has its
            // own row in the Downloads tray.
            _ = App.Catalog.InstallAsync(game, tf, item.Table);
        }
        return true;
    }

    /// <summary>
    /// FIX THEM NOW after AUTO-LINK: Fix table match for each table in turn. Closing a search asks whether to
    /// go on to the next or stop, so nobody is made to link a hundred tables in one go.
    /// </summary>
    internal async Task FixUnlinkedNowAsync(IReadOnlyList<InstalledItem> items)
    {
        for (var i = 0; i < items.Count; i++)
        {
            // Linked meanwhile (a rescan, or by hand), or its folder is gone.
            if (!IsUnlinked(items[i]) || !items[i].CanRename)
            {
                continue;
            }

            if (await MatchOneAsync(items[i], $"Table {i + 1} of {items.Count}"))
            {
                continue;
            }

            var left = items.Skip(i + 1).Count(t => IsUnlinked(t) && t.CanRename);
            if (
                left == 0
                || await Ui.ChoiceAsync(
                    "Skipped",
                    $"{items[i].Title} stays unlinked. {left} more to go: carry on with the next one, or stop and "
                        + "fix the rest later (they're under My Tables → Not linked).",
                    ["NEXT TABLE", "STOP FOR NOW"]
                ) != 0
            )
            {
                return;
            }
        }
    }

    /// <summary>"14 VPX tables": how many of the game's table files are of the file's kind.</summary>
    static string TablesLabel(VpsGame g, string file)
    {
        var n = TableFileMatch.TableFiles(g, file).Count;
        var kind = TableFileMatch.IsFuturePinball(file) ? "Future Pinball" : "VPX";
        return $"{n} {kind} table{(n == 1 ? "" : "s")}";
    }

    /// <summary>
    /// Which of the game's table files it is. Asked only when the file name doesn't settle it (or
    /// <paramref name="always"/>, when there's more than one), since update checks compare against this one.
    /// The table file <paramref name="current"/> (by id) goes first. Null when cancelled.
    /// </summary>
    async Task<VpsTableFile?> AskWhichVersionAsync(
        VpsGame game,
        string file,
        bool always = false,
        string? current = null
    )
    {
        var files = TableFileMatch
            .TableFiles(game, file)
            .OrderByDescending(t => current != null && t.Id == current)
            .ToList();
        if (files.Count <= 1 || (!always && TableFileMatch.TableFileIsClear(game, file)))
        {
            return files.FirstOrDefault();
        }

        var yours = await Task.Run(() => TableFileGuess.Likely(game, file));
        return await Ui.PickAsync(
            "Which table is it?",
            $"{Path.GetFileName(file)}\n\n{game.DisplayTitle} has {files.Count} tables in the catalog. "
                + "Pick the one you downloaded, so updates are checked against it. Each is shown with its latest version: "
                + "go by the author, even if yours is an older version. "
                + (
                    current != null && files[0].Id == current
                        ? "The one it's linked to now is first."
                        : "The likeliest is first."
                ),
            _ => files.Select(t => (t, PickLabel(t, yours))).ToList(),
            "THIS ONE"
        );
    }

    /// <summary>"Latest v1.0.1 — dkkohler…", starting with "Yours looks like v1.0.0" on the row the file points to.</summary>
    static string PickLabel(VpsTableFile t, TableFileGuess.Guess? yours)
    {
        var label = $"Latest {VersionLabel(t)}";
        return yours?.File.Id != t.Id ? label
            : TableFileGuess.EqualVersions(yours.Version, t.Version) ? $"Looks like yours  ·  {label}"
            : $"Yours looks like v{yours.Version?.TrimStart('v', 'V')}  ·  {label}";
    }

    /// <summary>"v1.1.0 — Flupper, RobbyKingPin, Rothbauerw +17 · Hybrid, VR, VLM · updated 2024-05-01".</summary>
    static string VersionLabel(VpsTableFile t)
    {
        var authors = t.Authors ?? [];
        var parts = new List<string>
        {
            $"v{(string.IsNullOrWhiteSpace(t.Version) ? "?" : t.Version.Trim().TrimStart('v', 'V'))} — "
                + (
                    authors.Count == 0
                        ? "unknown author"
                        : string.Join(", ", authors.Take(3))
                            + (authors.Count > 3 ? $" +{authors.Count - 3}" : "")
                ),
        };
        if (t.Features is { Count: > 0 } f)
        {
            parts.Add(string.Join(", ", f));
        }

        if (t.ReleasedAt is > 0)
        {
            parts.Add(
                "updated "
                    + DateTimeOffset
                        .FromUnixTimeMilliseconds(t.ReleasedAt.Value)
                        .ToString("yyyy-MM-dd")
            );
        }

        return string.Join("  ·  ", parts);
    }
}
