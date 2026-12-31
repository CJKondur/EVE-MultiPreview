using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Interop;
using EveMultiPreview.Interop;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using WpfButton = System.Windows.Controls.Button;

namespace EveMultiPreview.Tests;

/// <summary>The preview a name bar test hands the window: it records what it was asked, and draws nothing.</summary>
public sealed class FakePreview : IPreviewSurface
{
    public List<(IntPtr Source, System.Windows.Rect Dest)> Shows { get; } = new();
    public int Hides { get; private set; }
    public bool Disposed { get; private set; }
    public void Show(IntPtr source, System.Windows.Rect dest) => Shows.Add((source, dest));
    public void Hide() => Hides++;
    public void Dispose() => Disposed = true;
}

/// <summary>IDEAS #38, the compact name bar: which buttons it shows and in which order, what a click and a hover do, that it
/// never takes the focus from the game, and that the main thumbnails it replaces are held hidden (together with focus mode's
/// hold). No pixel is looked at here (ShellRenderNameBarTests does that); windows are shown off-screen only.</summary>
public class NameBarTests
{
    private static readonly IReadOnlyList<(string Name, string? Colour, IReadOnlyList<string> Members)> NoGroups =
        Array.Empty<(string, string?, IReadOnlyList<string>)>();

    private static readonly System.Windows.Rect Area = new(-10000, -10000, 1400, 900);   // where the harness puts a window: bar and area agree

    private static NameBarEntry Entry(string name, string? colour = null, string? severity = null, bool active = false) =>
        new(name, colour, severity, active);

    // ── the model ──

    [Fact]
    public void Entries_FollowTheSavedOrder_ThenAlphabetical()
    {
        var entries = NameBar.Entries(new[] { "Fixture Delta", "Fixture Bravo", "fixture alpha", "Fixture Charlie", "FIXTURE DELTA" },
            NoGroups, _ => null, "", new[] { "Fixture Charlie", "Fixture Gone", "fixture delta" });
        // The saved order first (a saved name matches in any case; one nobody runs is skipped), the rest A to Z; a client
        // of a name already listed adds nothing.
        Assert.Equal(new[] { "Fixture Charlie", "Fixture Delta", "fixture alpha", "Fixture Bravo" }, entries.Select(e => e.Name));
    }

    [Fact]
    public void Entries_CarryGroupColourAndWorstSeverity()
    {
        var groups = new (string Name, string? Colour, IReadOnlyList<string> Members)[]
        {
            ("Miners", "#ff0000", new[] { "Fixture Alpha", "fixture bravo" }),
            ("Logi", "#00ff00", new[] { "Fixture Bravo" }),
            ("Empty", null, new[] { "Fixture Charlie" }),
        };
        var severity = new Dictionary<string, string?>
        {
            ["Fixture Alpha"] = "critical", ["Fixture Bravo"] = "info", ["Fixture Charlie"] = "not-a-severity",
        };
        var entries = NameBar.Entries(new[] { "Fixture Alpha", "Fixture Bravo", "Fixture Charlie", "Fixture Delta" }, groups,
            name => severity.GetValueOrDefault(name), "", Array.Empty<string>());
        Assert.Equal(new NameBarEntry("Fixture Alpha", "#ff0000", "critical", false), entries[0]);
        Assert.Equal(new NameBarEntry("Fixture Bravo", "#ff0000", "info", false), entries[1]);         // the first group it is in, not the last
        Assert.Equal(new NameBarEntry("Fixture Charlie", null, null, false), entries[2]);               // a group without a colour, a severity nobody knows
        Assert.Equal(new NameBarEntry("Fixture Delta", null, null, false), entries[3]);                 // in no group, nothing unseen
    }

