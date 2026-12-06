using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class TextBordersPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);

    [Fact]
    public void TextSizes_AreWholeNumbers_ThatReadTheSameEverywhere()
    {
        var d = Find("thumbs.text.size");
        d.Set(S, 13.6);
        Assert.Equal("14", S.ThumbnailTextSize);
        Assert.Equal(14.0, d.Get(S));
        S.ThumbnailTextSize = "nonsense";
        Assert.Equal(12.0, d.Get(S));                         // ThumbnailManager's fallback, shown…
        Assert.Equal("nonsense", S.ThumbnailTextSize);        // …and not written
        Assert.Equal(Setting.ErrRange, d.Validate!(80.0));
        var stats = Find("thumbs.text.statsSize");
        S.ProcessStatsTextSize = "";
        Assert.Equal(9.0, stats.Get(S));
        Assert.Equal(new[] { "AppSettings.ProcessStatsTextSize" }, stats.Binds);
        Assert.False(stats.ShowIf!(new AppSettings { ShowProcessStats = false }));
    }

    [Fact]
    public void Font_CantBeEmpty()
    {
        var d = Find("thumbs.text.font");
        Assert.Equal("L.S.Err.FontName", d.Validate!("  "));
        Assert.Null(d.Validate!("Segoe UI"));
    }

    [Fact]
    public void TextStyle_AlsoReachesCropWindowNames()
    {
        foreach (var id in new[] { "thumbs.text.color", "thumbs.text.font", "thumbs.text.size" })
            Assert.Equal(ApplyScope.Thumbnails | ApplyScope.Crops, Find(id).Apply);
        Assert.Equal(ApplyScope.Thumbnails, Find("thumbs.text.showText").Apply);
    }

    [Fact]
    public void Margins_WriteTheNestedValue()
    {
        Find("thumbs.text.marginX").Set(S, 12.0);
        Assert.Equal(12.0, S.ThumbnailTextMargins.X);
        Assert.Equal(new[] { "AppSettings.ThumbnailTextMargins" }, Find("thumbs.text.marginY").Binds);
    }

    /// <summary>Final review I3: the old boxes stored whole numbers (the runtime casts to int).</summary>
    [Fact]
    public void Margins_AndStartPlace_StoreWholeNumbers()
    {
        S.ThumbnailTextMargins.X = 7;
        Find("thumbs.text.marginX").Set(S, 5.5);
        Assert.Equal(6.0, S.ThumbnailTextMargins.X);                 // half away from zero
        Find("thumbs.text.marginY").Set(S, 9.0);
        Assert.Equal((6.0, 9.0), (S.ThumbnailTextMargins.X, S.ThumbnailTextMargins.Y));   // Y leaves X alone
        Assert.Null(Find("thumbs.text.marginX").Validate!(5.5));     // "5.5" is accepted, then rounded
        Find("thumbs.layout.startX").Set(S, -10.5);
        Assert.Equal(-11.0, S.ThumbnailStartLocation.X);
        Find("thumbs.layout.startWidth").Set(S, 300.4);
        Assert.Equal(300.0, S.ThumbnailStartLocation.Width);
        foreach (var id in new[] { "thumbs.layout.startY", "thumbs.layout.startHeight" })
        {
            Find(id).Set(S, 123.5);
            Assert.Equal(124.0, Find(id).Get(S));
        }
    }

    /// <summary>Spec D11: the timer moved here from General.</summary>
    [Fact]
    public void SessionTimer_LivesHere_AndOnlySaves()
    {
        var d = Find("thumbs.text.showTimer");
        Assert.Equal(ThumbnailsPages.TextId, SettingsRegistry.PageOf(d.Id)!.Id);
        Assert.Equal(ApplyScope.Save, d.Apply);
        Assert.Contains("ChkShowTimer", d.Replaces);
    }

    [Fact]
    public void Highlight_OnlySaves_AndTheGroupOptionNeedsGroupBorders()
    {
        foreach (var id in new[] { "thumbs.text.highlight", "thumbs.text.highlightColor", "thumbs.text.highlightWidth", "thumbs.text.highlightInGroup" })
            Assert.Equal(ApplyScope.Save, Find(id).Apply);
        var inGroup = Find("thumbs.text.highlightInGroup");
        Assert.False(inGroup.ShowIf!(new AppSettings { ShowClientHighlightBorder = true, ShowAllColoredBorders = false }));
        Assert.True(inGroup.ShowIf!(new AppSettings { ShowClientHighlightBorder = true, ShowAllColoredBorders = true }));
        Assert.False(Find("thumbs.text.highlightColor").ShowIf!(new AppSettings { ShowClientHighlightBorder = false }));
    }

    [Fact]
    public void InactiveBorder_EmptyColourMeansNone()
    {
        var d = Find("thumbs.text.inactiveColor");
        Assert.Null(d.Validate!(""));
        d.Set(S, "");
        Assert.Equal("", S.InactiveClientBorderColor);
        Assert.Equal(ApplyScope.Thumbnails, d.Apply);
        Assert.Equal(Setting.ErrColor, Find("thumbs.text.highlightColor").Validate!(""));   // the highlight needs a colour
    }

    [Fact]
    public void BadgePosition_HasTheNineAnchors_AndShowsEmptyAsTopLeft()
    {
        var d = Find("thumbs.text.badgePosition");
        Assert.Equal(new object[] { "TopLeft", "Top", "TopRight", "Left", "Center", "Right", "BottomLeft", "Bottom", "BottomRight" },
            d.Options.Select(o => o.Value));
        S.CycleExclusionBadgePosition = "";
        Assert.Equal("TopLeft", d.Get(S));
        Assert.Equal("", S.CycleExclusionBadgePosition);     // shown, not written
        d.Set(S, "BottomRight");
        Assert.Equal("BottomRight", S.CycleExclusionBadgePosition);
        Assert.Equal(ApplyScope.Thumbnails, d.Apply);
    }

    [Fact]
    public void GroupBorders_OpenGroupsAtTheirSwitch()
    {
        var row = SettingsRegistry.Items.OfType<ActionRow>().Single(r => r.Id == "thumbs.text.groupBorders");
        row.Actions.Single().Run(_t.Ctx);
        Assert.Equal((ClientsPages.GroupsId, (string?)"clients.groups.showBorders"), _t.Host.Navigations.Single());
        // ShowAllColoredBorders has one switch, on Groups (spec §5).
        Assert.DoesNotContain(SettingsRegistry.Settings, s =>
            SettingsRegistry.PageOf(s.Id)?.Id == ThumbnailsPages.TextId && s.Binds.Contains("AppSettings.ShowAllColoredBorders"));
    }
}
