using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Forms;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>Plan 4 Task 2: the tray menu in the Fluent look. Every old command is still there; check marks follow the live
/// state; the profile and second-thumbnail lists are rebuilt each time the menu opens; Manage profiles… opens settings on
/// App › Profiles &amp; backups.</summary>
public class TrayMenuTests
{
    /// <summary>The old menu (App.xaml.cs at 9e617ba: SetupTrayIcon lines 661–877, RebuildProfileMenu 879–896). Its
    /// disabled "EVE MultiPreview" header was a label, not a command, and is gone, as in the reference.</summary>
    private static readonly string[] OldCommands =
    {
        TrayCommands.Settings, TrayCommands.Profiles, TrayCommands.Profile, TrayCommands.Suspend, TrayCommands.Lock,
        TrayCommands.HideThumbnails, TrayCommands.ClickThrough, TrayCommands.ClientWindows, TrayCommands.SavePositions,
        TrayCommands.RestorePositions, TrayCommands.SnapToSlots, TrayCommands.CloseAll, TrayCommands.Secondary,
        TrayCommands.SecondaryCharacter, TrayCommands.Exit,
    };

    private sealed class Fake
    {
        public readonly AppSettings S = new();
        public readonly List<string> Calls = new();
        public bool Suspended, Hidden, ClickThrough, SecondaryHidden, ConfirmAnswer;

        public TrayMenuActions Actions() => new()
        {
            Settings = () => S,
            ProfileNames = () => new[] { "Default", "Mining" },
            OpenSettings = () => Calls.Add("settings"),
            OpenSettingsPage = page => Calls.Add("page " + page),
            OpenAlertHistory = () => Calls.Add("history"),
            SwitchProfile = name => Calls.Add("profile " + name),
            IsSuspended = () => Suspended,
            ToggleSuspend = () => { Suspended = !Suspended; Calls.Add("suspend"); },
            ToggleLock = () => Calls.Add("lock"),
            ThumbnailsHidden = () => Hidden,
            ToggleThumbnails = () => Calls.Add("hide"),
            ClickThroughOn = () => ClickThrough,
            ToggleClickThrough = () => Calls.Add("clickThrough"),
            SecondaryHidden = () => SecondaryHidden,
            ToggleSecondary = () => Calls.Add("hideSecondary"),
            SetSecondary = (name, on) => Calls.Add($"pip {name} {on}"),
            SavePositions = () => Calls.Add("save"),
            RestorePositions = () => Calls.Add("restore"),
            SnapToSlots = () => Calls.Add("snap"),
            ConfirmCloseAll = () => { Calls.Add("ask"); return ConfirmAnswer; },
            CloseAll = () => Calls.Add("closeAll"),
            Exit = () => Calls.Add("exit"),
        };
    }

    [Fact]
    public void TrayMenu_KeepsEveryOldCommand_AndAddsTheNewOnes() => Sta.Run(() =>
    {
        var f = new Fake();
        f.S.SecondaryThumbnails["Logi"] = new SecondaryThumbnailSettings { Enabled = 1 };
        using var tray = new TrayMenu(f.Actions());
        var expected = OldCommands.Append(TrayCommands.ManageProfiles).Append(TrayCommands.HideSecondary)
            .Append(TrayCommands.AlertHistory).Append(TrayCommands.DoNotDisturb)
            .Append(TrayCommands.HotkeySheet)   // IDEAS #16
            .Append(TrayCommands.FocusMode)     // IDEAS P124
            .Append(TrayCommands.StreamerMode)  // IDEAS #19
            .Append(TrayCommands.StatReport)    // IDEAS #20
            .Append(TrayCommands.FleetBoard)    // IDEAS #18
            .Append(TrayCommands.MuteAllAudio).Append(TrayCommands.UnmuteAllAudio)   // #124
            .ToHashSet();
        Assert.True(expected.SetEquals(tray.CommandNames()),
            "Commands now: " + string.Join(", ", tray.CommandNames().OrderBy(n => n)));
    });

    /// <summary>IDEAS #1: the alert history opens from the tray, right under Settings and the profile.</summary>
    [Fact]
    public void AlertHistory_OpensFromTheTray() => Sta.Run(() =>
    {
        var f = new Fake();
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var tray = new TrayMenu(f.Actions());
        var item = tray.Find(TrayCommands.AlertHistory);
        Assert.Equal("Alert history…", item.Text);
        Assert.Equal(FluentMenu.Glyphs.History, FluentMenu.GlyphOf(item));
        // IDEAS #9: the downtime line and its separator (hidden while the switch is off) are Items[0] and Items[1].
        Assert.Equal(4, tray.Strip.Items.IndexOf(item));                    // downtime, separator, Settings, Profile, Alert history…, then the separator
        Assert.Equal(TrayCommands.StatReport, tray.Strip.Items[5].Name);   // IDEAS #20: Session reports sits right under Alert history…
        Assert.Equal(TrayCommands.FleetBoard, tray.Strip.Items[6].Name);   // IDEAS #18: the fleet board follows Session reports
        Assert.Equal(TrayCommands.HotkeySheet, tray.Strip.Items[7].Name);  // IDEAS #16: the hotkey cheat sheet follows it
        Assert.IsType<ToolStripSeparator>(tray.Strip.Items[8]);            // and the separator comes after the four
        item.PerformClick();
        Assert.Equal(new[] { "history" }, f.Calls);
    });

