using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>#134: tokens in a crop window's name ({system}, {isk}, {iskhr}, {iskall} ...), and the all-accounts ISK number.</summary>
public class CropNameTokenTests
{
    private const string Alpha = "Fixture Alpha";

    private static Dictionary<string, string?> Values(string? isk = "12.3M", string? iskhr = "4.5M", string? iskall = "30M", string? system = "Jita") =>
        new() { ["name"] = Alpha, ["system"] = system, ["isk"] = isk, ["iskhr"] = iskhr, ["iskall"] = iskall };

    // ── The rule ────────────────────────────────────────────────

    [Fact]
    public void TheIskTokens_AreFilled_InTheOrderTheTemplateHasThem()
    {
        Assert.Equal("12.3M · 4.5M · 30M", TextTemplate.Render("{isk} · {iskhr} · {iskall}", Values()));
        Assert.Equal("Jita | 30M/12.3M", TextTemplate.Render("{system} | {iskall}/{isk}", Values()));
        Assert.Equal("12.3M 12.3M", TextTemplate.Render("{isk} {ISK}", Values()));
    }

    [Fact]
    public void AnEmptyIskToken_TakesItsSeparatorWithIt_AsAnyOtherToken()
    {
        Assert.Equal("Jita · 30M", TextTemplate.Render("{system} · {isk} · {iskall}", Values(isk: "")));
        Assert.Equal("Jita", TextTemplate.Render("{system} ({iskhr})", Values(iskhr: null)));
        Assert.Equal("Jita", TextTemplate.Render("{system} · {isk} · {iskhr} · {iskall}", Values(isk: "", iskhr: "", iskall: "")));
    }

    [Fact]
    public void DoubledBraces_AreLiteral_SoNoIskTokenIsFound()
    {
        Assert.Equal("{isk}", TextTemplate.Render("{{isk}}", Values()));
        Assert.False(TextTemplate.HasToken("{{isk}}"));
    }

    [Fact]
    public void AValueThatLooksLikeAToken_IsNotFilledAgain()
    {
        Assert.Equal("{iskall} 30M", TextTemplate.Render("{isk} {iskall}", Values(isk: "{iskall}")));
    }

