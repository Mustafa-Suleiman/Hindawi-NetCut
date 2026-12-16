using ArpShaper;
using Xunit;

namespace ArpShaper.Tests;

public class GamePingTests
{
    [Theory]
    [InlineData(12, "Excellent")]
    [InlineData(59.9, "Excellent")]
    [InlineData(60, "Good")]
    [InlineData(109.9, "Good")]
    [InlineData(110, "Fair")]
    [InlineData(179.9, "Fair")]
    [InlineData(180, "Poor")]
    [InlineData(420, "Poor")]
    public void QualityUsesCheckPingStyleBands(double milliseconds, string expected)
    {
        Assert.Equal(expected, GamePingService.QualityFor(milliseconds));
    }

    [Fact]
    public void PubgPresetHasTheSevenHostingRegions()
    {
        Assert.Equal(7, GamePresets.Pubg.Regions.Count);
        Assert.Equal("Frankfurt", GamePresets.Pubg.Regions[0].Label);
        Assert.Equal("Tokyo", GamePresets.Pubg.Regions[^1].Label);
        Assert.Equal(7, GamePresets.Pubg.Regions.Select(r => r.Id).Distinct().Count());
        Assert.All(
            GamePresets.Pubg.Regions,
            region => Assert.Equal(Uri.UriSchemeHttps, region.Endpoint.Scheme));
    }

    [Fact]
    public void SteamPresetCoversTheMajorSteamRegions()
    {
        Assert.Equal(10, GamePresets.Steam.Regions.Count);
        Assert.Equal(10, GamePresets.Steam.Regions.Select(r => r.Id).Distinct().Count());
        Assert.Contains(GamePresets.Steam.Regions, r => r.Label == "Seoul");
        Assert.Contains(GamePresets.Steam.Regions, r => r.Label == "Sydney");
        Assert.All(
            GamePresets.Steam.Regions,
            region => Assert.Equal(Uri.UriSchemeHttps, region.Endpoint.Scheme));
    }

    [Fact]
    public void NoReplyIsReportedHonestly()
    {
        var result = new GamePingResult(GamePresets.Pubg.Regions[0], null, null, null, 0, 0, 7);

        Assert.False(result.HasReply);
        Assert.Equal("No reply", result.Quality);
    }
}
