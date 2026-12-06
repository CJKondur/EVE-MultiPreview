using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class AppearancePageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);
    private static EditorItem Editor(string id) => SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == id);

    [Fact]
    public void Appearance_OpensTheThumbnailsGroup() =>
        Assert.Equal(ThumbnailsPages.AppearanceId, SettingsRegistry.Pages.First(p => p.Group == NavGroup.Thumbnails).Id);

    /// <summary>Review Focus 3: ThumbnailManager.ParseColor paints anything else grey.</summary>
    [Theory]
    [InlineData("#4CC2FF", true)]
    [InlineData("0x4cc2ff", true)]
    [InlineData("4CC2FF", true)]
    [InlineData(" #4CC2FF ", true)]
    [InlineData("rgb(1,2,3)", false)]
    [InlineData("#ABC", false)]
    [InlineData("#FF4CC2FF", false)]
    [InlineData("Red", false)]
    [InlineData("", false)]
    public void ThumbnailColours_AcceptOnlyWhatThumbnailsPaint(string input, bool ok) =>
        Assert.Equal(ok, Find("thumbs.appearance.background").Validate!(input) == null);

    [Fact]
    public void Colour_IsStoredLikeTheOldWindowStoredIt()
    {
        var d = Find("thumbs.appearance.background");
        d.Set(S, "#4CC2FF");                                   // the picker's form
        Assert.Equal("0x4cc2ff", S.ThumbnailBackgroundColor);
        d.Set(S, " 0xAABBCC ");                                // typed: trimmed, kept
        Assert.Equal("0xAABBCC", S.ThumbnailBackgroundColor);
        Assert.Equal(ApplyScope.Thumbnails, d.Apply);
        Assert.Equal(new[] { "AppSettings.ThumbnailBackgroundColor" }, d.Binds);
    }

    [Fact]
    public void HoverScale_IsAPercentage_ThatNeverMovesAStoredValue()
    {
        var d = Find("thumbs.appearance.hoverScale");
        S.HoverScale = 1.5;
        Assert.Equal(150.0, d.Get(S));
        foreach (var p in Enumerable.Range(110, 191))
        {
            d.Set(S, (double)p);
            Assert.Equal((double)p, d.Get(S));
        }
        S.HoverScale = 0.9;                                    // "no zoom" by value
        Assert.Equal(ThumbnailFields.ZoomMin, d.Get(S));       // shown at the slider's end…
        Assert.Equal(0.9, S.HoverScale);                       // …and not written
        Assert.False(d.ShowIf!(new AppSettings { ResizeThumbnailsOnHover = false }));
        Assert.True(d.ShowIf!(new AppSettings { ResizeThumbnailsOnHover = true }));
        Assert.Equal(ApplyScope.Thumbnails, d.Apply);
        Assert.Equal(ApplyScope.Thumbnails, Find("thumbs.appearance.hoverZoom").Apply);
    }

    [Fact]
    public void Opacity_IsHomesCard_AndHoverFollowsTheOpacityPath()
    {
        var d = Find("thumbs.appearance.opacity");
        d.Set(S, 50.0);
        Assert.Equal(128, S.ThumbnailOpacity);
        Assert.Equal(50, d.Get(S));
        Assert.Equal(ApplyScope.Opacity, d.Apply);
        Assert.Equal(ApplyScope.Opacity, Find("thumbs.appearance.opacityOnHover").Apply);   // ApplyOpacityToAll reads it
        Assert.Equal(ApplyScope.Save, Find("thumbs.appearance.individualResize").Apply);    // read at each resize gesture
    }

    [Fact]
    public void ResizeAll_ValidatesThenStoresTheStartSize()
    {
        Assert.Equal(Setting.ErrNotANumber, ResizeAll.Apply(_t.Ctx, "wide", "225"));
        Assert.Equal(Setting.ErrRange, ResizeAll.Apply(_t.Ctx, "10", "225"));
        Assert.False(_t.Timer.Armed);
        Assert.Null(ResizeAll.Apply(_t.Ctx, "400", "225"));    // no thumbnails running: only the starting size
        Assert.Equal((400.0, 225.0), (S.ThumbnailStartLocation.Width, S.ThumbnailStartLocation.Height));
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, _t.Calls);
    }

    [Fact]
    public void ResizeAllEditor_ShowsTheStartSize_AndWritesNothing() => Sta.Run(() =>
    {
        S.ThumbnailStartLocation.Width = 333;
        S.ThumbnailStartLocation.Height = 200;
        var editor = new ResizeAllEditor(_t.Ctx);
        Assert.Equal(("333", "200"), (editor.WidthText, editor.HeightText));
        Assert.False(_t.Timer.Armed);
    });

    /// <summary>IDEAS P26: the minimum size has its cards now; the old boxes are claimed by them, not by Resize every
    /// thumbnail, and the parity data no longer excludes the setting.</summary>
    [Trait("Category", "LocalOnly")] // needs docs/superpowers/specs/2026-10-07-settings-ui-parity.json, which is local only (docs/ is not in git)
    [Fact]
    public void MinimumSize_HasItsCards_AndTheOldBoxesMoveToThem()
    {
        var parity = ParityData.Load();
        Assert.False(parity.Excluded.ContainsKey("AppSettings.ThumbnailMinimumSize"));
        Assert.DoesNotContain("TxtMinWidth", Editor("thumbs.appearance.resizeAll").Replaces);
        Assert.Contains("TxtMinWidth", Find("thumbs.appearance.minWidth").Replaces);
        Assert.Contains("TxtMinHeight", Find("thumbs.appearance.minHeight").Replaces);
    }
}