    [Theory]
    [InlineData("{isk}", true)]
    [InlineData("{iskhr}", true)]
    [InlineData("{iskall}", true)]
    [InlineData("Scout {system}", true)]
    [InlineData("Fixture Cargo", false)]
    [InlineData("ISK farm", false)]
    [InlineData("{notAToken}", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void HasToken_IsTrueOnlyForAWordTheTemplateKnows(string? template, bool expected) =>
        Assert.Equal(expected, TextTemplate.HasToken(template));

    [Fact]
    public void ForName_ReturnsAPlainNameAsTyped_WithoutAskingForValues()
    {
        int asked = 0;
        Func<IReadOnlyDictionary<string, string?>> values = () => { asked++; return Values(); };
        Assert.Equal("  Fixture   Cargo ", TextTemplate.ForName("  Fixture   Cargo ", values));   // not trimmed, not collapsed: as it always was
        Assert.Equal("Cargo {unknown}", TextTemplate.ForName("Cargo {unknown}", values));
        Assert.Equal("", TextTemplate.ForName(null, values));
        Assert.Equal(0, asked);
        Assert.Equal("Cargo 12.3M", TextTemplate.ForName("Cargo {isk}", values));
        Assert.Equal(1, asked);
    }

    // ── The numbers ─────────────────────────────────────────────

    [Fact]
    public void TheAllAccountsTotal_AddsEveryCharactersSession_AndDropsOneThatLoggedOff()
    {
        var tracker = new StatTrackerService();
        Assert.Equal(0, tracker.GetAllBountySession());
        tracker.RecordBounty("One", 1_000_000);
        tracker.RecordBounty("One", 500_000);
        tracker.RecordBounty("Two", 2_000_000);
        tracker.RecordBounty("Three", 250_000);
        Assert.Equal(3_750_000, tracker.GetAllBountySession());
        tracker.RemoveCharacter("Three");
        Assert.Equal(3_500_000, tracker.GetAllBountySession());
    }

    [Fact]
    public void TheIskTokens_UseTheStatsOverlaysNumberFormat_AndAreEmptyUntilABountyIsPaid()
    {
        var tracker = new StatTrackerService();
        Assert.Equal(("", "", ""), tracker.IskTokens("One"));
        tracker.RecordBounty("One", 12_300_000);
        tracker.RecordBounty("Two", 1_000_000);
        var (isk, iskhr, iskall) = tracker.IskTokens("One");
        Assert.Equal(StatTrackerService.FormatNumber(12_300_000), isk);
        Assert.Equal(StatTrackerService.FormatNumber(13_300_000), iskall);
        Assert.Equal("", iskhr);                                             // under a minute since the first bounty: no rate yet
        Assert.Equal(("", "", StatTrackerService.FormatNumber(13_300_000)), tracker.IskTokens("Nobody"));
    }

    [Fact]
    public void TheCombinedRate_IsTheSumOfEachCharactersRate()
    {
        var tracker = new StatTrackerService();
        Assert.Equal(0, tracker.GetAllBountyRate());
        tracker.RecordBounty("One", 1_000_000);                              // a bounty just now: under a minute, so no rate for it
        Assert.Equal(0, tracker.GetAllBountyRate());
    }

    [Fact]
    public void TheOverlay_WritesTheAllAccountsLines_OnlyWhenTheNumberIsOn()
    {
        var tracker = new StatTrackerService();
        tracker.RecordBounty("One", 1_000_000);
        tracker.RecordBounty("Two", 2_000_000);
        var off = tracker.GetOverlayText("One", StatMetrics.Tips);
        Assert.DoesNotContain("ALL", off);
        var on = tracker.GetOverlayText("One", StatMetrics.Tips | StatMetrics.TipsAll);
        Assert.Contains("TIPS:" + StatTrackerService.FormatNumber(1_000_000), on);
        Assert.Contains("ALL:" + StatTrackerService.FormatNumber(3_000_000), on);
        Assert.Contains("ALL/h:", on);
        Assert.Contains("ALL:" + StatTrackerService.FormatNumber(3_000_000), tracker.GetOverlayText("Two", StatMetrics.TipsAll));   // the same total for each character
    }

    [Fact]
    public void TheNewNumber_IsInTheRattingGroup_ButNotInTheOldCategorySwitchMigration()
    {
        Assert.True((StatMetrics.RatMask & StatMetrics.TipsAll) != 0);
        Assert.True((StatMetrics.AllMetrics & StatMetrics.TipsAll) != 0);
        Assert.Contains(StatsFields.Metrics, m => m.Bit == StatMetrics.TipsAll);
        Assert.Contains("RatMask & ~StatMetrics.TipsAll", SourceText.Code("Models", "AhkConfigRoot.cs"));
    }

    [Fact]
    public void TheNewWords_AreInNineLanguages_AndTheHelpNamesTheTokens()
    {
        NewKeys.InNineLanguages("L.S.Stat.TipsAll");
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            foreach (var key in new[] { "L.S.thumbs.text.template.Desc", "L.Help.thumbs.text.template.Body", "L.Help.thumbs.crops.crops.Body" })
                foreach (var token in new[] { "{isk}", "{iskhr}", "{iskall}" })
                    Assert.Contains(token, strings[key]);
            Assert.Contains("{system}", strings["L.Help.thumbs.crops.crops.Body"]);
            Assert.Contains("ALL", strings["L.Help.tools.stats.numbers.Body"]);
            if (language != "en")
                foreach (var key in new[] { "L.Wiki.Crop", "L.Wiki.StatsOverlay" })
                    Assert.Contains(key == "L.Wiki.Crop" ? "{iskall}" : "ALL", strings[key]);
        }
        Assert.Contains("{iskhr} and {iskall}", SourceText.Code("Views", "SettingsWindow.xaml.cs"));
    }

    // ── The crop window ─────────────────────────────────────────

    private static TextBlock Block(Window w, string name) => (TextBlock)w.FindName(name);

    private static TextOverlayWindow OverlayOf(CropWindow win) =>
        (TextOverlayWindow)typeof(CropWindow).GetField("_textOverlay", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(win)!;

    private static CropWindow Shown(SurfaceHarness h, string name, Func<string, IReadOnlyDictionary<string, string?>>? values)
    {
        var win = new CropWindow { LabelValues = values };
        win.Initialize(IntPtr.Zero, Alpha, new CropDefinition { PopupX = -20000, PopupY = -20000, ShowLabel = true, Name = name });
        h.Show(win);
        win.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);   // the window loads: its overlay is made and labelled
        return win;
    }

    [Fact]
    public void ACropName_WithTokens_ShowsTheValues_AndFollowsThemEachTick() => Sta.Run(() =>
    {
        StreamerMask.Reset();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var current = Values();
        var win = Shown(h, "{system} · {isk}", _ => current);
        var name = Block(OverlayOf(win), "NameOverlay");
        Assert.Equal("Jita · 12.3M", name.Text);
        Assert.Equal(Visibility.Visible, name.Visibility);

        current = Values(isk: "13M", system: "Amarr");
        win.RefreshLabel();                                                  // the once-a-second look
        Assert.Equal("Amarr · 13M", name.Text);

        current = Values(isk: "", system: "Amarr");
        win.RefreshLabel();
        Assert.Equal("Amarr", name.Text);                                    // nothing yet: the separator goes with it
        Assert.Equal(Alpha, win.CharacterName);
    });

    [Fact]
    public void ACropName_WithoutTokens_IsDrawnExactlyAsBefore_AndTheTickLeavesItAlone() => Sta.Run(() =>
    {
        StreamerMask.Reset();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        int asked = 0;
        var win = Shown(h, "Fixture Cargo", _ => { asked++; return Values(); });
        var name = Block(OverlayOf(win), "NameOverlay");
        Assert.Equal("Fixture Cargo", name.Text);
        win.RefreshLabel();
        Assert.Equal("Fixture Cargo", name.Text);
        Assert.Equal(0, asked);                                              // no token: no values asked for
    });

    [Fact]
    public void ACropName_WithTokens_ComesFromTheValuesOnly_SoStreamerModeMasksWhatTheValuesMask() => Sta.Run(() =>
    {
        StreamerMask.Reset();
        bool on = true;
        StreamerMask.Follow(() => on);
        try
        {
            using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
            var win = Shown(h, "{name} {isk}", _ => new Dictionary<string, string?> { ["name"] = StreamerMask.Name(StreamerKind.Character, Alpha), ["isk"] = "12.3M" });
            var name = Block(OverlayOf(win), "NameOverlay");
            Assert.Equal("Client 1 12.3M", name.Text);
            Assert.DoesNotContain("Alpha", name.Text);
        }
        finally { StreamerMask.Reset(); }
    });

    [Fact]
    public void ACropName_WithTokens_AndNoValueSource_IsEmptyNotBroken() => Sta.Run(() =>
    {
        StreamerMask.Reset();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var win = Shown(h, "{isk}", null);
        Assert.Equal("", Block(OverlayOf(win), "NameOverlay").Text);
    });

    [Fact]
    public void TheManager_FeedsTheCropsFromTheThumbnailsValues_OnTheThumbnailsOwnTick()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        Assert.Contains("LabelsTick?.Invoke();", manager);
        Assert.Contains("UpdateIskTokens();", manager);
        var crops = SourceText.Code("Services", "CropManager.cs");
        Assert.Contains("_thumbnailManager.LabelsTick += RefreshLabels;", crops);
        Assert.Contains("TemplateValuesOf", crops);
    }
}