    /// <summary>Review Focus 1 (Plan 4): the old items were CheckOnClick, so a pause by hotkey or from Home left the tray's
    /// mark wrong. The click only toggles the pause now: the hub follows every pause on its own (AlertHub.FollowPauseOf,
    /// IDEAS P37).</summary>
    [Fact]
    public void Pause_TogglesTheHotkeysOnly_TheHubFollowsByItself() => Sta.Run(() =>
    {
        var f = new Fake { Suspended = true };   // paused with the hotkey
        using var tray = new TrayMenu(f.Actions());
        tray.Refresh();                           // the menu opens
        Assert.True(tray.Find(TrayCommands.Suspend).Checked);
        tray.Find(TrayCommands.Suspend).PerformClick();
        Assert.Equal(new[] { "suspend" }, f.Calls);
        Assert.False(f.Suspended);
    });

    [Fact]
    public void Checks_FollowTheLiveState_WhenTheMenuOpens() => Sta.Run(() =>
    {
        var f = new Fake();
        using var tray = new TrayMenu(f.Actions());
        Assert.DoesNotContain(new[] { TrayCommands.Suspend, TrayCommands.Lock, TrayCommands.HideThumbnails, TrayCommands.ClickThrough, TrayCommands.HideSecondary },
            n => tray.Find(n).Checked);
        f.Suspended = f.Hidden = f.ClickThrough = f.SecondaryHidden = true;
        f.S.LockPositions = true;
        tray.Refresh();
        Assert.All(new[] { TrayCommands.Suspend, TrayCommands.Lock, TrayCommands.HideThumbnails, TrayCommands.ClickThrough, TrayCommands.HideSecondary },
            n => Assert.True(tray.Find(n).Checked, n));
        Assert.False(tray.Find(TrayCommands.Suspend).CheckOnClick);   // only the live state sets the mark
    });

    [Fact]
    public void EveryToggle_CallsWhatTheOldMenuCalled() => Sta.Run(() =>
    {
        var f = new Fake();
        using var tray = new TrayMenu(f.Actions());
        foreach (var n in new[] { TrayCommands.Settings, TrayCommands.Lock, TrayCommands.HideThumbnails, TrayCommands.ClickThrough,
                                  TrayCommands.HideSecondary, TrayCommands.SavePositions, TrayCommands.RestorePositions, TrayCommands.Exit })
            tray.Find(n).PerformClick();
        Assert.Equal(new[] { "settings", "lock", "hide", "clickThrough", "hideSecondary", "save", "restore", "exit" }, f.Calls);
    });

    [Fact]
    public void Profiles_ListEveryProfile_MarkTheCurrentOne_AndOfferManage() => Sta.Run(() =>
    {
        var f = new Fake();
        using var tray = new TrayMenu(f.Actions());
        var profiles = tray.Find(TrayCommands.Profiles);
        Assert.Equal("Profile: Default", profiles.Text);
        var items = profiles.DropDownItems.OfType<ToolStripMenuItem>().Where(i => i.Name == TrayCommands.Profile).ToList();
        Assert.Equal(new[] { "Default", "Mining" }, items.Select(i => i.Text));
        Assert.Equal(new[] { true, false }, items.Select(i => i.Checked));
        items[1].PerformClick();
        tray.Find(TrayCommands.ManageProfiles).PerformClick();
        Assert.Equal(new[] { "profile Mining", "page " + TrayMenu.ProfilesPageId }, f.Calls);
        Assert.NotNull(SettingsRegistry.Page(TrayMenu.ProfilesPageId));
    });

    /// <summary>The old list was built once at startup: a second thumbnail added later, or a profile switch, never showed.</summary>
    [Fact]
    public void SecondThumbnails_AreReadAgainOnEveryOpen() => Sta.Run(() =>
    {
        var f = new Fake();
        using var tray = new TrayMenu(f.Actions());
        Assert.False(tray.Find(TrayCommands.Secondary).Enabled);          // nothing to list
        f.S.SecondaryThumbnails["Logi"] = new SecondaryThumbnailSettings { Enabled = 1 };
        f.S.SecondaryThumbnails["Scout"] = new SecondaryThumbnailSettings { Enabled = 0 };
        tray.Refresh();
        var items = tray.Find(TrayCommands.Secondary).DropDownItems.OfType<ToolStripMenuItem>().ToList();
        Assert.Equal(new[] { ("Logi", true), ("Scout", false) }, items.Select(i => (i.Text ?? "", i.Checked)));
        items[0].PerformClick();
        items[1].PerformClick();
        Assert.Equal(new[] { "pip Logi False", "pip Scout True" }, f.Calls);
    });

