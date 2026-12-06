using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P124 (Plan 20, Task 4): focus mode holds the second thumbnails, crop windows and stats windows of the
/// characters it hides, says that it is on (the tray's item and the tray's tip), says so when there is no group to show
/// instead of turning on, and shows a client that logs in while it is on for half a second. Windows are shown off-screen.</summary>
public class FocusModeReachTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo", C = "Fixture Charlie";
    private static readonly (string Name, IReadOnlyList<string> Members) Miners = ("Miners", new[] { A, B });

    private static HashSet<string> Set(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;

    private static void SetField(object owner, string name, object value) =>
        owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(owner, value);

    // ── pure rules ───────────────────────────────────────────────────────────

    [Fact]
    public void AHeldCharacter_IsHeldInEveryWindowKind_AnyCase_AndNobodyAtCharacterSelect()
    {
        Assert.True(FocusMode.Holds(Set(A), A));
        Assert.True(FocusMode.Holds(Set(A), "fixture alpha"));
        Assert.False(FocusMode.Holds(Set(A), B));
        Assert.False(FocusMode.Holds(Set(A), null));
        Assert.False(FocusMode.Holds(Set(A, ""), ""));             // a client at character select is never held
        Assert.False(FocusMode.Holds(FocusMode.Nobody, A));
    }

    [Fact]
    public void Pressing_WithAGroupToShow_TurnsItOn_AndWhileOn_AlwaysTurnsItOff()
    {
        Assert.Equal(FocusPress.On, FocusMode.Press(false, "", Miners));
        Assert.Equal(FocusPress.On, FocusMode.Press(false, "Miners", Miners));
        Assert.Equal(FocusPress.Off, FocusMode.Press(true, "", Miners));
        Assert.Equal(FocusPress.Off, FocusMode.Press(true, "", null));              // the way out is never blocked
        Assert.Equal(FocusPress.Off, FocusMode.Press(true, "Gone", null));
    }

    /// <summary>Final review M4 of Plan 14: with no group to show it used to turn on and hide nothing.</summary>
    [Fact]
    public void Pressing_WithNoGroupToShow_SaysSo_InsteadOfTurningOn()
    {
        Assert.Equal(FocusPress.NoGroup, FocusMode.Press(false, "", null));        // the client is in no group, or at character select
        Assert.Equal(FocusPress.NoSuchGroup, FocusMode.Press(false, "Gone", null)); // the chosen group no longer exists
    }

    [Fact]
    public void EachPress_HasANote_WhoseEnglishIsTheCatalogs_InNineLanguages()
    {
        var en = TestStrings.English();
        var keys = new List<string>();
        foreach (var press in Enum.GetValues<FocusPress>())
        {
            var (key, english) = FocusMode.Note(press);
            Assert.Equal(en[key], english);                                         // code falls back to the catalog's English
            keys.Add(key);
        }
        Assert.Equal(4, keys.Distinct().Count());
        Assert.Equal("Focus mode: Miners", FocusMode.Say(FocusPress.On, "Miners"));
        Assert.Equal("Focus mode stays off: there is no group called Gone", FocusMode.Say(FocusPress.NoSuchGroup, "Gone"));
        Assert.Equal(en["L.Focus.NoGroup"], FocusMode.Say(FocusPress.NoGroup, "ignored"));
        Assert.Equal(en["L.Focus.Off"], FocusMode.Say(FocusPress.Off, "ignored"));
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
            foreach (var key in keys)
                Assert.False(string.IsNullOrWhiteSpace(TestStrings.Load(lang)[key]), lang + ": " + key);
        // The placeholder is the same in every language: the group's name where the English has one, nowhere else.
        foreach (var lang in LocalizationConsistencyTests.Languages)
            foreach (var key in keys)
                Assert.Equal(en[key].Contains("{0}"), TestStrings.Load(lang)[key].Contains("{0}"));
    }

    [Fact]
    public void AClientThatJustArrived_ShowsThrough_WhetherOrNotAlertsShowThrough()
    {
        var running = new[] { A, B, C };
        var held = FocusMode.Held(Miners, running, alertsShow: false, alerting: _ => false, arrived: n => n == C);
        Assert.Empty(held);                                                         // C is outside the group, but only just arrived
        Assert.Equal(new[] { C }, FocusMode.Held(Miners, running, alertsShow: false, alerting: _ => false).ToArray());
        Assert.Equal(new[] { C }, FocusMode.Held(Miners, running, true, _ => false, arrived: n => n == A).ToArray());   // arrival of a member changes nothing
    }

    // ── half a second for a client that logs in ──────────────────────────────

    private static readonly DateTime T0 = new(2026, 10, 29, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void AnArrival_IsShownForHalfASecond_AndThenHeld()
    {
        var arrivals = new FocusArrivals();
        arrivals.Begin(new[] { A, B });
        Assert.Empty(arrivals.Look(T0, new[] { A, B }));                            // nobody new
        Assert.Contains(C, arrivals.Look(T0.AddSeconds(1), new[] { A, B, C }));
        Assert.Contains(C, arrivals.Look(T0.AddSeconds(1).AddMilliseconds(499), new[] { A, B, C }));
        Assert.DoesNotContain(C, arrivals.Look(T0.AddSeconds(1).AddMilliseconds(500), new[] { A, B, C }));
        Assert.Equal(TimeSpan.FromMilliseconds(500), FocusArrivals.Shown);
    }

    [Fact]
    public void WhoWasRunningWhenItTurnedOn_NeverCountsAsArrived_AndTurningOnAgainStartsOver()
    {
        var arrivals = new FocusArrivals();
        Assert.Empty(arrivals.Look(T0, new[] { A, B }));                            // no Begin: the first look is the baseline
        Assert.Empty(arrivals.Look(T0.AddSeconds(5), new[] { A, B }));
        arrivals.Look(T0.AddSeconds(6), new[] { A, B, C });                          // C arrives while it is on
        arrivals.Begin(new[] { A, B, C });                                           // off and on again
        Assert.Empty(arrivals.Look(T0.AddSeconds(6).AddMilliseconds(100), new[] { A, B, C }));
    }

    [Fact]
    public void ACharacterThatLogsOutAndInAgain_ArrivesAgain_InAnyCase()
    {
        var arrivals = new FocusArrivals();
        arrivals.Begin(new[] { A });
        arrivals.Look(T0, new[] { A, B });
        Assert.Empty(arrivals.Look(T0.AddSeconds(2), new[] { A }));                 // B left
        Assert.Contains(B, arrivals.Look(T0.AddSeconds(3), new[] { A, B }));        // and logs in again
        Assert.Empty(arrivals.Look(T0.AddSeconds(4), new[] { "fixture alpha", "FIXTURE BRAVO" }));   // same people, other case
        Assert.Empty(arrivals.Look(T0.AddSeconds(5), new[] { A, "" }));              // character select is nobody
    }

    [Fact]
    public void AClockSetBack_NeverKeepsAnArrivalShown()
    {
        var arrivals = new FocusArrivals();
        arrivals.Begin(new[] { A });
        Assert.Contains(B, arrivals.Look(T0.AddHours(1), new[] { A, B }));
        Assert.DoesNotContain(B, arrivals.Look(T0, new[] { A, B }));                // an hour back: not "still within half a second"
        // ... and the arrival is dropped, not kept: when the clock gets back to the hour B is not shown again.
        Assert.DoesNotContain(B, arrivals.Look(T0.AddHours(1).AddMilliseconds(100), new[] { A, B }));
    }

    // ── second thumbnails and stats windows ──────────────────────────────────

    private static StatOverlayWindow Stats(SurfaceHarness h, string who)
    {
        var win = new StatOverlayWindow();
        win.Initialize(who, "Stats", -20000, -20000);
        return h.Show(win);
    }

    private static ThumbnailWindow Pip(string who)
    {
        var pip = new ThumbnailWindow();
        pip.Initialize(IntPtr.Zero, who, 200, 120, -20000, -20000);
        pip.ShowWithOverlay();
        return pip;
    }

    [Fact]
    public void TheHold_ReachesSecondThumbnailsAndStatsWindows_OfTheHeldCharactersOnly() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var pipA = Pip(A);
        using var pipB = Pip(B);
        try
        {
            var statA = Stats(h, A);
            var statB = Stats(h, B);
            var pips = Field<ConcurrentDictionary<string, ThumbnailWindow>>(manager, "_secondaryThumbnails");
            var stats = Field<ConcurrentDictionary<string, StatOverlayWindow>>(manager, "_statWindows");
            pips[A] = pipA; pips[B] = pipB; stats[A] = statA; stats[B] = statB;

            manager.HoldForFocus(Set(A));
            Assert.True(pipA.HeldHidden);
            Assert.False(pipA.Visible);
            Assert.True(statA.HeldHidden);
            Assert.False(statA.IsVisible);
            Assert.False(pipB.HeldHidden);                                          // B is not held: nothing of B changes
            Assert.True(pipB.Visible);
            Assert.True(statB.IsVisible);

            // Whatever else shows them (Hide all off, settings closing, the focus sweep) can not bring them back.
            pipA.Visibility = System.Windows.Visibility.Visible;
            statA.Visibility = System.Windows.Visibility.Visible;
            Assert.False(pipA.Visible);
            Assert.False(statA.IsVisible);

            manager.HoldForFocus(FocusMode.Nobody);                                 // focus mode off
            Assert.False(pipA.HeldHidden);
            Assert.True(pipA.Visible);
            Assert.False(statA.HeldHidden);
            Assert.True(statA.IsVisible);
        }
        finally { pipA.Cleanup(); pipB.Cleanup(); t.Service.Dispose(); }
    });

    [Fact]
    public void LettingGo_ShowsOnlyWhatNothingElseHides_ForSecondThumbnailsAndStatsWindows() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var pipA = Pip(A);
        try
        {
            var statA = Stats(h, A);
            Field<ConcurrentDictionary<string, ThumbnailWindow>>(manager, "_secondaryThumbnails")[A] = pipA;
            Field<ConcurrentDictionary<string, StatOverlayWindow>>(manager, "_statWindows")[A] = statA;
            manager.HoldForFocus(Set(A));
            SetField(manager, "_secondaryHidden", true);                            // "hide second thumbnails" is on
            SetField(manager, "_primaryHidden", true);                              // and so is "hide primary", which takes the stats windows with it
            manager.HoldForFocus(FocusMode.Nobody);
            Assert.False(pipA.HeldHidden);
            Assert.False(pipA.Visible);                                             // let go, but still hidden by the other switch
            Assert.False(statA.HeldHidden);
            Assert.False(statA.IsVisible);
        }
        finally { pipA.Cleanup(); t.Service.Dispose(); }
    });

    /// <summary>A second thumbnail made while focus mode holds its character (its client logged in, or its settings were
    /// switched on, after the last look) is held from the start; one of a character that is not held is shown. Behaviour:
    /// ThumbnailManager.CreateSecondaryThumbnail is called as ClientMarkReachTests calls it.</summary>
    [Fact]
    public void ASecondThumbnailMadeWhileItsCharacterIsHeld_IsHeldAtOnce() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        var pips = Field<ConcurrentDictionary<string, ThumbnailWindow>>(manager, "_secondaryThumbnails");
        try
        {
            manager.HoldForFocus(Set(A));                                           // focus mode is on and holds A
            var secondary = new SecondaryThumbnailSettings { Enabled = 1, X = -20000, Y = -20000, Width = 160, Height = 120 };
            var create = typeof(ThumbnailManager).GetMethod("CreateSecondaryThumbnail", BindingFlags.NonPublic | BindingFlags.Instance)!;
            create.Invoke(manager, new object[] { A, (IntPtr)1001, secondary });
            create.Invoke(manager, new object[] { B, (IntPtr)1002, secondary });
            Assert.True(pips[A].HeldHidden);
            Assert.False(pips[A].Visible);
            Assert.False(pips[B].HeldHidden);
            Assert.True(pips[B].Visible);
        }
        finally
        {
            foreach (var pip in pips.Values) { pip.Cleanup(); pip.Close(); }
            t.Service.Dispose();
        }
    });

    /// <summary>A stats window is made by code that needs the stat tracker, which a test does not have: read, and named for
    /// what it reads (the hold is asked for after the window is shown, with the same rule as the thumbnails').</summary>
    [Fact]
    public void AStatsWindow_IsHeldByTheSameRule_RightAfterItIsShown()
    {
        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        var stat = code[code.IndexOf("private void CreateStatWindowsForCharacter(", StringComparison.Ordinal)..];
        stat = stat[..stat.IndexOf("\n    }", StringComparison.Ordinal)];
        Assert.True(stat.IndexOf("statWin.Show();", StringComparison.Ordinal) < stat.IndexOf("statWin.SetHeldHidden(FocusMode.Holds(_focusHeld, charName));", StringComparison.Ordinal));
    }

    // ── crop windows ─────────────────────────────────────────────────────────

    /// <summary>A crop is hidden (a toggle, or focus mode holding its character) in the instant between its Show and its
    /// Loaded: the label overlay that is made then must stay hidden with it, not show its label or mark over nothing.</summary>
    [Fact]
    public void ACropHiddenBeforeItsOverlayExists_ShowsNoLabelOrMarkOverIt() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var win = new CropWindow();
        win.Initialize(IntPtr.Zero, A, new CropDefinition { PopupX = -20000, PopupY = -20000, ShowLabel = true, Name = "Label" });
        win.SetClientMark(ClientMark.NotResponding);
        h.Show(win);
        win.SetHidden(true);                                                        // as CropManager does right after Show
        win.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);   // the window loads: its overlay is made
        var overlay = Field<TextOverlayWindow>(win, "_textOverlay");
        Assert.NotNull(overlay);
        Assert.False(overlay.IsVisible);
        win.SetHidden(false);                                                       // let go: the label and mark come back with it
        Assert.True(overlay.IsVisible);

        // And a crop whose hidden state was set before the window was ever shown (held for focus from the start).
        var early = new CropWindow();
        early.Initialize(IntPtr.Zero, B, new CropDefinition { PopupX = -20000, PopupY = -20000, ShowLabel = true, Name = "Label" });
        early.SetClientMark(ClientMark.Disconnected);
        early.SetHidden(true);
        h.Show(early);
        early.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        Assert.False(Field<TextOverlayWindow>(early, "_textOverlay").IsVisible);
    });

    private static CropWindow Crop(SurfaceHarness h, string who)
    {
        var win = new CropWindow();
        win.Initialize(IntPtr.Zero, who, new CropDefinition { PopupX = -20000, PopupY = -20000 });
        return h.Show(win);
    }

    [Fact]
    public void TheHold_ReachesCropWindows_AndHideCropsStillWins() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var crops = new CropManager(new WindowDiscoveryService(), t.Service);
        var cropA = Crop(h, A);
        var cropB = Crop(h, B);
        var windows = Field<ConcurrentDictionary<string, Dictionary<string, CropWindow>>>(crops, "_windows");
        windows[A] = new Dictionary<string, CropWindow> { ["one"] = cropA };
        windows[B] = new Dictionary<string, CropWindow> { ["one"] = cropB };

        crops.HoldForFocus(Set(A));
        Assert.False(cropA.IsVisible);
        Assert.True(cropB.IsVisible);

        // The Hide/Show crops switch and the sweeps that re-show every crop must not show a held one.
        typeof(CropManager).GetMethod("ApplyHiddenToAll", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(crops, null);
        Assert.False(cropA.IsVisible);
        Assert.True(cropB.IsVisible);

        crops.HoldForFocus(FocusMode.Nobody);
        Assert.True(cropA.IsVisible);

        // Let go while crops are hidden by their own switch: they stay hidden.
        SetField(crops, "_cropsHidden", true);
        crops.HoldForFocus(Set(B));
        crops.HoldForFocus(FocusMode.Nobody);
        Assert.False(cropA.IsVisible);
        Assert.False(cropB.IsVisible);
    });

    [Fact]
    public void TheManagersLook_IsHeardByTheCropManager() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var crops = new CropManager(new WindowDiscoveryService(), t.Service);
        crops.AttachThumbnailManager(manager);
        var cropA = Crop(h, A);
        Field<ConcurrentDictionary<string, Dictionary<string, CropWindow>>>(crops, "_windows")[A] = new Dictionary<string, CropWindow> { ["one"] = cropA };
        try
        {
            manager.HoldForFocus(Set(A));                                           // what App's one call does
            Assert.False(cropA.IsVisible);
            manager.HoldForFocus(FocusMode.Nobody);
            Assert.True(cropA.IsVisible);
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void ACropMadeOrReconciledWhileHeld_StartsAndStaysHidden()
    {
        var code = SourceText.Code("Services", "CropManager.cs");
        Assert.Equal(0, code.Split("SetHidden(_cropsHidden)").Length - 1);           // every show/hide asks the character's whole state
        Assert.Contains("existing.SetHidden(HiddenFor(charName));", code);
        Assert.Contains("if (HiddenFor(charName)) win.SetHidden(true);", code);
        Assert.Contains("_thumbnailManager.FocusHeldChanged += HoldForFocus;", code);
        Assert.Contains("_thumbnailManager.FocusHeldChanged -= HoldForFocus;", code);
    }

    // ── the tray ─────────────────────────────────────────────────────────────

    private sealed class Tray
    {
        public readonly AppSettings S = new();
        public readonly List<string> Calls = new();
        public bool On;
        public TrayMenuActions Actions() => new()
        {
            Settings = () => S,
            FocusModeOn = () => On,
            ToggleFocusMode = () => { On = !On; Calls.Add("focus"); },
        };
    }

    [Fact]
    public void TheTrayItem_IsCheckedWhileFocusModeIsOn_AndPressingItToggles() => Sta.Run(() =>
    {
        var f = new Tray();
        f.S.FocusModeHotkey = "^F11";
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var tray = new TrayMenu(f.Actions());
        var item = tray.Find(TrayCommands.FocusMode);
        Assert.Equal(TestStrings.English()["L.Tray.FocusMode"], item.Text);
        Assert.False(item.Checked);
        Assert.False(item.CheckOnClick);                                            // only the live state sets the mark
        Assert.Equal("Ctrl + F11", item.ShortcutKeyDisplayString);

        f.On = true;                                                                // the hotkey, or a command, turned it on
        tray.Refresh();                                                             // the menu opens
        Assert.True(item.Checked);
        item.PerformClick();
        Assert.Equal(new[] { "focus" }, f.Calls);
        tray.Refresh();
        Assert.False(item.Checked);

        f.S.FocusModeHotkey = "";
        tray.Refresh();
        Assert.Null(item.ShortcutKeyDisplayString);                                 // no key: no hint
    });

    [Fact]
    public void TheTrayTip_SaysFocusModeIsOn_AndStillFitsWindowsLimit_InEveryLanguage() => Sta.Run(() =>
    {
        var before = LocalizationService.DetachedStrings;
        try
        {
            LocalizationService.DetachedStrings = _ => null;                       // the English fallbacks
            Assert.Equal("EVE MultiPreview", TrayMenu.TooltipText(false, 0, false, false));
            Assert.Equal("EVE MultiPreview\nFocus mode: on", TrayMenu.TooltipText(false, 0, false, true));
            Assert.Equal(TrayMenu.TooltipText(true, 3, true), TrayMenu.TooltipText(true, 3, true, false));   // without it: as before

            using var icon = new NotifyIcon();
            foreach (var lang in new[] { "pseudo" }.Concat(LocalizationConsistencyTests.Languages).Append("en"))
            {
                var catalog = SurfaceHarness.Catalog(lang);
                LocalizationService.DetachedStrings = key => catalog.TryGetValue(key, out var text) ? text : null;
                // The longest tip: paused, do-not-disturb, focus mode and the longest error line together.
                var tip = TrayMenu.UncutTooltipText(true, int.MaxValue, true, true);
                Assert.True(tip.Length <= TrayMenu.TooltipMax, lang + ": " + tip.Length);
                Assert.True(tip.Contains(catalog["L.Tray.FocusOn"]) || tip.Contains(TrayMenu.FocusModeMark), lang);   // in words, or the mark where the words don't fit
                Assert.Contains(catalog["L.Tray.FocusOn"], TrayMenu.UncutTooltipText(false, 0, false, true));
                icon.Text = TrayMenu.TooltipText(true, int.MaxValue, true, true);   // throws past 127
            }
            var pseudo = SurfaceHarness.Catalog("pseudo");
            LocalizationService.DetachedStrings = key => pseudo.TryGetValue(key, out var text) ? text : null;
            Assert.Contains(TrayMenu.FocusModeMark, TrayMenu.UncutTooltipText(true, int.MaxValue, true, true));   // the long locale: the mark stands in
            Assert.DoesNotContain(TrayMenu.FocusModeMark, TrayMenu.UncutTooltipText(true, int.MaxValue, true, false));
        }
        finally { LocalizationService.DetachedStrings = before; }
    });

    // ── App wiring (App.xaml.cs can't run in a test) ─────────────────────────

    private static string Body(string code, string signature)
    {
        int at = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, signature);
        return code[at..code.IndexOf("\n    }", at, StringComparison.Ordinal)];
    }

    [Fact]
    public void App_TurnsFocusModeOnOnlyWhenThereIsAGroup_SaysSo_AndFreshensTheTip()
    {
        var app = SourceText.Code("App.xaml.cs");
        var toggle = Body(app, "private void ToggleFocusMode()");
        Assert.Contains("var press = FocusMode.Press(_focusModeOn, chosen, group);", toggle);
        Assert.Contains("_focusModeOn = press == FocusPress.On;", toggle);          // NoGroup / NoSuchGroup leave it off
        Assert.Equal(1, toggle.Split("_focusModeOn = ").Length - 1);
        Assert.Contains("ShowTooltipFeedback(FocusMode.Say(press,", toggle);        // every press is answered, the refusals too
        Assert.Contains("_focusArrivals.Begin(_thumbnailManager.GetActiveCharacterNames());", toggle);
        Assert.Contains("QueueTrayText();", toggle);
        Assert.DoesNotContain("NoGroupEnglish", app);                                // the words live with the rule now

        var follow = Body(app, "private void FollowFocusMode()");
        Assert.Contains("var arrived = _focusArrivals.Look(DateTime.UtcNow, _thumbnailManager.GetActiveCharacterNames());", follow);
        Assert.Contains("name => _thumbnailManager.Attention.Has(name), arrived.Contains));", follow);
    }

    [Fact]
    public void App_HandsTheTrayTheFocusState_ToItsItemAndToEveryTip()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("FocusModeOn = () => _focusModeOn,", app);
        Assert.Contains("ToggleFocusMode = ToggleFocusMode,", app);
        Assert.Equal(3, app.Split("TrayMenu.TooltipText(").Length - 1);              // still the three places
        Assert.Equal(3, app.Split("ErrorLog.Shared.Count, DoNotDisturbOn, _focusModeOn)").Length - 1);   // and each says it
    }

    [Fact]
    public void TheFocusStrings_AreInNineLanguages_AndTheHelpNamesTheTrayItemByItsOwnWords()
    {
        NewKeys.InNineLanguages("L.Tray.FocusMode", "L.Tray.FocusOn");
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var strings = TestStrings.Load(lang);
            Assert.Contains("**" + strings["L.Tray.FocusMode"] + "**", strings["L.Help.clients.groups.focus.Body"]);   // a button named by its own label
        }
    }
}
