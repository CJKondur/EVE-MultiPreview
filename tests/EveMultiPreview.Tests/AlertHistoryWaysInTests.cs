using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Point = System.Windows.Point;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #1, P34 and P35: the ways into the alert history (the hub's menu, the tray, Alerts › Alert hub),
/// Dismiss all in the hub's menu, and the age on a toast that outlives "now". The hub and its toasts are built here but
/// never shown, and the hub's menu (a window that takes focus) is never opened.</summary>
public class AlertHistoryWaysInTests : IDisposable
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static string HubCode => File.ReadAllText(RepoPaths.File("Views", "AlertHub.cs")).Replace("\r\n", "\n");

    // ── P35: Dismiss all ──

    [Fact]
    public void DismissAll_ClearsTheCount_AndLeavesTheHubWhereItIs() => Sta.Run(() =>
    {
        var s = new AppSettings { AlertHubX = 300, AlertHubY = 200 };
        var hub = new AlertHub(s);
        try
        {
            typeof(AlertHub).GetField("_unreadCount", Private)!.SetValue(hub, 4);
            typeof(AlertHub).GetMethod("UpdateBadge", Private)!.Invoke(hub, null);
            Assert.Equal(Visibility.Visible, hub.Parts.Badge.Visibility);

            hub.DismissAll();

            Assert.Equal(0, hub.UnreadCount);
            Assert.Equal(Visibility.Collapsed, hub.Parts.Badge.Visibility);
            Assert.Equal(new Point(300, 200), hub.HubPosition);                 // P35's worry: the hub must not move
            Assert.Equal((300, 200), (s.AlertHubX, s.AlertHubY));
            Assert.Equal((AlertHubVisuals.HubWindowSize, AlertHubVisuals.HubWindowSize), (hub.Parts.Root.Width, hub.Parts.Root.Height));
        }
        finally { hub.Dispose(); }
    });

    /// <summary>A click on the bell does what it always did, through the same method.</summary>
    [Fact]
    public void TheBellsClick_IsDismissAll_AndItsOtherGesturesAreAsTheyWere()
    {
        var code = HubCode;
        int up = code.IndexOf("hubContainer.MouseLeftButtonUp += (_, e) =>", StringComparison.Ordinal);
        var click = code[up..code.IndexOf("\n        };", up, StringComparison.Ordinal)];
        Assert.Contains("// Was a click — dismiss all toasts + clear badge\n            DismissAll();", click);
        Assert.Contains("if (dx > 3 || dy > 3)", click);                        // a drag is still not a click

        int right = code.IndexOf("hubContainer.MouseRightButtonDown += (_, e) =>", StringComparison.Ordinal);
        var rightClick = code[right..code.IndexOf("\n        };", right, StringComparison.Ordinal)];
        Assert.Contains("_hubWindow.DragMove(); // Ctrl+right for drag", rightClick);
        Assert.Contains("ShowDirectionPicker();", rightClick);
    }

    /// <summary>P35 left Dismiss all out because a button beside the bell widened the hub window, which moved the
    /// saved hub position and the toast stack. The two new buttons live in the picker (a window of its own): the hub
    /// window's size is set once, to the constant, and nothing else writes it.</summary>
    [Fact]
    public void TheHubWindow_IsNeverWidened()
    {
        var code = HubCode;
        Assert.Single(Regex.Matches(code, @"Width = AlertHubVisuals\.HubWindowSize,"));
        Assert.Single(Regex.Matches(code, @"Height = AlertHubVisuals\.HubWindowSize,"));
        // Any write of the hub window's size: "=", and "+=", "-=", "*=", "/=" too, but not a comparison ("==").
        var sizeWrite = new Regex(@"_hubWindow\.(Width|Height|MinWidth|MaxWidth|MinHeight|MaxHeight|SizeToContent)\s*[-+*/]?=(?!=)");
        Assert.Empty(sizeWrite.Matches(code));
        Assert.Equal(68, AlertHubVisuals.HubWindowSize);
        // The pattern itself: it must see what it is there to catch, and leave a read alone.
        foreach (var write in new[] { "_hubWindow.Width = 102;", "_hubWindow.Width += 34;", "_hubWindow.Height -= 1;", "_hubWindow.MinWidth*=2;",
                                      "_hubWindow.MaxHeight /= 2;", "_hubWindow.SizeToContent = SizeToContent.Width;" })
            Assert.Matches(sizeWrite, write);
        foreach (var read in new[] { "if (_hubWindow.Width == 68)", "double w = _hubWindow.Width / 2;", "_hubWindow.Left + (_hubWindow.Width / 2)" })
            Assert.DoesNotMatch(sizeWrite, read);

        // The two things the new buttons do never touch the hub window at all: not its size, and not its place either
        // (Left and Top are written elsewhere, where the hub is put and dragged).
        string Body(string signature)
        {
            int at = code.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at > 0, "not found in AlertHub.cs: " + signature);
            return code[at..code.IndexOf("\n    }", at, StringComparison.Ordinal)];
        }
        Assert.DoesNotContain("_hubWindow.", Body("public void DismissAll()"));
        Assert.DoesNotContain("_hubWindow.", Body("private Border PickerAction(Window popup, string glyph, string key, string english, Action run)"));

        int picker = code.IndexOf("private void ShowDirectionPicker()", StringComparison.Ordinal);
        var body = code[picker..code.IndexOf("\n    }", picker, StringComparison.Ordinal)];
        Assert.Contains("Width = 100,", body);                                  // the picker is as large as it was
        Assert.Contains("Height = 100,", body);
        Assert.Contains("AlertHubVisuals.Glyphs.DismissAll, \"L.Hub.DismissAll\", \"Dismiss all toasts\", DismissAll)", body);
        Assert.Contains("AlertHubVisuals.Glyphs.History, \"L.Hub.History\", \"Alert history\", () => HistoryRequested?.Invoke())", body);
    }

    /// <summary>A corner button closes the picker and does its one thing; it says what it does to a mouse and to a
    /// screen reader.</summary>
    [Fact]
    public void ACornerButton_ClosesThePicker_ThenDoesItsThing() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var hub = new AlertHub(new AppSettings());
        try
        {
            int ran = 0;
            var popup = new Window();                                           // never shown
            var picker = typeof(AlertHub).GetField("_directionPicker", Private)!;
            picker.SetValue(hub, popup);
            typeof(AlertHub).GetMethod("RefreshIcon", Private)!.Invoke(hub, null);
            Assert.Equal(AlertHubVisuals.Glyphs.Close, hub.Parts.Icon.Text);    // the picker is open
            var button = (Border)typeof(AlertHub).GetMethod("PickerAction", Private)!.Invoke(hub, new object[]
            {
                popup, AlertHubVisuals.Glyphs.History, "L.Hub.History", "Alert history", (Action)(() => ran++),
            })!;

            Assert.Equal("Alert history", button.ToolTip);
            Assert.Equal("Alert history", AutomationProperties.GetName(button));
            Assert.Equal((AlertHubVisuals.PickerActionSize, AlertHubVisuals.PickerActionSize), (button.Width, button.Height));
            Assert.Equal(AlertHubVisuals.Glyphs.History, ((TextBlock)button.Child).Text);

            button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            Assert.Equal(1, ran);
            Assert.Null(picker.GetValue(hub));                                  // the picker is closed
            Assert.Equal(AlertHubVisuals.Glyphs.Bell, hub.Parts.Icon.Text);
        }
        finally { hub.Dispose(); }
    });

    [Fact]
    public void TheCornerButtons_FitInsideThePicker_AndMissTheArrows()
    {
        // The picker is 100 x 100; the four arrows are 28 x 28 at the middle of each edge, the close button 26 x 26 in the centre.
        var arrows = new[] { new Rect(36, 2, 28, 28), new Rect(70, 36, 28, 28), new Rect(36, 70, 28, 28), new Rect(2, 36, 28, 28), new Rect(37, 37, 26, 26) };
        double size = AlertHubVisuals.PickerActionSize, far = 100 - 2 - size;
        foreach (var corner in new[] { new Rect(2, far, size, size), new Rect(far, far, size, size) })
        {
            Assert.True(new Rect(0, 0, 100, 100).Contains(corner));
            Assert.DoesNotContain(arrows, a => a.IntersectsWith(corner));
        }
    }

    /// <summary>Compare snapshots/plan8-hub-menu.png: the picker as right-click opens it, with Dismiss all in its lower
    /// left corner and the alert history in its lower right.</summary>
    [Fact]
    public void HubMenu_Snapshot() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var canvas = new Canvas { Width = 100, Height = 100, Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x10, 0x11, 0x14)) };
        void Place(Border button, double left, double top)
        {
            Canvas.SetLeft(button, left);
            Canvas.SetTop(button, top);
            canvas.Children.Add(button);
        }
        Place(AlertHubVisuals.BuildPickerButton(AlertHubVisuals.Glyphs.Up, current: true), 36, 2);
        Place(AlertHubVisuals.BuildPickerButton(AlertHubVisuals.Glyphs.Right, current: false), 70, 36);
        Place(AlertHubVisuals.BuildPickerButton(AlertHubVisuals.Glyphs.Down, current: false), 36, 70);
        Place(AlertHubVisuals.BuildPickerButton(AlertHubVisuals.Glyphs.Left, current: false), 2, 36);
        Place(AlertHubVisuals.BuildPickerButton(AlertHubVisuals.Glyphs.Close, current: false, size: 26, round: true), 37, 37);
        double far = 100 - 2 - AlertHubVisuals.PickerActionSize;
        Place(AlertHubVisuals.BuildPickerAction(AlertHubVisuals.Glyphs.DismissAll, "Dismiss all toasts"), 2, far);
        Place(AlertHubVisuals.BuildPickerAction(AlertHubVisuals.Glyphs.History, "Alert history"), far, far);
        h.Lay(canvas);
        Snapshot.Save(canvas, "plan8-hub-menu");
        Assert.Equal(7, canvas.Children.Count);
    });

    // ── P34: the age on a toast ──

    [Theory]
    [InlineData(1, false)]
    [InlineData(6, false)]       // the default toast length: such a toast would only ever read "now"
    [InlineData(10, false)]
    [InlineData(11, true)]
    [InlineData(120, true)]
    public void AToast_ShowsAnAge_OnlyWhenItOutlivesNow(int toastSeconds, bool shows) =>
        Assert.Equal(shows, AlertHubVisuals.ToastShowsAge(toastSeconds));

    [Fact]
    public void TheToastsSecondLine_NamesTheAge_OnceItIsNotNow() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        Assert.Equal("Jita · click to switch", AlertHubVisuals.ToastText("Logi", "attack", "Jita").Subtitle);
        Assert.Equal("Jita · click to switch", AlertHubVisuals.ToastText("Logi", "attack", "Jita", TimeSpan.FromSeconds(9)).Subtitle);
        Assert.Equal("Jita · 40 s · click to switch", AlertHubVisuals.ToastText("Logi", "attack", "Jita", TimeSpan.FromSeconds(47)).Subtitle);
        Assert.Equal("Jita · 2 min · click to switch", AlertHubVisuals.ToastText("Logi", "attack", "Jita", TimeSpan.FromSeconds(125)).Subtitle);
        Assert.Equal("Click to switch", AlertHubVisuals.ToastText("Logi", "attack", null, TimeSpan.FromSeconds(3)).Subtitle);
        Assert.Equal("40 s · click to switch", AlertHubVisuals.ToastText("Logi", "attack", " ", TimeSpan.FromSeconds(40)).Subtitle);
        Assert.Equal("Logi · Under attack", AlertHubVisuals.ToastText("Logi", "attack", "Jita", TimeSpan.FromSeconds(40)).Title);
    });

    /// <summary>A toast of the default length has no age timer at all; a long one has one, which stops when the toast closes.</summary>
    [Theory]
    [InlineData(6, false)]
    [InlineData(30, true)]
    public void OnlyALongToast_HasAnAgeTimer(int toastSeconds, bool hasTimer) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var hub = new AlertHub(new AppSettings { AlertToastDuration = toastSeconds });
        try
        {
            var toast = typeof(AlertHub).GetMethod("NewToast", Private)!.Invoke(hub, new object[] { "Logi", "attack", "critical", false })!;
            var timer = (DispatcherTimer?)toast.GetType().GetField("_ageTimer", Private)!.GetValue(toast);
            Assert.Equal(hasTimer, timer != null);
            Assert.False(timer?.IsEnabled ?? false);                            // it starts with Show, which no test calls
            ((IDisposable)toast).Dispose();
        }
        finally { hub.Dispose(); }
    });

    [Fact]
    public void TheToast_StartsItsAgeTimerWhenShown_AndStopsItWhenClosed()
    {
        var code = HubCode;
        int start = code.IndexOf("class AlertToast", StringComparison.Ordinal);   // public since the toast's clicks are tested by raising them
        Assert.True(start > 0);
        var toast = code[start..];
        Assert.Contains("if (AlertHubVisuals.ToastShowsAge(durationSeconds))", toast);
        Assert.Contains("Window.Closed += (_, _) => _ageTimer?.Stop();", toast);
        int show = toast.IndexOf("public void Show()", StringComparison.Ordinal);
        Assert.Contains("_ageTimer?.Start();", toast[show..toast.IndexOf("\n    }", show, StringComparison.Ordinal)]);
    }

    // ── the settings page ──

    [Fact]
    public void AlertHubPage_HasOpenHistory_WhichAsksTheApp()
    {
        var row = SettingsRegistry.Items.OfType<ActionRow>().Single(r => r.Id == "alerts.hub.historyRow");
        Assert.Null(row.ShowIf);                                                // also while the hub is off
        Assert.Equal(AlertsPages.HubId, SettingsRegistry.PageOf(row.Id)!.Id);
        var open = row.Actions.Single();
        Assert.Equal("alerts.hub.openHistory", open.Id);
        Assert.False(open.Confirm);

        open.Run(_t.Ctx);                                                       // no app behind the window (tests): nothing happens

        int opened = 0;
        var ctx = new SettingsContext(_t.Service, _t.Applier, new AppServices { OpenAlertHistory = () => opened++ }, _t.Host);
        open.Run(ctx);
        Assert.Equal(1, opened);
        Assert.False(_t.Timer.Armed);                                           // opening a window saves nothing
        Assert.Equal((AlertsPages.HubId, "historyWindow"), (HelpTopics.ForSetting(row.Id)!.PageId, HelpTopics.ForSetting(row.Id)!.Id));
    }
}
