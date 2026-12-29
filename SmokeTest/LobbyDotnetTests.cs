using System.IO.Compression;
using PinballLobby.Tests;
using VPTableManager.Lobby;
using VPTableManager.Models;
using VPTableManager.Services;

namespace SmokeTest;

public class LobbyDotnetTests : SmokeBase
{
    [Fact]
    public void LobbyRuntimeIsFound()
    {
        Check(
            LobbyDotnet.HasLobbyRuntime(LobbyDotnet.DotnetRoots()),
            "lobby runtime: found on this PC (the SDK that builds this test includes it)"
        );
    }
}
