# iScored gamerooms

[iScored](https://www.iscored.info/) hosts scoreboards called gamerooms, run by clubs, tournaments and players. VP Table Manager can send your new high scores to the gamerooms you play in, and shows their boards on My Tables and in the Pinball Lobby.

It's off until you turn it on. You don't need an iScored account to send scores. Running a gameroom does need one, which iScored charges for once.

## Set it up

1. In **Setup → Leaderboards**, open the **ISCORED** tab.
2. Paste the gameroom's address (`https://www.iscored.info/Name`) and click **ADD**. The app says how many of your tables are in it. You can add several gamerooms.
3. In **Setup → Profiles**, enter the name you want on the scoreboard (up to 25 letters, numbers, spaces and underscores) and the initials you use on the machines. If you use more than one, put commas between them: `ANN, ANNIE`.
4. Tick **Use iScored**.

Other people who play here can send their scores too: see [Profiles](profiles.md).

**CHECK** reads a gameroom again, for games added since.

## What gets sent

When you quit a Visual Pinball table, the app compares its high scores with those from before the game. New ones entered with your initials are sent to every gameroom that has the table. A score too low for the table's list, which the machine asks no initials for, is sent too (the best one, where the app can follow each game), for the [profile](profiles.md) that is playing. That works for one-player games. If there are several, only the best goes, unless the gameroom's game keeps several scores from each player.

These aren't sent:

- a score entered with other initials,
- a score below the table's list from a game with more than one player, or on a table whose last score the app can't read,
- scores from the first game on a newly installed table. Until then there is nothing to compare with, and the machine's list comes with scores in it,
- mode champions and buy-in scores,
- a score lower than the one you have in the gameroom, unless its game keeps several scores from each player.

It works with ROM tables whose high scores the app can read, and with tables without a ROM that save their list as `HighScore1`, `HighScore1Name` and so on in their `user\VPReg.ini`. Those send only scores that make the list. For Stern SPIKE 2 tables (VPMU), a score below the table's list is sent only for the last game before you quit. Future Pinball and Pinball FX tables aren't covered.

If iScored can't be reached, the app tries three times over about a minute, then keeps the score and tries again when the app or the lobby next starts and after your next game, for up to 30 days. The same goes for a score that was on its way when the PC was switched off.

`%APPDATA%\VPTableManager\play.log` says what was sent after each game, or why nothing was. Look for lines with `iScored:`.

## Which game is which table

A gameroom's owner can link each game to its table on the Virtual Pinball Spreadsheet. The app goes by those links, so tables installed from **Get Tables**, or linked to the catalog, are found without any setup. A link can be to one version of a table; then only that version counts, unless you choose yours.

**GAMES** beside a gameroom in **Setup → Leaderboards → iScored** lists its games and which of your tables each one is. A game linked to a different version of your table has **USE MY VERSION**; the gameroom's owner may want one version so scores compare fairly, so it stays off until you choose it.

A table whose new high scores go to a gameroom has an **ISCORED** badge naming it in My Tables. Point at the badge for the games.

For a game without a link, choose it in the table's **⋯ → Scores & achievements → iScored**. The same menu turns iScored off for one table. A `.vpx` lying loose in the tables folder has no such menu, and its scores aren't sent.

## Seeing the boards

- **My Tables:** **⋯ → Scores & achievements → High scores…** has a tab for each gameroom with the table.
- **Pinball Lobby:** the boards take turns with the table's other scores. Click the **left stick** (Ctrl+L on a keyboard) for the next one.

## If you run a gameroom

- In iScored's settings, turn on API read and write access. Without write access, scores can still be added if public score entry is on.
- Give each game a tag with the table's link from the [Virtual Pinball Spreadsheet](https://virtualpinballspreadsheet.github.io/).

The app follows the same tags as VPin Studio:

| Tag | What it does |
| --- | --- |
| A spreadsheet link | Says which table the game is. With a `#` and a version at the end, only that version counts. |
| `vps:allVersions` | Every version of the linked table counts. |
| `vps:singlescore` | One score from each player; later ones aren't sent. |
| `vps:multiscore` | Keeps several scores from each player. |
| `vps:disabled` | The app ignores the game. |

Scores aren't sent to locked or hidden games.
