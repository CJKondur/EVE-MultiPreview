using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.Views;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace EveMultiPreview.Tests;

/// <summary>Plan 4 Task 5: the quick-switch wheel in the F2 look: cards around a centre disc, rows when a ring won't fit.
/// Tests build the wheel with Populate and show it off-screen without focus (ShowWheel takes focus; it is never called).</summary>
public class QuickSwitchWheelTests
{
    private static readonly Size FullHd = new(1920 * 0.9, 1040 * 0.9);

    private static Rect Card(QuickSwitchLayout l, int i) => new(l.Slots[i], new Size(QuickSwitchLayout.CardWidth, QuickSwitchLayout.CardHeight));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(16)]
    public void Ring_CardsNeverOverlap_NorTouchTheDisc(int count)
    {
        var l = QuickSwitchLayout.For(count, FullHd);
        Assert.True(l.Ring);
        Assert.Equal(count, l.Slots.Count);
        for (int i = 0; i < count; i++)
        {
            var card = Card(l, i);
            Assert.True(card.Left >= -0.5 && card.Top >= -0.5 && card.Right <= l.Canvas.Width + 0.5 && card.Bottom <= l.Canvas.Height + 0.5, $"card {i} leaves the canvas");
            for (int j = i + 1; j < count; j++) Assert.False(card.IntersectsWith(Card(l, j)), $"cards {i} and {j} overlap");
            // The nearest point of the card to the centre stays outside the disc.
            var nearest = new Point(System.Math.Clamp(l.Centre.X, card.Left, card.Right), System.Math.Clamp(l.Centre.Y, card.Top, card.Bottom));
            Assert.True((nearest - l.Centre).Length > l.Disc / 2, $"card {i} touches the disc");
        }
        Assert.True(l.Slots[0].Y < l.Centre.Y && System.Math.Abs(l.Slots[0].X + QuickSwitchLayout.CardWidth / 2 - l.Centre.X) < 0.5);   // 1 at the top
    }

    /// <summary>Review Focus 2: twenty or more clients on a 1080p screen. A ring that size wouldn't fit, so the cards go
    /// in rows that do.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(40)]
    public void Layout_FallsBackToRows_WhenTheRingWontFit(int count)
    {
        var l = QuickSwitchLayout.For(count, FullHd);
        Assert.False(l.Ring);
        Assert.True(l.Canvas.Width <= FullHd.Width && l.Canvas.Height <= FullHd.Height, $"{l.Canvas} doesn't fit");
        Assert.Equal(new Point(0, 0), l.Slots[0]);
        Assert.Equal(QuickSwitchLayout.MaxColumns * QuickSwitchLayout.CardWidth + (QuickSwitchLayout.MaxColumns - 1) * QuickSwitchLayout.Gap, l.Canvas.Width);
        Assert.Equal(1, l.SlotAt(new Point(QuickSwitchLayout.CardWidth + QuickSwitchLayout.Gap + 5, 5)));
        Assert.Equal(-1, l.SlotAt(new Point(QuickSwitchLayout.CardWidth + 2, 5)));   // the gap between two cards
    }

    [Fact]
    public void Wheel_ShowsEveryCard_WithItsKeyAndSystem() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var names = Enumerable.Range(1, 11).Select(i => "Pilot " + i).ToList();
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(names, n => n == "Pilot 1" ? "Jita" : null);
        wheel.UpdateLayout();
        Assert.Equal(names, wheel.CardOrder);
        Assert.Equal(new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "", "" }, wheel.CardNumbers);   // keys 1–9 only
        var texts = SurfaceHarness.Texts(wheel).Select(t => t.Text).ToList();
        Assert.Contains("Jita", texts);
        Assert.Contains("Press 1–9 or click", texts);
        Assert.True(wheel.Topmost);   // born topmost in its XAML, as before; nothing else sets it
    });

    [Theory]
    [InlineData(1, "Press 1 or click")]
    [InlineData(5, "Press 1–5 or click")]
    public void Hint_SaysWhichKeysWork(int count, string hint) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(Enumerable.Range(1, count).Select(i => "Pilot " + i).ToList());
        Assert.Equal(hint, ((TextBlock)wheel.FindName("TxtCount")).Text);
    });

    [Fact]
    public void EditOrder_ThenSave_SavesTheOrder() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Main", "Scout", "Logi" });
        List<string>? saved = null;
        wheel.OrderSaved += order => saved = order;
        var edit = (Button)wheel.FindName("BtnEdit");
        Assert.Equal("Edit order", edit.Content);
        edit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(("Save order", "Drag to reorder"), ((string)edit.Content, ((TextBlock)wheel.FindName("TxtCount")).Text));
        edit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(new[] { "Main", "Scout", "Logi" }, saved);
        Assert.Equal("Edit order", edit.Content);
    });

    /// <summary>The disc grows to hold its text in long languages instead of letting it spill past the circle.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("pseudo")]
    [InlineData("de")]
    [InlineData("ja")]
    public void Wheel_FitsInEveryLanguage(string lang) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog(lang), lang is "ja" or "zh" or "ko" ? lang : null);
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Main", "Scout", "Logi", "Miner 1", "Miner 2" }, n => "Jita");
        wheel.UpdateLayout();
        var disc = (FrameworkElement)wheel.FindName("DiscContent");
        Assert.True(System.Math.Sqrt(disc.DesiredSize.Width * disc.DesiredSize.Width + disc.DesiredSize.Height * disc.DesiredSize.Height) <= wheel.CardLayout.Disc + 0.5,
            $"{lang}: the disc's text ({disc.DesiredSize.Width:F0} × {disc.DesiredSize.Height:F0}) spills past the {wheel.CardLayout.Disc:F0} px disc");
        Assert.Empty(SurfaceHarness.CutOff(wheel));
        Assert.Empty(SurfaceHarness.RawKeys(wheel));
        if (lang is "en" or "pseudo") Snapshot.Save((FrameworkElement)wheel.Content, $"phase2-wheel-{lang}");
    });

    /// <summary>Edit mode swaps in "Drag to reorder" and "Save order", which can be longer: the disc is sized for both states.</summary>
    [Theory]
    [InlineData("pseudo")]
    [InlineData("ru")]
    [InlineData("de")]
    [InlineData("fr")]
    public void Wheel_EditMode_FitsInEveryLanguage(string lang) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog(lang));
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Main", "Scout", "Logi", "Miner 1", "Miner 2" }, n => "Jita");
        ((Button)wheel.FindName("BtnEdit")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));   // what the Edit button does
        wheel.UpdateLayout();
        var disc = (FrameworkElement)wheel.FindName("DiscContent");
        Assert.True(System.Math.Sqrt(disc.DesiredSize.Width * disc.DesiredSize.Width + disc.DesiredSize.Height * disc.DesiredSize.Height) <= wheel.CardLayout.Disc + 0.5,
            $"{lang}: the edit-mode text ({disc.DesiredSize.Width:F0} x {disc.DesiredSize.Height:F0}) spills past the {wheel.CardLayout.Disc:F0} px disc");
        Assert.Empty(SurfaceHarness.CutOff(wheel));
    });

    /// <summary>Forces edit-mode text far longer than the normal-mode text: the disc must already be big enough when edit mode starts.</summary>
    [Fact]
    public void Wheel_EditMode_LongText_FitsTheDisc() => Sta.Run(() =>
    {
        var strings = SurfaceHarness.Catalog("en").ToDictionary(kv => kv.Key, kv => kv.Value);
        strings["L.Qs.Reorder"] = "Drag the cards around to change their order";
        strings["L.Qs.Save"] = "Save the new order";
        using var h = new SurfaceHarness(strings);
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Main", "Scout", "Logi" });
        ((Button)wheel.FindName("BtnEdit")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        wheel.UpdateLayout();
        var disc = (FrameworkElement)wheel.FindName("DiscContent");
        Assert.True(System.Math.Sqrt(disc.DesiredSize.Width * disc.DesiredSize.Width + disc.DesiredSize.Height * disc.DesiredSize.Height) <= wheel.CardLayout.Disc + 0.5,
            $"the edit-mode text ({disc.DesiredSize.Width:F0} x {disc.DesiredSize.Height:F0}) spills past the {wheel.CardLayout.Disc:F0} px disc");
    });

    /// <summary>Compare snapshots/phase2-wheel-en.png (five cards) and phase2-wheel-rows.png with the reference's wheel.</summary>
    [Fact]
    public void Wheel_RowsSnapshot() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(Enumerable.Range(1, 60).Select(i => "Pilot " + i).ToList());   // too many for a ring even on a 4K screen
        wheel.UpdateLayout();
        Assert.False(wheel.CardLayout.Ring);
        Snapshot.Save((FrameworkElement)wheel.Content, "phase2-wheel-rows");
    });

    [Fact]
    public void WheelStrings_HaveNoEmoji() =>
        Assert.True(SurfaceHarness.SymbolsIn("L.Qs.").Count == 0, string.Join(", ", SurfaceHarness.SymbolsIn("L.Qs.")));

    /// <summary>The project memory's z-order rule: the wheel is born topmost in XAML and nothing manages it a second way.</summary>
    [Fact]
    public void Wheel_ManagesTopmostOneWayOnly()
    {
        Assert.Contains("Topmost=\"True\"", File.ReadAllText(RepoPaths.File("Views", "QuickSwitchWheel.xaml")));
        var code = File.ReadAllText(RepoPaths.File("Views", "QuickSwitchWheel.xaml.cs"));
        Assert.DoesNotContain("SetWindowPos", code);
        Assert.DoesNotContain("Topmost", code);
    }

    // ── IDEAS P20: the alert badge in a card's number row ────────

    private static (int Count, string Severity)? Alerts(string name) => name switch
    {
        "Fixture Alpha" => (3, "critical"),
        "Fixture Bravo Two" => (1, "warning"),
        _ => null,
    };

    private static Color Severity(AppSettings s, string severity) => ThumbnailManager.ParseColor(AlertColours.Resolve(s, "", severity));

    [Fact]
    public void Badge_ShowsTheCount_InTheSeverityColour_OnlyOnCardsWithUnseenAlerts() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var settings = new AppSettings();
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Fixture Alpha", "Fixture Bravo Two", "Fixture Delta" }, _ => "Jita", Alerts, settings);
        wheel.UpdateLayout();
        var badges = wheel.CardBadges;
        Assert.Equal(("3", Severity(settings, "critical")), (badges[0].Text, badges[0].Colour));
        Assert.Equal(("1", Severity(settings, "warning")), (badges[1].Text, badges[1].Colour));
        Assert.Equal("", badges[2].Text);                                                       // nothing unseen: no badge
        // The disc takes the severity's colour, not the colour of the event that flashed the thumbnail: only the count and the
        // top severity reach the wheel, so the two can differ on purpose (plan 23, ruling 1).
        Assert.NotEqual(badges[0].Colour, badges[1].Colour);                                     // the colour follows the severity
        Assert.Equal(new[] { "1", "2", "3" }, wheel.CardNumbers);                                // the key numbers are untouched
        Assert.Equal(new[] { ("Fixture Alpha", "Jita"), ("Fixture Bravo Two", "Jita"), ("Fixture Delta", "Jita") }, wheel.CardTexts);
    });

    /// <summary>The colour is the player's: a severity colour set in the settings is the one the badge takes.</summary>
    [Fact]
    public void Badge_TakesThePlayersSeverityColour() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var settings = new AppSettings();
        settings.SeverityColors["critical"] = "0x112233";
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Fixture Alpha" }, null, Alerts, settings);
        Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), wheel.CardBadges[0].Colour);
    });

    [Theory]
    [InlineData(1, "1")]
    [InlineData(9, "9")]
    [InlineData(10, "9+")]
    [InlineData(20, "9+")]
    public void Badge_CapsAtNinePlus(int count, string shown) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Fixture Alpha" }, null, _ => (count, "info"), new AppSettings());
        Assert.Equal(shown, wheel.CardBadges[0].Text);
    });

    /// <summary>The ink is the one with the better contrast on the player's colour: white on dark, black on light, and
    /// across the middle (a red at 3.7:1 for white is 5.7:1 for black).</summary>
    [Theory]
    [InlineData("0x000080", 0xFF)]   // navy: white
    [InlineData("0x1B5E20", 0xFF)]   // dark green: white
    [InlineData("0xFFFF00", 0x00)]   // yellow: black
    [InlineData("0xFFFFFF", 0x00)]   // white: black
    [InlineData("0xF44336", 0x00)]   // mid red: black reads better than white
    [InlineData("0x808080", 0x00)]   // mid grey: black
    [InlineData("0x6A1B9A", 0xFF)]   // purple: white
    public void Badge_InkReadsOnThePlayersColour(string colour, int ink) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var settings = new AppSettings();
        settings.SeverityColors["critical"] = colour;
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Fixture Alpha" }, null, Alerts, settings);
        Assert.Equal(Color.FromRgb((byte)ink, (byte)ink, (byte)ink), wheel.CardBadges[0].Ink);
        Assert.Equal(ThumbnailManager.ParseColor(colour), wheel.CardBadges[0].Colour);
    });

    /// <summary>The badge sits in the number's row, so it must not make the card's content taller than the card: the content
    /// with a badge fits CardHeight less its padding (8 + 8) and edge (1 + 1), on a card with a number and one past the
    /// ninth without, and no taller than the same card without a badge by more than the row's own growth.</summary>
    [Fact]
    public void Badge_DoesNotOverflowTheCard() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var names = Enumerable.Range(1, 11).Select(i => "Pilot " + i).ToList();
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(names, _ => "Jita", n => n is "Pilot 1" or "Pilot 11" ? (12, "critical") : null, new AppSettings());
        wheel.UpdateLayout();
        var heights = wheel.CardContentHeights;
        double room = QuickSwitchLayout.CardHeight - 18;
        Assert.Equal("9+", wheel.CardBadges[0].Text);
        Assert.Equal("9+", wheel.CardBadges[10].Text);
        Assert.Equal("", wheel.CardNumbers[10]);                       // the eleventh has no number: its row is the badge alone
        Assert.True(heights[0] <= room, $"a card with a number and a badge asks for {heights[0]} of {room}");
        Assert.True(heights[10] <= room, $"a card past the ninth with a badge asks for {heights[10]} of {room}");
        Assert.True(heights[1] > 0 && heights[1] <= room, $"a card without a badge asks for {heights[1]} of {room}");
        Assert.True(heights[0] - heights[1] < 4, $"the badge made the row {heights[0] - heights[1]} taller");
    });

    /// <summary>A card past the ninth has no key number but still has its alert; a count of nothing draws nothing.</summary>
    [Fact]
    public void Badge_ShowsOnACardWithoutANumber_AndNotForNothing() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var names = Enumerable.Range(1, 11).Select(i => "Pilot " + i).ToList();
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(names, null, n => n == "Pilot 11" ? (2, "info") : n == "Pilot 2" ? (0, "critical") : null, new AppSettings());
        Assert.Equal("", wheel.CardNumbers[10]);
        Assert.Equal("2", wheel.CardBadges[10].Text);
        Assert.Equal("", wheel.CardBadges[1].Text);
    });

    /// <summary>No alert input (the old call) and the wheel is built anew on every open: no badge is left behind.</summary>
    [Fact]
    public void Badge_IsGone_WhenTheWheelIsBuiltAgainWithoutIt() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Fixture Alpha" }, _ => "Jita", Alerts, new AppSettings());
        Assert.Equal("3", wheel.CardBadges[0].Text);
        wheel.Populate(new List<string> { "Fixture Alpha" }, _ => "Jita");
        Assert.Equal("", wheel.CardBadges[0].Text);
        wheel.Populate(new List<string> { "Fixture Alpha" }, _ => "Jita", Alerts);      // no settings handed in: the defaults colour it
        Assert.Equal(Severity(new AppSettings(), "critical"), wheel.CardBadges[0].Colour);
    });

    /// <summary>Streamer mode: the badge is a number and nothing else, so there is no name in it to mask.</summary>
    [Fact]
    public void Badge_HasNoName_InStreamerMode() => Sta.Run(() =>
    {
        bool on = true;
        StreamerMask.Reset();
        StreamerMask.Follow(() => on);
        try
        {
            using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
            var wheel = h.Show(new QuickSwitchWheel());
            wheel.Populate(new List<string> { "Fixture Alpha", "Fixture Bravo Two" }, _ => "Jita", Alerts, new AppSettings());
            Assert.Equal(new[] { ("Client 1", ""), ("Client 2", "") }, wheel.CardTexts);
            Assert.Matches(@"^\d\+?$", wheel.CardBadges[0].Text);
            Assert.Matches(@"^\d\+?$", wheel.CardBadges[1].Text);
            Assert.DoesNotContain(SurfaceHarness.Texts(wheel).Select(t => t.Text), t => t.Contains("Fixture"));
        }
        finally { StreamerMask.Reset(); }
    });

    /// <summary>The wheel's input is the manager's own table: the rule is AlertAttention's, not a second copy of it.</summary>
    [Fact]
    public void TheManager_HandsTheWheel_TheAttentionSummary_AndTheSettings()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        Assert.Contains("_quickSwitchWheel.ShowWheel(ordered, GetCharacterSystem, Attention.For, _settings.Settings);", manager);
    }
}
