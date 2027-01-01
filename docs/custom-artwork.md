# Custom artwork, videos and sounds

VP Table Manager picks pictures, videos and sounds for every table automatically. You can change any of them for each table:

| What | Where it shows | Picked by default | To change it |
|---|---|---|---|
| Card picture | The table's card in **My Tables** | The catalog's (VPS) picture of the game, or of your version's playfield ([Card pictures](#card-pictures)) | `artwork\card.*` |
| Panel picture | The top of the table panel in **My Tables** ([The table panel](#the-table-panel)) | Your backglass picture, else the picture in its installed `.directb2s`, else the catalog's backglass, else the card picture | `artwork\panel.*` |
| Playfield picture | The cabinet's playfield in the Pinball Lobby | The playfield inside the `.vpx`, else the catalog's picture | `artwork\playfield.*` |
| Backglass picture | The cabinet's backglass in the Pinball Lobby | The backglass from the table's VR cabinet, else the picture in its installed `.directb2s`, else the backglass picture inside the `.vpx`, else the catalog's | `artwork\backglass.*` |
| Wheel art | The game's logo over the selected lobby cabinet | None until you get one (catalog wheel art or media pack) | `artwork\wheel.*` |
| Playfield video | Moving playfields on the lobby cabinets | None until you get one | A media pack, a VPX recording, or a video file you have |
| Loading video | A big screen in the Pinball Lobby while the table starts | None until you get one | A media pack, or a video file you have (one table, or every table) |
| Attract sound | Plays from the selected lobby cabinet | A music file in the table's folder, else the table's ROM, recorded once | `music\attract.*` |

Files you add are used instead of what the app picks. Remove them and the defaults come back.

## Pictures

### From the app

1. Go to **My Tables**.
2. Open the table's **⋯** menu.
3. Pick one:
   - **My artwork → Card picture in My Tables…**
   - **My artwork → Panel picture in My Tables…**
   - **Playfield picture…**, **Backglass picture…** or **Wheel art (the game's logo)…** under **Pinball Lobby media → My lobby pictures**
4. Choose a `.png`, `.jpg`, `.jpeg`, `.webp` or `.bmp` file.

The app copies your file into the table's `artwork` folder, so you can delete or move the original afterwards. A new card or panel picture shows straight away. Lobby pictures show the next time the Pinball Lobby opens.

**My artwork → Remove my pictures** deletes all of them and puts the defaults back.

### By hand

**My artwork → Open the artwork folder** opens the right folder. Put files there named after what they're for:

```
<Tables>\<table folder>\
    artwork\
        card.jpg          the card in My Tables
        panel.jpg         the table panel in My Tables
        playfield.png     the lobby cabinet's playfield
        backglass.png     the lobby cabinet's backglass
        wheel.png         the logo over the selected lobby cabinet
```

- Any of `.png`, `.jpg`, `.jpeg`, `.webp` or `.bmp` works. If there are two (`card.png` and `card.jpg`), the newer one is used.
- Choose **TOOLS → Rescan** in My Tables to see a card or panel picture you added by hand.
- Pictures for tables without a separate folder are kept in `%APPDATA%\VPTableManager\artwork\<table name>-<code>\` instead. That covers Future Pinball, Pinball FX and Pinball M, and a `.vpx` sitting loose in your Tables folder. The **Open the artwork folder** menu item always opens the right place.
- A table you put in a folder yourself keeps the pictures you choose in the app in `%APPDATA%` too. A picture you put in its `artwork` folder by hand is also used.

### Picture tips

- **Card:** portrait, about 3:4 (for example 600 × 800). The app crops it to fill the card, so keep the important part in the middle.
- **Panel:** a wide strip, about 8:3 (for example 1200 × 450). The app crops it to fill the space, and the table's name covers the bottom left.
- **Playfield:** the playfield seen straight from above, top of the playfield at the top, about 1:2 (for example 1024 × 2048). The lobby shows it at up to 2048 pixels on the long side.
- **Backglass:** the backglass picture, landscape, about 4:3 (for example 1280 × 1024). It also replaces the backglass on the table's VR cabinet, which helps when that one is blank or drawn by the table's script.
- **Wheel art:** the game's logo on a transparent background (`.png`), landscape, like a front end's wheel image (for example 800 × 300). The lobby fits it into about 75 × 28 cm over the title.

If the VR cabinet that comes with a table looks wrong in the lobby, its **⋯** menu → **My artwork** → **Use the generic cabinet in the Pinball Lobby** shows the table on the generic cabinet instead, with the same playfield and backglass. **Setup → Pinball Lobby → Cabinet style** does this for every table.

## All the Pinball Lobby media at once

A table's media pack in the catalog usually has its playfield video, loading video, music and wheel art. You can get all of them in one go instead of one menu item at a time. Only what's missing is added: nothing the table already has, or that you chose yourself, is replaced.

- **One table:** its **⋯** menu → **Get all Pinball Lobby media**. Media packs are big, so it downloads one at most once and keeps every missing piece from it. When only the wheel art or music is missing, it tries the catalog's small wheel and sound files first, and often doesn't need a pack at all. If there's still no playfield video at the end, it offers to record one in VPX, once the table has its ROM. If there's still no music, a ROM table gets its music recorded from the ROM in the background.
- **Many tables:** **TOOLS → Get lobby media** at the top of **My Tables** does the same for every table shown, one after another, so search or filter first if you only want some. You choose whether tables still without a playfield video get recorded in VPX afterwards, about half a minute each in a small window. ROM tables still without music get it recorded from their ROMs at the end, and the question says how long that takes. Tables missing their ROM are skipped.

  While it runs, the button turns into **■ STOP**, which ends the run. Cancelling one table's job in the Downloads list skips just that table. You can't launch the Pinball Lobby while tables are being recorded.

Downloads from the table sites happen in your web browser: each download page opens, and you click **Download** there. Some sites make you wait on a timer first. The app keeps what it needs from each download and deletes the rest.

## Playfield videos (Pinball Lobby)

With a lobby video, a cabinet's playfield moves in the Pinball Lobby. Every cabinet you can see plays its video. VPX tables only. From the table's **⋯** menu:

- **Get a playfield video for the Pinball Lobby** uses the playfield video from the table's media pack in the catalog. When there is none, it offers to record the attract mode in VPX instead: a small VPX window opens for about half a minute with the sound off, then closes by itself.
- **Record lobby video in VPX** records even when a media pack exists.
- **Use my own lobby video…** turns a video file you have into the lobby video. `.mp4` (H.264) works best; `.m4v`, `.mov`, `.wmv`, `.avi` and `.mkv` work when Windows can play them. The first 12 seconds loop. A sideways video is turned to match the table's playfield picture.
- **Remove lobby video** deletes it.

The video is stored as frames in `<table folder>\medias\lobby-video\`.

## Wheel art (Pinball Lobby)

The selected cabinet in the Pinball Lobby shows the game's logo over its title, the picture front ends such as PinUP Popper and PinballX show on their selection wheel. VPX tables in a separate folder only. From the table's **⋯** menu:

- **Get wheel art for the Pinball Lobby** downloads the catalog's wheel art for the game, or its media pack when there's none, and keeps just the wheel picture. If the download has wheels for lots of games, it picks the one for this game. For a download that is a single picture, not a zip, the file name decides: with "wheel" or "backglass" in it, it's used as that, unless the table already has one. Otherwise you're asked which it is, and your choice replaces what the table has. Say **DON'T USE IT** and the app goes on waiting for the download.
- Getting a playfield video, attract audio or loading video from a media pack also keeps the pack's wheel, when the table has none yet.
- **Remove wheel art** deletes the downloaded one.

It's stored as `<table folder>\medias\(Wheel) <table folder>.png`. A picture added with **My artwork → Pinball Lobby wheel art…** is used instead of it, and works for every kind of table.

## Loading video (Pinball Lobby)

While a table starts, the Pinball Lobby's loading screen can play a video on a big screen where the cabinet stood, with its sound, like the loading videos front ends show on a cabinet. It loops if the table takes longer, and stops when the table takes over the headset.

- **Get a loading video for the Pinball Lobby** (the table's **⋯** menu) uses the loading video from the table's media pack in the catalog (PinUP Popper's `Loading` video). VPX tables in a separate folder only.
- **Use my own loading video…** turns a video file you have into the table's loading video.
- **Setup → Pinball Lobby → Starting tables → CHOOSE A VIDEO…** sets one loading video for every table that doesn't have one, such as one of the generic loading videos front-end users share.
- **Remove loading video** (the **⋯** menu) or **REMOVE** (Setup) deletes it.

When you choose a video file, the app asks whether to turn it a quarter, for a video made sideways for a cabinet's screen. To turn one you already have, use **Rotate loading video…** in the table's **⋯** menu, or **ROTATE…** next to the one for every table on Setup. If the video you chose is still where it was, it's made again from that, so nothing's lost; otherwise its frames are turned.

The first 30 seconds are used, at the video's original shape, with its sound. `.mp4` (H.264) works best; `.m4v`, `.mov`, `.wmv`, `.avi`, `.mkv` and `.f4v` work when Windows can play them. A video for a single table is stored in `<table folder>\medias\loading-video\`, the one for every table in `%APPDATA%\VPTableManager\loading-video\`.

It plays only with **Show a loading screen in the Pinball Lobby while a table starts** on. Turn off **Play a loading video on the loading screen** to keep the plain loading screen.

## Attract sound (Pinball Lobby)

When you settle on a cabinet in the lobby, the table's music plays from its backbox, for 10 seconds unless you change **Music length** under **Setup → Pinball Lobby → Music**. It comes from the first of these:

1. An `.ogg`, `.mp3` or `.wav` file in the table's folder or its `music` folder. Names containing "attract", "intro" or "theme" are picked first, so `music\attract.mp3` is the safest name. **Get attract audio for the Pinball Lobby** in the table's **⋯** menu saves one there from the table's media pack.
2. The table's ROM: its start-up music, recorded once and kept as a small MP3. **GENERATE ATTRACT MUSIC** under **Setup → Pinball Lobby → Music** records every ROM table without music, several at a time. GET LOBBY MEDIA, Get all Pinball Lobby media and PREPARE TABLES can do it too. Any table you haven't recorded gets recorded by the lobby when you stop on it, unless you turn that off. [Attract music](pinball-lobby.md#attract-music) has the details.

To use a different sound, put a file named `attract.mp3` (or `.ogg` / `.wav`) into the table's `music` folder. **Remove attract audio** in the **⋯** menu deletes the one there.

## Card pictures

**VIEW → ART** in My Tables chooses the picture on every card:

- **Game** (the default): the catalog's picture of the game, often its backglass art.
- **Playfield**: the catalog's picture of the playfield of the version you have. A table with none keeps the picture it has on **Game**.

A card picture you chose yourself is used with either one.

## Card size

**VIEW → SIZE** in My Tables switches between **Large**, **Wide** (the picture beside the details), **Medium**, **Small** and **Text** (no pictures). The app remembers your choice. Each card has **Play** and **⋯**, and everything else is in the **⋯** menu. Large cards also have buttons for add-ons, rules, scores, the table folder and removing the table. Wide cards have **ADD-ONS ▾**. A table that is missing something it needs to play has a button for that too, such as **GET ROM**.

## The table panel

Tick **VIEW → PANEL** in My Tables to keep a panel open to the right of the cards. Click a card, or move to it with the cabinet's buttons, and the panel shows that table. Its version, release date, authors and features are under its name, then there are three tabs:

- **On this PC:** your best score and the machine's high score list. **ALL SCORES AND ACHIEVEMENTS…** opens the scores window when the table has other boards too, such as achievements, PINemHi or iScored.
- **World top 10:** the table's world scores from pinemhi.com, looked up when you open this tab.
- **Details:** what doesn't fit on a card, such as the author's note, the machine's theme and designers, add-ons and where the file is, with links to the rules and the author's page.

The panel also has Play, favourite, table settings, collections and the **⋯** menu. Tables for Future Pinball, Pinball FX and Pinball M show only their details. The **✕** hides the panel, and the app remembers whether it's on.
