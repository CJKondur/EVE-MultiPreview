using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using DrawingSize = System.Drawing.Size;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P26 and P27: the minimum thumbnail size becomes the drag-resize floor once its new switch is on, and
/// ThumbnailGutter spaces the column MultiPreview lays out. Files holding the stored defaults see no change.</summary>
public class ResizeLimitAndGapTests
{
    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);

    /// <summary>Review Focus 2: a fresh file (50 × 50), an EVE-O import (192 × 108), an old AHK file without the key
    /// (100 × 60) and a player's 100 × 100 all keep today's 80 × 50 floor until the limit is turned on.</summary>
    [Theory]
    [InlineData(50, 50)]
    [InlineData(192, 108)]
    [InlineData(100, 60)]
    [InlineData(100, 100)]
    public void ResizeFloor_StaysAt80x50_UntilTheLimitIsOn(double width, double height)
    {
        var s = new AppSettings { ThumbnailMinimumSize = new ThumbnailSize { Width = width, Height = height } };
        Assert.Equal((80, 50), ThumbnailManager.ResizeFloor(s));
        s.ThumbnailMinimumSizeEnabled = true;
        Assert.Equal(((int)width, (int)height), ThumbnailManager.ResizeFloor(s));
    }

    [Fact]
    public void ResizeFloor_HoldsAnOddStoredSizeToItsRange()
    {
        var s = new AppSettings { ThumbnailMinimumSizeEnabled = true, ThumbnailMinimumSize = new ThumbnailSize { Width = 0, Height = 99999 } };
        Assert.Equal((ThumbnailManager.MinFloor, ThumbnailManager.MaxFloor), ThumbnailManager.ResizeFloor(s));
    }

    [Fact]
    public void ResizeDrag_StopsAtTheFloor() => Sta.Run(() =>
    {
        Assert.Equal((80, 50), ThumbnailWindow.ResizedTo(300, 170, -400, -400, new DrawingSize(80, 50)));
        Assert.Equal((192, 108), ThumbnailWindow.ResizedTo(300, 170, -400, -400, new DrawingSize(192, 108)));
        Assert.Equal((340, 190), ThumbnailWindow.ResizedTo(300, 170, 40, 20, new DrawingSize(192, 108)));
        using var thumb = new ThumbnailWindow();
        Assert.Equal(new DrawingSize(80, 50), thumb.ResizeFloor);    // until ApplySettings hands it the setting
    });

    [Fact]
    public void LimitCards_ShowTheSizeOnlyWhileOn()
    {
        Assert.Equal(new[] { "AppSettings.ThumbnailMinimumSizeEnabled" }, Find("thumbs.appearance.minSizeOn").Binds);
        Assert.Equal(ApplyScope.Thumbnails, Find("thumbs.appearance.minSizeOn").Apply);
        foreach (var id in new[] { "thumbs.appearance.minWidth", "thumbs.appearance.minHeight" })
        {
            var d = Find(id);
            Assert.Equal(new[] { "AppSettings.ThumbnailMinimumSize" }, d.Binds);
            Assert.Equal(ApplyScope.Thumbnails, d.Apply);
            Assert.False(d.ShowIf!(new AppSettings()));
            Assert.True(d.ShowIf!(new AppSettings { ThumbnailMinimumSizeEnabled = true }));
            Assert.Equal(Setting.ErrRange, d.Validate!(0.0));   // below the 1 px floor
        }
        var s = new AppSettings();
        Find("thumbs.appearance.minWidth").Set(s, 120.4);
        Assert.Equal(120, s.ThumbnailMinimumSize.Width);            // whole pixels, as the old box stored
    }

    /// <summary>The default 8 px gives exactly the old fixed layout.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(11)]
    [InlineData(12)]
    public void FlowSlot_WithTheDefaultGap_IsTheOldLayout(int index)
    {
        const int startX = 20, startY = 20, width = 280, height = 180, gap = 8, bottom = 1040;
        int maxPerCol = Math.Max(1, (bottom - startY) / (height + gap));
        var old = (startX + index / maxPerCol * (width + gap), startY + index % maxPerCol * (height + gap));
        Assert.Equal(old, ThumbnailManager.FlowSlot(index, startX, startY, width, height, new AppSettings().ThumbnailGutter, bottom));
    }

    [Fact]
    public void FlowSlot_UsesTheGap()
    {
        Assert.Equal((20, 20 + 2 * (180 + 30)), ThumbnailManager.FlowSlot(2, 20, 20, 280, 180, 30, 1040));
        Assert.Equal((20 + 280 + 30, 20), ThumbnailManager.FlowSlot(4, 20, 20, 280, 180, 30, 1040));   // 4 fit in a column
        Assert.Equal((20, 20 + 180), ThumbnailManager.FlowSlot(1, 20, 20, 280, 180, -5, 1040));         // a negative gap is 0
    }

    /// <summary>Home › Direction for new thumbnails: columns by default, else rows that wrap at the work area's right edge.</summary>
    [Fact]
    public void DefaultSlot_GoesDown_OrAcrossWhenHorizontal()
    {
        var wa = new System.Drawing.Rectangle(1920, 100, 1000, 700);   // a second monitor
        var s = new AppSettings();
        Assert.Equal((1940, 120 + 188), ThumbnailManager.DefaultSlot(s, 1, wa, 280, 180));
        Assert.Equal((1940 + 288, 120), ThumbnailManager.DefaultSlot(s, 3, wa, 280, 180));      // 3 fit in a column
        s.ThumbnailStartHorizontal = true;
        Assert.Equal((1940, 120), ThumbnailManager.DefaultSlot(s, 0, wa, 280, 180));
        Assert.Equal((1940 + 288, 120), ThumbnailManager.DefaultSlot(s, 1, wa, 280, 180));
        Assert.Equal((1940, 120 + 188), ThumbnailManager.DefaultSlot(s, 3, wa, 280, 180));      // 3 fit in a row
    }

    [Fact]
    public void DirectionCard_IsOnHomeInSimpleMode_AndVerticalByDefault()
    {
        var d = Find("home.spawnDirection");
        var s = new AppSettings();
        Assert.True(d.Simple);
        Assert.Equal("vertical", d.Get(s));
        d.Set(s, "horizontal");
        Assert.True(s.ThumbnailStartHorizontal);
        Assert.Equal("horizontal", d.Get(s));
        NewKeys.OlderFileLoads("ThumbnailStartHorizontal", x => x.ThumbnailStartHorizontal, false, x => x.ThumbnailStartHorizontal = true, true);
    }

    /// <summary>Applying settings again puts each thumbnail with no saved place back in its own slot, not all on the start place.</summary>
    [Fact]
    public void ReapplyingSettings_KeepsUnsavedThumbnailsApart() =>
        Assert.Contains("DefaultSlot(s, thumb.DefaultSlotIndex, GetTargetMonitorWorkArea(s.PreferredMonitor), startW, startH)",
            System.IO.File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs")));

    [Fact]
    public void FlowSlot_HoldsAHugeGapToTheCardsRange()
    {
        Assert.Equal(ThumbnailManager.FlowSlot(7, 20, 20, 280, 180, 200, 1040), ThumbnailManager.FlowSlot(7, 20, 20, 280, 180, int.MaxValue, 1040));
        Assert.Equal(ThumbnailManager.FlowSlot(7, 20, 20, 280, 180, 200, 1040), ThumbnailManager.FlowSlot(7, 20, 20, 280, 180, 5000, 1040));
    }

    [Trait("Category", "LocalOnly")] // needs docs/superpowers/specs/2026-10-07-settings-ui-parity.json, which is local only (docs/ is not in git)
    [Fact]
    public void GapCard_ClaimsTheOldBox()
    {
        var d = Find("thumbs.layout.gap");
        Assert.Equal(new[] { "AppSettings.ThumbnailGutter" }, d.Binds);
        Assert.Equal(ApplyScope.Save, d.Apply);                      // read when a thumbnail is placed
        Assert.Contains("TxtGutter", d.Replaces);
        Assert.False(ParityData.Load().Excluded.ContainsKey("AppSettings.ThumbnailGutter"));
    }

    // IDEAS P7 (Plan 19): keep the dragged thumbnail's own shape while the mouse resizes it.
    private static readonly DrawingSize Floor = new(80, 50);
    private const double Wide = 400.0 / 225.0;

    [Fact]
    public void WithoutARatio_NothingChanges()
    {
        Assert.Equal((80, 50), ThumbnailWindow.ResizedTo(300, 170, -400, -400, Floor, null));
        Assert.Equal((192, 108), ThumbnailWindow.ResizedTo(300, 170, -400, -400, new DrawingSize(192, 108), null));
        Assert.Equal((340, 190), ThumbnailWindow.ResizedTo(300, 170, 40, 20, new DrawingSize(192, 108), null));
        Assert.Equal(ThumbnailWindow.ResizedTo(300, 170, 40, 20, Floor), ThumbnailWindow.ResizedTo(300, 170, 40, 20, Floor, null));
    }

    [Fact]
    public void AWiderDrag_GrowsBothSides_InTheRatio()
    {
        Assert.Equal((560, 315), ThumbnailWindow.ResizedTo(400, 225, 160, 0, Floor, Wide));
        Assert.Equal((560, 315), ThumbnailWindow.ResizedTo(400, 225, 160, 50, Floor, Wide));      // dy asks for less width than dx: dx wins
        Assert.Equal((560, 315), ThumbnailWindow.ResizedTo(400, 225, 160, -50, Floor, ThumbnailWindow.RatioOf(400, 225)));
    }

    /// <summary>The rule: dy counts as dy * ratio of width, and whichever of that and dx has the larger absolute value
    /// drives the width (a tie goes to dx). So a drag with only a vertical movement works, down grows and up shrinks.</summary>
    [Fact]
    public void AVerticalOnlyDrag_GrowsAndShrinks_InTheRatio()
    {
        Assert.Equal((560, 315), ThumbnailWindow.ResizedTo(400, 225, 0, 90, Floor, Wide));
        Assert.Equal((240, 135), ThumbnailWindow.ResizedTo(400, 225, 0, -90, Floor, Wide));
        // A vertical drag on a square keeps it a square.
        Assert.Equal((350, 350), ThumbnailWindow.ResizedTo(300, 300, 0, 50, Floor, 1.0));
        Assert.Equal((250, 250), ThumbnailWindow.ResizedTo(300, 300, 0, -50, Floor, 1.0));
    }

    [Fact]
    public void ADiagonalDrag_FollowsTheLargerMovement()
    {
        Assert.Equal((560, 315), ThumbnailWindow.ResizedTo(400, 225, 160, 45, Floor, Wide));       // dx larger
        Assert.Equal((560, 315), ThumbnailWindow.ResizedTo(400, 225, 40, 90, Floor, Wide));        // dy larger
        Assert.Equal((240, 135), ThumbnailWindow.ResizedTo(400, 225, -160, 45, Floor, Wide));      // dx larger, shrinking
        Assert.Equal((240, 135), ThumbnailWindow.ResizedTo(400, 225, 100, -90, Floor, Wide));      // dy larger, shrinking
        Assert.Equal((350, 350), ThumbnailWindow.ResizedTo(300, 300, 50, 50, Floor, 1.0));         // a tie: dx
        Assert.Equal((250, 250), ThumbnailWindow.ResizedTo(300, 300, -50, -50, Floor, 1.0));
    }

    [Fact]
    public void ASmallerDrag_ShrinksBothSides() =>
        Assert.Equal((240, 135), ThumbnailWindow.ResizedTo(400, 225, -160, 0, Floor, Wide));

    [Fact]
    public void TheFloor_IsKeptWithTheRatio()
    {
        foreach (var (dx, dy) in new[] { (-399, -224), (-1000, -1000), (-320, 0), (-398, -5000) })
        {
            var (w, h) = ThumbnailWindow.ResizedTo(400, 225, dx, dy, Floor, Wide);
            Assert.True(w >= Floor.Width && h >= Floor.Height, $"{w} x {h} is under the floor");
            Assert.True(Math.Abs(h - w / Wide) <= 1.0, $"{w} x {h} is not in the ratio");
        }
        Assert.Equal((89, 50), ThumbnailWindow.ResizedTo(400, 225, -399, -224, Floor, Wide));
        // A start at the floor stays at it; a tall shape grows its width to keep the height at the floor's.
        Assert.Equal((80, 50), ThumbnailWindow.ResizedTo(80, 50, 0, 0, Floor, 1.6));
        var tall = ThumbnailWindow.ResizedTo(100, 400, -60, 0, Floor, 0.25);
        Assert.True(tall.Width >= 80 && tall.Height >= 50 && Math.Abs(tall.Width - tall.Height * 0.25) <= 1.0, tall.ToString());
    }

    [Fact]
    public void AVeryWideShape_HoldsTheFloorOnItsThinSide() =>
        Assert.Equal((2000, 50), ThumbnailWindow.ResizedTo(4000, 100, -3950, 0, Floor, 40.0));

    [Fact]
    public void ARatioOfOne_GivesASquare()
    {
        Assert.Equal((350, 350), ThumbnailWindow.ResizedTo(300, 300, 50, -20, Floor, 1.0));
        Assert.Equal((80, 80), ThumbnailWindow.ResizedTo(300, 300, -290, 0, Floor, 1.0));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ABadRatio_ActsAsNone(double ratio)
    {
        foreach (var (dx, dy) in new[] { (40, 20), (-400, -400), (0, 0) })
            Assert.Equal(ThumbnailWindow.ResizedTo(300, 170, dx, dy, Floor, null), ThumbnailWindow.ResizedTo(300, 170, dx, dy, Floor, ratio));
    }

    [Fact]
    public void ABadStartSize_DoesNotDivideByZero()
    {
        Assert.Equal(400.0 / 225.0, ThumbnailWindow.RatioOf(400, 225));
        Assert.Equal(1.0, ThumbnailWindow.RatioOf(7, 7));
        foreach (var (w, h) in new[] { (0.0, 0.0), (0.0, 50.0), (50.0, 0.0), (-10.0, 50.0), (50.0, -10.0), (double.NaN, 50.0),
                                       (50.0, double.NaN), (double.PositiveInfinity, 50.0), (50.0, double.PositiveInfinity), (1e308, 1e-308) })
            Assert.Null(ThumbnailWindow.RatioOf(w, h));
        // A zero start size gives no ratio, so the drag is the plain one.
        Assert.Equal(ThumbnailWindow.ResizedTo(0, 0, 50, 50, Floor), ThumbnailWindow.ResizedTo(0, 0, 50, 50, Floor, ThumbnailWindow.RatioOf(0, 0)));
    }

    [Theory]
    [InlineData(1e9)]
    [InlineData(1e-9)]
    public void AnAbsurdRatio_NeverOverflowsOrDropsUnderTheFloor(double ratio)
    {
        var (w, h) = ThumbnailWindow.ResizedTo(400, 225, -1000, -1000, Floor, ratio);
        Assert.InRange(w, Floor.Width, short.MaxValue);
        Assert.InRange(h, Floor.Height, short.MaxValue);
    }
}