    [Fact]
    public void ClientWindows_SnapOnlyInFixedSlots_RestoreOtherwise() => Sta.Run(() =>
    {
        var f = new Fake();
        using var tray = new TrayMenu(f.Actions());
        Assert.Equal((false, true), (tray.Find(TrayCommands.SnapToSlots).Enabled, tray.Find(TrayCommands.RestorePositions).Enabled));
        f.S.ClientPositionMode = 3;
        tray.Refresh();
        Assert.Equal((true, false), (tray.Find(TrayCommands.SnapToSlots).Enabled, tray.Find(TrayCommands.RestorePositions).Enabled));
        tray.Find(TrayCommands.SnapToSlots).PerformClick();
        Assert.Equal(new[] { "snap" }, f.Calls);
    });

    [Fact]
    public void HotkeyHints_ShowTheBoundKeys() => Sta.Run(() =>
    {
        var f = new Fake();
        f.S.SuspendHotkey = "^Pause";
        f.S.LockPositionsHotkey = "^l";
        f.S.HideSecondaryHotkey = "XButton1";
        using var tray = new TrayMenu(f.Actions());
        Assert.Equal("Ctrl + Pause", tray.Find(TrayCommands.Suspend).ShortcutKeyDisplayString);
        Assert.Equal("Ctrl + L", tray.Find(TrayCommands.Lock).ShortcutKeyDisplayString);
        Assert.Equal("Mouse 4", tray.Find(TrayCommands.HideSecondary).ShortcutKeyDisplayString);
        Assert.Null(tray.Find(TrayCommands.ClickThrough).ShortcutKeyDisplayString);   // no key: no hint
    });

    [Fact]
    public void CloseAll_AsksFirst() => Sta.Run(() =>
    {
        var f = new Fake();
        using var tray = new TrayMenu(f.Actions());
        tray.Find(TrayCommands.CloseAll).PerformClick();
        f.ConfirmAnswer = true;
        tray.Find(TrayCommands.CloseAll).PerformClick();
        Assert.Equal(new[] { "ask", "ask", "closeAll" }, f.Calls);
        Assert.True(FluentMenu.IsDestructive(tray.Find(TrayCommands.CloseAll)));
    });

    /// <summary>Issue #86: the menu re-reads its labels each time it opens, so a language change applies at once.</summary>
    [Fact]
    public void Labels_FollowTheLanguage() => Sta.Run(() =>
    {
        var f = new Fake();
        using (new SurfaceHarness(SurfaceHarness.Catalog("en")))
        {
            using var tray = new TrayMenu(f.Actions());
            Assert.Equal("Settings", tray.Find(TrayCommands.Settings).Text);
            using (new SurfaceHarness(SurfaceHarness.Catalog("de")))
            {
                tray.Refresh();
                var de = TestStrings.Load("de");
                Assert.Equal(de["L.Tray.Settings"], tray.Find(TrayCommands.Settings).Text);
                Assert.Equal(string.Format(de["L.Tray.ProfileFmt"], "Default"), tray.Find(TrayCommands.Profiles).Text);
            }
        }
    });

    [Fact]
    public void TrayStrings_HaveNoEmoji() =>
        Assert.True(SurfaceHarness.SymbolsIn("L.Tray.").Count == 0, string.Join(", ", SurfaceHarness.SymbolsIn("L.Tray.")));

    /// <summary>Compare snapshots/phase2-tray-menu.png with the reference's tray menu.</summary>
    [Fact]
    public void TrayMenu_Snapshot() => Sta.Run(() =>
    {
        var f = new Fake { Suspended = true };
        f.S.SuspendHotkey = "^Pause";
        f.S.LockPositionsHotkey = "^l";
        f.S.HideShowThumbnailsHotkey = "^h";
        f.S.ClickThroughHotkey = "^t";
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var tray = new TrayMenu(f.Actions());
        using var bmp = MenuSnapshot.Render(tray.Strip, "phase2-tray-menu");
        Assert.Equal(FluentPalette.Drawing("Fx.Flyout").ToArgb(), bmp.GetPixel(bmp.Width / 2, 1).ToArgb());
        using var profilesBmp = MenuSnapshot.Render(tray.Find(TrayCommands.Profiles).DropDown, "phase2-tray-profiles");
    });

