using System.IO.Compression;
using PinballLobby.Tests;
using VPTableManager.Lobby;
using VPTableManager.Models;
using VPTableManager.Services;

namespace SmokeTest;

public class UrlClassificationTests : SmokeBase
{
    [Fact]
    public void ClassifiesUrls()
    {
        // 5. URL classification
        Check(
            BrowserDownloader.IsDirectFileUrl("https://github.com/a/b/releases/download/v1/t.zip"),
            "GitHub asset is direct"
        );
        Check(
            !BrowserDownloader.IsDirectFileUrl(
                "https://vpuniverse.com/files/file/24896-rise-against/"
            ),
            "VPU page goes through browser"
        );
    }
}
