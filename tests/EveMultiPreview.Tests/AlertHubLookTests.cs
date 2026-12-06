using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.Views;
using Color = System.Windows.Media.Color;
using Orientation = System.Windows.Controls.Orientation;

namespace EveMultiPreview.Tests;

/// <summary>Plan 4 Task 4: the alert hub's bell and badge, the toasts and the direction picker in the F2 look. The hub and
/// the toasts are built here but never shown.</summary>
public class AlertHubLookTests
{
    [Theory]
    [InlineData(false, false, AlertHubVisuals.Glyphs.Bell)]
    [InlineData(false, true, AlertHubVisuals.Glyphs.Pause)]
    [InlineData(true, true, AlertHubVisuals.Glyphs.Close)]
    [InlineData(true, false, AlertHubVisuals.Glyphs.Close)]
    public void HubIcon_FollowsOneRule(bool pickerOpen, bool paused, string glyph) =>
        Assert.Equal(glyph, AlertHubVisuals.HubGlyph(pickerOpen, paused));

    [Theory]
    [InlineData(1, "1")]
    [InlineData(9, "9")]
    [InlineData(10, "9+")]
    public void Badge_CountsToNinePlus(int count, string text) => Assert.Equal(text, AlertHubVisuals.BadgeText(count));

    /// <summary>The old hub showed 🚨 from startup until the first click, and lost the pause sign after a click while paused.</summary>
    [Fact]
    public void Hub_StartsWithTheBell_AndKeepsThePauseSign() => Sta.Run(() =>
    {
        var hub = new AlertHub(new AppSettings());
        try
        {
            Assert.Equal(AlertHubVisuals.Glyphs.Bell, hub.Parts.Icon.Text);
            hub.SetSuspended(true);
            Assert.Equal(AlertHubVisuals.Glyphs.Pause, hub.Parts.Icon.Text);
            hub.SetSuspended(false);
            Assert.Equal(AlertHubVisuals.Glyphs.Bell, hub.Parts.Icon.Text);
            Assert.Equal(Visibility.Collapsed, hub.Parts.Badge.Visibility);
            Assert.Equal((AlertHubVisuals.HubWindowSize, AlertHubVisuals.HubWindowSize), (hub.Parts.Root.Width, hub.Parts.Root.Height));
        }
        finally { hub.Dispose(); }
    });

