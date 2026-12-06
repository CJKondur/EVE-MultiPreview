using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using EveMultiPreview.Models;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>Plan 4 Task 3: a thumbnail's right-click menu in the Fluent look, with spec D6 "Open ‹character›'s settings".</summary>
public class ThumbnailMenuTests
{
    /// <summary>The old menu (Views/ThumbnailWindow.cs at 9e617ba, BuildContextMenu lines 139–223): Edit label, Mute alerts
    /// with four durations and Unmute, Audio with its slider, Mute and 100%, and Close client.</summary>
    private static readonly string[] OldCommands =
    {
        ThumbnailCommands.EditLabel, ThumbnailCommands.Mute, ThumbnailCommands.Mute10, ThumbnailCommands.Mute30,
        ThumbnailCommands.Mute60, ThumbnailCommands.MuteUntil, ThumbnailCommands.Unmute, ThumbnailCommands.Audio,
        ThumbnailCommands.AudioSlider, ThumbnailCommands.AudioMute, ThumbnailCommands.Audio100, ThumbnailCommands.CloseClient,
        // #124 adds Unmute / Mute all / Unmute all beside the old Mute and 100% items
        ThumbnailCommands.AudioUnmute, ThumbnailCommands.AudioMuteAll, ThumbnailCommands.AudioUnmuteAll,
    };

    private static readonly System.DateTime Now = new(2026, 10, 8, 12, 0, 0);

    private static (ThumbnailMenu Menu, List<string> Calls) Build()
    {
        var calls = new List<string>();
        var menu = new ThumbnailMenu(
            editLabel: () => calls.Add("label"),
            mute: m => calls.Add("mute " + m),
            audio: v => calls.Add("audio " + v),
            openSettings: () => calls.Add("settings"),
            closeClient: () => calls.Add("close"));
        return (menu, calls);
    }

    private static ThumbnailMenuState State(string name = "Logi", string? system = "Jita", System.DateTime? muted = null, int volume = 80) =>
        new(name, system, muted, volume, Now);

    [Fact]
    public void ThumbnailMenu_KeepsEveryOldCommand_AndAddsD6() => Sta.Run(() =>
    {
        var (menu, _) = Build();
        using (menu)
        {
            var expected = OldCommands.Append(ThumbnailCommands.Header).Append(ThumbnailCommands.OpenSettings).Append(ThumbnailCommands.Snoozed)
                .Append(ThumbnailCommands.EndFrozen)   // IDEAS #22: shown only on a frozen client
                .Append(ThumbnailCommands.CopySystem).Append(ThumbnailCommands.Dotlan)     // P1: lookup links
                .Append(ThumbnailCommands.ZKill).Append(ThumbnailCommands.EveWho)
                .Append(ThumbnailCommands.DotlanRange)                                     // Open range on Dotlan ›
                .Concat(Enumerable.Range(0, EveMultiPreview.Services.LookupLinks.RangeClasses.Count).Select(i => ThumbnailCommands.DotlanRange + "." + i))
                .ToHashSet();
            Assert.True(expected.SetEquals(menu.CommandNames()), "Commands now: " + string.Join(", ", menu.CommandNames().OrderBy(n => n)));
        }
    });

    [Fact]
    public void EveryItem_RaisesWhatTheOldMenuRaised() => Sta.Run(() =>
    {
        var (menu, calls) = Build();
        using (menu)
        {
            menu.Refresh(State());
            foreach (var n in new[] { ThumbnailCommands.EditLabel, ThumbnailCommands.Mute10, ThumbnailCommands.Mute30, ThumbnailCommands.Mute60,
                                      ThumbnailCommands.MuteUntil, ThumbnailCommands.Unmute, ThumbnailCommands.AudioMute, ThumbnailCommands.Audio100,
                                      ThumbnailCommands.OpenSettings, ThumbnailCommands.CloseClient })
                menu.Find(n).PerformClick();
            Assert.Equal(new[] { "label", "mute 10", "mute 30", "mute 60", "mute " + int.MaxValue, "mute 0", "audio -1", "audio 100", "settings", "close" }, calls);
            Assert.True(FluentMenu.IsDestructive(menu.Find(ThumbnailCommands.CloseClient)));
        }
    });

