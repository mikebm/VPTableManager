using VPTableManager.Services;

namespace VPTableManager.ViewModels;

public sealed partial class PlayViewModel
{
    /// <summary>
    /// The first time a Stern SPIKE 2 table is started: asks once, for all of them, whether to turn achievements on.
    /// Returns false when the player goes to Setup to get HomeTeam instead of playing.
    /// </summary>
    async Task<bool> OfferAchievementsAsync(InstalledItem item)
    {
        if (
            Settings.HomeTeamTurnOn != null
            || !HomeTeam.IsOn(Settings)
            || HomeTeam.TitleFor(item.Table.Manifest) == null
        )
        {
            return true;
        }
        var installed = HomeTeam.PluginDir(Settings) != null;
        if (!installed && HomeTeam.WhyNot(Settings) != null)
        {
            return true; // it can't be installed now: ask another time
        }
        const string What =
            "Stern's SPIKE 2 machines have achievements. The app can turn them on in all your Stern tables that run with VPMU. They are kept on this PC.\n\n";
        const string Once =
            "The first start of a table you've never played takes about 10 seconds longer.\n\n"
            + "You can change this in Setup → Stern Achievements.";
        var chosen = await Ui.ChoiceAsync(
            "Turn on achievements?",
            installed
                ? What + Once
                : What
                    + "This needs HomeTeam, a free plugin for Visual Pinball X. GET HOMETEAM opens Setup, where you can install it.\n\n"
                    + Once,
            installed ? ["TURN ON", "NO THANKS"] : ["GET HOMETEAM", "NO THANKS"]
        );
        if (chosen < 0)
        {
            return true; // closed without an answer: ask another time
        }
        SaveSetting(s => s.HomeTeamTurnOn = chosen == 0);
        App.HomeTeam.LoadSettings(Settings);
        if (chosen != 0 || installed)
        {
            return true;
        }
        App.Couch.Close(); // it covers Setup
        App.OpenSetupCommand.Execute("hometeam");
        return false;
    }
}
