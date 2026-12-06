using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using User32 = EveMultiPreview.Interop.User32;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #30: where a player snoozes one event for one character (a toast's right-click menu), and where
/// they see and end what is snoozed (the thumbnail's menu, Alerts › Events).</summary>
public class SnoozeSurfacesTests
{
    private const string Alpha = "Fixture Alpha", Bravo = "Fixture Bravo Two";
    private static readonly DateTime Noon = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);

    // ── the toast's menu ─────────────────────────────────────────────────────

    [Fact]
    public void AToastsMenu_OffersDismissFirst_ThenThreeSnoozes() => Sta.Run(() =>
    {
        var calls = new List<string>();
        using var menu = new ToastMenu(Alpha, "Asteroid depleted", () => calls.Add("dismiss"),
            length => calls.Add("snooze " + (length?.TotalMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "restart")));
        Assert.True(new HashSet<string> { ToastCommands.Dismiss, ToastCommands.Header, ToastCommands.Snooze15, ToastCommands.Snooze60, ToastCommands.SnoozeRestart }
            .SetEquals(menu.CommandNames()));
        Assert.Equal(ToastCommands.Dismiss, menu.Strip.Items[0].Name);          // what a right-click used to do is one click away
        Assert.Contains("Asteroid depleted", menu.Find(ToastCommands.Header).Text);
        Assert.Contains(Alpha, menu.Find(ToastCommands.Header).Text);
        foreach (var name in new[] { ToastCommands.Dismiss, ToastCommands.Snooze15, ToastCommands.Snooze60, ToastCommands.SnoozeRestart })
            menu.Find(name).PerformClick();
        Assert.Equal(new[] { "dismiss", "snooze 15", "snooze 60", "snooze restart" }, calls);
    });

    /// <summary>A custom rule's name is the player's own text. In a WinForms menu an ampersand would underline the next
    /// letter and vanish; it is shown as it is.</summary>
    [Fact]
    public void ANameWithAnAmpersand_IsShownAsItIs() => Sta.Run(() =>
    {
        Assert.Equal("R&&D ping", SnoozeText.Menu("R&D ping"));
        Assert.Equal("", SnoozeText.Menu(""));
        using var menu = new ToastMenu(Alpha, "R&D ping", () => { }, _ => { });
        Assert.Contains("R&&D ping", menu.Find(ToastCommands.Header).Text);
    });

    [Theory]
    [InlineData(15 * 60, 15)]
    [InlineData((14 * 60) + 1, 15)]      // a started minute counts
    [InlineData(60, 1)]
    [InlineData(1, 1)]
    [InlineData(60 * 60, 60)]
    public void ASnoozeSaysHowManyMinutesAreLeft(int secondsLeft, int minutes)
    {
        var snooze = new EventSnooze(Alpha, "mine_asteroid_depleted", Noon.AddSeconds(secondsLeft));
        Assert.Equal(minutes, SnoozeText.MinutesLeft(snooze, Noon));
        Assert.Contains("Asteroid depleted", SnoozeText.Line(snooze, Noon));
        Assert.Contains(minutes.ToString(System.Globalization.CultureInfo.InvariantCulture), SnoozeText.Line(snooze, Noon));
    }

    [Fact]
    public void ASnoozeUntilRestart_SaysSo_AndTheConfirmationNamesBoth()
    {
        var line = SnoozeText.Line(new EventSnooze(Alpha, "system_change", DateTime.MaxValue), Noon);
        Assert.Contains("System changed", line);
        Assert.Contains("MultiPreview", line);
        var done = SnoozeText.Done(Alpha, "system_change");
        Assert.Contains("System changed", done);
        Assert.Contains(Alpha, done);
    }

    /// <summary>What follows the menu closing (its toast's time runs again) is run once, whichever way the menu goes:
    /// it closes by itself, it is disposed while open, or both. A strip that is disposed while open raises no Closed,
    /// so Dispose sees to it.</summary>
    [Fact]
    public void WhatFollowsAToastsMenuClosing_RunsOnce_WhicheverWayItGoes() => Sta.Run(() =>
    {
        int ran = 0;
        var closedThenDisposed = new ToastMenu(Alpha, "Asteroid depleted", () => { }, _ => { }, closed: () => ran++);
        RaiseClosed(closedThenDisposed.Strip);
        Assert.Equal(1, ran);
        RaiseClosed(closedThenDisposed.Strip);                                 // a strip can say it twice
        closedThenDisposed.Dispose();
        closedThenDisposed.Dispose();
        Assert.Equal(1, ran);
        Assert.True(closedThenDisposed.Strip.IsDisposed);

        ran = 0;
        var disposedWhileOpen = new ToastMenu(Alpha, "Asteroid depleted", () => { }, _ => { }, closed: () => ran++);
        disposedWhileOpen.Dispose();                                           // no Closed came: Dispose runs it
        Assert.Equal(1, ran);
        disposedWhileOpen.Dispose();
        Assert.Equal(1, ran);

        using var withNothingToFollow = new ToastMenu(Alpha, "Asteroid depleted", () => { }, _ => { });
        RaiseClosed(withNothingToFollow.Strip);                                // must not throw
    });

    /// <summary>Raises the strip's Closed event, as the menu does when it closes (OnClosed is protected).</summary>
    private static void RaiseClosed(ContextMenuStrip strip) =>
        typeof(ToolStripDropDown).GetMethod("OnClosed", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(strip, new object[] { new ToolStripDropDownClosedEventArgs(ToolStripDropDownCloseReason.AppClicked) });

    // ── the menu goes away when the pointer does ─────────────────────────────

    /// <summary>A toast and its menu never become the foreground window, so what closes an ordinary context menu (a
    /// click somewhere else, a key) never reaches this one while an EVE client is in front: it stayed on the screen
    /// until one of its items was clicked. It closes itself when the pointer has been away from it for half a second
    /// without a break, and "away" is outside its bounds grown by 32 pixels on every side. This is the decision
    /// alone, with the menu's place, the pointer's place and the time handed in: no menu is opened, no pointer is
    /// read and no timer runs.</summary>
    [Fact]
    public void AToastsMenu_ClosesWhenThePointerHasBeenAwayFromItForHalfASecond()
    {
        var menu = new System.Drawing.Rectangle(1000, 500, 200, 150);       // device pixels: x 1000 to 1199, y 500 to 649
        static System.Drawing.Point At(int x, int y) => new(x, y);
        Assert.Equal((32, 500), (ToastMenu.AwayMargin, ToastMenu.AwayMs));
        long? away = null;

        // On the menu, however long: it stays.
        Assert.False(ToastMenu.ClosesNow(menu, At(1100, 560), 0, ref away));
        Assert.False(ToastMenu.ClosesNow(menu, At(1100, 560), 60_000, ref away));
        Assert.Null(away);
        // Just off it, within the 32 pixels: that is still on it (the four corners, to the pixel).
        foreach (var near in new[] { At(968, 468), At(1231, 681), At(968, 681), At(1231, 468) })
            Assert.False(ToastMenu.ClosesNow(menu, near, 60_100, ref away));
        Assert.Null(away);

        // Away: counted from the look that first found it away.
        Assert.False(ToastMenu.ClosesNow(menu, At(967, 560), 70_000, ref away));
        Assert.Equal(70_000, away);
        Assert.False(ToastMenu.ClosesNow(menu, At(100, 100), 70_400, ref away));    // 400 ms: not yet
        Assert.False(ToastMenu.ClosesNow(menu, At(100, 100), 70_499, ref away));
        Assert.Equal(70_000, away);
        Assert.True(ToastMenu.ClosesNow(menu, At(100, 100), 70_500, ref away));     // half a second: it closes
        Assert.True(ToastMenu.ClosesNow(menu, At(100, 100), 99_000, ref away));

        // Away, back on it, away again: the half second starts anew.
        away = null;
        Assert.False(ToastMenu.ClosesNow(menu, At(1232, 560), 1_000, ref away));
        Assert.False(ToastMenu.ClosesNow(menu, At(1232, 560), 1_400, ref away));
        Assert.False(ToastMenu.ClosesNow(menu, At(1100, 560), 1_450, ref away));    // back on the menu
        Assert.Null(away);
        Assert.False(ToastMenu.ClosesNow(menu, At(1232, 560), 1_600, ref away));    // 600 ms after it first left, but away again only now
        Assert.False(ToastMenu.ClosesNow(menu, At(1232, 560), 2_099, ref away));
        Assert.True(ToastMenu.ClosesNow(menu, At(1232, 560), 2_100, ref away));

        // Each side by itself, one pixel past the margin.
        foreach (var off in new[] { At(967, 560), At(1232, 560), At(1100, 467), At(1100, 682) })
        {
            long? since = null;
            Assert.False(ToastMenu.ClosesNow(menu, off, 5_000, ref since));
            Assert.Equal(5_000, since);
            Assert.True(ToastMenu.ClosesNow(menu, off, 5_500, ref since));
        }
    }

    /// <summary>A menu that was built and never put on the screen watches nothing: no timer exists for it, whatever
    /// is done with it. (No test opens a real menu, so no test starts that timer.)</summary>
    [Fact]
    public void AToastsMenu_ThatWasNeverOpened_WatchesNothing() => Sta.Run(() =>
    {
        var menu = new ToastMenu(Alpha, "Asteroid depleted", () => { }, _ => { });
        Assert.False(menu.Watching);
        menu.Find(ToastCommands.Snooze15).PerformClick();
        RaiseClosed(menu.Strip);
        Assert.False(menu.Watching);
        menu.Dispose();
        Assert.False(menu.Watching);
    });

    /// <summary>The lines no test can run, because they need a real menu on the screen: the watch starts when the
    /// menu has opened and stops when it has closed, whichever way; each look asks the pure decision with the
    /// strip's bounds and the pointer's place, both in device pixels, and closes the strip on its answer. And what
    /// this menu must never do: read a key or a button, set a hook, or take the foreground or the mouse.</summary>
    [Fact]
    public void AToastsMenu_WatchesThePointerOnlyWhileItIsOpen_AndReadsNoKeyOrButton()
    {
        var code = File.ReadAllText(RepoPaths.File("Views", "ToastMenu.cs")).Replace("\r\n", "\n");
        string Body(string signature)
        {
            int start = code.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start > 0, signature);
            return code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        }
        Assert.Contains("Strip.Opened += (_, _) => StartWatching();", code);
        Assert.Contains("Strip.Closed += (_, _) =>\n        {\n            StopWatching();\n            RunClosed();\n        };", code);

        var start = Body("private void StartWatching()");
        Assert.Contains("_awaySinceMs = null;", start);                              // afresh at every open
        Assert.Contains("_watch = new System.Windows.Forms.Timer { Interval = WatchMs };", start);
        Assert.Contains("_watch.Tick += (_, _) => Watch();", start);
        Assert.Contains("_watch.Start();", start);
        Assert.Equal(1, code.Split("new System.Windows.Forms.Timer").Length - 1);    // one timer, made in one place
        Assert.Equal(1, code.Split(".Start();").Length - 1);
        Assert.Equal(1, code.Split("StartWatching();").Length - 1);                  // and started only when the menu has opened
        Assert.InRange(ToastMenu.WatchMs, 50, 200);

        var stop = Body("private void StopWatching()");
        Assert.Contains("_watch = null;", stop);
        Assert.Contains("watch.Stop();", stop);
        Assert.Contains("watch.Dispose();", stop);

        var look = Body("private void Watch()");
        int gone = look.IndexOf("if (Strip.IsDisposed || !Strip.Visible)", StringComparison.Ordinal);
        int stops = look.IndexOf("StopWatching();", StringComparison.Ordinal);
        int asks = look.IndexOf("if (ClosesNow(Strip.Bounds, Cursor.Position, Environment.TickCount64, ref _awaySinceMs)) Strip.Close();", StringComparison.Ordinal);
        Assert.True(gone > 0 && stops > gone && asks > stops, "a menu that is gone stops its own watch; else the decision is asked, and the strip closed on its answer");
        Assert.Contains("catch (Exception ex)", look);                               // a look that fails ends the watch, never the app

        Assert.Contains("StopWatching();", Body("public void Dispose()"));
        foreach (var never in new[]
                 {
                     "GetAsyncKeyState", "GetKeyState", "MouseButtons", "ModifierKeys", "Keys.", "KeyDown", "PreviewKey",
                     "SetWindowsHookEx", "SetForegroundWindow", ".Activate(", ".Focus(", "Capture",
                 })
            Assert.False(code.Contains(never, StringComparison.Ordinal), never);
        // The help of the snooze says how the menu goes away.
        Assert.Contains("pointer", TestStrings.English()["L.Help.alerts.events.snoozes.Body"]);
    }

    // ── the toast ────────────────────────────────────────────────────────────

    /// <summary>A toast that is never shown: a window object, and a handle only where a test makes one.</summary>
    private static AlertToast Toast(string who = Alpha, string type = "mine_asteroid_depleted", bool topmost = true) =>
        new(who, type, System.Windows.Media.Colors.OrangeRed, durationSeconds: 6, system: "Jita", topmost: topmost);

    private static void Raise(AlertToast toast, System.Windows.RoutedEvent what, System.Windows.Input.MouseButton button) =>
        ((System.Windows.UIElement)toast.Window.Content).RaiseEvent(
            new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, button) { RoutedEvent = what });

    private static void LeftClick(AlertToast toast) => Raise(toast, System.Windows.UIElement.MouseLeftButtonDownEvent, System.Windows.Input.MouseButton.Left);
    private static void RightDown(AlertToast toast) => Raise(toast, System.Windows.UIElement.MouseRightButtonDownEvent, System.Windows.Input.MouseButton.Right);
    private static void RightUp(AlertToast toast) => Raise(toast, System.Windows.UIElement.MouseRightButtonUpEvent, System.Windows.Input.MouseButton.Right);

    private static void PointerLeaves(AlertToast toast) =>
        ((System.Windows.UIElement)toast.Window.Content).RaiseEvent(
            new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = System.Windows.UIElement.MouseLeaveEvent });

    /// <summary>What a toast does, in order: "clicked" (it asks for its client), "menu" (it asks for its menu), "closed".</summary>
    private static List<string> Watch(AlertToast toast, bool someoneShowsAMenu)
    {
        var log = new List<string>();
        toast.Clicked += () => log.Add("clicked");
        if (someoneShowsAMenu) toast.MenuRequested += () => log.Add("menu");
        toast.Window.Closed += (_, _) => log.Add("closed");
        return log;
    }

    /// <summary>A toast is clicked in a fight, and a click must never make it the foreground window: the keys would
    /// stop reaching the EVE client. From the moment it has a handle (made here without showing anything) the window
    /// has the no-activate style the carried-keys HUD, the crops and the stats windows have, and its topmost band is
    /// still what the hub asked for.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AToast_IsANoActivateWindow_SoAClickNeverTakesTheForeground(bool topmost) => Sta.Run(() =>
    {
        var toast = Toast(topmost: topmost);
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(toast.Window).EnsureHandle();   // raises SourceInitialized
            int style = User32.GetWindowLong(hwnd, User32.GWL_EXSTYLE);
            Assert.Equal(User32.WS_EX_NOACTIVATE, style & User32.WS_EX_NOACTIVATE);
            Assert.Equal(User32.WS_EX_TOOLWINDOW, style & User32.WS_EX_TOOLWINDOW);
            Assert.Equal(topmost, (style & User32.WS_EX_TOPMOST) != 0);
            Assert.False(toast.Window.IsVisible);                                   // a handle, and nothing on the screen
            Assert.False(toast.Window.ShowActivated);
        }
        finally { toast.Dispose(); }
    });

    [Fact]
    public void ALeftClickOnAToast_AsksForItsClient_ThenCloses_AndNeverAsksForTheMenu() => Sta.Run(() =>
    {
        var toast = Toast();
        var log = Watch(toast, someoneShowsAMenu: true);
        LeftClick(toast);
        Assert.Equal(new[] { "clicked", "closed" }, log);
        Assert.True(toast.IsClosed);
        toast.Dispose();
    });

    /// <summary>The menu opens when the button is let go, as a thumbnail's does: opened on the press, the release
    /// would land on the menu, whose first item is Dismiss.</summary>
    [Fact]
    public void ARightClickOnAToast_AsksForItsMenu_WhenTheButtonIsLetGo() => Sta.Run(() =>
    {
        var toast = Toast();
        var log = Watch(toast, someoneShowsAMenu: true);
        RightDown(toast);
        Assert.Empty(log);                                                          // the press alone does nothing
        RightUp(toast);
        Assert.Equal(new[] { "menu" }, log);
        Assert.False(toast.IsClosed);                                               // the toast stays: the menu is about it
        RightUp(toast);                                                             // a release with no press before it
        Assert.Equal(new[] { "menu" }, log);
        toast.Dispose();
    });

    [Fact]
    public void ARightClickOnAToast_WithNobodyToShowAMenu_DismissesIt_WhenTheButtonIsLetGo() => Sta.Run(() =>
    {
        var toast = Toast();
        var log = Watch(toast, someoneShowsAMenu: false);
        RightDown(toast);
        Assert.Empty(log);
        Assert.False(toast.IsClosed);
        RightUp(toast);
        Assert.Equal(new[] { "closed" }, log);                                      // dismissed, and its client was not asked for
        toast.Dispose();
    });

    /// <summary>A button that was already down when the toast came up under the pointer, or that was pressed on the
    /// toast and let go somewhere else, is no click on the toast.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARelease_WhosePressWasNotOnTheToast_DoesNothing(bool someoneShowsAMenu) => Sta.Run(() =>
    {
        var toast = Toast();
        var log = Watch(toast, someoneShowsAMenu);
        RightUp(toast);                                                             // pressed elsewhere, let go here
        RightDown(toast);
        PointerLeaves(toast);                                                       // pressed here, moved off
        RightUp(toast);                                                             // and back with another release
        Assert.Empty(log);
        Assert.False(toast.IsClosed);
        toast.Dispose();
    });

    /// <summary>A menu holds its toast (Hold) and lets it go (Resume). A toast that closed meanwhile is not started
    /// again: its time would run for a window that is gone.</summary>
    [Fact]
    public void HoldAndResume_StopAndStartAToastsTime_AndAClosedToastIsNotStartedAgain() => Sta.Run(() =>
    {
        var toast = Toast();
        Assert.False(toast.TimeRunning);                                            // never shown: its time has not begun
        toast.Resume();
        Assert.True(toast.TimeRunning);
        toast.Hold();
        Assert.False(toast.TimeRunning);
        toast.Resume();
        Assert.True(toast.TimeRunning);

        toast.Hold();
        toast.Window.Close();
        Assert.True(toast.IsClosed);
        toast.Resume();
        Assert.False(toast.TimeRunning);
        toast.Hold();                                                               // harmless on a closed toast
        toast.Dispose();
        Assert.False(toast.TimeRunning);
    });

    // ── the toast's menu in the hub ──────────────────────────────────────────

    /// <summary>A hub whose window is never shown, with toasts that are never shown. A menu it would put on the screen
    /// is handed to a list instead, and what it asks App to do is written down.</summary>
    private sealed class TestHub : IDisposable
    {
        public readonly AlertHub Hub = new(new AppSettings());
        public readonly List<ToastMenu> Menus = new();
        public readonly List<string> Asked = new();

        public TestHub(params AlertToast[] toasts)
        {
            Hub.ShowMenu = Menus.Add;
            Hub.SnoozeRequested += (who, type, length) =>
                Asked.Add($"snooze {who} {type} {length?.TotalMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "restart"}");
            Hub.FocusCharacterRequested += who => Asked.Add("switch " + who);
            foreach (var toast in toasts) Hub.Take(toast);
        }

        /// <summary>Right-clicks a toast as the player does, and gives the menu the hub opened for it.</summary>
        public ToastMenu RightClick(AlertToast toast)
        {
            int before = Menus.Count;
            RightDown(toast);
            RightUp(toast);
            Assert.Equal(before + 1, Menus.Count);
            return Menus[^1];
        }

        public void Dispose() => Hub.Dispose();
    }

    [Fact]
    public void ALeftClickOnAToastInTheHub_SwitchesToItsClient_AndOpensNoMenu() => Sta.Run(() =>
    {
        var (a, b) = (Toast(Alpha), Toast(Bravo));
        using var h = new TestHub(a, b);
        LeftClick(b);
        Assert.Equal(new[] { "switch " + Bravo }, h.Asked);
        Assert.Empty(h.Menus);
        Assert.True(b.IsClosed);
        Assert.False(a.IsClosed);
    });

    [Fact]
    public void ARightClickOnAToastInTheHub_OpensThatToastsMenu() => Sta.Run(() =>
    {
        var (a, b) = (Toast(Alpha, "mine_asteroid_depleted"), Toast(Bravo, "warp_scramble"));
        using var h = new TestHub(a, b);
        var menu = h.RightClick(b);
        Assert.Contains(Bravo, menu.Find(ToastCommands.Header).Text);
        Assert.Contains("Warp scrambled", menu.Find(ToastCommands.Header).Text);
        Assert.False(b.IsClosed);                                                   // what a right-click did before is the menu's first item now
        Assert.Empty(h.Asked);
    });

    /// <summary>The toast stays up while its menu is open, and its time runs again when the menu has closed, whichever
    /// way. A second menu opening, and the hub going away, dispose a menu that may still be open: no Closed comes then,
    /// and the toast must not stay up for ever.</summary>
    [Fact]
    public void TheHub_HoldsAToastWhileItsMenuIsOpen_AndLetsItGoWhenTheMenuGoes_WhicheverWay() => Sta.Run(() =>
    {
        var (a, b) = (Toast(Alpha), Toast(Bravo));
        var h = new TestHub(a, b);
        ToastMenu? last = null;
        try
        {
            a.Resume();                                                             // their time is running, as on shown toasts
            b.Resume();
            var first = h.RightClick(a);
            Assert.False(a.TimeRunning);                                            // held
            Assert.True(b.TimeRunning);

            RaiseClosed(first.Strip);                                               // the menu closed by itself (an item, a click away)
            Assert.True(a.TimeRunning);

            first = h.RightClick(a);
            Assert.False(a.TimeRunning);
            var second = h.RightClick(b);                                           // another toast's menu opens over an open one
            Assert.True(first.Strip.IsDisposed);
            Assert.True(a.TimeRunning);                                             // no Closed came from the first: it was let go all the same
            Assert.False(b.TimeRunning);

            last = h.RightClick(b);                                                 // the same toast's menu a second time
            Assert.True(second.Strip.IsDisposed);
            Assert.False(b.TimeRunning);                                            // let go by the old menu, held by the new one
        }
        finally { h.Dispose(); }                                                    // the hub goes away with a menu open
        Assert.True(last!.Strip.IsDisposed);
    });

    /// <summary>A failure while the menu is put on the screen costs the menu, never the toast: the toast is not left
    /// held, and the click throws nothing at the player.</summary>
    [Fact]
    public void AMenuThatCannotBeShown_LeavesItsToastRunning() => Sta.Run(() =>
    {
        var a = Toast(Alpha);
        using var h = new TestHub(a);
        h.Hub.ShowMenu = _ => throw new InvalidOperationException("no menu today");
        a.Resume();
        RightDown(a);
        RightUp(a);
        Assert.True(a.TimeRunning);
        Assert.False(a.IsClosed);
    });

    [Fact]
    public void DismissInAToastsMenu_ClosesThatToastOnly() => Sta.Run(() =>
    {
        var (a, twin, b) = (Toast(Alpha), Toast(Alpha), Toast(Bravo));
        using var h = new TestHub(a, twin, b);
        h.RightClick(a).Find(ToastCommands.Dismiss).PerformClick();
        Assert.True(a.IsClosed);
        Assert.False(twin.IsClosed);
        Assert.False(b.IsClosed);
        Assert.Empty(h.Asked);                                                      // nothing snoozed, nobody switched to
    });

    /// <summary>The player snoozed the alert because it is noise: every toast of that event for that character goes,
    /// and no other. What is snoozed is the toast's own character and event.</summary>
    [Theory]
    [InlineData(ToastCommands.Snooze15, "15")]
    [InlineData(ToastCommands.Snooze60, "60")]
    [InlineData(ToastCommands.SnoozeRestart, "restart")]
    public void ASnoozeChosenOnAToast_AsksApp_AndClosesTheOtherToastsOfThatEventForThatCharacter(string item, string length) => Sta.Run(() =>
    {
        var clicked = Toast(Alpha, "mine_asteroid_depleted");
        var same = Toast(Alpha, "mine_asteroid_depleted");
        var sameInOtherCase = Toast("FIXTURE alpha", "mine_asteroid_depleted");     // a window title's spelling of the name
        var otherEvent = Toast(Alpha, "warp_scramble");
        var otherCharacter = Toast(Bravo, "mine_asteroid_depleted");
        using var h = new TestHub(same, otherEvent, clicked, otherCharacter, sameInOtherCase);

        h.RightClick(clicked).Find(item).PerformClick();
        Assert.Equal(new[] { $"snooze {Alpha} mine_asteroid_depleted {length}" }, h.Asked);
        Assert.True(clicked.IsClosed);
        Assert.True(same.IsClosed);
        Assert.True(sameInOtherCase.IsClosed);
        Assert.False(otherEvent.IsClosed);                                          // the same miner's scram stays up
        Assert.False(otherCharacter.IsClosed);                                      // and another miner's rock too
    });

    /// <summary>A toast can close while its menu is open (the hub makes room for a newer toast, or the bell dismisses
    /// all). The menu's items still do what they say, and nothing throws.</summary>
    [Fact]
    public void AnItemClickedAfterItsToastClosed_StillSnoozes_AndDismissDoesNothing() => Sta.Run(() =>
    {
        var (gone, same) = (Toast(Alpha), Toast(Alpha));
        using var h = new TestHub(gone, same);
        var menu = h.RightClick(gone);
        gone.Dispose();                                                             // as the hub closes its oldest toast
        Assert.True(gone.IsClosed);

        menu.Find(ToastCommands.Dismiss).PerformClick();
        Assert.False(same.IsClosed);
        Assert.Empty(h.Asked);
        menu.Find(ToastCommands.Snooze15).PerformClick();
        Assert.Equal(new[] { $"snooze {Alpha} mine_asteroid_depleted 15" }, h.Asked);
        Assert.True(same.IsClosed);

        RaiseClosed(menu.Strip);                                                    // the menu closes: a closed toast is not started again
        Assert.False(gone.TimeRunning);
    });

    // ── the thumbnail's menu ─────────────────────────────────────────────────

    private static (ThumbnailMenu Menu, List<string> Ended) Thumbnail()
    {
        var ended = new List<string>();
        var menu = new ThumbnailMenu(() => { }, _ => { }, _ => { }, () => { }, () => { }, endSnooze: key => ended.Add(key ?? "ALL"));
        return (menu, ended);
    }

    private static ThumbnailMenuState State(string name, params EventSnooze[] snoozes) =>
        new(name, "Jita", null, 100, new DateTime(2026, 10, 11, 12, 0, 0)) { Snoozes = snoozes, UtcNow = Noon };

    [Fact]
    public void TheThumbnailsMenu_ListsThatCharactersSnoozes_AndEndsThem() => Sta.Run(() =>
    {
        var (menu, ended) = Thumbnail();
        using (menu)
        {
            menu.Refresh(State(Alpha));
            Assert.False(menu.Find(ThumbnailCommands.Snoozed).Available);       // nothing snoozed: no item

            menu.Refresh(State(Alpha,
                new EventSnooze(Alpha, "mine_asteroid_depleted", Noon.AddMinutes(12)),
                new EventSnooze(Alpha, "system_change", DateTime.MaxValue)));
            var snoozed = (ToolStripMenuItem)menu.Find(ThumbnailCommands.Snoozed);
            Assert.True(snoozed.Available);
            Assert.Contains("2", snoozed.Text);
            var items = snoozed.DropDownItems.Cast<ToolStripItem>().Where(i => i.Name == ThumbnailCommands.SnoozedEvent).ToList();
            Assert.Equal(2, items.Count);
            Assert.Contains("Asteroid depleted", items[0].Text);
            Assert.Contains("12", items[0].Text);
            Assert.Contains("System changed", items[1].Text);
            Assert.Equal(ThumbnailCommands.SnoozedHint, snoozed.DropDownItems[0].Name);

            items[0].PerformClick();
            menu.Find(ThumbnailCommands.SnoozedEndAll).PerformClick();
            Assert.Equal(new[] { "mine_asteroid_depleted", "ALL" }, ended);

            menu.Refresh(State(Alpha));                                         // ended: the item goes, with its old entries
            Assert.False(menu.Find(ThumbnailCommands.Snoozed).Available);
            Assert.Empty(((ToolStripMenuItem)menu.Find(ThumbnailCommands.Snoozed)).DropDownItems);
        }
    });

    [Fact]
    public void ALoginScreenThumbnail_HasNoSnoozes_AndTheOldConstructorStillWorks() => Sta.Run(() =>
    {
        var (menu, _) = Thumbnail();
        using (menu)
        {
            menu.Refresh(State("EVE", new EventSnooze("EVE", "attack", DateTime.MaxValue)));
            Assert.False(menu.Find(ThumbnailCommands.Snoozed).Available);
        }
        using var old = new ThumbnailMenu(() => { }, _ => { }, _ => { }, () => { }, () => { });      // five arguments, as before
        old.Refresh(new ThumbnailMenuState(Alpha, "Jita", null, 100, new DateTime(2026, 10, 11, 12, 0, 0)));
        Assert.False(old.Find(ThumbnailCommands.Snoozed).Available);
    });

    /// <summary>The manager hands a thumbnail its character's snoozes and ends what its menu asks for. The thumbnail is
    /// built here and never shown (as in PipMenuTests).</summary>
    [Fact]
    public void TheManager_HandsAThumbnailItsCharactersSnoozes_AndEndsWhatItsMenuAsks() => Sta.Run(() =>
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        using var t = new TestSettings();
        var snoozes = new EventSnoozes(() => Noon);
        snoozes.Snooze("Logi", "attack", TimeSpan.FromHours(1));
        snoozes.Snooze("Logi", "decloak", null);
        snoozes.Snooze(Bravo, "attack", null);
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service) { Snoozes = snoozes };
        var thumb = new ThumbnailWindow();
        thumb.Initialize(IntPtr.Zero, "Logi", 200, 120, -10000, -10000);
        try
        {
            typeof(ThumbnailManager).GetMethod("WireMenu", hidden)!.Invoke(manager, new object[] { thumb });
            Assert.Equal(new[] { "attack", "decloak" }, thumb.SnoozeLookup!("Logi").Select(s => s.EventKey));
            var asked = (Delegate)typeof(ThumbnailWindow).GetField("SnoozeEndRequested", hidden)!.GetValue(thumb)!;
            asked.DynamicInvoke(thumb, "attack");
            Assert.False(snoozes.IsSnoozed("Logi", "attack"));
            Assert.True(snoozes.IsSnoozed("Logi", "decloak"));
            asked.DynamicInvoke(thumb, null);                                   // End all: this character's only
            Assert.Empty(snoozes.Of("Logi"));
            Assert.True(snoozes.IsSnoozed(Bravo, "attack"));

            typeof(ThumbnailManager).GetMethod("UnwireMenu", hidden)!.Invoke(manager, new object[] { thumb });
            Assert.Null(thumb.SnoozeLookup);
            Assert.Null(typeof(ThumbnailWindow).GetField("SnoozeEndRequested", hidden)!.GetValue(thumb));
        }
        finally { thumb.Cleanup(); thumb.Dispose(); t.Service.Dispose(); }
    });

    // ── the settings page ────────────────────────────────────────────────────

    [Fact]
    public void TheSettingsCard_ListsEverySnooze_AndEndsOneOrAll() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var snoozes = new EventSnoozes(() => Noon);
        snoozes.Snooze(Bravo, "attack", null);
        snoozes.Snooze(Alpha, "mine_asteroid_depleted", TimeSpan.FromMinutes(15));
        snoozes.Snooze(Alpha, "system_change", null);                           // the same character, a second event
        snoozes.Snooze(Alpha, "decloak", TimeSpan.FromHours(1));                // and a third
        var ctx = new SettingsContext(t.Service, t.Applier, new AppServices { Snoozes = snoozes }, t.Host);
        var editor = new SnoozesEditor(ctx, () => Noon);
        string[] Rows() => editor.Shown.Select(s => $"{s.Character} {s.EventKey}").ToArray();

        Assert.Equal(new[] { $"{Alpha} decloak", $"{Alpha} mine_asteroid_depleted", $"{Alpha} system_change", $"{Bravo} attack" }, Rows());
        Assert.Contains("15", editor.Lines[1]);
        Assert.Contains("Asteroid depleted", editor.Lines[1]);
        Assert.Contains("Under attack", editor.Lines[3]);

        // End on a row ends that row's snooze and no other, also not another one of the same character.
        EndButtons(editor)[1].RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(new[] { $"{Alpha} decloak", $"{Alpha} system_change", $"{Bravo} attack" }, Rows());
        Assert.False(snoozes.IsSnoozed(Alpha, "mine_asteroid_depleted"));
        Assert.True(snoozes.IsSnoozed(Alpha, "system_change"));
        Assert.True(snoozes.IsSnoozed(Alpha, "decloak"));
        Assert.Equal(3, EndButtons(editor).Count);                              // a button for each row that is left

        editor.End(editor.Shown[0]);
        Assert.Equal(new[] { $"{Alpha} system_change", $"{Bravo} attack" }, Rows());
        editor.EndAll();
        Assert.Empty(editor.Shown);
        Assert.Empty(EndButtons(editor));
        Assert.False(snoozes.Any);
        Assert.False(t.Timer.Armed);                                            // nothing here asks the settings file to be saved
    });

    /// <summary>The End button of each row, top to bottom: the buttons made from the End key, each with a name of its own for
    /// screen readers that says which snooze it ends. (End all and Add snooze are made from other keys. Every button made from
    /// a key has a name since IDEAS #51, the label without its "_", so "has a name" no longer picks the rows out.)</summary>
    private static List<System.Windows.Controls.Button> EndButtons(System.Windows.DependencyObject root)
    {
        var found = new List<System.Windows.Controls.Button>();
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            if (child is System.Windows.Controls.Button button && ButtonKeys.Of(button) == "L.S.Snoozes.End"
                && !string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(button)))
                found.Add(button);
            found.AddRange(EndButtons(child));
        }
        return found;
    }

    private const string LongestName = "Wwwwwwwwwwwwwwwwwwwwwwww Wwwwwwwwwwww";   // 37 characters, as long as EVE lets a name be, and wide ones

    /// <summary>The card with rows in it, in the real settings window: three snoozes, one of them for a character with
    /// the longest name there can be, in the long pseudo-locale and at the window's smallest width. Nothing is cut off
    /// or pushed past the page, and every button has a name. (The other pages' layout test opens the window without
    /// the app, where this card is empty.)</summary>
    [Theory]
    [InlineData("en", 1240)]
    [InlineData("pseudo", 1240)]
    [InlineData("pseudo", 960)]
    [InlineData("de", 960)]
    [InlineData("ja", 960)]
    public void TheSnoozeCard_WithRows_FitsThePage(string lang, double width) => Sta.Run(() =>
    {
        Assert.Equal(37, LongestName.Length);
        using var t = new TestSettings();
        var snoozes = new EventSnoozes(() => Noon);
        // Until MultiPreview restarts: the longer of the two lines a row can say, and no clock in what is shown.
        snoozes.Snooze(LongestName, "mine_asteroid_depleted", null);
        snoozes.Snooze(LongestName, "mine_module_stopped", null);
        snoozes.Snooze(Bravo, "attack", null);
        using var h = new ShellHarness(t.Service, SurfaceHarness.Catalog(lang), width: width,
            fontLanguage: lang == "ja" ? lang : null, services: new AppServices { Snoozes = snoozes });
        h.Open(AlertsPages.EventsId);

        var editor = (SnoozesEditor)((EditorVM)h.Shell.Vm.Current!.Find(SnoozesEditor.ItemId)!).Element;
        Assert.Equal(3, editor.Shown.Count);
        Assert.Equal(3, EndButtons(editor).Count);
        Assert.All(EndButtons(editor), b => Assert.True(b.IsVisible && b.ActualWidth > 0));
        var shown = SurfaceHarness.Texts(editor).Select(x => x.Text).ToList();
        Assert.Contains(LongestName, shown);                                    // whole, on the page
        Assert.Empty(h.LayoutProblems());
        Assert.Empty(h.UnnamedControls());
        Assert.Empty(h.RawKeys());
        if (lang == "pseudo") h.SaveFullPage($"snoozes-{lang}-{width}");
    });

    [Fact]
    public void WithoutTheApp_TheCardIsEmpty_AndStillThere() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var editor = new SnoozesEditor(t.Ctx);                                  // a window opened without the app: no snoozes to show
        Assert.Empty(editor.Shown);
        editor.EndAll();
        var item = SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == SnoozesEditor.ItemId);
        Assert.Empty(item.Binds);                                               // it shows the app's state, not a setting
        Assert.Equal(AlertsPages.EventsId, SettingsRegistry.PageOf(SnoozesEditor.ItemId)!.Id);
        Assert.Equal("snoozes", HelpTopics.ForSetting(SnoozesEditor.ItemId)!.Id);
    });

    [Fact]
    public void KeepingSnoozes_IsOff_HasACard_AndAnOlderFileLoadsItOff()
    {
        Assert.False(new AppSettings().KeepAlertSnoozes);
        var card = SettingsRegistry.Settings.Single(d => d.Id == "alerts.events.keepSnoozes");
        Assert.Equal((SettingKind.Toggle, "AppSettings.KeepAlertSnoozes"), (card.Kind, card.Binds.Single()));
        Assert.Equal("snoozes", HelpTopics.ForSetting(card.Id)!.Id);
        // What "on" does is said by the restart it is about, in every language's own words.
        Assert.Contains("restart", TestStrings.English()["L.S.alerts.events.keepSnoozes.Desc"]);
        foreach (var lang in LocalizationConsistencyTests.Languages)
            Assert.False(string.IsNullOrWhiteSpace(TestStrings.Load(lang)["L.S.alerts.events.keepSnoozes.Desc"]), lang);
        // The Korean said that the snooze restarts. It is MultiPreview that restarts, as the card's title has it.
        Assert.Contains("MultiPreview를 다시 시작", TestStrings.Load("ko")["L.S.alerts.events.keepSnoozes"]);
        Assert.Contains("MultiPreview를 다시 시작", TestStrings.Load("ko")["L.S.alerts.events.keepSnoozes.Desc"]);
        Assert.DoesNotContain("일시 중지가 다시 시작", TestStrings.Load("ko")["L.S.alerts.events.keepSnoozes.Desc"]);

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()), "\\s*\"KeepAlertSnoozes\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("KeepAlertSnoozes", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.False(first.Settings.KeepAlertSnoozes);
        first.Settings.KeepAlertSnoozes = true;
        first.Save();
        var second = new SettingsService(path);
        second.Load();
        Assert.True(second.Settings.KeepAlertSnoozes);
    }

    // ── the wiring ───────────────────────────────────────────────────────────

    /// <summary>The one line no test can run: where the hub puts a toast's menu when no test stands in. At the pointer,
    /// as a thumbnail shows its menu (a no-activate window that has shown its menu so for many releases).</summary>
    [Fact]
    public void TheHub_ShowsAToastsMenuAtThePointer_AsAThumbnailDoes()
    {
        var hub = File.ReadAllText(RepoPaths.File("Views", "AlertHub.cs"));
        Assert.Contains("ShowMenu { get; set; } = menu => menu.Strip.Show(System.Windows.Forms.Cursor.Position);", hub);
        Assert.Contains("_menu.Strip.Show(Cursor.Position);", File.ReadAllText(RepoPaths.File("Views", "ThumbnailWindow.cs")));
    }

    [Fact]
    public void App_Snoozes_ListsAndKeepsThem()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        Assert.Contains("_alertHub.SnoozeRequested += (charName, alertType, length) =>", app);
        Assert.Contains("SnoozeEvent(charName, alertType, length);", app);   // FY-n3: which snoozes, and puts the thumbnail back
        Assert.Contains("_thumbnailManager.Snoozes = _snoozes;", app);
        Assert.Contains("Snoozes = _snoozes,", app);
        // The file is read only when the player turned keeping on, and never in a session whose settings did not load.
        Assert.Contains("if (_settings.LoadedSuccessfully && _settings.Settings.KeepAlertSnoozes) _snoozeFile.Load(_snoozes);", app);
        Assert.Contains("_snoozes.Changed += FollowSnoozeSwitch;", app);
        int start = app.IndexOf("private void FollowSnoozeSwitch()", StringComparison.Ordinal);
        var follow = app[start..app.IndexOf("\n    }", start, StringComparison.Ordinal)];
        Assert.Contains("!_settings.LoadedSuccessfully) return;", follow);
        Assert.Contains("_snoozeFile.Follow(_settings.Settings.KeepAlertSnoozes, _snoozes);", follow);
        int live = app.IndexOf("Action applyLiveSettings = () =>", StringComparison.Ordinal);
        Assert.Contains("FollowSnoozeSwitch();", app[live..app.IndexOf("\n        };", live, StringComparison.Ordinal)]);
    }
}
