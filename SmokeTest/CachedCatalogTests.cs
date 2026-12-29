using System.IO.Compression;
using PinballLobby.Tests;
using VPTableManager.Lobby;
using VPTableManager.Models;
using VPTableManager.Services;

namespace SmokeTest;

public class CachedCatalogTests : SmokeBase
{
    [Fact]
    public void CachedCatalogGivesBackglasses()
    {
        var games = Smoke.Games;

        if (VpsCatalog.LoadCached() is { } cachedGames)
        {
            var realIndex = LobbyArt.BackglassIndex(cachedGames);
            Console.WriteLine(
                $"cached VPS catalog: {cachedGames.Count} games, {realIndex.Count} with a backglass picture"
            );
            Check(
                realIndex.Count > 1000,
                "this PC's cached VPS catalog gives backglass pictures for most games"
            );
        }
    }
}