    /// <summary>IDEAS P129: the --mute command mutes for the longest timed length the menu offers, read from the menu itself
    /// (the items that mute for a number of minutes: not Unmute, not "until I unmute").</summary>
    [Fact]
    public void LongestTimedMuteMinutes_IsTheLongestTimedLengthTheMenuOffers() => Sta.Run(() =>
    {
        var (menu, calls) = Build();
        using (menu)
        {
            menu.Refresh(State());
            foreach (var n in new[] { ThumbnailCommands.Mute10, ThumbnailCommands.Mute30, ThumbnailCommands.Mute60, ThumbnailCommands.MuteUntil, ThumbnailCommands.Unmute })
                menu.Find(n).PerformClick();
            var timed = calls.Select(c => int.Parse(c.Split(' ')[1])).Where(m => m > 0 && m != int.MaxValue).ToList();
            Assert.Equal(3, timed.Count);
            Assert.Equal(ThumbnailMenu.LongestTimedMuteMinutes, timed.Max());
        }
    });

    /// <summary>Review Focus 3: a login-screen thumbnail ("EVE", or no name yet) has no settings page to open.</summary>
    [Theory]
    [InlineData("Logi", true)]
    [InlineData("EVE", false)]
    [InlineData("", false)]
    public void OpenSettings_OnlyForACharacter(string name, bool offered) => Sta.Run(() =>
    {
        var (menu, _) = Build();
        using (menu)
        {
            menu.Refresh(State(name));
            Assert.Equal(offered, menu.Find(ThumbnailCommands.OpenSettings).Available);
            Assert.Equal(offered, ThumbnailMenu.HasCharacter(name));
            if (offered) Assert.Equal("Open Logi's settings", menu.Find(ThumbnailCommands.OpenSettings).Text);
        }
    });

    [Fact]
    public void Caption_NamesTheCharacterAndSystem() => Sta.Run(() =>
    {
        var (menu, _) = Build();
        using (menu)
        {
            menu.Refresh(State());
            Assert.Equal("Logi · Jita", menu.Find(ThumbnailCommands.Header).Text);
            menu.Refresh(State(system: null));
            Assert.Equal("Logi", menu.Find(ThumbnailCommands.Header).Text);
            menu.Refresh(State("EVE"));
            Assert.Equal("Character select", menu.Find(ThumbnailCommands.Header).Text);
        }
    });

    [Fact]
    public void MuteItem_SaysHowLongAlertsStayMuted() => Sta.Run(() =>
    {
        var (menu, _) = Build();
        using (menu)
        {
            menu.Refresh(State());
            Assert.Equal("Mute alerts", menu.Find(ThumbnailCommands.Mute).Text);
            menu.Refresh(State(muted: Now.AddMinutes(9.2)));
            Assert.Equal("Alerts muted (10 min left)", menu.Find(ThumbnailCommands.Mute).Text);
            menu.Refresh(State(muted: System.DateTime.MaxValue));
            Assert.Equal("Alerts muted until you unmute", menu.Find(ThumbnailCommands.Mute).Text);
            menu.Refresh(State(muted: Now.AddMinutes(-1)));                       // a snooze that has run out
            Assert.Equal("Mute alerts", menu.Find(ThumbnailCommands.Mute).Text);
        }
    });

    [Fact]
    public void Volume_ShowsTheClientsLevel_AndTheSliderSetsIt() => Sta.Run(() =>
    {
        var (menu, calls) = Build();
        using (menu)
        {
            menu.Refresh(State(volume: 80));
            Assert.Equal("Game volume: 80%", menu.Find(ThumbnailCommands.Audio).Text);
            Assert.Equal(80, menu.SliderValue);
            Assert.Empty(calls);                                 // opening the menu changes nothing
            menu.DragSlider(35);
            Assert.Equal(new[] { "audio 35" }, calls);
            Assert.Equal("Game volume: 35%", menu.Find(ThumbnailCommands.Audio).Text);
        }
    });

