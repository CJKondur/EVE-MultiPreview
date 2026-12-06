using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P8: rounded thumbnail corners, off by default. The outline is pure; the setting is one profile key.
/// The window tests need a created handle and live in ShellRenderThumbnailCornersTests.</summary>
public class ThumbnailCornersTests
{
    private static SettingDescriptor Card() => SettingsRegistry.Settings.Single(d => d.Id == "thumbs.text.cornerRadius");

    [Fact]
    public void RoundedPath_HasTheWindowBounds_AndCutsTheCorner()
    {
        using var path = ThumbnailWindow.RoundedPath(200, 120, 12);
        var bounds = path.GetBounds();
        Assert.Equal((0f, 0f, 200f, 120f), (Math.Round(bounds.X), Math.Round(bounds.Y), Math.Round(bounds.Width), Math.Round(bounds.Height)));
        Assert.False(path.IsVisible(0, 0));           // the corner pixel is cut
        Assert.False(path.IsVisible(2, 2));
        Assert.True(path.IsVisible(5, 5));            // inside the arc
        Assert.False(path.IsVisible(197, 117));       // and the other corner, diagonally
        Assert.True(path.IsVisible(100, 60));         // the centre
        Assert.True(path.IsVisible(1, 60));           // the straight edges are whole
        Assert.True(path.IsVisible(100, 1));
    }

    [Fact]
    public void RoundedPath_ClampsTheRadiusToHalfTheShorterSide()
    {
        // 200 x 120: half the shorter side is 60. A radius of 500 must give the same outline as 60, not a bow tie.
        using var clamped = ThumbnailWindow.RoundedPath(200, 120, 500);
        using var pill = ThumbnailWindow.RoundedPath(200, 120, 60);
        for (int y = 0; y < 120; y += 3)
            for (int x = 0; x < 200; x += 3)
                Assert.Equal(pill.IsVisible(x, y), clamped.IsVisible(x, y));
        Assert.True(clamped.IsVisible(100, 60));
        Assert.False(clamped.IsVisible(2, 2));
    }

    [Fact]
    public void RoundedPath_ZeroRadius_IsTheWholeRectangle()
    {
        using var path = ThumbnailWindow.RoundedPath(80, 50, 0);
        Assert.True(path.IsVisible(0, 0));
        Assert.True(path.IsVisible(79, 49));
        using var negative = ThumbnailWindow.RoundedPath(80, 50, -5);
        Assert.True(negative.IsVisible(0, 0));
    }

    [Fact]
    public void CornerRadius_IsOneProfileKey_OldFilesLoadUnchanged()
    {
        Assert.Equal(0, new AppSettings().ThumbnailCornerRadius);
        Assert.Equal(0, new Profile().ThumbnailCornerRadius);
        // A save writes it once per profile, and the key is in the profile's Thumbnail Settings (the golden pins where).
        var saved = SettingsService.Canonical(new AppSettings());
        Assert.Single(Regex.Matches(saved, "\"ThumbnailCornerRadius\": 0"));
        NewKeys.OlderFileLoads("ThumbnailCornerRadius", s => s.ThumbnailCornerRadius, 0, s => s.ThumbnailCornerRadius = 12, 12);
    }

    [Theory]
    [InlineData(99, 24)]
    [InlineData(24, 24)]
    [InlineData(-5, 0)]
    [InlineData(7, 7)]
    public void AHandEditedFile_IsHeldToTheCardsRange_OnLoad(int inFile, int loaded)
    {
        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var text = SettingsService.Canonical(new AppSettings());
        Assert.Contains("\"ThumbnailCornerRadius\": 0", text);
        File.WriteAllText(path, text.Replace("\"ThumbnailCornerRadius\": 0", "\"ThumbnailCornerRadius\": " + inFile));
        var service = new SettingsService(path);
        service.Load();
        Assert.Equal(loaded, service.Settings.ThumbnailCornerRadius);
    }

    [Fact]
    public void TheCard_IsOnTheBordersHelp_ZeroToTwentyFour_AndApplyingRepaintsThumbnails()
    {
        var card = Card();
        Assert.Equal(new[] { "AppSettings.ThumbnailCornerRadius" }, card.Binds);
        Assert.Equal((0.0, (double)ThumbnailWindow.MaxCornerRadius, "L.S.Unit.Px"), (card.Min, card.Max, card.UnitKey));
        Assert.Equal(24, ThumbnailWindow.MaxCornerRadius);
        Assert.Equal(ApplyScope.Thumbnails, card.Apply);
        Assert.Null(card.ShowIf);
        Assert.Null(card.Validate!(0.0));
        Assert.Null(card.Validate!(24.0));
        Assert.Equal(Setting.ErrRange, card.Validate!(25.0));
        Assert.Equal(Setting.ErrRange, card.Validate!(-1.0));
        Assert.Equal(ThumbnailsPages.TextId, SettingsRegistry.PageOf(card.Id)!.Id);
        var topic = HelpTopics.ForSetting(card.Id);
        Assert.Equal(("thumbs.text", "borders"), (topic!.PageId, topic.Id));
    }

    [Fact]
    public void TheStrings_AreInNineLanguages_AndTheHelpNamesTheCardByItsOwnTitle()
    {
        NewKeys.InNineLanguages("L.S.thumbs.text.cornerRadius", "L.S.thumbs.text.cornerRadius.Desc");
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            Assert.Contains("**" + strings["L.S.thumbs.text.cornerRadius"] + "**", strings["L.Help.thumbs.text.borders.Body"]);
        }
    }

    [Theory]
    [InlineData(-3, 0)]
    [InlineData(0, 0)]
    [InlineData(12, 12)]
    [InlineData(24, 24)]
    [InlineData(99, 24)]
    public void TheWindow_HoldsTheRadiusToZeroToTwentyFour(int asked, int held) => Sta.Run(() =>
    {
        using var thumb = new ThumbnailWindow();
        thumb.Initialize(IntPtr.Zero, "Fixture Alpha", 200, 120, -10000, -10000);
        try
        {
            thumb.SetCornerRadius(asked);
            // Without a handle nothing is asked of Windows; the region the window holds is the one it would give.
            Assert.Equal(held == 0, thumb.Region == null);
            if (held > 0)
            {
                using var expected = ThumbnailWindow.RoundedPath(200, 120, held);
                using var expectedRegion = new Region(expected);
                using var screen = Graphics.FromHwnd(IntPtr.Zero);
                Assert.True(thumb.Region!.Equals(expectedRegion, screen));
            }
        }
        finally { thumb.Cleanup(); }
    });
}