    [Fact]
    public void OpenOn_ShowsThePage_OnlyInTheNewWindow() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SimpleMode = true;
        using var h = new ShellHarness(t.Service, ShellHarness.English());
        Assert.True(SettingsShell.OpenOn(h.Shell, TrayMenu.ProfilesPageId));
        Assert.Equal(TrayMenu.ProfilesPageId, h.Shell.Vm.Current!.Page.Id);
        Assert.True(t.Service.Settings.SimpleMode);                       // App pages are part of Simple mode
        Assert.False(SettingsShell.OpenOn(h.Shell, null));                // plain Settings: stays where it is
        Assert.Equal(TrayMenu.ProfilesPageId, h.Shell.Vm.Current!.Page.Id);
        Assert.False(SettingsShell.OpenOn(new Window(), TrayMenu.ProfilesPageId));   // the old window has no pages
    });

    /// <summary>Raises the strip's Opening event, as the NotifyIcon does on a right-click (OnOpening is protected).</summary>
    private static void RaiseOpening(ContextMenuStrip strip) =>
        typeof(ToolStripDropDown).GetMethod("OnOpening", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(strip, new object[] { new System.ComponentModel.CancelEventArgs() });

    /// <summary>Pins the hook the live-state fixes depend on: opening the menu runs Refresh.</summary>
    [Fact]
    public void OpeningTheMenu_RunsRefresh() => Sta.Run(() =>
    {
        var f = new Fake();
        using var tray = new TrayMenu(f.Actions());
        Assert.False(tray.Find(TrayCommands.Suspend).Checked);
        f.Suspended = true;                       // a hotkey pause while the menu was closed
        RaiseOpening(tray.Strip);
        Assert.True(tray.Find(TrayCommands.Suspend).Checked);
    });

    /// <summary>An exception on Opening reaches WinForms' own modal Quit dialog: Refresh must swallow and log it.</summary>
    [Fact]
    public void Refresh_DoesNotThrow_WhenAReadFails() => Sta.Run(() =>
    {
        var f = new Fake();
        var actions = f.Actions();
        bool fail = false;
        var tray = new TrayMenu(new TrayMenuActions { Settings = () => fail ? throw new System.InvalidOperationException("boom") : f.S });
        using (tray)
        {
            fail = true;
            RaiseOpening(tray.Strip);              // must not throw
            tray.Refresh();
        }
    });

    /// <summary>Rebuilding the lists disposes the old items (they were only cleared before).</summary>
    [Fact]
    public void Refresh_DisposesTheOldListItems() => Sta.Run(() =>
    {
        var f = new Fake();
        f.S.SecondaryThumbnails["Logi"] = new SecondaryThumbnailSettings { Enabled = 1 };
        using var tray = new TrayMenu(f.Actions());
        var oldProfile = tray.Find(TrayCommands.Profile);
        var oldPip = tray.Find(TrayCommands.SecondaryCharacter);
        bool profileGone = false, pipGone = false;
        oldProfile.Disposed += (_, _) => profileGone = true;
        oldPip.Disposed += (_, _) => pipGone = true;
        tray.Refresh();
        Assert.True(profileGone);
        Assert.True(pipGone);
        Assert.NotSame(oldProfile, tray.Find(TrayCommands.Profile));
    });

    /// <summary>IDEAS #55: the tooltip counts handled errors in the player's language and never passes Windows' 127
    /// characters, past which NotifyIcon.Text throws.</summary>
    [Fact]
    public void Tooltip_CountsErrors_AndFitsWindowsLimit() => Sta.Run(() =>
    {
        var before = LocalizationService.DetachedStrings;
        try
        {
            LocalizationService.DetachedStrings = _ => null;                       // the English fallbacks
            Assert.Equal("EVE MultiPreview", TrayMenu.TooltipText(false, 0));
            Assert.Equal("⏸ EVE MultiPreview (SUSPENDED)\nErrors handled: 3. See App settings › Diagnostics.", TrayMenu.TooltipText(true, 3));

            using var icon = new NotifyIcon();
            foreach (var lang in new[] { "pseudo" }.Concat(LocalizationConsistencyTests.Languages))
            {
                var catalog = SurfaceHarness.Catalog(lang);
                LocalizationService.DetachedStrings = key => catalog.TryGetValue(key, out var text) ? text : null;
                var tip = TrayMenu.UncutTooltipText(true, int.MaxValue);       // the longest, before the cut
                Assert.True(tip.Length <= TrayMenu.TooltipMax, lang + ": " + tip.Length);
                icon.Text = TrayMenu.TooltipText(true, int.MaxValue);                                                     // throws past 127
            }
        }
        finally { LocalizationService.DetachedStrings = before; }
    });
}