    /// <summary>#124: muted clients show "Game volume: Muted", offer Unmute (restore), and hide Mute.</summary>
    [Fact]
    public void Volume_WhenMuted_ShowsMutedLabel_AndUnmuteRestores() => Sta.Run(() =>
    {
        var (menu, calls) = Build();
        using (menu)
        {
            menu.Refresh(State(volume: 40));
            Assert.True(menu.Find(ThumbnailCommands.AudioMute).Available);
            Assert.False(menu.Find(ThumbnailCommands.AudioUnmute).Available);
            menu.Refresh(State(volume: 40) with { AudioMuted = true });
            Assert.Equal("Game volume: Muted", menu.Find(ThumbnailCommands.Audio).Text);
            Assert.False(menu.Find(ThumbnailCommands.AudioMute).Available);
            Assert.True(menu.Find(ThumbnailCommands.AudioUnmute).Available);
            menu.Find(ThumbnailCommands.AudioUnmute).PerformClick();
            Assert.Equal(new[] { "audio -2" }, calls);
        }
    });

    /// <summary>Plan 17 P1: a menu whose link opener, clipboard and name lookup are seams (no test opens a URL or touches the clipboard).</summary>
    private static (ThumbnailMenu Menu, List<string> Calls) BuildLookup(System.Func<string, long?>? characterId = null)
    {
        var calls = new List<string>();
        var menu = new ThumbnailMenu(
            editLabel: () => { }, mute: _ => { }, audio: _ => { }, openSettings: () => { }, closeClient: () => { },
            openUrl: u => calls.Add("open " + u),
            copyText: t => calls.Add("copy " + t),
            characterId: characterId ?? (n => n == "Fixture Pilot" ? 2112000001L : null));
        return (menu, calls);
    }

    private static readonly string[] LookupCommands =
        { ThumbnailCommands.CopySystem, ThumbnailCommands.Dotlan, ThumbnailCommands.ZKill, ThumbnailCommands.EveWho };

    private static string Shown(ThumbnailMenu menu) =>
        string.Join(",", LookupCommands.Where(n => menu.Find(n).Available).Select(n => n.Substring("thumb.".Length)));

    /// <summary>Review Focus 3 and 4: Copy and Dotlan need the system, the two character pages need the character's ID, the
    /// login screen gets none, and a character that is not in the name cache gets no character pages and no crash.</summary>
    [Fact]
    public void TheLookupItems_ShowWhatTheStateKnows() => Sta.Run(() =>
    {
        var (menu, _) = BuildLookup();
        using (menu)
        {
            menu.Refresh(State("Fixture Pilot", "Jita"));
            Assert.Equal("copySystem,dotlan,zkill,evewho", Shown(menu));
            menu.Refresh(State("Fixture Stranger", "Jita"));                  // not in the name cache
            Assert.Equal("copySystem,dotlan", Shown(menu));
            menu.Refresh(State("Fixture Pilot", null));                       // system not known yet
            Assert.Equal("zkill,evewho", Shown(menu));
            menu.Refresh(State("Fixture Pilot", "  "));
            Assert.Equal("zkill,evewho", Shown(menu));
            menu.Refresh(State("Fixture Pilot", new string('a', 65)));       // over-long: copyable, no Dotlan link
            Assert.Equal("copySystem,zkill,evewho", Shown(menu));
            menu.Refresh(State("EVE", "Jita"));                               // the login screen
            Assert.Equal("", Shown(menu));
            menu.Refresh(State("", "Jita"));
            Assert.Equal("", Shown(menu));
            menu.Refresh(State("Fixture Pilot", "Jita"));                     // and back: availability follows each open
            Assert.Equal("copySystem,dotlan,zkill,evewho", Shown(menu));
        }
    });