    /// <summary>Plan 38 addendum: an entry carries the event of the alert that sets its severity (the answer of
    /// AlertAttention.Top), only when it has a severity, and none when no one is asked.</summary>
    [Fact]
    public void NameBar_Entries_CarryTheEventOfTheTopAlert()
    {
        var now = new DateTime(2026, 10, 25, 12, 0, 0, DateTimeKind.Utc);
        var attention = new AlertAttention(() => now);
        attention.Raised("Fixture Alpha", "attack", "critical", false);
        attention.Raised("Fixture Alpha", "system_change", "info", false);      // newer, but less severe
        attention.Raised("Fixture Bravo", "mine_cargo_full", "warning", false);
        attention.Raised("Fixture Bravo", "mine_module_stopped", "warning", false);   // equal rank: the newest
        var running = new[] { "Fixture Alpha", "Fixture Bravo", "Fixture Charlie" };
        var entries = NameBar.Entries(running, NoGroups, name => attention.For(name)?.Severity, "", Array.Empty<string>(),
            name => attention.Top(name)?.EventKey);
        Assert.Equal(new string?[] { "attack", "mine_module_stopped", null }, entries.Select(e => e.EventKey));
        Assert.Equal(new string?[] { "critical", "warning", null }, entries.Select(e => e.Severity));

        // a character with no severity is not asked, and nobody asked means no event
        var asked = new List<string>();
        var guarded = NameBar.Entries(running, NoGroups, name => name == "Fixture Alpha" ? "info" : null, "", Array.Empty<string>(),
            name => { asked.Add(name); return "attack"; });
        Assert.Equal(new[] { "Fixture Alpha" }, asked);
        Assert.Equal(new string?[] { "attack", null, null }, guarded.Select(e => e.EventKey));
        Assert.All(NameBar.Entries(running, NoGroups, _ => "critical", "", Array.Empty<string>()), e => Assert.Null(e.EventKey));
    }

    [Fact]
    public void ActiveEntry_IsMarked()
    {
        var running = new[] { "Fixture Alpha", "Fixture Bravo" };
        var entries = NameBar.Entries(running, NoGroups, _ => null, "fixture bravo", Array.Empty<string>());
        Assert.Equal(new[] { false, true }, entries.Select(e => e.Active));
        Assert.All(NameBar.Entries(running, NoGroups, _ => null, "", Array.Empty<string>()), e => Assert.False(e.Active));
        Assert.All(NameBar.Entries(running, NoGroups, _ => null, "Fixture Zulu", Array.Empty<string>()), e => Assert.False(e.Active));
    }

    [Fact]
    public void NoRunningClients_NoEntries()
    {
        Assert.Empty(NameBar.Entries(Array.Empty<string>(), NoGroups, _ => null, "", new[] { "Fixture Alpha" }));
        Assert.Empty(NameBar.Entries(new[] { "" }, NoGroups, _ => null, "", Array.Empty<string>()));   // a client at character select has no button
    }

    // ── the key ──

    [Fact]
    public void TheKey_IsGlobalAndOffByDefault()
    {
        Assert.False(new AppSettings().NameBarMode);
        Assert.Null(typeof(Profile).GetProperty("NameBarMode"));                                // one switch for the whole app, not per profile
        NewKeys.OlderFileLoads("NameBarMode", s => s.NameBarMode, false, s => s.NameBarMode = true, true);
        Assert.Contains("\"NameBarMode\": 0,", SettingsService.Canonical(new AppSettings()));
        var card = SettingsRegistry.Settings.Single(s => s.Id == "thumbs.nameBar");
        Assert.Equal(SettingKind.Toggle, card.Kind);
        Assert.Contains("AppSettings.NameBarMode", card.Binds);
        Assert.Equal("thumbs.visibility", SettingsRegistry.PageOf("thumbs.nameBar")!.Id);
        Assert.Contains(ThumbnailsPages.Help, t => t.PageId == ThumbnailsPages.VisibilityId && t.SettingIds.Contains("thumbs.nameBar"));
    }

    [Fact]
    public void TheWords_AreInNineLanguages() => NewKeys.InNineLanguages("L.S.thumbs.nameBar", "L.S.thumbs.nameBar.Desc",
        "L.Help.thumbs.visibility.nameBar.Title", "L.Help.thumbs.visibility.nameBar.Body", "L.NameBar.Title");

    // ── the window ──

    private static List<NameBarEntry> Three() => new()
    {
        Entry("Fixture Alpha", "#4fc3f7", "critical", active: true), Entry("Fixture Bravo"), Entry("Fixture_Charlie", null, "info"),
    };

    [Fact]
    public void Click_SwitchesByName_AndNothingElse() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var switched = new List<string>();
        var preview = new FakePreview();
        var bar = h.Show(new NameBarWindow(() => Three(), switched.Add, _ => (IntPtr)1, preview, Area));

