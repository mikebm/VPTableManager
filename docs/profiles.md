# Profiles

Profiles keep scores apart when other people play on your PC. For a one-off visitor, pick **Guest**: there is nothing to set up.

## Add someone

In **Setup → Profiles**, enter their name and the initials they use on the machines, then click **ADD**. No two profiles can have the same initials. Dots, spaces and capitals make no difference: `Y.J`, `Y J` and `yj` are the same.

The rest is optional. Change it and click **SAVE**:

- **Name on iScored**, if it's not their profile name, and **Send their scores to iScored** (off for a new profile).
- **PINemHi name and code**, if they have an account. Without one, their games aren't sent to PINemHi. The code is kept in VP Table Manager's `settings.json`.
- **Stern achievements**, with [HomeTeam](stern-achievements.md). The app creates their HomeTeam player and keeps its name, initials (the first set of one to three letters) and colour the same as the profile. Without it, their games go to a HomeTeam player called Guest.

Your name, initials, iScored name and PINemHi account are at the top of the same page.

If you already have HomeTeam players, they become profiles the first time. You are the one with your initials, or else player 1. If that's wrong, click **THIS IS ME** on the right player.

## Scores from before

Scores already on a machine's list under a profile's initials count on their own. **PULL IN SCORES** is for earlier games that were too low for the list, so no initials were asked. For [Stern achievements](stern-achievements.md) tables it also offers the best score HomeTeam kept for the profile's player, already ticked, when it beats what's counted.

On a profile, it lists each table's last game, read from its saved scores, with the date they were last saved. Tick the ones that person played, or **Select all**. A score that's on the machine's list, or is another profile's best, isn't listed. Pulled-in scores stay on this PC and aren't sent to iScored or PINemHi.

It works with ROM tables whose saved scores include the last game, and only for one-player games.

## Who is playing

The current profile shows at the top of the window, in couch mode, and under the table ring in the Pinball Lobby. Change it there. The **＋** button beside it opens the page to add one. In the lobby, and in couch mode for the cabinet and game controller buttons:

| Controls | Button |
| --- | --- |
| Cabinet | VPX's second coin button (Coin 2) |
| Quest controllers | Hold the left grip and press B |
| Game controller | Click the right stick |
| Keyboard | Ctrl+U |

The choice stays until you change it, and goes back to you when VP Table Manager or a lobby shortcut is started.

## Whose score is it

- A score entered with initials goes to the profile that has them, whoever is picked.
- Initials that no profile has are ignored.
- Many tables without a ROM save a high score list in their `user\VPReg.ini`. The app reads those lists too, so a score entered with initials counts. A score too low for the list isn't saved by the table, so it isn't recorded.
- Your best is on the table's card and at the top of **On this PC** in its scores window, whether or not it made the machine's list.
- With most ROM tables, the best one-player game since it was started counts, not only the last. Some older machines keep the score where the app can't follow it, so only the last game counts there. The app reads the score from Visual Pinball's memory while you play, and changes nothing there. If it can't find it, the last game is read from the table's saved scores after you quit.
- A score too low for the machine's list is asked no initials. It goes to whoever is picked, in one-player games.
- **Guest** records nothing of its own and sends nothing to iScored, PINemHi or your achievements. Scores entered with a profile's initials still count for that profile. Play count and time are still kept.

A card in My Tables shows the best score of whoever is picked, and the lobby shows it before the other boards.

PINemHi sends under the picked profile's account, whatever initials are entered. Switch before someone else plays.

Scores already recorded stay with the profile they were recorded for. A score without initials made before you added someone stays yours. A listed score with their initials counts for them once they have a profile.

## Remove someone

**REMOVE** asks whether to keep their scores. Kept scores come back if you add the same initials again. Their HomeTeam player stays unless you tick **Also delete their achievements**. Anything already on iScored or PINemHi stays.