    /// <summary>The login screen has no character: even a name lookup that knew an ID for every name (including "EVE") gets none
    /// of the four items.</summary>
    [Fact]
    public void TheLookupItems_LoginScreenGetsNone_EvenIfTheLookupKnowsAnyName() => Sta.Run(() =>
    {
        var (menu, calls) = BuildLookup(_ => 2112000001L);
        using (menu)
        {
            menu.Refresh(State("EVE", "Jita"));
            Assert.Equal("", Shown(menu));
            menu.Refresh(State("", "Jita"));
            Assert.Equal("", Shown(menu));
            menu.Refresh(State("   ", "Jita"));
            Assert.Equal("", Shown(menu));
            Assert.Empty(calls);
        }
    });

    /// <summary>Open range on Dotlan ›: shown with Open system on Dotlan, one item per class in order, each opening the
    /// class's hull from the system at the Jump Drive Calibration level read at the click.</summary>
    [Fact]
    public void TheRangeSubmenu_OpensEachClassAtTheCalibrationLevel() => Sta.Run(() =>
    {
        var calls = new List<string>();
        int level = 5;
        using var menu = new ThumbnailMenu(
            editLabel: () => { }, mute: _ => { }, audio: _ => { }, openSettings: () => { }, closeClient: () => { },
            openUrl: u => calls.Add(u), copyText: _ => { }, characterId: _ => null, jumpCalibration: () => level);
        menu.Refresh(State("Fixture Pilot", null));
        Assert.False(menu.Find(ThumbnailCommands.DotlanRange).Available);   // no system, no range
        menu.Refresh(State("Fixture Pilot", "Turnur"));
        Assert.True(menu.Find(ThumbnailCommands.DotlanRange).Available);
        for (int i = 0; i < EveMultiPreview.Services.LookupLinks.RangeClasses.Count; i++) menu.Find(ThumbnailCommands.DotlanRange + "." + i).PerformClick();
        level = 3;
        menu.Find(ThumbnailCommands.DotlanRange + ".0").PerformClick();
        Assert.Equal(new[]
        {
            "https://evemaps.dotlan.net/range/Redeemer,5/Turnur",
            "https://evemaps.dotlan.net/range/Archon,5/Turnur",
            "https://evemaps.dotlan.net/range/Gaia,5/Turnur",
            "https://evemaps.dotlan.net/range/Bane,5/Turnur",
            "https://evemaps.dotlan.net/range/Rhea,5/Turnur",
            "https://evemaps.dotlan.net/range/Rorqual,5/Turnur",
            "https://evemaps.dotlan.net/range/Nyx,5/Turnur",
            "https://evemaps.dotlan.net/range/Avatar,5/Turnur",
            "https://evemaps.dotlan.net/range/Redeemer,3/Turnur",
        }, calls);
        Assert.All(calls, u => Assert.True(EveMultiPreview.Services.LookupLinks.IsAllowed(u)));
    });

    [Fact]
    public void TheLookupItems_RaiseTheirSeams() => Sta.Run(() =>
    {
        var (menu, calls) = BuildLookup();
        using (menu)
        {
            menu.Refresh(State("Fixture Pilot", "Old Man Star"));
            foreach (var n in LookupCommands) menu.Find(n).PerformClick();
            Assert.Equal(new[]
            {
                "copy Old Man Star",
                "open https://evemaps.dotlan.net/system/Old_Man_Star",
                "open https://zkillboard.com/character/2112000001/",
                "open https://evewho.com/character/2112000001",
            }, calls);
        }
    });

