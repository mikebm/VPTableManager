# Stern achievements (HomeTeam)

Stern's SPIKE 2 machines have achievements. On a real machine you sign in with Stern's Insider Connected to earn them. HomeTeam is a free plugin for Visual Pinball X, made by bennball3, that makes this work for tables that run with [VPMU](installing-tables.md#stern-spike-2-tables-vpmu). Everything is kept on your PC. It doesn't use Stern's online service, so nothing shows in Stern's app. The games call it Home Team in their menus.

HomeTeam is a separate program, not part of VP Table Manager, and you choose whether to install it. It works with SPIKE 2 tables only, not with other makers' tables that run with VPMU.

## Set it up

1. In **Setup → Stern Achievements**, click **GET HOMETEAM**. Its page on mega.nz opens in your browser. Click Download there, and the app installs the file when it's saved. It's about 150 MB. If you have the file already, click **I HAVE THE FILE…** instead. VPX has to be closed.
2. In **Setup → Profiles**, tick **Stern achievements** for yourself, and for anyone else who plays. See [Profiles](profiles.md).
3. Tick **Turn achievements on in each game**. The app also asks this the first time you start a Stern SPIKE 2 table from My Tables. The app turns achievements on the first time you start each table, from My Tables or the Pinball Lobby. It does this once in each game. For a table you've never played, it runs the game for about 10 seconds first, without a window or sound, because a game makes its settings file the first time it runs.

To turn them on or off in one game, click **⋯ → Scores & achievements → Turn achievements on** (or **off**) on its card in **My Tables**. A game you turned off stays off, and the achievements you have are kept.

You can also turn them on in the game's operator menu while you play. Set `ENABLE HOME TEAM` to **2** and `HOME TEAM MENU LOGS IN USER #1` to **1**. The app changes the same two settings. The second one signs player 1 in for you. Without it, choose your player in the game's Home Team menu each time.

With no player signed in you play as a guest, and nothing is saved. Some games, such as Dungeons & Dragons, need the player menu opened first: hold the left flipper or press the lockbar button, then press Start.

The plugin is on for the tables it supports when you start them from the app. To turn it off, untick **Use HomeTeam for the tables it supports**. It needs the app's VPX settings to be on (**Setup → Visual Pinball X**); with those off, the app can't turn HomeTeam on, and Setup → Stern Achievements says so.

## Players

HomeTeam's players are your [profiles](profiles.md). The profile picked at the top of the window, or in the Pinball Lobby, is the one the game signs in. A guest, and a profile without **Stern achievements**, play as a HomeTeam player called Guest.

The first time the app finds HomeTeam, its players become profiles: player 1 is you. A player added later in HomeTeam's dashboard is listed in **Setup → Profiles**, with **ADD AS PROFILE**.

Players can only be changed while no table is running. Removing a profile keeps its achievements unless you tick **Also delete their achievements**. HomeTeam's files are copied to its `data\backups` folder before each change.

## Seeing your achievements

- **My Tables:** the card says how many achievements player 1 has. Point at it to see the newest ones and the ones you're closest to. Click it, or **⋯ → Scores & achievements → Achievements…**, to see them all, with what each one asks for and how far you are. The pictures are the ones HomeTeam comes with; it has none for a few games. The same window has your players' best scores, and **SCORES** opens it too. With more than one player, each has a tab. These are the finished games HomeTeam has kept. Without HomeTeam, the app reads the game's own high score table and last game, as it does for [other tables](leaderboards.md#seeing-the-leaderboards).
- **Pinball Lobby:** the achievements and scores take turns with the table's other [high scores](leaderboards.md#seeing-the-leaderboards) over the picked cabinet.

## Updating

Get the newer file and install it with **I HAVE THE FILE…**. **DOWNLOAD AGAIN** opens the page the app knows, which may have an older version. Your players, achievements and scores are kept, and so are files you added to its folder. The app closes HomeTeam's dashboard first if it's running.

After an update of VPMU, HomeTeam may switch itself off if it doesn't know the new version. The table still plays, but no achievements are saved. **Setup → Stern Achievements** shows a warning with the reason. A newer HomeTeam may work with it.

## The dashboard

**START DASHBOARD** starts the HomeTeam service and opens its dashboard in your browser, where you can view achievements and scores. The app also shows the address for a phone on the same network. The service runs until you click **STOP DASHBOARD** or restart the PC.

The first time, Windows asks if other devices can connect. Say yes to use the dashboard on your phone, or no to use it on this PC only. The dashboard has no password, so if you say yes, anyone on your network can change the players or shut down the PC from it.

## Where the files are

HomeTeam is in `%APPDATA%\VPinballX\10.9\plugins\vpmu-net`. The players, achievements and scores are in the `data` folder there. To remove HomeTeam, close VPX and delete the `vpmu-net` folder. Copy `data` somewhere else first if you want to keep your achievements.

A game's settings are in the `.nv` file in the table's `pinmame\nvram` folder. Before the app turns achievements on or off, it copies the file, which also holds the game's high scores. The first copy is `.nv.bak`, and it's never replaced. Later copies go to `.nv.bak2`.
