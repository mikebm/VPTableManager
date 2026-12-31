# Virtual Pinball Table Manager

**Download, update, configure and play virtual pinball, on your monitor, on a pinball cabinet or in VR.** Virtual Pinball Table Manager (VP Table Manager for short) has the 2,000+ tables of the Virtual Pinball Spreadsheet. Pick one, click Install, and it downloads the table and its ROM, adds the extras (PuP videos, colour DMDs, remastered sound), sets up Visual Pinball X and starts the table. It runs Future Pinball, Pinball FX and Pinball M too.

![My Tables: your collection, with updates, add-ons and one-click Play](docs/screenshots/my-tables.jpg)

![The Pinball Lobby: your tables as 3D cabinets](PinballLobby/screenshots/screenshot.jpg)

## Download

- **The whole catalog.** Every VPX and Future Pinball table in the [Virtual Pinball Spreadsheet](https://virtualpinballspreadsheet.github.io/), with its versions, authors and features. Filter by VR-ready, VPMU, maker, era, type and theme.
- **One-click install.** For VPUniverse, VPForums and the other community sites, the table's page opens in your web browser, where you accept the site's terms. Click Download there and the app picks the file up from your downloads folder and installs it. GitHub and direct links just download. Installs queue up, and if you close the app mid-download it offers to finish them next time.
- **Already have the file?** **ADD A TABLE FILE…** in My Tables installs a zip, `.vpx` or `.fpt` you already downloaded. The app works out which catalog table it is from the file name and you confirm, so it still gets its ROM, add-ons and updates.
- **Already have tables?** The app copies the tables of another VPX install (with their ROMs, NVRAM, AltSound, AltColor, PuP packs and shared music) into the per-table layout, leaving the other install alone.
- **Ready to play.** Each table is put in a separate folder, laid out the way VPX 10.9 expects. The app reads the table's script to find the exact ROM it needs and fetches it, Stern's free game code included, along with any parent ROM it depends on.
- **Stern SPIKE 2 tables.** For tables made for [VPMU](https://github.com/VPMUnleashed/vpmu), the app installs VPMU and helps you make the ROM set from Stern's SD card image. See [Stern SPIKE 2 tables](docs/installing-tables.md#stern-spike-2-tables-vpmu).
- **Search.** Search matches the name, maker, author, theme, year or ROM, with words in any order. Typos are fine ("adams famly"), initials work ("afm", "tz", "lotr"), and "90s" or "1992" finds machines from then.

### Add-ons

- **PuP packs:** PinUP Player videos on the backglass and DMD.
- **Colour DMDs:** Serum and Pin2DMD colorizations turn the orange dot-matrix display into full colour.
- **AltSound:** remastered soundtracks that replace the ROM's original sound.
- **Backglasses:** `.directb2s` backglasses from the catalog.
- **VPU Remixes:** mods of a table shared as a `.dif` patch. The app says which remix fits the table you have, makes it from your copy, and can put the original back. See [VPU Remixes](docs/installing-tables.md#vpu-remixes).
- **Rules:** The Pinball Primer's rules and strategy guide, and the table's instruction cards.

Add-ons are matched to the table's ROM and installed where VPX's plugins look. Already have a pack? Each add-on menu has **Add a … you already have** for its archive or unpacked folder.

## Update

- Every time the app starts, it checks for new versions of VP Table Manager, your tables, their add-ons, Visual Pinball X, VPMU, UEVR and BAM.
- **SHOW THEM** (or **FILTERS → Status → Updates available**) lists the tables with a newer version. Update one, or all of them with one button.
- Updating a table keeps its ROMs, high scores, settings, favourite star and play history.
- If you would rather not see table updates in My Tables, untick **Show table updates in My Tables** on **Setup → Updates**. Update tracking for a single table is in its ⋯ menu; it is on by default.

## Configure

- **Visual Pinball X.** Setup installs the official VPX build with one click. VPX has to be version 10.9 or later. Future Pinball runs through BAM, and Setup can install both. See [Future Pinball](docs/future-pinball.md).
- **Your settings are kept.** `VPinballX.ini` isn't changed. Separate VR, desktop and cabinet settings are applied on top of it. See [VPX settings](docs/vpx-settings.md).
- **Controls.** Set VPX keys and buttons on **VPX → VPX controls**; Future Pinball's buttons and analog controls are on **Future Pinball → Controls**.
- **Pinball cabinet.** **Setup → Pinball cabinet** is where you pick a screen for the playfield, backglass, DMD and topper, and tell VPX your screen size and where you stand. A cabinet already set up in VPX needs none of this.
- **VR headset.** Setup checks your OpenXR runtime (Meta Quest Link, Virtual Desktop, SteamVR or Windows Mixed Reality), and sets the refresh rate, spacewarp and graphics quality. **FIT VR TO ME** puts every table at the same height and at real size.
- **Custom artwork.** Use a different card picture, lobby playfield, backglass, wheel art, videos and music for any table. See [Custom artwork, videos and sounds](docs/custom-artwork.md).
- **Upkeep.** Setup shows what's using your disk space, clears caches, and backs up your settings and play history. When a table crashes or closes early, **Setup → Maintenance** shows what VPX's log says about it.

### 10.8 tables on VPX 10.9

**Many VR tables were made for VPX 10.8, and some of them have a DMD or backglass that no longer works in 10.9, because VPX changed how flashers and backglass screens show a picture. VP Table Manager offers to patch those tables.** With the patch and the other VR fixes the app applies, most 10.8 tables should work in 10.9.

- After you copy or install tables, the app lists the ones that need the patch for VR play. Tick the ones to patch. **TOOLS → VR patch all tables** on My Tables (in VR mode), or **Setup → Visual Pinball X → CHECK ALL TABLES FOR THE VR PATCH**, lists them for every table.
- When you play a table that needs the patch, the app asks first. Choose **PATCH AND PLAY**, or **PLAY AS IS** to leave the table alone.
- The original table file is kept, and **Undo the VR patch** puts it back.
- Smaller problems, such as a VR room that's switched off or a PuP pack in the wrong folder, are fixed when you play in VR.

See [Fixes made for VR](docs/installing-tables.md#fixes-made-for-vr).

## Play

Pick **VR**, **Desktop** or **Cabinet** at the top of **My Tables**, or press Ctrl+1, 2 or 3. **Play** then starts a table that way, and the app remembers your pick. To play one table a different way just once, use its **⋯** menu.

When other people play on your PC, add [profiles](docs/profiles.md) so their scores are kept apart from yours.

- **Desktop:** you play in a window on your monitor.
- **Cabinet:** for a PC built into a pinball cabinet.
- **VR:** you play in your headset. It works with any PC VR headset that has an OpenXR runtime (a Meta Quest through Link, Air Link or Virtual Desktop; a Valve Index, HTC Vive or Pico through SteamVR; Windows Mixed Reality) and the VPX 10.9 VR build (currently in beta).

The app hides while you play and comes back when you quit.

### Pinball Lobby

Your tables are shown as 3D pinball cabinets in an arcade. It runs in a window on your desktop, on a pinball cabinet's screens, or in your headset. The VR cabinet that comes with the table is used when there is one. Otherwise a generic cabinet with the table's art is used. Playfields move with their lobby videos, and the selected one plays a bit of its music. Start a table and, when you quit, you're back in the lobby on the same table. It works with your cabinet's buttons and DOF effects, a game controller or VR controllers.

- **Lobby media in one go.** **TOOLS → Get lobby media** fetches playfield videos, loading videos, music and wheel art for every table shown, from the community media packs and the catalog.
- **Passthrough.** With a Quest running Virtual Desktop, you can see the lobby's cabinets in your real room. See [Passthrough](docs/pinball-lobby.md#passthrough).

See [Pinball Lobby](docs/pinball-lobby.md).

![Attack from Mars in the Pinball Lobby](PinballLobby/screenshots/screenshot-afm.jpg)

### Couch mode

Press **COUCH MODE** on My Tables, or F11, to see your tables full screen with big pictures. Move through Recently played, Favourites, Most played, All tables and your collections, then press Start or Enter to play. Tick **Start in couch mode** to have the app open this way. See [Couch mode](docs/cabinet-buttons.md#couch-mode).

![Couch mode: a row of tables full screen, with Medieval Madness selected and Play below](docs/screenshots/couch-mode.jpg)

### And more

- **Controllers and cabinet buttons.** You can use the whole app without a mouse. The flipper, magna-save and Start buttons you set up in VPX move around the screens and menus, and so does an Xbox or PlayStation pad. See [Moving around the manager](docs/cabinet-buttons.md#moving-around-the-manager).
- **Favourites, play history and high scores**, shared between the app and the lobby. Grand champion scores are read from each table's saved memory.
- **Online leaderboards.** Optionally send your scores to [PINemHi](https://www.pinemhi.com/) and see its boards in the lobby and beside the table, or to the [iScored](https://www.iscored.info/) gamerooms you play in. See [Online leaderboards](docs/leaderboards.md) and [iScored](docs/iscored.md).
- **Stern achievements.** For Stern SPIKE 2 tables, the app installs the HomeTeam plugin, which keeps the machines' achievements on your PC, and shows them in My Tables and in the lobby. See [Stern achievements](docs/stern-achievements.md).
- **Collections.** Group tables any way you like ("Party night", "Learning the rules"), or save a search as a smart collection that keeps itself up to date. Ready-made ones include Never played, New this month, Forgotten favourites and VPMU. They're filters in the Pinball Lobby too.
- **Pinball FX and Pinball M** launch in VR through UEVR, with pinball-tuned VR settings. See [Pinball FX and Pinball M](docs/pinball-fx-and-pinball-m.md).

## Screenshots

| | |
|---|---|
| ![A table card's ⋯ menu, open at Add-ons: PuP pack, backglass and the VR patch](docs/screenshots/table-cards.jpg) | ![Get Tables: the whole Virtual Pinball Spreadsheet catalog](docs/screenshots/get-tables.jpg) |
| **Add-ons and rules** on every table card, with Play and a ⋯ menu | **Get Tables:** 2,000+ tables, with filters |
| ![A table's versions, authors and features, each with Install](docs/screenshots/table-versions.jpg) | ![Setup: installing Visual Pinball X, your table folders and the layered VPX settings](docs/screenshots/setup.jpg) |
| **Every version** of a table, with one-click Install | **Setup:** installing VPX, your table folders, and the VR, desktop and cabinet settings that go on top of VPinballX.ini |

## Getting started

1. Download the latest `VPTableManager-<version>-win-x64.zip` from [Releases](https://github.com/mikebm/VPTableManager/releases), unzip it anywhere and run `VPTableManager.exe`.
2. On **Setup**, install Visual Pinball X with one click. For VR, make sure your headset's OpenXR runtime is active (Meta Quest Link or Virtual Desktop for a Quest, SteamVR for most other headsets).
3. On **Get Tables**, pick a table and click **Install**. Its page opens in your browser: sign in if it asks, accept the site's terms and click Download. The app does the rest.
4. Pick **Desktop**, **Cabinet** or **VR** at the top of My Tables and click **Play**.

You need Windows 10 or 11 (64-bit) and a web browser. There's nothing else to install: the Pinball Lobby is in the zip, ready to run. [Installing tables and add-ons](docs/installing-tables.md) has more detail.

## Updating from VR Table Manager

Update from **Setup → Updates** as usual. Your tables, settings, high scores, favourites and play history should be kept. The app renames its folders and files the first time it needs them.

- Shortcuts that start `VrTableManager.exe` should keep working.
- You can't go back to VR Table Manager afterwards: it doesn't know the new names.
- If you allowed the app through Windows controlled folder access, you may need to allow `VPTableManager.exe` too.
- SteamVR should treat the Pinball Lobby as a new app, so settings you made for it there may need setting again.

## Guides

- [Installing tables and add-ons](docs/installing-tables.md): installing, VPU Remixes, ROMs, Stern SPIKE 2 tables, PuP packs, colour DMDs, AltSound and backglasses, and where each one goes
- [Pinball Lobby](docs/pinball-lobby.md): the 3D arcade table picker for a headset, a desktop window or a pinball cabinet: controls, getting around, cabinets, videos and music
- [Online leaderboards (PINemHi)](docs/leaderboards.md): sending your scores to pinemhi.com, leaderboards in the lobby and beside the table
- [iScored](docs/iscored.md): sending your scores to iScored gamerooms
- [Profiles](docs/profiles.md): keeping scores apart when other people play on your PC
- [Stern achievements (HomeTeam)](docs/stern-achievements.md): achievements for Stern SPIKE 2 tables, kept on your PC
- [Custom artwork, videos and sounds](docs/custom-artwork.md): changing the pictures, videos and music for any table
- [Future Pinball](docs/future-pinball.md): installing it with BAM, controls, PuP packs
- [VPX settings for VR, desktop and cabinet play](docs/vpx-settings.md): VPinballX.ini, the settings for each way of playing, FIT VR TO ME and controls
- [Cabinet buttons and game controllers](docs/cabinet-buttons.md): PinOne, Pinscape, Xbox and PlayStation controllers in the lobby and the app, couch mode, and DOF
- [Pinball FX and Pinball M](docs/pinball-fx-and-pinball-m.md): playing them in VR through UEVR
- [Launching a table from the command line](docs/command-line.md): `VPTableManager.exe --play`, for shortcuts and other front ends

Want to build it yourself or help out? See [DEVELOPING.md](DEVELOPING.md).

## Credits

- Table data from the [Virtual Pinball Spreadsheet](https://virtualpinballspreadsheet.github.io/).
- High scores are read with maps from the [Pinball Memory Maps](https://github.com/tomlogic/pinball-memory-maps) project. This program makes use of content from the Pinball Memory Maps project, available under the [Open Database License (ODbL) v1.0](http://opendatacommons.org/licenses/odbl/1.0/).
- Rules and strategy pages from [The Pinball Primer](https://pinballprimer.github.io/).

## License

Virtual Pinball Table Manager is released under the [MIT License](LICENSE). The libraries, fonts and data it uses have separate licenses; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