    [Fact]
    public void TheLookupItems_ReadTheNameCacheOnEveryOpen() => Sta.Run(() =>
    {
        long? id = null;
        var (menu, calls) = BuildLookup(_ => id);
        using (menu)
        {
            menu.Refresh(State("Fixture Late", "Jita"));
            Assert.Equal("copySystem,dotlan", Shown(menu));
            id = 77;                                                          // the name cache learned the character meanwhile
            menu.Refresh(State("Fixture Late", "Jita"));
            Assert.Equal("copySystem,dotlan,zkill,evewho", Shown(menu));
            menu.Find(ThumbnailCommands.EveWho).PerformClick();
            Assert.Equal(new[] { "open https://evewho.com/character/77" }, calls);
        }
    });

    [Fact]
    public void TheLookupItems_SitBetweenOpenSettingsAndTheCloseLine() => Sta.Run(() =>
    {
        var (menu, _) = BuildLookup();
        using (menu)
        {
            var order = menu.Strip.Items.Cast<ToolStripItem>().Select(i => i.Name).ToList();
            int settings = order.IndexOf(ThumbnailCommands.OpenSettings), copy = order.IndexOf(ThumbnailCommands.CopySystem);
            int evewho = order.IndexOf(ThumbnailCommands.EveWho), close = order.IndexOf(ThumbnailCommands.CloseClient);
            Assert.True(settings >= 0 && settings < copy && copy < evewho && evewho < close, string.Join(",", order));
        }
    });

    [Fact]
    public void TheLookupStrings_AreInNineLanguages() =>
        NewKeys.InNineLanguages("L.Ctx.CopySystem", "L.Ctx.OpenDotlan", "L.Ctx.OpenZKill", "L.Ctx.OpenEveWho");

    [Fact]
    public void TheLookupItems_ReadTheirTextFromTheCatalog() => Sta.Run(() =>
    {
        var (menu, _) = BuildLookup();
        using (menu)
        {
            menu.Refresh(State("Fixture Pilot", "Jita"));
            var en = TestStrings.English();
            Assert.Equal(en["L.Ctx.CopySystem"], menu.Find(ThumbnailCommands.CopySystem).Text);
            Assert.Equal(en["L.Ctx.OpenDotlan"], menu.Find(ThumbnailCommands.Dotlan).Text);
            Assert.Equal(en["L.Ctx.OpenZKill"], menu.Find(ThumbnailCommands.ZKill).Text);
            Assert.Equal(en["L.Ctx.OpenEveWho"], menu.Find(ThumbnailCommands.EveWho).Text);
        }
    });

    [Fact]
    public void ThumbnailMenuStrings_HaveNoEmoji() =>
        Assert.True(SurfaceHarness.SymbolsIn("L.Ctx.").Count == 0, string.Join(", ", SurfaceHarness.SymbolsIn("L.Ctx.")));