        bar.ButtonOf("Fixture Bravo")!.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(new[] { "Fixture Bravo" }, switched);                                       // one name per click
        bar.Click("Fixture_Charlie");
        Assert.Equal(new[] { "Fixture Bravo", "Fixture_Charlie" }, switched);
        Assert.Empty(preview.Shows);

        // The window's own code reaches user32 for the z-order alone; the style bits come from NoFocusStyle, and it never
        // activates, focuses or foregrounds anything.
        var code = SourceText.Code("Views", "NameBarWindow.cs");
        Assert.Equal(new[] { "SetWindowPos" }, Regex.Matches(code, @"User32\.([A-Za-z]+)\(").Select(m => m.Groups[1].Value).Distinct().ToArray());
        foreach (var banned in new[] { ".Activate(", ".Focus(", "Keyboard.Focus", "SetForegroundWindow", "SetFocus", "SendInput", "PostMessage", "DragMove", "Topmost =" })
            Assert.DoesNotContain(banned, code);
        Assert.DoesNotContain("Save(", code);                                                    // no saved place: it is not dragged and it is not remembered
        Assert.Contains("switchTo", code);
    });

    [Fact]
    public void Hover_ShowsThePreviewAfterTheDelay_AndHidesOnLeave() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var preview = new FakePreview();
        var sources = new Dictionary<string, IntPtr> { ["Fixture Alpha"] = (IntPtr)101, ["Fixture Bravo"] = (IntPtr)102 };
        var bar = h.Show(new NameBarWindow(() => Three(), _ => { }, name => sources.GetValueOrDefault(name), preview, Area));
        Assert.Equal(TimeSpan.FromMilliseconds(150), NameBarWindow.HoverDelay);
        Assert.False(bar.HoverTimer.IsEnabled);

        bar.HoverOn("Fixture Alpha");
        Assert.True(bar.HoverTimer.IsEnabled);                                                   // waiting: the timer is what the delay is
        Assert.Equal(NameBarWindow.HoverDelay, bar.HoverTimer.Interval);
        Assert.Empty(preview.Shows);                                                             // nothing before the delay
        bar.HoverElapsed();                                                                      // what the timer's tick does
        var (source, dest) = Assert.Single(preview.Shows);
        Assert.Equal((IntPtr)101, source);
        Assert.False(bar.HoverTimer.IsEnabled);
        Assert.True(bar.PreviewShowing);
        Assert.Equal((NameBarWindow.PreviewWidth, NameBarWindow.PreviewHeight), (dest.Width, dest.Height));
        Assert.True(dest.Top >= bar.Top + bar.ActualHeight - 0.5, "the preview is below the bar");
        Assert.True(dest.Left >= Area.Left - 0.5 && dest.Right <= Area.Right + 0.5, "the preview is inside the work area");

        bar.HoverOff();
        Assert.Equal(1, preview.Hides);
        Assert.False(bar.PreviewShowing);
        bar.HoverOff();
        Assert.Equal(1, preview.Hides);                                                          // nothing to take away twice

        // Leaving before the delay: nothing is ever shown, even if the tick comes late.
        bar.HoverOn("Fixture Bravo");
        bar.HoverOff();
        bar.HoverElapsed();
        Assert.Single(preview.Shows);
        Assert.False(bar.HoverTimer.IsEnabled);

        // A client with no window (0) shows nothing; moving to another button takes the first picture away.
        bar.HoverOn("Fixture_Charlie");
        bar.HoverElapsed();
        Assert.Single(preview.Shows);
        bar.HoverOn("Fixture Alpha");
        bar.HoverElapsed();
        Assert.Equal(2, preview.Shows.Count);
        bar.HoverOn("Fixture Bravo");
        Assert.Equal(2, preview.Hides);                                                          // Alpha's picture went when the pointer moved on
    });

    [Fact]
    public void ARealMouseEnterAndLeave_AreWhatStartAndEndTheHover() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var bar = h.Show(new NameBarWindow(() => Three(), _ => { }, _ => (IntPtr)7, new FakePreview(), Area));
        var button = bar.ButtonOf("Fixture Bravo")!;
        button.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = System.Windows.UIElement.MouseEnterEvent });
        Assert.True(bar.HoverTimer.IsEnabled);
        button.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = System.Windows.UIElement.MouseLeaveEvent });
        Assert.False(bar.HoverTimer.IsEnabled);
    });

    [Fact]
    public void Streamer_NamesAreMasked() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var switched = new List<string>();
        try
        {
            StreamerMask.Reset();
            StreamerMask.Follow(() => true);
            var bar = h.Show(new NameBarWindow(() => Three(), switched.Add, _ => IntPtr.Zero, new FakePreview(), Area));
            Assert.Equal(3, bar.Texts.Count);
            Assert.All(bar.Texts, text => Assert.DoesNotContain("Fixture", text));               // what is shown
            Assert.Equal(StreamerMask.Name(StreamerKind.Character, "Fixture Alpha"), bar.Texts[0]);
            Assert.All(bar.Buttons, b => Assert.DoesNotContain("Fixture", System.Windows.Automation.AutomationProperties.GetName(b)));   // and what a screen reader says
            bar.Click("Fixture Alpha");
            Assert.Equal(new[] { "Fixture Alpha" }, switched);                                  // a click still names the real client

            StreamerMask.Follow(() => false);                                                   // the flip: the next Refresh draws the real names
            bar.Refresh();
            Assert.Equal(new[] { "Fixture Alpha", "Fixture Bravo", "Fixture_Charlie" }, bar.Texts);
        }
        finally { StreamerMask.Reset(); }
    });

    [Fact]
    public void ANameIsShownAsItIs_AnUnderscoreIsNeverAnAccessKey() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var bar = h.Show(new NameBarWindow(() => Three(), _ => { }, _ => IntPtr.Zero, new FakePreview(), Area));
        var button = bar.ButtonOf("Fixture_Charlie")!;
        Assert.Contains("Fixture_Charlie", bar.Texts);
        Assert.DoesNotContain(SurfaceHarness.Descendants(button), d => d is System.Windows.Controls.AccessText);
        Assert.Contains(SurfaceHarness.Texts(button), t => t.Text == "Fixture_Charlie");
        Assert.Equal("Fixture_Charlie", System.Windows.Automation.AutomationProperties.GetName(button));
    });

    [Fact]
    public void Refresh_RebuildsOnlyWhatChanged_AndTakesTheHoverOffAGoneClient() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var list = Three();
        var preview = new FakePreview();
        var bar = h.Show(new NameBarWindow(() => list, _ => { }, _ => (IntPtr)9, preview, Area));
        var before = bar.ButtonOf("Fixture Bravo")!;
        bar.Refresh();
        Assert.Same(before, bar.ButtonOf("Fixture Bravo"));                                      // nothing changed: nothing rebuilt under the pointer

        bar.HoverOn("Fixture Bravo");
        bar.HoverElapsed();
        Assert.True(bar.PreviewShowing);
        list.RemoveAt(1);                                                                        // its client closed
        bar.Refresh();
        Assert.Null(bar.ButtonOf("Fixture Bravo"));
        Assert.False(bar.PreviewShowing);
        Assert.Equal(1, preview.Hides);

        list.Clear();
        bar.Refresh();
        Assert.Empty(bar.Buttons);                                                               // no client: no buttons
    });

    [Fact]
    public void Refresh_ASeverityOrActiveChange_RepaintsInPlace_AndKeepsTheHover() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var list = Three();
        var preview = new FakePreview();
        var bar = h.Show(new NameBarWindow(() => list, _ => { }, _ => (IntPtr)9, preview, Area));
        var alpha = bar.ButtonOf("Fixture Alpha")!;
        var bravo = bar.ButtonOf("Fixture Bravo")!;
        var charlie = bar.ButtonOf("Fixture_Charlie")!;
        Assert.Equal(1, bravo.BorderThickness.Left);                                             // no alert: the thin border
        bar.HoverOn("Fixture Bravo");
        bar.HoverElapsed();
        Assert.True(bar.PreviewShowing);

        list[1] = Entry("Fixture Bravo", null, "warning");                                       // an alert came in on the hovered client
        list[0] = Entry("Fixture Alpha", "#4fc3f7", null, active: false);                        // the front client moved away from Alpha...
        list[2] = Entry("Fixture_Charlie", null, "info", active: true);                          // ...to Charlie
        bar.Refresh();

        Assert.Same(alpha, bar.ButtonOf("Fixture Alpha"));                                       // the same buttons: focus and hover are not lost
        Assert.Same(bravo, bar.ButtonOf("Fixture Bravo"));
        Assert.Same(charlie, bar.ButtonOf("Fixture_Charlie"));
        Assert.Equal(new[] { alpha, bravo, charlie }, bar.Buttons);
        Assert.Equal(2, bravo.BorderThickness.Left);                                             // but they were repainted
        Assert.Equal(1, alpha.BorderThickness.Left);                                             // Alpha's alert was seen
        Assert.True(bar.PreviewShowing);                                                         // the pointer is still on Bravo, its picture stays
        Assert.Equal(0, preview.Hides);
        Assert.Equal(System.Windows.FontWeights.SemiBold, SurfaceHarness.Texts(charlie).First().FontWeight);   // the new front client is bold...
        Assert.NotEqual(System.Windows.FontWeights.SemiBold, SurfaceHarness.Texts(alpha).First().FontWeight);  // ...and the old one is not
        bar.HoverOff();
        Assert.Equal(1, preview.Hides);                                                          // the hover is still the bar's to end

        list[0] = Entry("Fixture Alpha", "#ff0000", null);                                       // a group colour changed: the stripe is structure, so this one is rebuilt
        bar.Refresh();
        Assert.NotSame(alpha, bar.ButtonOf("Fixture Alpha"));
    });

    [Fact]
    public void TheBar_NeverTakesTheFocus_AndIsReRaisedWithoutActivating() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var preview = new FakePreview();
        var window = new NameBarWindow(() => Three(), _ => { }, _ => IntPtr.Zero, preview, Area);       // the real z-order call: the style it has once shown
        Assert.False(window.ShowActivated);
        Assert.False(window.ShowInTaskbar);
        Assert.False(window.RaiseTimer.IsEnabled);                                               // not before it shows
        Assert.Equal(TimeSpan.FromMilliseconds(250), window.RaiseTimer.Interval);
        var bar = h.Show(window);
        Assert.False(bar.IsActive);
        Assert.False(bar.Topmost);                                                               // never both WPF Topmost and SetWindowPos: the band comes from SetWindowPos alone
        int ex = User32.GetWindowLong(new WindowInteropHelper(bar).Handle, User32.GWL_EXSTYLE);
        Assert.NotEqual(0, ex & User32.WS_EX_NOACTIVATE);
        Assert.NotEqual(0, ex & User32.WS_EX_TOOLWINDOW);
        Assert.NotEqual(0, ex & User32.WS_EX_TOPMOST);                                           // the band is SetWindowPos's: Loaded raised it, and that set the bit
        Assert.True(bar.RaiseTimer.IsEnabled);

        bar.HoverOn("Fixture Alpha");
        bar.Close();
        Assert.False(bar.RaiseTimer.IsEnabled);                                                  // stops when it closes
        Assert.False(bar.HoverTimer.IsEnabled);
        Assert.True(preview.Disposed);                                                           // and its preview goes with it
    });

    [Fact]
    public void TheReRaise_AsksForTheTopmostBand_NeverMovesSizesOrActivates() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var calls = new List<(IntPtr After, uint Flags)>();
        var bar = h.Show(new NameBarWindow(() => Three(), _ => { }, _ => IntPtr.Zero, new FakePreview(), Area,
            (hwnd, after, flags) => { calls.Add((after, flags)); return true; }));
        Assert.NotEmpty(calls);                                                                  // Loaded raised it once
        calls.Clear();
        bar.ReRaise();                                                                           // what a tick does
        var call = Assert.Single(calls);
        Assert.Equal(User32.HWND_TOPMOST, call.After);
        Assert.Equal(User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE, call.Flags);
    });

    [Fact]
    public void ThePreviewWindow_IsOpaque_NeverTopmostByWpf_AndLetsGoOfItsPictureOnHide() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var window = new NameBarPreview();
        Assert.False(window.AllowsTransparency);                                                 // a DWM source on a layered window can go black
        Assert.False(window.ShowActivated);
        var preview = h.Show(window);
        Assert.False(preview.Topmost);

        IPreviewSurface surface = preview;
        surface.Show(IntPtr.Zero, new System.Windows.Rect(-10000, -10000, 200, 120));            // a source DWM can't register: an empty frame, no handle kept
        Assert.False(preview.HasPicture);
        int ex = User32.GetWindowLong(new WindowInteropHelper(preview).Handle, User32.GWL_EXSTYLE);
        Assert.NotEqual(0, ex & User32.WS_EX_NOACTIVATE);
        Assert.NotEqual(0, ex & User32.WS_EX_TOOLWINDOW);
        Assert.NotEqual(0, ex & User32.WS_EX_TOPMOST);                                           // SetWindowPos in Show raised it, and that set the bit
        surface.Hide();
        Assert.False(preview.IsVisible);
        surface.Dispose();
        surface.Dispose();                                                                       // closing twice is nothing

        var calls = new List<(IntPtr After, uint Flags)>();
        var other = h.Show(new NameBarPreview((hwnd, after, flags) => { calls.Add((after, flags)); return true; }));
        calls.Clear();
        other.ReRaise();
        var call = Assert.Single(calls);
        Assert.Equal(User32.HWND_TOPMOST, call.After);
        Assert.Equal(User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE, call.Flags);

        var code = SourceText.Code("Views", "NameBarPreview.cs");
        Assert.Contains("DwmApi.RegisterThumbnail(", code);
        Assert.True(Regex.Matches(code, @"DwmApi\.UnregisterThumbnail\(").Count == 1, "one place lets the picture go, and Hide, Dispose and Closed all reach it");
        Assert.DoesNotContain("Topmost =", code);
    });

    // ── the thumbnails it replaces ──

    private static ConcurrentDictionary<IntPtr, ThumbnailWindow> Thumbnails(ThumbnailManager manager) =>
        (ConcurrentDictionary<IntPtr, ThumbnailWindow>)typeof(ThumbnailManager)
            .GetField("_thumbnails", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(manager)!;

    private static IReadOnlySet<string> Set(params string[] names) => new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void ThumbnailManager_HoldsBoth() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var alpha = new ThumbnailWindow();
        using var bravo = new ThumbnailWindow();
        try
        {
            alpha.Initialize(IntPtr.Zero, "Fixture Alpha", 200, 120, -20000, -20000);
            bravo.Initialize(IntPtr.Zero, "Fixture Bravo", 200, 120, -20000, -20000);
            var thumbnails = Thumbnails(manager);
            thumbnails[(IntPtr)1001] = alpha;
            thumbnails[(IntPtr)1002] = bravo;

            manager.SetNameBarHold(true);                                                        // the bar holds every main thumbnail
            Assert.True(alpha.HeldHidden);
            Assert.True(bravo.HeldHidden);
            manager.HoldForFocus(FocusMode.Nobody);                                              // focus mode looking (and holding nobody) lets nothing go
            Assert.True(alpha.HeldHidden);
            Assert.True(bravo.HeldHidden);

            manager.HoldForFocus(Set("Fixture Alpha"));                                          // focus mode holds Alpha as well
            manager.SetNameBarHold(false);                                                       // the bar lets go: Alpha is still focus mode's, Bravo is free
            Assert.True(alpha.HeldHidden);
            Assert.False(bravo.HeldHidden);
            Assert.True(bravo.Visible);                                                          // let go and nothing else hides it: it shows

            manager.SetNameBarHold(true);
            manager.HoldForFocus(FocusMode.Nobody);
            Assert.True(alpha.HeldHidden);                                                       // focus mode let go of Alpha; the bar still has it
            manager.SetNameBarHold(false);
            Assert.False(alpha.HeldHidden);
            manager.SetNameBarHold(false);                                                       // again: nothing to do
            Assert.False(bravo.HeldHidden);
        }
        finally { alpha.Cleanup(); bravo.Cleanup(); t.Service.Dispose(); }
    });

    /// <summary>#139: "Hide while only one client is running" uses the same hold.</summary>
    [Fact]
    public void ThumbnailManager_HoldsTheOnlyClient_AndASecondOneLetsBothShow() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var alpha = new ThumbnailWindow();
        using var second = new ThumbnailWindow();
        try
        {
            alpha.Initialize(IntPtr.Zero, "Fixture Alpha", 200, 120, -20000, -20000);
            second.Initialize(IntPtr.Zero, "", 200, 120, -20000, -20000);                        // still at character select: it counts
            var thumbnails = Thumbnails(manager);
            thumbnails[(IntPtr)1001] = alpha;
            alpha.ShowWithOverlay();

            manager.FollowLoneClient();                                                          // off by default
            Assert.True(alpha.Visible);

            t.Service.Settings.HideThumbnailsWithOneClient = true;
            manager.FollowLoneClient();
            Assert.False(alpha.Visible);
            alpha.ShowWithOverlay();                                                             // no other path shows it
            manager.HoldForFocus(FocusMode.Nobody);
            Assert.False(alpha.Visible);

            thumbnails[(IntPtr)1002] = second;
            second.ShowWithOverlay();
            manager.FollowLoneClient();
            Assert.True(alpha.Visible);
            Assert.True(second.Visible);

            thumbnails.TryRemove((IntPtr)1002, out _);                                           // the second client closes
            manager.FollowLoneClient();
            Assert.False(alpha.Visible);

            manager.HoldForFocus(Set("Fixture Alpha"));                                          // focus mode holds it as well
            t.Service.Settings.HideThumbnailsWithOneClient = false;
            manager.FollowLoneClient();
            Assert.False(alpha.Visible);
            manager.HoldForFocus(FocusMode.Nobody);
            Assert.True(alpha.Visible);
        }
        finally { alpha.Cleanup(); second.Cleanup(); t.Service.Dispose(); }
    });

    [Fact]
    public void TheLoneClientHold_IsFollowedByBothApps()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Equal(2, Regex.Matches(app, @"_thumbnailManager\?\.FollowLoneClient\(\);").Count);   // the half-second look, and settings applying
        var linux = SourceText.Code("Linux/Program.cs");
        Assert.Contains("bool loneClient = S.HideThumbnailsWithOneClient && _thumbs.Count == 1;", linux);
        Assert.Contains("&& !lostFocus && !loneClient", linux);
    }

    [Fact]
    public void ThumbnailManager_AClientAtCharacterSelect_IsNotHeld_UntilItHasAName() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var alpha = new ThumbnailWindow();
        using var select = new ThumbnailWindow();
        try
        {
            alpha.Initialize(IntPtr.Zero, "Fixture Alpha", 200, 120, -20000, -20000);
            select.Initialize(IntPtr.Zero, "", 200, 120, -20000, -20000);                        // at character select: no name, so no button
            var thumbnails = Thumbnails(manager);
            thumbnails[(IntPtr)1001] = alpha;
            thumbnails[(IntPtr)1002] = select;
            select.ShowWithOverlay();

            manager.SetNameBarHold(true);
            Assert.True(alpha.HeldHidden);
            Assert.False(select.HeldHidden);                                                     // nothing else reaches this client: its thumbnail stays
            Assert.True(select.Visible);

            select.UpdateCharacterName("Fixture Echo");                                          // it logs in: now it has a button
            manager.HoldForFocus(FocusMode.Nobody);                                              // what the title change asks for
            Assert.True(select.HeldHidden);
            Assert.False(select.Visible);

            select.UpdateCharacterName("");                                                      // and logs out again: the thumbnail comes back
            manager.HoldForFocus(FocusMode.Nobody);
            Assert.False(select.HeldHidden);
            Assert.True(select.Visible);
            select.UpdateCharacterName("EVE");                                                   // the game's own title with no character
            manager.HoldForFocus(FocusMode.Nobody);
            Assert.False(select.HeldHidden);
        }
        finally { alpha.Cleanup(); select.Cleanup(); t.Service.Dispose(); }
    });

    [Fact]
    public void ThumbnailManager_HoldsBoth_ByTheSourceToo()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        string Body(string signature)
        {
            int at = manager.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, signature);
            return manager[at..manager.IndexOf("\n    }", at, StringComparison.Ordinal)];
        }
        var hold = Body("public void HoldForFocus(IReadOnlySet<string> held)");
        Assert.Contains("bool hold = (_nameBarHold && ThumbnailMenu.HasCharacter(thumb.CharacterName)) || (!string.IsNullOrEmpty(thumb.CharacterName) && held.Contains(thumb.CharacterName));", hold);
        Assert.Contains("thumb.SetHeldHidden(hold);", hold);
        var shows = manager[manager.IndexOf("private bool ShowsWhenLetGo(IntPtr hwnd, ThumbnailWindow thumb) =>", StringComparison.Ordinal)..];
        shows = shows[..shows.IndexOf(';')];
        Assert.Contains("!(_nameBarHold && ThumbnailMenu.HasCharacter(thumb.CharacterName))", shows);   // ShowsWhenLetGo asks both; a nameless client has no button, so it is not the bar's
        Assert.Contains("!_primaryHiddenByFocus", shows);
        var set = Body("public void SetNameBarHold(bool hold)");
        Assert.Contains("HoldForFocus(_focusHeld);", set);                                       // the one hold, not a second pass over the thumbnails
        Assert.DoesNotContain("_secondaryThumbnails", set);                                      // crops, second thumbnails and stats are not touched
        Assert.DoesNotContain("FocusHeldChanged", set);
        // A thumbnail made while the bar is on is held when it is made, right after it is shown.
        Assert.True(manager.IndexOf("thumbWindow.Show();", StringComparison.Ordinal) < manager.IndexOf("if (_nameBarHold && ThumbnailMenu.HasCharacter(window.CharacterName)) thumbWindow.SetHeldHidden(true);", StringComparison.Ordinal));
        // And a client that gets its name later (it logs in) is held then: the title change asks for the hold again.
        int title = manager.IndexOf("private void OnWindowTitleChanged(EveWindow window, string oldTitle)", StringComparison.Ordinal);
        var changed = manager[title..manager.IndexOf("\n    }", title, StringComparison.Ordinal)];
        Assert.Contains("if (_nameBarHold) HoldForFocus(_focusHeld);", changed);
    }

    // ── the app's side ──

    [Fact]
    public void App_FollowsTheSwitch_OnItsHalfSecondTimer_AndWhenSettingsApply()
    {
        var app = SourceText.Code("App.xaml.cs");
        int timer = app.IndexOf("hotkeyToggleTimer.Tick += (_, _) =>", StringComparison.Ordinal);
        Assert.Contains("FollowNameBar();", app[timer..app.IndexOf("hotkeyToggleTimer.Start();", timer, StringComparison.Ordinal)]);
        int applied = app.IndexOf("Action applyLiveSettings = () =>", StringComparison.Ordinal);
        Assert.Contains("FollowNameBar();", app[applied..app.IndexOf("Window? opened = null;", applied, StringComparison.Ordinal)]);

        int start = app.IndexOf("private void FollowNameBar()", StringComparison.Ordinal);
        var follow = app[start..app.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
        Assert.Contains("_settings.Settings.NameBarMode", follow);                               // the live reader of the key
        Assert.Contains("name => SwitchToCharacter(name)", follow);                              // a click is the switch every other way in uses
        Assert.Contains("thumbnails.GetHwndForCharacter(name)", follow);
        Assert.Contains("thumbnails.SetNameBarHold(true);", follow);
        Assert.Contains("SetNameBarHold(false);", follow);
        Assert.Contains("open?.Close();", follow);
        int failed = follow.IndexOf("catch (Exception ex)", StringComparison.Ordinal);
        Assert.Contains("SetNameBarHold(false);", follow[failed..]);                             // a bar that could not be made gives the thumbnails back
        Assert.Contains("_nameBarFailed = true;", follow[failed..]);                             // and is not retried twice a second
        Assert.Contains("bar?.Close();", follow[failed..]);                                      // a bar that was made closes with the failure...
        Assert.Contains("preview?.Dispose();", follow[failed..]);                                // ...and so does a preview the bar's constructor never took
        Assert.True(follow.IndexOf("preview = new Views.NameBarPreview();", StringComparison.Ordinal) < follow.IndexOf("bar = new Views.NameBarWindow(", StringComparison.Ordinal));
        Assert.True(follow.IndexOf("Views.NameBarWindow? bar = null;", StringComparison.Ordinal) < follow.IndexOf("\n        try\n", StringComparison.Ordinal));   // both kept outside the try
        Assert.DoesNotContain("_streamerMaskDrawn", follow);                                     // the bar re-masks itself on Refresh; the history window's flag is not the bar's

        var entries = app[app.IndexOf("private IReadOnlyList<NameBarEntry> NameBarEntries()", StringComparison.Ordinal)..];
        entries = entries[..entries.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.Contains("thumbnails.SnapshotCharacters()", entries);
        Assert.Contains("s.QuickSwitchCardOrder", entries);
        Assert.Contains("thumbnails.Attention.For(name)?.Severity", entries);
        Assert.Contains("_nameBar?.Close();", app[app.IndexOf("protected override void OnExit", StringComparison.Ordinal)..]);
        Assert.Contains("_nameBar?.Refresh();", app);                                            // streamer mode flips redraw the names
    }
}
