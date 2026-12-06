using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #37 (Plan 23, Task 7): the indicator legend. What the lines say is pure (every line, their order, missing
/// parts, the streamer mask, long names), the snapshot of a thumbnail runs on fakes with handed-in clocks, the window's
/// watch is run without a mouse or a keyboard, and what can't be run (the popup that never takes focus) is read from the
/// source. Every character is "Fixture ..."; no clock is the PC's; no name reaches a log.</summary>
public class IndicatorLegendTests : IDisposable
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo";
    private static readonly IReadOnlyDictionary<string, string> En = TestStrings.English();
    private readonly Func<string, string?>? _stringsBefore = LocalizationService.DetachedStrings;

    public IndicatorLegendTests()
    {
        StreamerMask.Reset();
        LocalizationService.DetachedStrings = key => En.TryGetValue(key, out var text) ? text : null;
    }

    public void Dispose()
    {
        LocalizationService.DetachedStrings = _stringsBefore;
        StreamerMask.Reset();
    }

    private static string Say(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, En[key], args);

    private static LegendEvent Evt(string name, bool playerWrote = false) => new(name, playerWrote);

    private static IndicatorSnapshot Everything() => new()
    {
        Character = A,
        GroupName = "Fixture Group",
        GroupColour = "#4fc3f7",
        Active = true,
        Alert = new LegendAlert(Evt("Under attack"), 5),
        Unseen = 3,
        CycleExcluded = true,
        NotLoggedIn = true,
        Mute = new LegendMute(false, TimeSpan.FromSeconds(125)),
        Snoozes = new[] { new LegendSnooze(Evt("Decloaked"), false, TimeSpan.FromMinutes(20)) },
        Mark = ClientMark.NotResponding,
        HeldHidden = true,
    };

    // ── the lines ────────────────────────────────────────────

    [Fact]
    public void EveryIndicator_IsOneLine_InTheOrderTheOwnerSet()
    {
        var lines = IndicatorLegend.Describe(Everything());
        Assert.Equal(new[]
        {
            LegendKind.Group, LegendKind.Active, LegendKind.Alert, LegendKind.Unseen, LegendKind.CycleExcluded, LegendKind.NotLoggedIn,
            LegendKind.Muted, LegendKind.Snoozed, LegendKind.Frozen, LegendKind.HeldHidden,
        }, lines.Select(l => l.Kind));
    }

    [Fact]
    public void EachLine_IsItsCatalogString_WithTheValuesAsArguments()
    {
        var lines = IndicatorLegend.Describe(Everything()).ToDictionary(l => l.Kind);
        Assert.Equal(Say("L.Legend.Group", "Fixture Group"), lines[LegendKind.Group].Text);
        Assert.Equal(En["L.Legend.Active"], lines[LegendKind.Active].Text);
        Assert.Equal(Say("L.Legend.Alert", "Under attack", "5"), lines[LegendKind.Alert].Text);
        Assert.Equal(Say("L.Legend.Unseen", "3"), lines[LegendKind.Unseen].Text);
        Assert.Equal(En["L.Legend.Excluded"], lines[LegendKind.CycleExcluded].Text);
        Assert.Equal(En["L.Legend.NotLoggedIn"], lines[LegendKind.NotLoggedIn].Text);
        Assert.Equal(Say("L.Legend.Muted", "2:05"), lines[LegendKind.Muted].Text);
        Assert.Equal(Say("L.Legend.Snoozed", "Decloaked", "20:00"), lines[LegendKind.Snoozed].Text);
        Assert.Equal(En["L.Legend.NotResponding"], lines[LegendKind.Frozen].Text);
        Assert.Equal(En["L.Legend.HeldHidden"], lines[LegendKind.HeldHidden].Text);
    }

    [Fact]
    public void TheGroupLine_CarriesTheColour_AndDoesWithoutOne()
    {
        Assert.Equal("#4fc3f7", IndicatorLegend.Describe(Everything()).First().Colour);
        var plain = IndicatorLegend.Describe(new IndicatorSnapshot { GroupName = "Fixture Group" }).Single();
        Assert.Equal(LegendKind.Group, plain.Kind);
        Assert.Null(plain.Colour);                                                     // group borders are off: the name still says why
        Assert.All(IndicatorLegend.Describe(Everything()).Skip(1), l => Assert.Null(l.Colour));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AGroupWithNoName_IsStillAGroup_AndNeverAnEmptyName(string name)
    {
        var line = IndicatorLegend.Describe(new IndicatorSnapshot { GroupName = name, GroupColour = "#112233" }).Single();
        Assert.Equal(En["L.Legend.GroupUnnamed"], line.Text);
        Assert.Equal("#112233", line.Colour);
    }

    [Fact]
    public void NoGroup_MeansNoGroupLine()
    {
        Assert.DoesNotContain(IndicatorLegend.Describe(Everything() with { GroupName = null, GroupColour = "#4fc3f7" }), l => l.Kind == LegendKind.Group);
    }

    [Fact]
    public void AnAlertThatStaysUntilYouSwitch_HasNoSeconds()
    {
        var line = IndicatorLegend.Describe(new IndicatorSnapshot { Alert = new LegendAlert(Evt("Warp scrambled"), null) }).Single();
        Assert.Equal(Say("L.Legend.AlertHeld", "Warp scrambled"), line.Text);
        Assert.DoesNotContain("{", line.Text);
    }

    [Theory]
    [InlineData(0, "0:01")]
    [InlineData(1, "0:01")]
    [InlineData(59.2, "1:00")]                                                          // counted up: never "0:00" while it is on
    [InlineData(60, "1:00")]
    [InlineData(125, "2:05")]
    [InlineData(3599, "59:59")]
    [InlineData(3725, "1:02:05")]
    [InlineData(36000, "10:00:00")]
    public void ATimeLeft_IsCountedUp_ToWholeSeconds(double seconds, string shown)
    {
        var snapshot = new IndicatorSnapshot { Mute = new LegendMute(false, TimeSpan.FromSeconds(seconds)) };
        Assert.Equal(Say("L.Legend.Muted", shown), IndicatorLegend.Describe(snapshot).Single().Text);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void AnAlertWhoseLastSecondHasGone_StillSaysOneSecondLeft(int seconds)
    {
        var line = IndicatorLegend.Describe(new IndicatorSnapshot { Alert = new LegendAlert(Evt("Under attack"), seconds) }).Single();
        Assert.Equal(Say("L.Legend.Alert", "Under attack", "1"), line.Text);              // never "0 s left" for an alert that is still listed
    }

    [Fact]
    public void TheActiveLine_MentionsTheBorder_OnlyWhenThereIsOne()
    {
        var withBorder = IndicatorLegend.Describe(new IndicatorSnapshot { Active = true }).Single();
        Assert.Equal(En["L.Legend.Active"], withBorder.Text);                             // the default: the highlight border is on
        var plain = IndicatorLegend.Describe(new IndicatorSnapshot { Active = true, ActiveBorderShown = false }).Single();
        Assert.Equal(LegendKind.Active, plain.Kind);
        Assert.Equal(En["L.Legend.ActivePlain"], plain.Text);
        Assert.DoesNotContain("(", plain.Text);
    }

    [Theory]
    [InlineData(true, false, true)]      // Alt on its own
    [InlineData(true, true, false)]      // AltGr (Windows reports Ctrl+Alt), and Ctrl+Alt
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    public void OnlyAltOnItsOwn_IsTheLegendsKey(bool alt, bool ctrl, bool expected) =>
        Assert.Equal(expected, IndicatorLegend.AltOnly(alt, ctrl));

    [Fact]
    public void AMute_UntilCleared_SaysSo_AndNamesNoTime()
    {
        var line = IndicatorLegend.Describe(new IndicatorSnapshot { Mute = new LegendMute(true, TimeSpan.Zero) }).Single();
        Assert.Equal(LegendKind.Muted, line.Kind);
        Assert.Equal(En["L.Legend.MutedCleared"], line.Text);
    }

    [Fact]
    public void Snoozes_AreListedUpToThree_AndTheRestAreCounted()
    {
        LegendSnooze Snooze(string name, bool restart = false) => new(Evt(name), restart, TimeSpan.FromMinutes(5));
        var few = IndicatorLegend.Describe(new IndicatorSnapshot { Snoozes = new[] { Snooze("One"), Snooze("Two", restart: true) } });
        Assert.Equal(new[] { Say("L.Legend.Snoozed", "One", "5:00"), En["L.Legend.SnoozedRestart"].Replace("{0}", "Two") }, few.Select(l => l.Text));
        Assert.All(few, l => Assert.Equal(LegendKind.Snoozed, l.Kind));

        var many = IndicatorLegend.Describe(new IndicatorSnapshot { Snoozes = new[] { Snooze("One"), Snooze("Two"), Snooze("Three"), Snooze("Four"), Snooze("Five") } });
        Assert.Equal(4, many.Count);
        Assert.Equal(Say("L.Legend.SnoozedMore", "2"), many[^1].Text);
        Assert.DoesNotContain(many, l => l.Text.Contains("Four") || l.Text.Contains("Five"));
        Assert.Equal(3, IndicatorLegend.Describe(new IndicatorSnapshot { Snoozes = new[] { Snooze("One"), Snooze("Two"), Snooze("Three") } }).Count);   // exactly three: no "and 0 more"
    }

    [Fact]
    public void TheClientMarks_AreTheirOwnLines_AndNoneIsNoLine()
    {
        Assert.Equal(En["L.Legend.Disconnected"], IndicatorLegend.Describe(new IndicatorSnapshot { Mark = ClientMark.Disconnected }).Single().Text);
        Assert.Equal(LegendKind.Disconnected, IndicatorLegend.Describe(new IndicatorSnapshot { Mark = ClientMark.Disconnected }).Single().Kind);
        Assert.Equal(LegendKind.Frozen, IndicatorLegend.Describe(new IndicatorSnapshot { Mark = ClientMark.NotResponding }).Single().Kind);
        Assert.Equal(LegendKind.Nothing, IndicatorLegend.Describe(new IndicatorSnapshot { Mark = ClientMark.None }).Single().Kind);
    }

    [Fact]
    public void WithNothingOn_TheLegendSaysSo_InsteadOfShowingAnEmptyBox()
    {
        var lines = IndicatorLegend.Describe(new IndicatorSnapshot());
        Assert.Equal(LegendKind.Nothing, lines.Single().Kind);
        Assert.Equal(En["L.Legend.Nothing"], lines.Single().Text);
        Assert.DoesNotContain(IndicatorLegend.Describe(Everything()), l => l.Kind == LegendKind.Nothing);
    }

    [Theory]
    [InlineData(LegendKind.Group)]
    [InlineData(LegendKind.Active)]
    [InlineData(LegendKind.Alert)]
    [InlineData(LegendKind.Unseen)]
    [InlineData(LegendKind.CycleExcluded)]
    [InlineData(LegendKind.NotLoggedIn)]
    [InlineData(LegendKind.Muted)]
    [InlineData(LegendKind.Snoozed)]
    [InlineData(LegendKind.Frozen)]
    [InlineData(LegendKind.HeldHidden)]
    public void AMissingPart_LeavesOnlyItsOwnLineOut_AndTheOthersStayInOrder(LegendKind missing)
    {
        var s = Everything();
        s = missing switch
        {
            LegendKind.Group => s with { GroupName = null },
            LegendKind.Active => s with { Active = false },
            LegendKind.Alert => s with { Alert = null },
            LegendKind.Unseen => s with { Unseen = 0 },
            LegendKind.CycleExcluded => s with { CycleExcluded = false },
            LegendKind.NotLoggedIn => s with { NotLoggedIn = false },
            LegendKind.Muted => s with { Mute = null },
            LegendKind.Snoozed => s with { Snoozes = Array.Empty<LegendSnooze>() },
            LegendKind.Frozen => s with { Mark = ClientMark.None },
            _ => s with { HeldHidden = false },
        };
        var all = IndicatorLegend.Describe(Everything()).Select(l => l.Kind).ToList();
        all.Remove(missing);
        Assert.Equal(all, IndicatorLegend.Describe(s).Select(l => l.Kind));
    }

    // ── what a player wrote ──────────────────────────────────

    [Fact]
    public void StreamerMode_MasksTheGroup_TheCustomEvents_AndTheTitle_AndTheRealNamesAppearNowhere()
    {
        bool on = true;
        StreamerMask.Follow(() => on);
        var s = Everything() with
        {
            Character = "Fixture Secret Pilot",
            GroupName = "Fixture Secret Group",
            Alert = new LegendAlert(Evt("Fixture Secret Rule", playerWrote: true), 4),
            Snoozes = new[] { new LegendSnooze(Evt("Fixture Secret Rule Two", playerWrote: true), false, TimeSpan.FromMinutes(1)) },
        };
        var lines = IndicatorLegend.Describe(s);
        var drawn = string.Join("\n", lines.Select(l => l.Text)) + "\n" + IndicatorLegend.Title(s);

        Assert.DoesNotContain("Secret", drawn);
        Assert.Equal(Say("L.Legend.Group", StreamerMask.Name(StreamerKind.Group, "Fixture Secret Group")), lines[0].Text);
        Assert.Equal(StreamerMask.Name(StreamerKind.Character, "Fixture Secret Pilot"), IndicatorLegend.Title(s));
        Assert.NotEqual("Fixture Secret Pilot", IndicatorLegend.Title(s));
        Assert.Equal(Say("L.Legend.Alert", En["L.Legend.CustomEvent"], "4"), lines.Single(l => l.Kind == LegendKind.Alert).Text);   // a label is hidden, not left empty
        Assert.Equal(Say("L.Legend.Snoozed", En["L.Legend.CustomEvent"], "1:00"), lines.Single(l => l.Kind == LegendKind.Snoozed).Text);

        on = false;                                                                    // off: the names as they are
        Assert.Equal("Fixture Secret Pilot", IndicatorLegend.Title(s));
        Assert.Contains("Fixture Secret Rule", IndicatorLegend.Describe(s).Single(l => l.Kind == LegendKind.Alert).Text);
    }

    [Fact]
    public void ABuiltInEvent_IsNeverMasked()
    {
        StreamerMask.Follow(() => true);
        var line = IndicatorLegend.Describe(new IndicatorSnapshot { Alert = new LegendAlert(Evt("Under attack"), 4) }).Single();
        Assert.Equal(Say("L.Legend.Alert", "Under attack", "4"), line.Text);
    }

    [Theory]
    [InlineData("{0}")]
    [InlineData("{1}{0}")]
    [InlineData("{0:D5} {99}")]
    [InlineData("100% {")]
    public void APlayersText_IsAnArgument_NeverTheFormat(string name)
    {
        var s = new IndicatorSnapshot
        {
            GroupName = name,
            Alert = new LegendAlert(Evt(name, playerWrote: true), 7),
            Snoozes = new[] { new LegendSnooze(Evt(name, playerWrote: true), true, TimeSpan.Zero) },
        };
        var lines = IndicatorLegend.Describe(s);
        Assert.Equal(Say("L.Legend.Group", name), lines[0].Text);
        Assert.Equal(Say("L.Legend.Alert", name, "7"), lines[1].Text);
        Assert.Contains(name, lines[2].Text);
    }

    [Fact]
    public void ALongName_IsCut_WithAnEllipsis_AndNeverInTheMiddleOfASurrogatePair()
    {
        var group = new string('G', 300);
        var line = IndicatorLegend.Describe(new IndicatorSnapshot { GroupName = group }).Single();
        Assert.True(line.Text.Length < 120, line.Text.Length.ToString());
        Assert.Equal(Say("L.Legend.Group", new string('G', IndicatorLegend.MaxName) + "…"), line.Text);

        var exactly = new string('G', IndicatorLegend.MaxName);
        Assert.Equal(Say("L.Legend.Group", exactly), IndicatorLegend.Describe(new IndicatorSnapshot { GroupName = exactly }).Single().Text);   // at the limit: kept whole

        var pairs = "G" + string.Concat(Enumerable.Repeat("\U0001F680", 60));          // the 40th char is the first half of a pair
        var cut = IndicatorLegend.Describe(new IndicatorSnapshot { GroupName = pairs }).Single().Text;
        for (int i = 0; i < cut.Length; i++)
        {
            if (char.IsHighSurrogate(cut[i])) { Assert.True(i + 1 < cut.Length && char.IsLowSurrogate(cut[i + 1]), "a high surrogate without its pair"); i++; }
            else Assert.False(char.IsLowSurrogate(cut[i]), "a low surrogate without its pair");
        }

        var title = IndicatorLegend.Title(new IndicatorSnapshot { Character = new string('C', 300) });
        Assert.Equal(new string('C', IndicatorLegend.MaxName) + "…", title);
    }

    [Fact]
    public void AnEventOfARule_IsTheRulesNameMarkedAsPlayersText_AndABuiltInOneIsNot()
    {
        var shown = new List<string>();
        string Name(string key) { shown.Add(key); return "Name of " + key; }
        var rule = IndicatorLegend.EventOf(CustomAlertTypes.Prefix + "fixture", Name);
        Assert.Equal(("Name of custom:fixture", true), (rule.Name, rule.PlayerWrote));
        var builtIn = IndicatorLegend.EventOf("attack", Name);
        Assert.Equal(("Name of attack", false), (builtIn.Name, builtIn.PlayerWrote));
        Assert.Equal(new[] { "custom:fixture", "attack" }, shown);
    }

    // ── when it shows, and where ─────────────────────────────

    [Theory]
    [InlineData(true, false, false, true, true)]
    [InlineData(false, false, false, true, false)]      // the pointer is not on it
    [InlineData(true, true, false, true, false)]        // a drag
    [InlineData(true, false, true, true, false)]        // a menu
    [InlineData(true, false, false, false, false)]      // Alt is up
    public void TheLegendShows_OnlyWhilePointerIsOn_AltIsDown_AndNoDragOrMenu(bool over, bool dragging, bool menu, bool alt, bool wanted) =>
        Assert.Equal(wanted, IndicatorLegend.Wanted(over, dragging, menu, () => alt));

    [Fact]
    public void TheKeyboard_IsReadOnlyWhenItCouldMatter()
    {
        int asked = 0;
        bool Alt() { asked++; return true; }
        Assert.False(IndicatorLegend.Wanted(false, false, false, Alt));
        Assert.False(IndicatorLegend.Wanted(true, true, false, Alt));
        Assert.False(IndicatorLegend.Wanted(true, false, true, Alt));
        Assert.Equal(0, asked);
        Assert.True(IndicatorLegend.Wanted(true, false, false, Alt));
        Assert.Equal(1, asked);
    }

    [Theory]
    [InlineData(100, 100, 200, 80, 116, 116)]           // room: below and right of the pointer
    [InlineData(1800, 100, 200, 80, 1584, 116)]         // no room on the right: to the left of the pointer
    [InlineData(100, 1000, 200, 80, 116, 904)]          // no room below: above the pointer
    [InlineData(1800, 1000, 200, 80, 1584, 904)]        // both
    [InlineData(100, 100, 3000, 80, 0, 116)]            // wider than the area: at its left edge
    [InlineData(100, 100, 200, 3000, 116, 0)]           // taller than the area: at its top edge
    public void ThePopup_StandsNearThePointer_InsideTheWorkArea(double px, double py, double w, double h, double x, double y) =>
        Assert.Equal((x, y), IndicatorLegend.Place(px, py, w, h, 0, 0, 1920, 1040));

    [Fact]
    public void ThePopup_FollowsAWorkAreaThatDoesNotStartAtZero()
    {
        // A second monitor to the left: negative coordinates.
        var (x, y) = IndicatorLegend.Place(-100, 50, 200, 80, -1920, 0, 0, 1040);
        Assert.Equal((-316d, 66d), (x, y));                                              // flipped left of the pointer, inside the area
        Assert.InRange(x, -1920, 0 - 200);
        var (x2, _) = IndicatorLegend.Place(-1919, 50, 200, 80, -1920, 0, 0, 1040);
        Assert.Equal(-1903d, x2);
    }

    // ── the words ────────────────────────────────────────────

    private static readonly string[] Keys =
    {
        "L.Legend.Group", "L.Legend.GroupUnnamed", "L.Legend.Active", "L.Legend.Alert", "L.Legend.AlertHeld", "L.Legend.Unseen",
        "L.Legend.Excluded", "L.Legend.NotLoggedIn", "L.Legend.Muted", "L.Legend.MutedCleared", "L.Legend.Snoozed", "L.Legend.SnoozedRestart",
        "L.Legend.SnoozedMore", "L.Legend.NotResponding", "L.Legend.Disconnected", "L.Legend.HeldHidden", "L.Legend.Nothing", "L.Legend.CustomEvent",
        "L.Legend.ActivePlain",
    };

    [Fact]
    public void TheWords_AreInNineLanguages_WithTheSamePlaceholders()
    {
        NewKeys.InNineLanguages(Keys);
        foreach (var lang in LocalizationConsistencyTests.Languages)
        {
            var strings = TestStrings.Load(lang);
            foreach (var key in Keys)
                Assert.Equal(Placeholders(En[key]), Placeholders(strings[key]));
        }
        static IEnumerable<string> Placeholders(string s) => Regex.Matches(s, @"\{\d\}").Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("de", "zurückgestellt", "pausiert")]
    [InlineData("it", "posticipat", "rimandat")]
    public void TheSnoozeWord_IsTheOneTheRestOfTheCatalogUses(string language, string word, string old)
    {
        var strings = TestStrings.Load(language);
        // The word the menu and the confirmation use for a snooze (L.Ctx.SnoozedFmt, L.Snooze.Done) is the one the legend uses.
        Assert.Contains(word, strings["L.Ctx.SnoozedFmt"] + strings["L.Snooze.Done"], StringComparison.OrdinalIgnoreCase);
        foreach (var key in new[] { "L.Legend.Snoozed", "L.Legend.SnoozedRestart", "L.Legend.SnoozedMore" })
        {
            Assert.Contains(word, strings[key], StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(old, strings[key], StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void TheHelpOfTheThumbnailsBorders_TellsAboutTheAltLegend_InNineLanguages()
    {
        foreach (var language in LocalizationConsistencyTests.Languages.Append("en"))
        {
            var body = TestStrings.Load(language)["L.Help.thumbs.text.borders.Body"];
            Assert.Contains("**Alt**", body);                                            // the key, as bold text in every language
            int lastBullet = body.LastIndexOf("\n- ", StringComparison.Ordinal);
            Assert.True(lastBullet > 0, language);
            Assert.Contains("**Alt**", body[lastBullet..]);                              // and it is the last bullet, after the others
        }
    }

    /// <summary>The English the code falls back to is the catalog's, and every key of the legend is asked for by the code.</summary>
    [Fact]
    public void EachCallSite_FallsBackToTheCatalogsEnglish()
    {
        var code = SourceText.Code("Services", "IndicatorLegend.cs");
        var found = Regex.Matches(code, "Str\\(\"(L\\.Legend\\.[A-Za-z]+)\",\\s*\"((?:[^\"\\\\]|\\\\.)*)\"\\)")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value.Replace("\\\"", "\""));
        Assert.Equal(Keys.OrderBy(k => k, StringComparer.Ordinal), found.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (key, english) in found) Assert.Equal(En[key], english);
    }

    // ── the snapshot of a thumbnail ──────────────────────────

    private static readonly DateTime T0 = new(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);
    private static readonly BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

    private sealed class Rig : IDisposable
    {
        public readonly TestSettings Settings = new();
        public readonly ThumbnailManager Manager;
        public DateTime Now = T0;
        public readonly List<ThumbnailWindow> Windows = new();
        private readonly ConcurrentDictionary<IntPtr, ThumbnailWindow> _thumbs;

        public Rig()
        {
            Manager = new ThumbnailManager(new WindowDiscoveryService(), Settings.Service)
            {
                FlashClock = () => Now,
                MuteClock = () => Now,
                Snoozes = new EventSnoozes(() => Now),
            };
            _thumbs = (ConcurrentDictionary<IntPtr, ThumbnailWindow>)typeof(ThumbnailManager).GetField("_thumbnails", Hidden)!.GetValue(Manager)!;
        }

        public ThumbnailWindow Add(string who, int hwnd)
        {
            var thumb = new ThumbnailWindow();
            thumb.Initialize((IntPtr)hwnd, who, 200, 120, -20000, -20000);
            Windows.Add(thumb);
            _thumbs[(IntPtr)hwnd] = thumb;
            return thumb;
        }

        public void InFront(int hwnd) => typeof(ThumbnailManager).GetField("_lastActiveEveHwnd", Hidden)!.SetValue(Manager, (IntPtr)hwnd);

        public void Exclude(string who) =>
            ((ConcurrentDictionary<string, byte>)typeof(ThumbnailManager).GetField("_excludedFromCycle", Hidden)!.GetValue(Manager)!)[who] = 0;

        public void Dispose()
        {
            foreach (var w in Windows) { w.Cleanup(); w.Dispose(); }
            Settings.Service.Dispose();
            Settings.Dispose();
        }
    }

    [Fact]
    public void SnapshotFor_ReadsEveryIndicator_FromTheStateTheThumbnailAlreadyHas() => Sta.Run(() =>
    {
        using var rig = new Rig();
        var s = rig.Settings.Service.Settings;
        s.ShowAllColoredBorders = true;
        s.ThumbnailGroups.Add(new Models.ThumbnailGroup { Name = "Fixture Group", Color = "#4fc3f7", Members = { "fixture alpha" } });   // any letter case
        var thumb = rig.Add(A, 1001);
        rig.Add(B, 1002);
        rig.InFront(1001);
        rig.Exclude(A);
        rig.Manager.SetCharacterAlertMute(A, 10);                                      // a mute clears a flash that is on: so the flash comes after it
        rig.Manager.SetAlertFlash(A, "critical", "attack");
        rig.Manager.Attention.Raised(A, "attack", "critical", clientInFront: false);
        rig.Manager.Attention.Raised(A, "warp_scramble", "warning", clientInFront: false);
        rig.Manager.Snoozes!.Snooze(A, "decloak", TimeSpan.FromMinutes(30));
        thumb.SetClientMark(ClientMark.Disconnected);
        thumb.SetHeldHidden(true);
        rig.Now = T0.AddSeconds(3);

        var snap = rig.Manager.SnapshotFor(thumb);

        Assert.Equal(A, snap.Character);
        Assert.Equal(("Fixture Group", "#4fc3f7"), (snap.GroupName, snap.GroupColour));
        Assert.True(snap.Active);
        Assert.Equal(2, snap.Unseen);
        Assert.True(snap.CycleExcluded);
        Assert.False(snap.NotLoggedIn);
        Assert.Equal(ClientMark.Disconnected, snap.Mark);
        Assert.True(snap.HeldHidden);

        Assert.Equal(5, snap.Alert!.Value.SecondsLeft);                                // a critical flash lasts 8 s; 3 s have gone
        Assert.Equal(Views.AlertHub.EventDisplayName("attack"), snap.Alert.Value.Event.Name);
        Assert.False(snap.Alert.Value.Event.PlayerWrote);

        Assert.False(snap.Mute!.Value.UntilCleared);
        Assert.Equal(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(3), snap.Mute.Value.Left);
        var snooze = Assert.Single(snap.Snoozes);
        Assert.Equal(TimeSpan.FromMinutes(30) - TimeSpan.FromSeconds(3), snooze.Left);
        Assert.False(snooze.UntilRestart);
        Assert.Equal(Views.AlertHub.EventDisplayName("decloak"), snooze.Event.Name);
    });

    [Fact]
    public void SnapshotFor_AnotherCharactersStateDoesNotLeak_AndAQuietOneIsEmpty() => Sta.Run(() =>
    {
        using var rig = new Rig();
        var a = rig.Add(A, 1001);
        var b = rig.Add(B, 1002);
        rig.InFront(1001);
        rig.Exclude(A);
        rig.Manager.SetAlertFlash(A, "critical", "attack");
        rig.Manager.Attention.Raised(A, "attack", "critical", clientInFront: false);
        rig.Manager.SetCharacterAlertMute(A, int.MaxValue);
        rig.Manager.Snoozes!.Snooze(A, "decloak", null);

        var quiet = rig.Manager.SnapshotFor(b);

        Assert.Equal(B, quiet.Character);
        Assert.Null(quiet.GroupName);
        Assert.False(quiet.Active);
        Assert.Null(quiet.Alert);
        Assert.Equal(0, quiet.Unseen);
        Assert.False(quiet.CycleExcluded);
        Assert.Null(quiet.Mute);
        Assert.Empty(quiet.Snoozes);
        Assert.Equal(ClientMark.None, quiet.Mark);
        Assert.False(quiet.HeldHidden);
        Assert.Equal(LegendKind.Nothing, IndicatorLegend.Describe(quiet).Single().Kind);

        var loud = rig.Manager.SnapshotFor(a);
        Assert.True(loud.Mute!.Value.UntilCleared);
        Assert.True(loud.Snoozes.Single().UntilRestart);
    });

    [Fact]
    public void SnapshotFor_TheFlashLeftFollowsTheEventsOwnDuration_AndAnExpiredOrZeroDurationOne() => Sta.Run(() =>
    {
        using var rig = new Rig();
        var s = rig.Settings.Service.Settings;
        var thumb = rig.Add(A, 1001);

        rig.Manager.SetAlertFlash(A, "info", "system_change");                          // info: 4 s by default
        rig.Now = T0.AddSeconds(1.2);
        Assert.Equal(3, rig.Manager.SnapshotFor(thumb).Alert!.Value.SecondsLeft);       // 2.8 s left, counted up

        s.AlertDurations["system_change"] = 20;                                         // the event's own number wins
        Assert.Equal(19, rig.Manager.SnapshotFor(thumb).Alert!.Value.SecondsLeft);

        s.AlertDurations["system_change"] = 0;                                          // 0: until you switch to it
        var held = rig.Manager.SnapshotFor(thumb).Alert!.Value;
        Assert.Null(held.SecondsLeft);
        Assert.Equal(Views.AlertHub.EventDisplayName("system_change"), held.Event.Name);

        s.AlertDurations["system_change"] = 20;
        rig.Now = T0.AddSeconds(20);
        Assert.Null(rig.Manager.SnapshotFor(thumb).Alert);                              // over, though the tick has not removed it yet
        rig.Now = T0.AddSeconds(-5);
        Assert.Null(rig.Manager.SnapshotFor(thumb).Alert);                              // the clock was set back: over, as the tick has it
    });

    [Fact]
    public void SnapshotFor_AMuteOrSnoozeThatRanOut_IsNotListed() => Sta.Run(() =>
    {
        using var rig = new Rig();
        var thumb = rig.Add(A, 1001);
        rig.Manager.SetCharacterAlertMute(A, 5);
        rig.Manager.Snoozes!.Snooze(A, "decloak", TimeSpan.FromMinutes(5));
        rig.Now = T0.AddMinutes(5);
        var snap = rig.Manager.SnapshotFor(thumb);
        Assert.Null(snap.Mute);
        Assert.Empty(snap.Snoozes);
    });

    [Fact]
    public void SnapshotFor_ALoginScreen_IsNotLoggedIn_AndIsInNoGroup() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Settings.Service.Settings.ShowAllColoredBorders = true;
        rig.Settings.Service.Settings.ThumbnailGroups.Add(new Models.ThumbnailGroup { Name = "Fixture Group", Members = { "" , "EVE" } });
        var login = rig.Add("EVE", 1003);
        var snap = rig.Manager.SnapshotFor(login);
        Assert.True(snap.NotLoggedIn);
        Assert.Null(snap.GroupName);
        Assert.Equal("", snap.Character);                                              // "EVE" is the window's title, not a character
        Assert.Equal(LegendKind.NotLoggedIn, IndicatorLegend.Describe(snap).Single().Kind);
    });

    [Fact]
    public void SnapshotFor_GroupBordersOff_KeepsTheName_AndDropsTheColour() => Sta.Run(() =>
    {
        using var rig = new Rig();
        var s = rig.Settings.Service.Settings;
        s.ShowAllColoredBorders = false;
        s.ThumbnailGroups.Add(new Models.ThumbnailGroup { Name = "Fixture Group", Color = "#4fc3f7", Members = { A } });
        var snap = rig.Manager.SnapshotFor(rig.Add(A, 1001));
        Assert.Equal("Fixture Group", snap.GroupName);
        Assert.Null(snap.GroupColour);
    });

    [Fact]
    public void SnapshotFor_TheSwatchIsTheGroupsColour_OnlyWhereTheBorderReallyIsThat() => Sta.Run(() =>
    {
        using var rig = new Rig();
        var s = rig.Settings.Service.Settings;
        s.ShowAllColoredBorders = true;
        s.ThumbnailGroups.Add(new Models.ThumbnailGroup { Name = "Fixture Group", Color = "#4fc3f7", Members = { A, B } });
        var a = rig.Add(A, 1001);
        var b = rig.Add(B, 1002);
        rig.InFront(1001);                                                               // A is the active client

        Assert.Equal("#4fc3f7", rig.Manager.SnapshotFor(a).GroupColour);                // the group paints it (the highlight does not keep it out)
        Assert.Equal("#4fc3f7", rig.Manager.SnapshotFor(b).GroupColour);

        s.HighlightOverridesGroupColor = true;                                           // the active client keeps the highlight colour instead
        var active = rig.Manager.SnapshotFor(a);
        Assert.Equal("Fixture Group", active.GroupName);                                 // still in the group
        Assert.Null(active.GroupColour);                                                 // but its border is not the group's colour: no swatch
        Assert.Equal("#4fc3f7", rig.Manager.SnapshotFor(b).GroupColour);                // the others are

        s.HighlightOverridesGroupColor = false;
        s.CustomColorsActive = true;                                                     // a colour of its own comes before the group's
        s.CustomColors[B] = new Models.CustomColorEntry { Border = "112233", InactiveBorder = "445566" };
        Assert.Null(rig.Manager.SnapshotFor(b).GroupColour);
        Assert.Equal("#4fc3f7", rig.Manager.SnapshotFor(a).GroupColour);                // A has none of its own
    });

    [Fact]
    public void SnapshotFor_TheActiveLineMentionsTheBorderOnlyWhileTheHighlightBorderIsOn() => Sta.Run(() =>
    {
        using var rig = new Rig();
        var s = rig.Settings.Service.Settings;
        var a = rig.Add(A, 1001);
        rig.InFront(1001);
        s.ShowClientHighlightBorder = true;
        var on = rig.Manager.SnapshotFor(a);
        Assert.Equal(En["L.Legend.Active"], IndicatorLegend.Describe(on).Single().Text);
        s.ShowClientHighlightBorder = false;
        var off = rig.Manager.SnapshotFor(a);
        Assert.True(off.Active);
        Assert.Equal(En["L.Legend.ActivePlain"], IndicatorLegend.Describe(off).Single().Text);
    });

    private static System.Windows.Window FakePopup(string marker)
    {
        var window = new System.Windows.Window { Left = -10000, Top = -10000, ShowActivated = false, Content = new System.Windows.Controls.TextBlock { Text = marker } };
        return window;       // never shown: a stand-in for the popup the manager keeps
    }

    private static IEnumerable<string> PopupTexts(System.Windows.Window window)
    {
        var found = new List<string>();
        void Walk(object? node)
        {
            if (node is System.Windows.Controls.TextBlock t) found.Add(t.Text);
            if (node is System.Windows.DependencyObject d)
                foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(d)) Walk(child);
        }
        Walk(window.Content);
        return found;
    }

    private static void ShowAsLegend(ThumbnailManager manager, ThumbnailWindow thumb, System.Windows.Window popup)
    {
        typeof(ThumbnailManager).GetField("_legendWindow", Hidden)!.SetValue(manager, popup);
        typeof(ThumbnailManager).GetField("_legendFor", Hidden)!.SetValue(manager, thumb);
    }

    [Fact]
    public void ThePopup_IsRedrawnWhenItsTextsChange_AndOnlyThen() => Sta.Run(() =>
    {
        using var rig = new Rig();
        var thumb = rig.Add(A, 1001);
        var other = rig.Add(B, 1002);
        rig.Manager.SetAlertFlash(A, "critical", "attack");                              // a critical flash lasts 8 s
        var popup = FakePopup("old");
        ShowAsLegend(rig.Manager, thumb, popup);

        Assert.False(rig.Manager.RefreshIndicatorLegend(other));                         // not the thumbnail the popup is for
        Assert.Equal(new[] { "old" }, PopupTexts(popup));

        Assert.True(rig.Manager.RefreshIndicatorLegend(thumb));                          // first look: what it says differs from "nothing yet"
        var first = PopupTexts(popup).ToList();
        Assert.Contains(first, t => t == Say("L.Legend.Alert", Views.AlertHub.EventDisplayName("attack"), "8"));
        var content = popup.Content;

        Assert.False(rig.Manager.RefreshIndicatorLegend(thumb));                         // the same second: the same text, nothing is touched
        Assert.Same(content, popup.Content);

        rig.Now = T0.AddSeconds(3);                                                      // a countdown moved
        Assert.True(rig.Manager.RefreshIndicatorLegend(thumb));
        Assert.Contains(PopupTexts(popup), t => t == Say("L.Legend.Alert", Views.AlertHub.EventDisplayName("attack"), "5"));
        Assert.NotSame(content, popup.Content);

        rig.Now = T0.AddSeconds(30);                                                     // the alert ran out while the legend was up
        Assert.True(rig.Manager.RefreshIndicatorLegend(thumb));
        Assert.DoesNotContain(PopupTexts(popup), t => t.StartsWith(En["L.Legend.Alert"].Split('{')[0], StringComparison.Ordinal));
        Assert.Contains(En["L.Legend.Nothing"], PopupTexts(popup));

        rig.Manager.SetCharacterAlertMute(A, 10);                                        // a mute began
        Assert.True(rig.Manager.RefreshIndicatorLegend(thumb));
        Assert.Contains(PopupTexts(popup), t => t == Say("L.Legend.Muted", "10:00"));
    });

    [Fact]
    public void WithNoPopup_ARefreshDoesNothing() => Sta.Run(() =>
    {
        using var rig = new Rig();
        var thumb = rig.Add(A, 1001);
        Assert.False(rig.Manager.RefreshIndicatorLegend(thumb));
    });

    [Fact]
    public void TheRefresh_RidesTheLegendsTimer_AndIsWiredLikeTheRest()
    {
        var window = SourceText.Code("Views", "ThumbnailWindow.cs");
        Assert.Single(Regex.Matches(window, @"_legendTimer = new "));                    // still one timer
        Assert.Contains("LegendRefreshWanted?.Invoke(this);", Body(window, "private void LegendTick()", "private void SetLegend("));
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        var region = Body(manager, "public bool TryGetFlash(", "private void SnapThumbnail(");   // the legend's code, as the manager has it
        Assert.DoesNotContain("Timer", region);                                          // no timer of the manager's own for the popup
        Assert.Contains("thumb.LegendRefreshWanted += OnLegendRefresh;", Body(manager, "private void WireMenu(", "private void UnwireMenu("));
        Assert.Contains("thumb.LegendRefreshWanted -= OnLegendRefresh;", Body(manager, "private void UnwireMenu(", "private void OnLabelEditRequested("));
    }

    [Fact]
    public void TheKeyIsAltOnItsOwn_NotAltGr_AsTheWindowAsksTheKeyboard()
    {
        var window = SourceText.Code("Views", "ThumbnailWindow.cs");
        var held = Body(window, "protected virtual bool AltHeld()", "protected virtual bool OnScreen()");
        Assert.Contains("IndicatorLegend.AltOnly(User32.IsKeyDown(0x12), User32.IsKeyDown(0x11))", held);   // Alt and Ctrl, both asked
    }

    [Fact]
    public void TryGetFlash_AnswersForTheCharacterOnly()
    {
        using var rig = new Rig();
        rig.Manager.SetAlertFlash(A, "warning", "decloak");
        Assert.True(rig.Manager.TryGetFlash(A, out var info));
        Assert.Equal(("warning", "decloak"), (info!.Severity, info.EventType));
        Assert.False(rig.Manager.TryGetFlash(B, out var none));
        Assert.Null(none);
        Assert.False(rig.Manager.TryGetFlash("", out _));
    }

    // ── the window's watch ───────────────────────────────────

    private sealed class Probe : ThumbnailWindow
    {
        public bool Alt;
        public bool Inside = true;
        public bool Visibly = true;
        public int AltReads;
        public int Refreshes;
        public readonly List<bool> Said = new();

        public Probe()
        {
            LegendWanted += (_, on) => Said.Add(on);
            LegendRefreshWanted += _ => Refreshes++;
        }
        protected override bool AltHeld() { AltReads++; return Alt; }
        protected override bool CursorOnMe() => Inside;
        protected override bool OnScreen() => Visibly;

        public void PointerOn() => OnMouseEnter(EventArgs.Empty);
        public void PointerOff() => OnMouseLeave(EventArgs.Empty);
    }

    private static System.Windows.Forms.Timer? Watch(ThumbnailWindow w) =>
        (System.Windows.Forms.Timer?)typeof(ThumbnailWindow).GetField("_legendTimer", Hidden)!.GetValue(w);

    private static void Elapse(System.Windows.Forms.Timer timer) =>
        typeof(System.Windows.Forms.Timer).GetMethod("OnTick", Hidden)!.Invoke(timer, new object[] { EventArgs.Empty });

    private static Probe Hovered()
    {
        var p = new Probe();
        p.Initialize(IntPtr.Zero, A, 200, 120, -20000, -20000);
        return p;
    }

    [Fact]
    public void TheWatch_ExistsOnlyWhileThePointerIsOnTheThumbnail() => Sta.Run(() =>
    {
        var p = Hovered();
        try
        {
            Assert.Null(Watch(p));                                                      // idle: no timer at all
            p.PointerOn();
            Assert.True(Watch(p) is { Enabled: true });
            var first = Watch(p);
            p.PointerOn();                                                              // said twice (the alert enlargement does): still one
            Assert.Same(first, Watch(p));
            p.PointerOff();
            Assert.Null(Watch(p));
            Assert.Empty(p.Said);                                                       // it was never shown: nothing to hide
            Assert.Equal(0, p.AltReads);                                                // and the keyboard was never read without a tick
        }
        finally { p.Cleanup(); p.Dispose(); }
    });

    [Fact]
    public void AltHeldOverTheThumbnail_ShowsIt_OnceAndHidesItWhenAltIsReleased() => Sta.Run(() =>
    {
        var p = Hovered();
        try
        {
            p.PointerOn();
            Elapse(Watch(p)!);
            Assert.Empty(p.Said);                                                       // Alt is up
            p.Alt = true;
            Elapse(Watch(p)!);
            Elapse(Watch(p)!);
            Assert.Equal(new[] { true }, p.Said);                                       // said once, not at every tick
            p.Alt = false;
            Elapse(Watch(p)!);
            Elapse(Watch(p)!);
            Assert.Equal(new[] { true, false }, p.Said);
            p.Alt = true;
            Elapse(Watch(p)!);
            Assert.Equal(new[] { true, false, true }, p.Said);
        }
        finally { p.Cleanup(); p.Dispose(); }
    });

    [Fact]
    public void ThePointerLeaving_HidesIt_AndEndsTheWatch() => Sta.Run(() =>
    {
        var p = Hovered();
        try
        {
            p.Alt = true;
            p.PointerOn();
            Elapse(Watch(p)!);
            p.PointerOff();
            Assert.Equal(new[] { true, false }, p.Said);
            Assert.Null(Watch(p));
        }
        finally { p.Cleanup(); p.Dispose(); }
    });

    [Fact]
    public void AThumbnailThatIsHidden_ShowsNoLegend_AndEndsTheWatch() => Sta.Run(() =>
    {
        var p = Hovered();
        try
        {
            p.Alt = true;
            p.PointerOn();
            Elapse(Watch(p)!);
            Assert.Equal(new[] { true }, p.Said);
            p.Visibly = false;                                                             // the thumbnail was hidden under the pointer
            Elapse(Watch(p)!);
            Assert.Equal(new[] { true, false }, p.Said);
            Assert.Null(Watch(p));
        }
        finally { p.Cleanup(); p.Dispose(); }
    });

    [Fact]
    public void WhileTheLegendShows_TheWindowAsksForARefresh_AboutOnceASecond() => Sta.Run(() =>
    {
        var p = Hovered();
        try
        {
            p.PointerOn();
            for (int i = 0; i < 3 * ThumbnailWindow.LegendRefreshTicks; i++) Elapse(Watch(p)!);   // Alt is up: it never shows, nothing to refresh
            Assert.Equal(0, p.Refreshes);

            p.Alt = true;
            Elapse(Watch(p)!);                                                           // shown (the first tick of it)
            for (int i = 1; i < ThumbnailWindow.LegendRefreshTicks - 1; i++) Elapse(Watch(p)!);
            Assert.Equal(0, p.Refreshes);                                                // not yet a second
            Elapse(Watch(p)!);
            Assert.Equal(1, p.Refreshes);                                                // about a second after it came up
            for (int i = 0; i < ThumbnailWindow.LegendRefreshTicks; i++) Elapse(Watch(p)!);
            Assert.Equal(2, p.Refreshes);

            p.Alt = false;                                                               // hidden again: no more
            Elapse(Watch(p)!);
            for (int i = 0; i < 2 * ThumbnailWindow.LegendRefreshTicks; i++) Elapse(Watch(p)!);
            Assert.Equal(2, p.Refreshes);
            p.Alt = true;                                                                // and a new showing counts its own second
            Elapse(Watch(p)!);
            for (int i = 1; i < ThumbnailWindow.LegendRefreshTicks - 1; i++) Elapse(Watch(p)!);
            Assert.Equal(2, p.Refreshes);
        }
        finally { p.Cleanup(); p.Dispose(); }
    });

    [Fact]
    public void ACursorThatLeftWithoutALeaveMessage_EndsTheWatchToo() => Sta.Run(() =>
    {
        var p = Hovered();
        try
        {
            p.Alt = true;
            p.PointerOn();
            Elapse(Watch(p)!);
            p.Inside = false;                                                           // WinForms missed the leave (the safety net of #95 covers the same)
            Elapse(Watch(p)!);
            Assert.Equal(new[] { true, false }, p.Said);
            Assert.Null(Watch(p));
        }
        finally { p.Cleanup(); p.Dispose(); }
    });

    [Fact]
    public void ADragOrAMenu_HidesIt_AndTheKeyboardIsNotRead() => Sta.Run(() =>
    {
        var p = Hovered();
        var mode = typeof(ThumbnailWindow).GetField("_dragMode", Hidden)!;
        try
        {
            p.Alt = true;
            p.PointerOn();
            Elapse(Watch(p)!);
            Assert.Equal(new[] { true }, p.Said);

            int reads = p.AltReads;
            mode.SetValue(p, Enum.ToObject(mode.FieldType, 1));                          // a drag begins
            Elapse(Watch(p)!);
            Assert.Equal(new[] { true, false }, p.Said);
            Assert.Equal(reads, p.AltReads);
            mode.SetValue(p, Enum.ToObject(mode.FieldType, 0));                          // and ends: Alt is still down, so it shows again
            Elapse(Watch(p)!);
            Assert.Equal(new[] { true, false, true }, p.Said);

            p.NoteMenu(true);                                                            // a menu is counted open (no test shows one)
            try
            {
                Elapse(Watch(p)!);
                Assert.Equal(new[] { true, false, true, false }, p.Said);
            }
            finally { p.NoteMenu(false); }
        }
        finally { p.Cleanup(); p.Dispose(); }
    });

    [Fact]
    public void AClosingThumbnail_EndsTheWatch_AndHidesTheLegend() => Sta.Run(() =>
    {
        var p = Hovered();
        try
        {
            p.Alt = true;
            p.PointerOn();
            Elapse(Watch(p)!);
            p.Cleanup();
            Assert.Null(Watch(p));
            Assert.Equal(new[] { true, false }, p.Said);
        }
        finally { p.Dispose(); }
    });

    // ── what is read from the source ─────────────────────────

    private static string Body(string code, string start, string end)
    {
        int at = code.IndexOf(start, StringComparison.Ordinal);
        Assert.True(at >= 0, start + " is gone");
        int to = code.IndexOf(end, at + start.Length, StringComparison.Ordinal);
        Assert.True(to > at, end + " does not follow " + start);
        return code[at..to];
    }

    [Fact]
    public void ThePopup_NeverTakesFocusFromEve_AndIsNotShownOverAMenuOrADrag()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        var show = Body(manager, "private void ShowIndicatorLegend(", "private void HideIndicatorLegend(");
        Assert.Contains("ShowActivated = false", show);                                // as ShowTooltipFeedback does (#110)
        Assert.Contains("Topmost = true", show);
        Assert.Contains("ShowInTaskbar = false", show);
        Assert.Contains("WindowStyle = WindowStyle.None", show);
        Assert.Contains("Interop.User32.WS_EX_NOACTIVATE", show);                      // and never activated by a click or a hover either
        Assert.Contains("Interop.User32.WS_EX_TRANSPARENT", show);                     // the pointer passes through it: it can't take the hover from the thumbnail
        Assert.Contains("ThumbnailWindow.MenuOpen", show);
        Assert.Contains("thumb.IsDragging", show);
        foreach (var never in new[] { ".Activate(", "Focus(", "ShowDialog", "SetForegroundWindow", "Interop.User32.SetFocus" })
            Assert.DoesNotContain(never, show);
        Assert.Contains("IndicatorLegend.Place(", show);                               // near the pointer, inside the work area
        Assert.Contains("WorkingArea", show);

        // It is a window like the tooltip's: the manager keeps one, and lets go of it when it goes.
        Assert.Contains("HideIndicatorLegend();", Body(manager, "public void Dispose()", "public class AlertFlashInfo"));
        Assert.Contains("thumb.LegendWanted += OnLegendWanted;", Body(manager, "private void WireMenu(", "private void UnwireMenu("));
        var unwire = Body(manager, "private void UnwireMenu(", "private void OnLabelEditRequested(");
        Assert.Contains("thumb.LegendWanted -= OnLegendWanted;", unwire);
        Assert.Contains("if (ReferenceEquals(_legendFor, thumb)) HideIndicatorLegend();", unwire);   // a thumbnail that goes while its legend shows takes it away
    }

    [Fact]
    public void TheTimer_IsMadeInOnePlace_StartedByThePointerComing_AndStoppedByItLeavingAndByTheWindowClosing()
    {
        var window = SourceText.Code("Views", "ThumbnailWindow.cs");
        Assert.Single(Regex.Matches(window, @"_legendTimer = new "));
        Assert.Contains("_legendTimer = new System.Windows.Forms.Timer", Body(window, "private void StartLegendWatch()", "private void StopLegendWatch()"));
        Assert.Contains("StartLegendWatch();", Body(window, "protected override void OnMouseEnter(", "protected override void OnMouseLeave("));
        Assert.Contains("StopLegendWatch();", Body(window, "protected override void OnMouseLeave(", "private void RegisterDwmThumbnail()"));
        Assert.Contains("StopLegendWatch();", Body(window, "public void Cleanup()", "_textOverlay?.Close();"));
        var stop = Body(window, "private void StopLegendWatch()", "private void LegendTick()");
        Assert.Contains("_legendTimer?.Stop();", stop);
        Assert.Contains("_legendTimer?.Dispose();", stop);
        Assert.Contains("_legendTimer = null;", stop);
        // The key is read in one place, and the keyboard's Alt is VK_MENU.
        Assert.Single(Regex.Matches(window, @"User32\.IsKeyDown\(0x12\)"));
        Assert.Contains("User32.IsKeyDown(0x12)", Body(window, "protected virtual bool AltHeld()", "protected virtual bool CursorOnMe()"));
        // The tick shows nothing itself: it asks the pure rule and tells the manager.
        Assert.Contains("IndicatorLegend.Wanted(", Body(window, "private void LegendTick()", "private void SetLegend("));
    }

    [Fact]
    public void ThePopupsTexts_AreCatalogLookups_AndTheHoverOnlyHasThePureRuleAndTheSnapshot()
    {
        var code = SourceText.Code("Services", "IndicatorLegend.cs");
        var literal = new Regex("\"[^\"]*[A-Za-z]{3,}[^\"]*\"");
        foreach (var line in code.Split('\n').Where(l => !l.Contains("Str(") && !l.TrimStart().StartsWith("[JsonPropertyName", StringComparison.Ordinal)))
            Assert.DoesNotMatch(literal, line);                                          // no English written outside a catalog lookup
        Assert.DoesNotContain("Debug.", code);
        Assert.DoesNotContain("ErrorLog", code);                                         // names are never logged
        Assert.DoesNotContain("System.Windows.Window", code);                            // the pure part has no window in it
    }
}
