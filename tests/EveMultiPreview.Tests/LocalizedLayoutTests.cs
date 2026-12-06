using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Spec §2 criterion 4 and §11.5: no text is cut off or pushed past the page at +40 % string length or in
/// Japanese, Chinese or Korean, with help closed or open, and down to the window's minimum width.</summary>
public class LocalizedLayoutTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    /// <summary>Review Focus 5.</summary>
    [Theory]
    [InlineData("en", 1240, false)]
    [InlineData("pseudo", 1240, false)]
    [InlineData("pseudo", 1240, true)]
    [InlineData("ja", 1240, false)]
    [InlineData("ja", 1240, true)]
    [InlineData("zh", 1240, false)]
    [InlineData("ko", 1240, false)]
    [InlineData("en", 960, false)]
    [InlineData("pseudo", 960, false)]
    public void EveryPage_FitsInEveryLanguage(string lang, double width, bool help) => Fits(lang, width, help, null);

    /// <summary>The same nine cases in Classic (owner decision O27), whose scroll bar takes 17 px of the page and whose
    /// rows put the label in a column.</summary>
    [Theory]
    [InlineData("en", 1240, false)]
    [InlineData("pseudo", 1240, false)]
    [InlineData("pseudo", 1240, true)]
    [InlineData("ja", 1240, false)]
    [InlineData("ja", 1240, true)]
    [InlineData("zh", 1240, false)]
    [InlineData("ko", 1240, false)]
    [InlineData("en", 960, false)]
    [InlineData("pseudo", 960, false)]
    public void EveryPage_FitsInEveryLanguage_InClassic(string lang, double width, bool help) => Fits(lang, width, help, UiStyles.Classic);

    /// <summary>Owner decision O27: the looks of plan S3 run three cases each: English at the minimum width, the
    /// pseudo-locale (+40 %) and Japanese at 1240.</summary>
    public static IEnumerable<object[]> FlatCases =>
        FlatLooksTests.Flat.SelectMany(id => new[] { new object[] { id, "en", 960.0 }, new object[] { id, "pseudo", 1240.0 }, new object[] { id, "ja", 1240.0 } });

    [Theory]
    [MemberData(nameof(FlatCases))]
    public void EveryPage_FitsInEveryLanguage_InEachFlatLook(string look, string lang, double width) => Fits(lang, width, false, UiStyles.Find(look));

    /// <summary>Fix round D of plan S4: App settings › Look, whose gallery holds every look's miniature, in the
    /// pseudo-locale at 1240 px, in a window of every look (Task 10 saw a miniature's slider label cut there, in Ink and
    /// in Neon).</summary>
    [Theory]
    [MemberData(nameof(LookCardTests.Looks), MemberType = typeof(LookCardTests))]
    public void TheLookPage_FitsInThePseudoLocale_InEveryLook(string look) => Fits("pseudo", 1240, false, UiStyles.Find(look), AppPages.LookId);

    /// <summary>Owner decision O27: the five looks of plan S4 run three cases each: English at the minimum width, the
    /// pseudo-locale (+40 %) and Japanese at 1240.</summary>
    public static IEnumerable<object[]> MovingCases =>
        MovingLooksTests.Moving.SelectMany(id => new[] { new object[] { id, "en", 960.0 }, new object[] { id, "pseudo", 1240.0 }, new object[] { id, "ja", 1240.0 } });

    [Theory]
    [MemberData(nameof(MovingCases))]
    public void EveryPage_FitsInEveryLanguage_InEachMovingLook(string look, string lang, double width) => Fits(lang, width, false, UiStyles.Find(look));

    private void Fits(string lang, double width, bool help, UiStyle? style, string? onlyPage = null) => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        var strings = lang switch
        {
            "pseudo" => PseudoLocale.Catalog(),
            "en" => ShellHarness.English(),
            _ => ShellHarness.Language(lang),
        };
        using var h = new ShellHarness(_t.Service, strings, width: width, helpOpen: help,
            fontLanguage: lang is "ja" or "zh" or "ko" ? lang : null, style: style);
        var problems = new List<string>();
        var look = style?.Id ?? "windows11";
        foreach (var id in onlyPage != null ? new[] { onlyPage } : SettingsRegistry.Pages.Select(p => p.Id).Append(CharacterPage.IdFor("Logi")))
        {
            h.Open(id);
            problems.AddRange(h.LayoutProblems().Select(p => id + " → " + p));
            if (width == 1240 && !help && lang is "pseudo" or "ja") h.SaveFullPage($"l10n-{look}-{lang}-{id.Replace('/', '-')}");
        }
        Assert.True(problems.Count == 0, $"{look}, {lang} at {width} px{(help ? " with help open" : "")}: " + string.Join(" | ", problems));
    });

    [Fact]
    public void HelpColumn_KeepsRoomForThePage() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), width: 1000);
        var area = SystemParameters.WorkArea;
        Assert.Equal(Math.Min(SettingsShell.ClosedMinWidth, area.Width), h.Shell.MinWidth);
        h.Shell.Vm.HelpOpen = true;
        Assert.Equal(Math.Min(SettingsShell.HelpOpenMinWidth, area.Width), h.Shell.MinWidth);
        Assert.True(h.Shell.Width >= h.Shell.MinWidth);      // help opening widens the window itself
        Assert.True(h.Shell.ActualWidth >= h.Shell.MinWidth - 0.5);
        Assert.Equal(-10000, h.Shell.Left);                  // a window off the screen isn't pulled onto it
        h.Shell.Vm.HelpOpen = false;
        Assert.Equal(Math.Min(SettingsShell.ClosedMinWidth, area.Width), h.Shell.MinWidth);
    });

    /// <summary>The window's minimum width is outside the content's scale transform, so it grows with the UI size setting.</summary>
    [Fact]
    public void MinWidth_FollowsTheSettingsWindowScale() => Sta.Run(() =>
    {
        _t.Service.Settings.SettingsUiFontSize = 15;   // 15 / 12 = 1.25
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), width: 1000);
        var area = SystemParameters.WorkArea;
        Assert.Equal(Math.Min(SettingsShell.ClosedMinWidth * 1.25, area.Width), h.Shell.MinWidth);
        h.Shell.Vm.HelpOpen = true;
        Assert.Equal(Math.Min(SettingsShell.HelpOpenMinWidth * 1.25, area.Width), h.Shell.MinWidth);
    });

    /// <summary>Opening help adds its column on the window's right instead of taking it from the page (owner,
    /// 2026-10-08), and closing help gives that width back. Moving between pages with help open changes nothing.</summary>
    [Fact]
    public void Help_ExtendsTheWindowToTheRight_AndClosingGivesTheWidthBack() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), width: 1000);
        var before = h.Shell.Width;
        h.Shell.Vm.HelpOpen = true;
        Assert.Equal(before + SettingsShell.HelpWidth, h.Shell.Width);
        Assert.Equal(-10000, h.Shell.Left);
        h.Open("app.general");
        Assert.Equal(before + SettingsShell.HelpWidth, h.Shell.Width);
        h.Shell.Vm.HelpOpen = false;
        Assert.Equal(before, h.Shell.Width);
    });

    /// <summary>A window opened with help already open (remembered) keeps its saved width: it isn't widened again.</summary>
    [Fact]
    public void Help_RememberedOpen_DoesNotWidenAgainOnOpen() => Sta.Run(() =>
    {
        _t.Service.Settings.SettingsHelpOpen = true;
        _t.Service.Settings.SettingsWindowWidth = 1400;   // saved with the help column open
        var shell = new SettingsShell(_t.Service, new AppServices(), new FakeTimer(), SettingsRegistry.Pages);
        try { Assert.Equal(Math.Min(1400, SystemParameters.WorkArea.Width), shell.Width); }
        finally { shell.Close(); }
    });

    [Theory]
    [InlineData(1000, true, 320, 1240, 2560, 1320)]   // opening adds the column
    [InlineData(1320, false, 320, 960, 2560, 1000)]   // closing gives it back
    [InlineData(1100, false, 320, 960, 2560, 960)]    // never below the minimum width
    [InlineData(2400, true, 320, 1240, 2560, 2560)]   // never wider than the monitor
    public void WidthForHelp_AddsOrRemovesTheColumn(double width, bool opening, double column, double min, double area, double expected) =>
        Assert.Equal(expected, SettingsShell.WidthForHelp(width, opening, column, min, area));

    [Theory]
    [InlineData(1500, 1240, 0, 1920, 680)]     // would run off the right edge: nudged left
    [InlineData(100, 1240, 0, 1920, 100)]      // fits: stays
    [InlineData(-10000, 1240, 0, 1920, -10000)] // off the monitor (a test's window): stays
    [InlineData(1500, 1240, 1920, 3840, 1500)] // on another monitor than this work area: stays
    [InlineData(1000, 1240, 0, 1000, 1000)]    // area narrower than the window: left is outside, stays
    public void NudgedLeft_KeepsTheWindowInsideItsMonitor(double left, double width, double areaLeft, double areaRight, double expected) =>
        Assert.Equal(expected, SettingsShell.NudgedLeft(left, width, areaLeft, areaRight));

    [Theory]
    [InlineData("On")]
    [InlineData("Browse…")]
    [InlineData("Open {0}'s settings")]
    [InlineData("- **Bold** item\n- another {1:N0}")]
    public void Pseudo_GrowsByAtLeast40Percent_AndKeepsWhatCodeReads(string english)
    {
        var pseudo = PseudoLocale.Pseudo(english);
        Assert.True(pseudo.Length >= english.Length * 1.4, pseudo);
        string[] Holes(string s) => Regex.Matches(s, @"\{\d+(?:[,:][^}]*)?\}").Select(m => m.Value).ToArray();
        Assert.Equal(Holes(english), Holes(pseudo));
        Assert.Equal(Regex.Matches(english, @"\*\*").Count, Regex.Matches(pseudo, @"\*\*").Count);
        Assert.Equal(english.Split('\n').Length, pseudo.Split('\n').Length);
        Assert.Equal(english.Split('\n').Count(l => l.StartsWith("- ")), pseudo.Split('\n').Count(l => l.StartsWith("- ")));
    }
}