    /// <summary>Compare snapshots/phase2-thumbnail-menu.png with the reference's thumbnail menu.</summary>
    [Fact]
    public void ThumbnailMenu_Snapshot() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var (menu, _) = Build();
        using (menu)
        {
            menu.Refresh(State());
            using var bmp = MenuSnapshot.Render(menu.Strip, "phase2-thumbnail-menu");
            Assert.Equal(FluentPalette.Drawing("Fx.Flyout").ToArgb(), bmp.GetPixel(bmp.Width / 2, 1).ToArgb());
            using var mute = MenuSnapshot.Render(((ToolStripMenuItem)menu.Find(ThumbnailCommands.Mute)).DropDown, "phase2-thumbnail-mute");
        }
    });

    /// <summary>D6 end to end on the settings side: the character's page opens, in the new window, also from Simple mode.</summary>
    [Fact]
    public void D6_OpensTheCharactersPage() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SimpleMode = true;
        using var h = new ShellHarness(t.Service, ShellHarness.English());
        Assert.True(SettingsShell.OpenOn(h.Shell, CharacterPage.IdFor("Logi")));
        Assert.Equal(("character/Logi", "Logi"), (h.Shell.Vm.Current!.Page.Id, h.Shell.Vm.Current.Page.Title));
        Assert.False(t.Service.Settings.SimpleMode);
        Assert.True(SettingsShell.OpenOn(h.Shell, CharacterPage.IdFor("Scout")));   // already open: moves to the other page
        Assert.Equal("character/Scout", h.Shell.Vm.Current!.Page.Id);
    });

    /// <summary>IDEAS P80 (6): a thumbnail's open right-click menu is closed on request, and the count of open menus
    /// (NoteMenu, which the hover zoom and the enlarge read) goes down with it. Windows will not place a drop-down off
    /// the monitors, so the menu is shown fully transparent (and never activated) for the length of the test; the cursor is
    /// never read. With no menu it does nothing and does not throw.</summary>
    [Fact]
    public void CloseMenu_ClosesAnOpenMenu_AndIsHarmlessWithNone() => Sta.Run(() =>
    {
        var window = new ThumbnailWindow();
        var (menu, _) = Build();
        var field = typeof(ThumbnailWindow).GetField("_menu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        try
        {
            window.CloseMenu();                                          // no menu was ever built: nothing happens

            menu.Refresh(State());
            field.SetValue(window, menu);
            window.CloseMenu();                                          // a menu that is built but not shown: nothing happens
            Assert.False(menu.Strip.Visible);

            menu.Strip.Closed += (_, _) => window.NoteMenu(false);       // what ShowContextMenu hooks
            var before = ThumbnailWindow.MenuOpen;
            window.NoteMenu(true);
            Assert.True(ThumbnailWindow.MenuOpen);
            menu.Strip.Opacity = 0;                                      // Windows keeps a drop-down on a monitor: it is shown, fully clear and never activated
            menu.Strip.Show(new System.Drawing.Point(-30000, -30000));
            Assert.True(menu.Strip.Visible);

            window.CloseMenu();
            Assert.False(menu.Strip.Visible);
            Assert.Equal(before, ThumbnailWindow.MenuOpen);              // and it is no longer counted as open
            window.CloseMenu();                                          // twice is harmless
        }
        finally
        {
            window.NoteMenu(false);                                      // a failed assert must not leave the static count of open menus up for the next test (counts once per window)
            field.SetValue(window, null);                                // so the window does not dispose the menu a second time
            menu.Dispose();
            window.Dispose();
        }
    });

    /// <summary>IDEAS P80 (6): the manager closes the menus when an EVE client (exefile) takes the foreground, and only
    /// then: MultiPreview's own windows (the menu is one) must not close it, and a program that is neither changes nothing.
    /// The call is read from the source of the foreground handler: after the block for "neither EVE nor us", inside the
    /// branch that asks for the EVE process alone, once.</summary>
    [Fact]
    public void TheForegroundHandler_ClosesMenus_OnlyForAnEveWindow()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        var start = manager.IndexOf("private void OnForegroundOrMinimizeEvent(", System.StringComparison.Ordinal);
        var body = manager[start..manager.IndexOf("private void UpdateActiveBorders()", start, System.StringComparison.Ordinal)];

        Assert.Equal(1, body.Split("CloseMenu()").Length - 1);
        var notUs = body.IndexOf("if (!Interop.User32.IsEveOrAppProcess(proc))", System.StringComparison.Ordinal);
        var notUsEnd = body.IndexOf("_lastZOrderHwnd = IntPtr.Zero;\n            }", System.StringComparison.Ordinal);
        var eveOnly = body.IndexOf("else if (Interop.User32.IsEveProcessName(proc))", System.StringComparison.Ordinal);
        var call = body.IndexOf("t.CloseMenu();", System.StringComparison.Ordinal);
        Assert.True(notUs >= 0 && notUs < notUsEnd, "the block for a foreground that is neither EVE nor us");
        Assert.True(notUsEnd < eveOnly && eveOnly < call, "the close sits in the branch for an EVE window, after that block");
        Assert.Contains("\n            else if (Interop.User32.IsEveProcessName(proc))\n            {", body);   // chained to the same check, not a second one
        Assert.Contains("foreach (var (_, t) in _thumbnails) t.CloseMenu();", body);
    }
}