    [Fact]
    public void ToastText_NamesTheCharacterEventAndSystem() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        Assert.Equal(("Logi · Under attack", "Jita · click to switch"), AlertHubVisuals.ToastText("Logi", "attack", "Jita"));
        Assert.Equal(("Logi · Under attack", "Click to switch"), AlertHubVisuals.ToastText("Logi", "attack", null));
        using var de = new SurfaceHarness(SurfaceHarness.Catalog("de"));
        var strings = TestStrings.Load("de");
        Assert.Equal(("Logi · " + strings["L.AlertEvt.attack"], string.Format(strings["L.Hub.SystemClickFmt"], "Jita")),
            AlertHubVisuals.ToastText("Logi", "attack", "Jita"));
    });

    /// <summary>The bar uses the player's severity colour (Alerts › Look &amp; severity), not the reference's sample colours.</summary>
    [Fact]
    public void Toast_BarHasTheSeverityColour_AndTheToastNeverGrows() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var severity = Color.FromRgb(0x12, 0x34, 0x56);
        var toast = h.Lay(AlertHubVisuals.BuildToast("A very long character name that will not fit", "mine_asteroid_depleted", severity, "Some-Long-System-Name"));
        Assert.Equal((AlertHubVisuals.ToastWidth, AlertHubVisuals.ToastHeight), (toast.ActualWidth, toast.ActualHeight));
        var bar = SurfaceHarness.Descendants(toast).OfType<Border>().First(b => b.Width == 4);
        Assert.Equal(severity, ((SolidColorBrush)bar.Background).Color);
        Assert.Empty(SurfaceHarness.CutOff(toast));          // the two lines trim with "…" instead
        Assert.Empty(SurfaceHarness.RawKeys(toast));
    });

    private static IEnumerable<TextBlock> HeldMarks(DependencyObject toast) =>
        SurfaceHarness.Descendants(toast).OfType<TextBlock>().Where(t => t.Name == AlertHubVisuals.SoundHeldMarkName);

    /// <summary>P81: a toast of an alert whose sound was held carries the crossed bell the tray's tip uses, at its right
    /// edge and fully inside it; the toast keeps its size, the names still trim, and the bell is named for a screen
    /// reader. A toast of an alert whose sound played has none.</summary>
    [Fact]
    public void Toast_OfAHeldSound_ShowsTheCrossedBellAtTheRight_AndTheNamesStillTrim() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var severity = Color.FromRgb(0x12, 0x34, 0x56);
        Assert.Empty(HeldMarks(h.Lay(AlertHubVisuals.BuildToast("Logi", "attack", severity, "Jita"))));
        Assert.Empty(HeldMarks(h.Lay(AlertHubVisuals.BuildToast("Logi", "attack", severity, "Jita", soundHeld: false))));

        var toast = h.Lay(AlertHubVisuals.BuildToast("A very long character name that will not fit", "mine_asteroid_depleted", severity,
            "Some-Long-System-Name", soundHeld: true));
        Assert.Equal((AlertHubVisuals.ToastWidth, AlertHubVisuals.ToastHeight), (toast.ActualWidth, toast.ActualHeight));
        var mark = Assert.Single(HeldMarks(toast));
        Assert.Equal(TrayMenu.DoNotDisturbMark, mark.Text);
        var held = TestStrings.English()["L.Hist.SoundHeld"];
        Assert.Equal(held, mark.ToolTip);
        Assert.Equal(held, System.Windows.Automation.AutomationProperties.GetName(mark));

        // At the right edge, inside the toast's padding, and the first line ends before it instead of under it.
        double markLeft = mark.TranslatePoint(new System.Windows.Point(0, 0), toast).X;
        Assert.True(markLeft + mark.ActualWidth <= toast.ActualWidth - toast.Padding.Right + 0.5, "the bell runs past the toast");
        var first = SurfaceHarness.Texts(toast).First(t => t.FontSize == 13);
        Assert.True(first.TranslatePoint(new System.Windows.Point(first.ActualWidth, 0), toast).X <= markLeft + 0.5, "the name runs under the bell");
        Assert.Equal(TextTrimming.CharacterEllipsis, first.TextTrimming);
        Assert.Empty(SurfaceHarness.CutOff(toast));
        Assert.Empty(SurfaceHarness.RawKeys(toast));
    });

    /// <summary>P81: the toast window made for an alert takes the flag through its constructor to the bell.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheToastWindow_ShowsTheBell_ExactlyWhenTheSoundWasHeld(bool held) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var toast = new AlertToast("Fixture Alpha", "attack", Color.FromRgb(0xFF, 0x55, 0x55), 6, "Jita", topmost: false, soundHeld: held);
        try { Assert.Equal(held ? 1 : 0, HeldMarks((DependencyObject)toast.Window.Content).Count()); }
        finally { toast.Dispose(); }
    });

    [Fact]
    public void Picker_ShowsTheCurrentDirectionInAccent() => Sta.Run(() =>
    {
        var current = AlertHubVisuals.BuildPickerButton(AlertHubVisuals.Glyphs.Up, current: true);
        var other = AlertHubVisuals.BuildPickerButton(AlertHubVisuals.Glyphs.Down, current: false);
        TestStyles.Apply(new StackPanel { Children = { current, other } });   // the picker's window gives it the look
        Assert.Equal(FluentPalette.Color("Fx.Accent"), ((SolidColorBrush)current.Background).Color);
        Assert.Equal(FluentPalette.Color("Fx.Flyout"), ((SolidColorBrush)other.Background).Color);
    });

    /// <summary>The project memory's z-order rule: a window's topmost state is managed one way only. The hub and toasts
    /// use WPF Topmost (the focus-aware timer); nothing here may call SetWindowPos or name a topmost style.</summary>
    [Fact]
    public void Hub_ManagesTopmostOneWayOnly()
    {
        foreach (var file in new[] { "AlertHub.cs", "AlertHubVisuals.cs" })
        {
            var text = File.ReadAllText(RepoPaths.File("Views", file));
            foreach (var banned in new[] { "SetWindowPos", "BringWindowToTop", "SetWindowLongPtr", "HWND_TOPMOST", "WS_EX_TOPMOST" })
                Assert.DoesNotContain(banned, text);
        }
        Assert.DoesNotContain("SetWindowLong", File.ReadAllText(RepoPaths.File("Views", "AlertHubVisuals.cs")));
        var hub = File.ReadAllText(RepoPaths.File("Views", "AlertHub.cs"));
        // SetWindowLong is in the hub's file once, and not for the z-order: the toast's no-activate style (a click on a
        // toast must not take the foreground from EVE). It adds two bits to the style it read and names no other.
        // SnoozeSurfacesTests reads the style of a real toast back: no-activate, and topmost as WPF set it.
        var styles = System.Text.RegularExpressions.Regex.Matches(hub, @"SetWindowLong[^;]*;");
        Assert.Single(styles);
        Assert.EndsWith("ex | Interop.User32.WS_EX_NOACTIVATE | Interop.User32.WS_EX_TOOLWINDOW);", styles[0].Value);
        // Every statement that writes Topmost (object-initialiser "Topmost = true," at construction is not one) sits in the timer's method.
        int start = hub.IndexOf("void UpdateFocusAwareZOrder", StringComparison.Ordinal);
        Assert.True(start > 0);
        int end = hub.IndexOf("\n    }", start, StringComparison.Ordinal);
        var writes = System.Text.RegularExpressions.Regex.Matches(hub, @"\.Topmost\s*=[^=]");
        Assert.NotEmpty(writes);
        foreach (System.Text.RegularExpressions.Match m in writes)
            Assert.True(m.Index > start && m.Index < end, $"Topmost written outside UpdateFocusAwareZOrder at {m.Index}");
    }

    // ── IDEAS P80 (7): the hub's own window and its picker do not take the foreground either ──

    private static int ExStyle(Window window) =>
        EveMultiPreview.Interop.User32.GetWindowLong(new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle(),
            EveMultiPreview.Interop.User32.GWL_EXSTYLE);

    /// <summary>The style a toast has: two bits added to what the window has, the topmost bit and every other left as
    /// WPF set them.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(EveMultiPreview.Interop.User32.WS_EX_TOPMOST)]
    [InlineData(0x00000100)]                                  // WS_EX_WINDOWEDGE: nothing else is touched
    public void NoActivate_AddsTwoBits_AndNoOther(int before)
    {
        const int both = EveMultiPreview.Interop.User32.WS_EX_NOACTIVATE | EveMultiPreview.Interop.User32.WS_EX_TOOLWINDOW;
        Assert.Equal(before | both, NoActivate.With(before));
        Assert.Equal(before & ~both, NoActivate.With(before) & ~both);
        Assert.Equal(NoActivate.With(before), NoActivate.With(NoActivate.With(before)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANoActivateWindow_HasTheToastsStyle_FromItsFirstHandle(bool topmost) => Sta.Run(() =>
    {
        var window = new Window { ShowActivated = false, Topmost = topmost, Width = 50, Height = 50 };   // a handle, never shown
        try
        {
            NoActivate.Apply(window);
            int style = ExStyle(window);
            Assert.Equal(EveMultiPreview.Interop.User32.WS_EX_NOACTIVATE, style & EveMultiPreview.Interop.User32.WS_EX_NOACTIVATE);
            Assert.Equal(EveMultiPreview.Interop.User32.WS_EX_TOOLWINDOW, style & EveMultiPreview.Interop.User32.WS_EX_TOOLWINDOW);
            Assert.Equal(topmost, (style & EveMultiPreview.Interop.User32.WS_EX_TOPMOST) != 0);        // WPF's Topmost, untouched
            Assert.False(window.IsVisible);
        }
        finally { window.Close(); }
    });

    /// <summary>A click on the bell must leave EVE the foreground window. The hub is built and never shown; its window
    /// gets a handle, and that handle has the style. (The picker is made at a right-click: its wiring is read below.)</summary>
    [Fact]
    public void TheHubsWindow_IsANoActivateWindow() => Sta.Run(() =>
    {
        var hub = new AlertHub(new AppSettings());
        try
        {
            var window = (Window)typeof(AlertHub).GetField("_hubWindow", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(hub)!;
            int style = ExStyle(window);
            Assert.Equal(EveMultiPreview.Interop.User32.WS_EX_NOACTIVATE, style & EveMultiPreview.Interop.User32.WS_EX_NOACTIVATE);
            Assert.Equal(EveMultiPreview.Interop.User32.WS_EX_TOOLWINDOW, style & EveMultiPreview.Interop.User32.WS_EX_TOOLWINDOW);
            Assert.Equal(EveMultiPreview.Interop.User32.WS_EX_TOPMOST, style & EveMultiPreview.Interop.User32.WS_EX_TOPMOST);   // Topmost = true, as WPF set it
            Assert.False(window.ShowActivated);
            Assert.False(window.IsVisible);
        }
        finally { hub.Dispose(); }
    });

    /// <summary>The lines no test can run, because the picker is made at a right-click and shown: it takes the same style
    /// before it is shown and is not activated by being shown, and, since it can no longer lose the foreground, it
    /// closes when the pointer has left it (the toast menu's rule), looked at on the hub's focus timer. The helper
    /// is the only place that writes a window style besides the toast; nothing in it touches the z-order.</summary>
    [Fact]
    public void ThePicker_TakesTheStyle_IsNotActivated_AndClosesWhenThePointerLeaves()
    {
        var hub = SourceText.Code("Views", "AlertHub.cs");
        int at = hub.IndexOf("private void ShowDirectionPicker()", StringComparison.Ordinal);
        var picker = hub[at..hub.IndexOf("\n    }", at, StringComparison.Ordinal)];
        int made = picker.IndexOf("var popup = new Window", StringComparison.Ordinal);
        int styled = picker.IndexOf("NoActivate.Apply(popup);", StringComparison.Ordinal);
        int shown = picker.IndexOf("popup.Show();", StringComparison.Ordinal);
        Assert.True(made > 0 && styled > made && shown > styled, "the picker gets the style between being made and being shown");
        Assert.Contains("ShowActivated = false,", picker);
        Assert.Contains("_pickerAwaySinceMs = null;", picker);                    // a fresh half second at every opening
        Assert.DoesNotContain("Deactivated", picker);                            // a no-activate window never fires it: the pointer rule above is the only close-by-look

        Assert.Contains("NoActivate.Apply(_hubWindow);", hub);
        Assert.Contains("_focusTimer.Tick += (_, _) =>\n        {\n            UpdateFocusAwareZOrder();\n            ClosePickerWhenPointerAway();\n        };", hub);
        int away = hub.IndexOf("private void ClosePickerWhenPointerAway()", StringComparison.Ordinal);
        var watch = hub[away..hub.IndexOf("\n    }", away, StringComparison.Ordinal)];
        Assert.Contains("ToastMenu.ClosesNow(", watch);
        Assert.Contains("ref _pickerAwaySinceMs", watch);
        Assert.Contains("GetWindowRect(", watch);

        var helper = SourceText.Code("Views", "NoActivate.cs");
        Assert.Equal(1, helper.Split("SetWindowLong(").Length - 1);
        Assert.Contains("ex | User32.WS_EX_NOACTIVATE | User32.WS_EX_TOOLWINDOW", helper.Replace("Interop.User32", "User32"));
        foreach (var banned in new[] { "SetWindowPos", "BringWindowToTop", "SetWindowLongPtr", "HWND_TOPMOST", "WS_EX_TOPMOST", "SetForegroundWindow", ".Activate(" })
            Assert.DoesNotContain(banned, helper);
    }

    /// <summary>The picker closes when the pointer has been away from it, looked at on the focus timer: and Hide stops that
    /// timer. With auto-hide on and the pointer resting on the picker it would stay topmost over EVE after the hub went.
    /// So Hide, and Dispose, close it themselves. Read from the source (the picker is made at a right-click and shown).
    /// Mutants "Hide leaves it open", "Dispose leaves it open".</summary>
    [Fact]
    public void TheHub_ClosesItsPicker_WhenItHides_AndWhenItIsDisposed()
    {
        var hub = SourceText.Code("Views", "AlertHub.cs");
        string Body(string signature)
        {
            int at = hub.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at > 0, signature);
            return hub[at..hub.IndexOf("\n    }\n", at, StringComparison.Ordinal)];
        }
        var hide = Body("    public void Hide()\n");
        Assert.Contains("_hubWindow.Hide();", hide);
        Assert.Contains("ClosePicker();", hide);
        Assert.Contains("_focusTimer?.Stop();", hide);
        var dispose = Body("    public void Dispose()\n");          // the hub's: the toast's comes after it
        Assert.Contains("ClosePicker();", dispose);
        Assert.True(dispose.IndexOf("ClosePicker();", StringComparison.Ordinal) < dispose.IndexOf("_hubWindow.Close();", StringComparison.Ordinal),
            "the picker is closed before the hub window is");
        var close = Body("    private void ClosePicker()\n");
        Assert.Contains("_directionPicker.Close();", close);
        Assert.Contains("_directionPicker = null;", close);
    }

    /// <summary>The toast bar is the colour the thumbnail flashes (AlertColours.Resolve): own colour, severity, AlertFlashColor, red.</summary>
    [Fact]
    public void ToastColour_IsTheThumbnailFlashColour() => Sta.Run(() =>
    {
        var s = new AppSettings();
        s.AlertColors.Clear(); s.SeverityColors.Clear(); s.AlertFlashColor = "";
        var hub = new AlertHub(s);
        try
        {
            Assert.Equal(Color.FromRgb(0xFF, 0, 0), hub.ToastColor("attack", "critical"));
            s.AlertFlashColor = "0x00ff00";
            Assert.Equal(Color.FromRgb(0, 0xFF, 0), hub.ToastColor("attack", "critical"));
            s.SeverityColors["critical"] = "#112233";
            Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), hub.ToastColor("attack", "critical"));
            Assert.Equal(Color.FromRgb(0, 0xFF, 0), hub.ToastColor("attack", "info"));
            s.AlertColors["attack"] = "0xaabbcc";
            Assert.Equal(Color.FromRgb(0xAA, 0xBB, 0xCC), hub.ToastColor("attack", "critical"));
            Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), hub.ToastColor("other", "critical"));
            // the same helper answers the thumbnail's flash
            Assert.Equal("0xaabbcc", AlertColours.Resolve(s, "attack", "critical"));
        }
        finally { hub.Dispose(); }
    });

    [Fact]
    public void ThumbnailFlash_UsesTheSharedResolver()
    {
        var src = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs"));
        Assert.Contains("AlertColours.Resolve(s, eventType, severity)", src);
        Assert.DoesNotContain("s.AlertColors.TryGetValue", src);
    }

    /// <summary>The pause sign survives a new alert (UpdateBadge) and a picker opening and closing; a count of 0 hides the badge.</summary>
    [Fact]
    public void HubIcon_KeepsThePauseSign_ThroughBadgeAndPicker() => Sta.Run(() =>
    {
        var hub = new AlertHub(new AppSettings());
        try
        {
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var t = typeof(AlertHub);
            hub.SetSuspended(true);
            t.GetField("_unreadCount", F)!.SetValue(hub, 1);
            t.GetMethod("UpdateBadge", F)!.Invoke(hub, null);
            Assert.Equal(AlertHubVisuals.Glyphs.Pause, hub.Parts.Icon.Text);
            Assert.Equal("1", hub.Parts.BadgeLabel.Text);
            var refresh = t.GetMethod("RefreshIcon", F)!;
            var picker = t.GetField("_directionPicker", F)!;
            picker.SetValue(hub, new Window());                  // never shown
            refresh.Invoke(hub, null);
            Assert.Equal(AlertHubVisuals.Glyphs.Close, hub.Parts.Icon.Text);
            picker.SetValue(hub, null);
            refresh.Invoke(hub, null);
            Assert.Equal(AlertHubVisuals.Glyphs.Pause, hub.Parts.Icon.Text);
            AlertHubVisuals.SetBadge(hub.Parts, 0);
            Assert.Equal(Visibility.Collapsed, hub.Parts.Badge.Visibility);
        }
        finally { hub.Dispose(); }
    });

    [Fact]
    public void HubStrings_HaveNoEmoji() =>
        Assert.True(SurfaceHarness.SymbolsIn("L.Hub.").Count == 0, string.Join(", ", SurfaceHarness.SymbolsIn("L.Hub.")));

    /// <summary>Compare snapshots/phase2-alert-hub.png with the reference's alert hub: three toasts stacked over the bell
    /// with a badge of 3.</summary>
    [Fact]
    public void AlertHub_Snapshot() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var hub = AlertHubVisuals.BuildHub();
        AlertHubVisuals.SetBadge(hub, 3);
        var stack = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(0x10, 0x11, 0x14)) };
        foreach (var (name, type, colour, system) in new[]
        {
            ("Logi", "attack", Color.FromRgb(0xFF, 0x6B, 0x57), "Jita"),
            ("Miner 1", "mine_cargo_full", Color.FromRgb(0xE8, 0xB0, 0x4A), "Ikao"),
            ("Scout", "follow_warp", Color.FromRgb(0xE8, 0xB0, 0x4A), (string?)null),
        })
        {
            var toast = AlertHubVisuals.BuildToast(name, type, colour, system);
            toast.Margin = new Thickness(12, 12, 12, 0);
            stack.Children.Add(toast);
        }
        hub.Root.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
        hub.Root.Margin = new Thickness(0, 8, 12, 12);
        stack.Children.Add(hub.Root);
        var picker = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12) };
        foreach (var (glyph, current) in new[] { (AlertHubVisuals.Glyphs.Up, true), (AlertHubVisuals.Glyphs.Right, false), (AlertHubVisuals.Glyphs.Down, false), (AlertHubVisuals.Glyphs.Left, false) })
            picker.Children.Add(AlertHubVisuals.BuildPickerButton(glyph, current));
        stack.Children.Add(picker);
        h.Lay(stack);
        Snapshot.Save(stack, "phase2-alert-hub");
        Assert.Equal(Visibility.Visible, hub.Badge.Visibility);
        Assert.Equal("3", hub.BadgeLabel.Text);
    });

    /// <summary>S3F-m16: the badge pulses to a colour that shows against it in every look: white where white shows (the
    /// AHK flash, kept in Classic and Windows 11), the badge's own text colour on a pale badge (Dusk, Compact). White on
    /// those was no pulse at all.</summary>
    [Theory]
    [InlineData("classic", true)]
    [InlineData("windows11", true)]
    [InlineData("daylight", true)]
    [InlineData("dusk", false)]
    [InlineData("compact", false)]
    [InlineData("neon", true)]
    [InlineData("carbon", true)]
    public void TheBadgePulse_ShowsAgainstTheBadge(string id, bool white) => Sta.Run(() =>
    {
        var look = EveMultiPreview.SettingsUi.UiStyles.Find(id).Dictionary;
        var badge = (Color)look["Fx.AlertBadge"];
        var to = AlertHubVisuals.PulseTo(badge, (Color)look["Fx.OnAlertBadge"]);
        Assert.Equal(white, to == Colors.White);
        Assert.True(StyleContrastTests.Ratio(to, badge) >= 2.5, $"{id}: the pulse is {StyleContrastTests.Ratio(to, badge):F2} to 1 against the badge");
        if (id is "daylight" or "dusk") Assert.True(StyleContrastTests.Ratio(to, badge) >= 3, $"{id}: below 3 to 1");
    });
}
