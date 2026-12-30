using CommunityToolkit.Mvvm.Input;
using VPTableManager.Services;

namespace VPTableManager.ViewModels;

// My Tables → ⋯ → Scores & achievements → Turn achievements on/off: changes the game's Home Team settings without its operator menu.
public sealed partial class LibraryViewModel
{
    [RelayCommand]
    async Task SwitchAchievements(InstalledItem item)
    {
        var table = item.Table;
        if (!App.Status.TryBeginBusy(table.TablePath))
        {
            return;
        }
        var on = !item.AchievementsOn;
        try
        {
            App.Status.Text = $"Turning achievements {(on ? "on" : "off")} in {item.Title}…";
            await Task.Run(() => HomeTeamSwitch.Set(Settings, table, on));
            App.Status.Text = on
                ? $"Achievements are on in {item.Title}. Player 1 is signed in when you play."
                : $"Achievements are off in {item.Title}. The ones you have are kept.";
        }
        catch (Exception e) when (HomeTeamSwitch.IsExpected(e))
        {
            App.Status.Text = "";
            await Ui.ChoiceAsync(
                $"Couldn't turn achievements {(on ? "on" : "off")} in {item.Title}",
                e.Message,
                ["OK"]
            );
        }
        finally
        {
            App.Status.EndBusy(table.TablePath);
        }
        await ReadHomeTeamAsync([item]);
    }
}
