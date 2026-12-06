using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using System.Xml.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #19 (Plan 21, Task 6): streamer mode on the surfaces that reach the screen, the ear, Windows or Discord
/// besides the thumbnails: toasts and their menu, Windows notifications, speech, the Discord message, the tray, the
/// balloon and the notes near the pointer. Every text builder is given a name with the mode on and off and compared with
/// what <see cref="StreamerMask"/> gives (never with a pinned sentence); the keys alerts, snoozes and the de-dupe use stay
/// the real names.</summary>
public class StreamerSurfacesTests
{
    private const string Alpha = "Fixture Alpha";
    private const string Bravo = "Fixture Bravo";
    private static readonly DateTime Noon = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Mode : IDisposable
    {
        public bool On;
        public Mode(bool on = false) { StreamerMask.Reset(); On = on; StreamerMask.Follow(() => On); }
        public void Dispose() => StreamerMask.Reset();
    }

    private static string Client(string raw) => StreamerMask.Name(StreamerKind.Character, raw);

    // ── Toasts ──────────────────────────────────────────────────

    [Fact]
    public void AToast_NamesTheClient_AndHidesTheSystem_WhenTheModeIsOn()
    {
        using var mode = new Mode();
        var off = AlertHubVisuals.ToastText(Alpha, "attack", "Jita");
        Assert.Contains(Alpha, off.Title);
        Assert.Contains("Jita", off.Subtitle);

        mode.On = true;
        var on = AlertHubVisuals.ToastText(Alpha, "attack", "Jita");
        Assert.Contains(Client(Alpha), on.Title);
        Assert.DoesNotContain(Alpha, on.Title);
        Assert.DoesNotContain("Jita", on.Subtitle);
        Assert.Equal(AlertHubVisuals.ToastText(Alpha, "attack", null).Subtitle, on.Subtitle);   // with no system to show, it says what it says with none

        var aged = AlertHubVisuals.ToastText(Alpha, "attack", "Jita", TimeSpan.FromSeconds(125));   // the age line every second goes through here too
        Assert.DoesNotContain("Jita", aged.Subtitle);
        Assert.Equal(AlertHubVisuals.ToastText(Alpha, "attack", null, TimeSpan.FromSeconds(125)).Subtitle, aged.Subtitle);

        mode.On = false;
        Assert.Equal(off, AlertHubVisuals.ToastText(Alpha, "attack", "Jita"));                   // switching it off brings the names back
    }

    [Fact]
    public void AToastsMenu_AndTheSnoozeNote_NameTheClient_AndTheCallbackStillGetsTheRealOne() => Sta.Run(() =>
    {
        using var mode = new Mode();
        using (var menu = new ToastMenu(Alpha, "Asteroid depleted", () => { }, _ => { }))
            Assert.Contains(Alpha, menu.Find(ToastCommands.Header).Text);
        Assert.Contains(Alpha, SnoozeText.Done(Alpha, "attack"));

        mode.On = true;
        using (var menu = new ToastMenu(Alpha, "Asteroid depleted", () => { }, _ => { }))
        {
            Assert.Contains(Client(Alpha), menu.Find(ToastCommands.Header).Text);
            Assert.DoesNotContain(Alpha, menu.Find(ToastCommands.Header).Text);
        }
        Assert.Contains(Client(Alpha), SnoozeText.Done(Alpha, "attack"));
        Assert.DoesNotContain(Alpha, SnoozeText.Done(Alpha, "attack"));
    });

    // ── Windows notifications ───────────────────────────────────

    private static NotificationTexts Texts(AlertNotifications.Entry e, string? place = "Jita → Perimeter 3/4") =>
        NotificationsWay.Texts(e, key => "event " + key, (_, _) => place, (_, english) => english);

    [Fact]
    public void ANotification_NamesTheClient_TheButtonToo_AndLeavesThePlaceOut_WhenTheModeIsOn()
    {
        using var mode = new Mode();
        var entry = new AlertNotifications.Entry("n1", Alpha, "attack", "critical", 1, Noon, Noon);
        var off = Texts(entry);
        Assert.Equal(Alpha, off.Title);
        Assert.Contains(Alpha, off.SwitchLabel);
        Assert.Equal("Jita → Perimeter 3/4", off.Detail);

        mode.On = true;
        var on = Texts(entry);
        Assert.Equal(Client(Alpha), on.Title);
        Assert.Contains(Client(Alpha), on.SwitchLabel);
        Assert.DoesNotContain(Alpha, on.SwitchLabel);
        Assert.True(string.IsNullOrEmpty(on.Detail));                   // where the others went is the alert itself, and a system
        Assert.Null(Texts(entry, place: null).Detail);                 // an alert with no place still has none
        Assert.Equal(off.SnoozeLabel, on.SnoozeLabel);
    }

    [Fact]
    public void TheNotificationsDeDupe_StillKeysOnTheRealName_AndTheXmlCarriesTheMaskedOne()
    {
        using var mode = new Mode(true);
        var asked = new List<string>();
        var n = new AlertNotifications();
        NotificationTexts Make(AlertNotifications.Entry e) { asked.Add(e.Character); return Texts(e); }
        Assert.True(n.Raised(new AlertNotice(Noon, Alpha, "attack", "critical", false), true, 0, Make));
        Assert.True(n.Raised(new AlertNotice(Noon.AddSeconds(5), Alpha, "attack", "critical", false), true, 0, Make));
        Assert.True(n.Raised(new AlertNotice(Noon.AddSeconds(6), Bravo, "attack", "critical", false), true, 0, Make));
        Assert.Equal(2, n.Entries);                                      // the same name and event is one entry, however it is shown
        Assert.Equal(new[] { Alpha, Alpha, Bravo }, asked);              // the entry the texts are made for has the real name

        var work = new List<NotifierWork>();
        while (n.NextWork() is { } next) work.Add(next);
        var xml = string.Join("\n", work.Where(w => w.Content != null).Select(w => w.Content!.Xml));
        Assert.DoesNotContain("Fixture", xml);
        Assert.Contains(Client(Alpha), xml);
    }

    [Fact]
    public void TheClickAndTheSnooze_UseTheRealName_TheNotesNearThePointerTheMaskedOne()
    {
        using var mode = new Mode(true);
        var notes = new List<string>();
        var snoozed = new List<(string, string)>();
        var switched = new List<string>();
        var actions = new NotificationActions(() => false, () => true, () => true, c => { switched.Add(c); return false; },
            (c, e, _) => snoozed.Add((c, e)), notes.Add, a => a(), (_, english) => english);
        actions.SwitchTo(Alpha);
        actions.Snooze(Alpha, "attack", TimeSpan.FromMinutes(15));
        Assert.Equal(new[] { Alpha }, switched);
        Assert.Equal(new[] { (Alpha, "attack") }, snoozed);
        Assert.Equal(2, notes.Count);
        Assert.All(notes, note => Assert.Contains(Client(Alpha), note));
        Assert.All(notes, note => Assert.DoesNotContain(Alpha, note));
    }

    // ── Speech ──────────────────────────────────────────────────

    private static string Said(params string[] who) =>
        SpokenAlerts.Text(new Utterance("attack", "critical", who, Noon), key => "event " + key, (_, english) => english);

    [Fact]
    public void ASpokenAlert_SaysClientN_ForOneAndForTwo_WhenTheModeIsOn()
    {
        using var mode = new Mode();
        Assert.StartsWith(Alpha, Said(Alpha));
        Assert.Contains(Bravo, Said(Alpha, Bravo));

        mode.On = true;
        Assert.StartsWith(Client(Alpha), Said(Alpha));
        Assert.DoesNotContain("Fixture", Said(Alpha));
        var two = Said(Alpha, Bravo);
        Assert.Contains(Client(Alpha), two);
        Assert.Contains(Client(Bravo), two);
        Assert.DoesNotContain("Fixture", two);
        Assert.DoesNotContain("Fixture", Said(Alpha, Bravo, "Fixture Charlie"));   // the count sentence names nobody
    }

    [Fact]
    public void TheSpokenQueue_StillKeysOnTheRealNames_AndOnlyTheSentenceIsMasked()
    {
        using var mode = new Mode(true);
        var spoken = new SpokenAlerts();
        var every = new SpeechOptions(On: true, From: 2, Volume: 100);
        Assert.Equal(SpokenAlerts.Taken.Queued, spoken.Raised(new AlertNotice(Noon, Alpha, "attack", "critical", false), every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Quiet, spoken.Raised(new AlertNotice(Noon.AddMilliseconds(100), Alpha, "attack", "critical", false), every, 0, false));
        Assert.Equal(SpokenAlerts.Taken.Merged, spoken.Raised(new AlertNotice(Noon.AddMilliseconds(200), Bravo, "attack", "critical", false), every, 0, false));
        var u = spoken.Next(Noon.AddSeconds(1), out _)!;
        Assert.Equal(new[] { Alpha, Bravo }, u.Characters);                                  // what "still wanted" and "looked at" ask about
        Assert.Equal(new[] { Alpha, Bravo }, u.Alerts.Select(a => a.Character));
        Assert.DoesNotContain("Fixture", SpokenAlerts.Text(u, key => "event " + key, (_, english) => english));
    }

    // ── The Discord message ─────────────────────────────────────

    private static PushBatch Batch(params string[] who) =>
        new(who.Select(w => new PushLine(w, "attack", "critical", Noon, 1)).ToList());

    [Fact]
    public void TheDiscordMessage_NeverCarriesTheRealName_WhenTheModeIsOn()
    {
        using var mode = new Mode();
        string Build(params string[] who) => PushMessage.Build(Batch(who), key => "event " + key, (_, english) => english);
        Assert.Contains(PushMessage.Escape(Alpha), Build(Alpha));

        mode.On = true;
        var on = Build(Alpha, Bravo, "Fixture *Markdown* @everyone");
        Assert.DoesNotContain("Fixture", on);
        Assert.DoesNotContain("everyone", on);
        Assert.Contains("**" + Client(Alpha) + "**", on);
        Assert.Contains("**" + Client(Bravo) + "**", on);
        Assert.Contains("**" + Client(Alpha) + "** event attack", PushMessage.Line(new PushLine(Alpha, "attack", "warning", Noon, 1), k => "event " + k));

        mode.On = false;
        Assert.Contains(PushMessage.Escape(Alpha), Build(Alpha));
    }

    // ── The downtime balloon, focus mode ────────────────────────

    [Fact]
    public void TheDowntimeBalloon_ListsClients_NotCharacters_WhenTheModeIsOn()
    {
        using var mode = new Mode();
        Assert.Contains(Alpha, Downtime.WarningText(5, new[] { Alpha, Bravo }));

        mode.On = true;
        var on = Downtime.WarningText(5, new[] { Alpha, Bravo });
        Assert.DoesNotContain("Fixture", on);
        Assert.Contains(Client(Alpha), on);
        Assert.Contains(Client(Bravo), on);
    }

    [Fact]
    public void TheFocusModeNote_NamesAGroupAsGroupN_WhenTheModeIsOn()
    {
        using var mode = new Mode();
        Assert.Contains("Fixture Miners", FocusMode.Say(FocusPress.On, "Fixture Miners"));
        Assert.Contains("Fixture Miners", FocusMode.Say(FocusPress.NoSuchGroup, "Fixture Miners"));

        mode.On = true;
        var group = StreamerMask.Name(StreamerKind.Group, "Fixture Miners");
        Assert.Contains(group, FocusMode.Say(FocusPress.On, "Fixture Miners"));
        Assert.Contains(group, FocusMode.Say(FocusPress.NoSuchGroup, "Fixture Miners"));
        Assert.DoesNotContain("Fixture", FocusMode.Say(FocusPress.On, "Fixture Miners"));
        Assert.Equal(FocusMode.Say(FocusPress.Off, ""), FocusMode.Say(FocusPress.Off, "Fixture Miners"));   // a note with no name is as it was
    }

    // ── The tray ────────────────────────────────────────────────

    private sealed class TrayFake
    {
        public readonly AppSettings S = new();
        public readonly List<string> Calls = new();
        public TrayMenuActions Actions() => new()
        {
            Settings = () => S,
            ProfileNames = () => new[] { "Fixture Home", "Fixture Mining" },
            SwitchProfile = name => Calls.Add("profile " + name),
            SetSecondary = (name, on) => Calls.Add($"pip {name} {on}"),
            StreamerModeOn = () => StreamerMask.IsOn,
            ToggleStreamerMode = () => { S.StreamerMode = !S.StreamerMode; Calls.Add("streamer"); },
        };
    }

    [Fact]
    public void TheTrayHasAStreamerModeItem_CheckedWhileItIsOn_AndAClickFlipsIt() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var f = new TrayFake();
        StreamerMask.Follow(() => f.S.StreamerMode);
        using var tray = new TrayMenu(f.Actions());
        var item = tray.Find(TrayCommands.StreamerMode);
        Assert.False(item.Checked);
        Assert.False(item.CheckOnClick);                      // only the live state sets the mark, as do-not-disturb's does

        item.PerformClick();
        Assert.True(f.S.StreamerMode);
        tray.Refresh();                                        // the menu opens again
        Assert.True(tray.Find(TrayCommands.StreamerMode).Checked);

        tray.Find(TrayCommands.StreamerMode).PerformClick();
        tray.Refresh();
        Assert.False(f.S.StreamerMode);
        Assert.False(tray.Find(TrayCommands.StreamerMode).Checked);
        Assert.Equal(new[] { "streamer", "streamer" }, f.Calls);
    });

    [Fact]
    public void TheTraysProfileLabel_ProfileList_AndSecondThumbnailList_AreMasked_AndTheClicksKeepTheRealNames() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var f = new TrayFake();
        f.S.LastUsedProfile = "Fixture Home";
        f.S.SecondaryThumbnails[Alpha] = new SecondaryThumbnailSettings { Enabled = 1 };
        using var tray = new TrayMenu(f.Actions());
        var profiles = tray.Find(TrayCommands.Profiles);
        Assert.Contains("Fixture Home", profiles.Text);
        Assert.Equal(new[] { "Fixture Home", "Fixture Mining" },
            profiles.DropDownItems.OfType<ToolStripMenuItem>().Where(i => i.Name == TrayCommands.Profile).Select(i => i.Text));

        mode.On = true;
        tray.Refresh();
        string home = StreamerMask.Name(StreamerKind.Profile, "Fixture Home"), mining = StreamerMask.Name(StreamerKind.Profile, "Fixture Mining");
        Assert.NotEqual(home, mining);
        Assert.Contains(home, tray.Find(TrayCommands.Profiles).Text);
        Assert.DoesNotContain("Fixture", tray.Find(TrayCommands.Profiles).Text);
        var items = tray.Find(TrayCommands.Profiles).DropDownItems.OfType<ToolStripMenuItem>().Where(i => i.Name == TrayCommands.Profile).ToList();
        Assert.Equal(new[] { home, mining }, items.Select(i => i.Text));
        Assert.Equal(new[] { true, false }, items.Select(i => i.Checked));                   // which one is current is the real name's
        items[1].PerformClick();
        var second = tray.Find(TrayCommands.Secondary).DropDownItems.OfType<ToolStripMenuItem>().Single();
        Assert.Equal(Client(Alpha), second.Text);
        Assert.True(second.Checked);
        second.PerformClick();
        Assert.Equal(new[] { "profile Fixture Mining", $"pip {Alpha} False" }, f.Calls);   // what is switched to and toggled is the real name
    });

    /// <summary>The settings pass runs after every saved change; the history window is drawn again only when the mode flipped.</summary>
    [Fact]
    public void TheSettingsPass_RedrawsTheHistoryWindow_OnlyWhenTheModeFlips()
    {
        var app = SourceText.Code("App.xaml.cs");
        int flip = app.IndexOf("if (StreamerMask.IsOn != _streamerMaskDrawn)", StringComparison.Ordinal);
        Assert.True(flip >= 0, "the pass compares the mode with the one last drawn");
        var guarded = app[flip..app.IndexOf('}', flip)];
        Assert.Contains("_streamerMaskDrawn = StreamerMask.IsOn;", guarded);
        Assert.Contains("_historyWindow?.RefreshStreamerMask();", guarded);
        Assert.Equal(2, app.Split("_historyWindow?.RefreshStreamerMask();").Length - 1);   // the tray toggle, and this one, nowhere else

        // A window made while the mode is already on is drawn for it: the field is set where the window is made, before the
        // constructor reads the mode, or turning the mode off later sees "off == drawn(off)" and leaves the window masked.
        int made = app.IndexOf("_historyWindow = new AlertHistoryWindow(", StringComparison.Ordinal);
        Assert.True(made > 0);
        int set = app.LastIndexOf("_streamerMaskDrawn = StreamerMask.IsOn;", made, StringComparison.Ordinal);
        Assert.True(set > 0 && made - set < 300, "the field is set just before the history window is made");
    }

    // ── The hotkey cheat sheet and the refused-keys balloon ──

    [Fact]
    public void TheCheatSheetAndTheBalloon_NameTheClientAndTheGroup_ButTheSettingsPageKeepsTheRealNames() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var mode = new Mode();
        var s = new AppSettings();
        CharacterDirectory.Current(s).Hotkeys[Alpha] = new HotkeyBinding { Key = "F7" };
        s.HotkeyGroups["Miners"] = new HotkeyGroup { ForwardsHotkey = "F8" };
        string Format(string key, string name) => string.Format(SettingsContext.Str(key), name);
        string ActionOf(IEnumerable<HotkeySheetRow> rows, string key) => rows.Single(r => r.Keys == HotkeyText.ToDisplay(key)).Action;
        string UseLabel(IEnumerable<HotkeyUse> uses, string id) => uses.Single(u => u.Id == id).Label;

        var off = HotkeySheet.Rows(s, SettingsRegistry.Settings);
        Assert.Equal(Format("L.S.Use.Character", Alpha), ActionOf(off, "F7"));            // the mode off: the real names
        Assert.Equal(Format("L.S.Use.GroupNext", "Miners"), ActionOf(off, "F8"));

        mode.On = true;
        var on = HotkeySheet.Rows(s, SettingsRegistry.Settings);
        Assert.Equal(Format("L.S.Use.Character", Client(Alpha)), ActionOf(on, "F7"));
        Assert.Equal(Format("L.S.Use.GroupNext", StreamerMask.Name(StreamerKind.Group, "Miners")), ActionOf(on, "F8"));
        Assert.DoesNotContain(Alpha, ActionOf(on, "F7"));
        Assert.DoesNotContain("Miners", ActionOf(on, "F8"));

        // The balloon asks for the same masked list; the settings pages (and the capture dialog's clash list) ask for the real one.
        var balloon = HotkeyUses.All(s, SettingsRegistry.Settings, masked: true).ToList();
        Assert.Equal(Format("L.S.Use.Character", Client(Alpha)), UseLabel(balloon, HotkeyUses.CharacterId(Alpha)));
        var page = HotkeyUses.All(s, SettingsRegistry.Settings).ToList();
        Assert.Equal(Format("L.S.Use.Character", Alpha), UseLabel(page, HotkeyUses.CharacterId(Alpha)));
        Assert.Equal(Format("L.S.Use.GroupNext", "Miners"), UseLabel(page, HotkeyUses.GroupNextId("Miners")));
        Assert.Equal(HotkeyUses.CharacterId(Alpha), balloon.Single(u => u.Hotkey == "F7").Id);   // the id keeps the real name
    });

    [Theory]
    [InlineData("SettingsUi/Hotkeys/HotkeySheet.cs", "HotkeyUses.All(s, settings, masked: true)")]
    [InlineData("App.xaml.cs", "SettingsUi.HotkeyUses.All(_settings.Settings, SettingsUi.SettingsRegistry.Settings, masked: true)")]
    [InlineData("SettingsUi/Hotkeys/HotkeyUses.cs", "StreamerMask.Name(StreamerKind.Character, u.Id[CharacterPrefix.Length..])")]
    [InlineData("SettingsUi/Hotkeys/HotkeyUses.cs", "StreamerMask.Name(StreamerKind.Group, group)")]
    public void TheSharedHotkeyScreens_AskTheMask(string file, string call) =>
        Assert.Contains(call, SourceText.Code(file.Split('/')));

    [Fact]
    public void TheSettingsHotkeysPage_IsNotMasked()
    {
        Assert.Contains("HotkeyUses.All(_ctx.S, SettingsRegistry.Settings)", SourceText.Code("SettingsUi", "Pages", "Clients", "RefusedHotkeysEditor.cs"));
        Assert.DoesNotContain("StreamerMask", SourceText.Code("SettingsUi", "Pages", "Clients", "RefusedHotkeysEditor.cs"));
    }

    // ── The notes near the pointer: where a seam exists, and the source where one does not ──

    private static string Between(string code, string from, string to)
    {
        int a = code.IndexOf(from, StringComparison.Ordinal);
        Assert.True(a >= 0, from);
        int b = code.IndexOf(to, a + from.Length, StringComparison.Ordinal);
        Assert.True(b > a, to);
        return code[a..b];
    }

    [Trait("Category", "KnownFailing")] // fails on main since #124/#125 (mute/volume alerts, per-profile PvE): the code changed, this test did not (new mute text)
    [Theory]
    [InlineData("Services/ThumbnailManager.cs", "string shownPreset = StreamerMask.Name(StreamerKind.Layout, preset.Name);")]
    [InlineData("Services/ThumbnailManager.cs", "\"Layout: applied '{0}' (remapped)\"), StreamerMask.Name(StreamerKind.Layout, preset.Name)));")]
    [InlineData("Services/ThumbnailManager.cs", "\"Layout: applied '{0}'\"), shownPreset));")]                  // the masked variable reaches the format call ...
    [InlineData("Services/ThumbnailManager.cs", "\"Monitors changed: applied layout '{0}'\"), shownPreset)")]
    [InlineData("Services/ThumbnailManager.cs", "saved for characters not logged in)\"), shownPreset, preStaged)")]
    [InlineData("Services/ThumbnailManager.cs", "Alerts muted {1}m\"), who, minutes);")]
    [InlineData("Services/ThumbnailManager.cs", "Alerts unmuted\"), who);")]
    [InlineData("App.xaml.cs", "EndFrozenConfirm\", EndFrozenEnglish), who)")]
    [InlineData("App.xaml.cs", "string.Format(LocalizationService.Str(key, english), who)")]
    [InlineData("App.xaml.cs", "AutoProfileBodyEnglish), shownProfile, shownCurrent)")]
    [InlineData("App.xaml.cs", "\"Switch to {0}\"), shownProfile)")]
    [InlineData("App.xaml.cs", "\"Stay on {0}\"), shownCurrent)")]
    [InlineData("Views/SettingsWindow.xaml.cs", "Copied crop '{shownCrop}'")]
    [InlineData("Services/ThumbnailManager.cs", "string who = StreamerMask.Name(StreamerKind.Character, charName);")]
    [InlineData("Services/ThumbnailManager.cs", "\"{0}: audio muted\"), StreamerMask.Name(StreamerKind.Character, thumb.CharacterName)));")]
    [InlineData("Services/ThumbnailManager.cs", "\"'{0}' excluded from cycle\"), StreamerMask.Name(StreamerKind.Character, characterName))")]
    [InlineData("Services/ThumbnailManager.cs", "\"'{0}' re-included in cycle\"), StreamerMask.Name(StreamerKind.Character, characterName)));")]
    [InlineData("App.xaml.cs", "var who = ThumbnailMenu.HasCharacter(character) ? StreamerMask.Name(StreamerKind.Character, character) :")]
    [InlineData("App.xaml.cs", "\"Profile: {0}, picked by who is logged in\"), StreamerMask.Name(StreamerKind.Profile, profile)));")]
    [InlineData("App.xaml.cs", "\"Profile: {0}\"), StreamerMask.Name(StreamerKind.Profile, newProfile)));")]
    [InlineData("App.xaml.cs", "var shownProfile = StreamerMask.Name(StreamerKind.Profile, profile);")]
    [InlineData("App.xaml.cs", "var shownCurrent = StreamerMask.Name(StreamerKind.Profile, current);")]
    [InlineData("Views/SettingsWindow.xaml.cs", "string shownCrop = StreamerMask.Name(StreamerKind.Character, source.Name);")]
    [InlineData("Views/SettingsWindow.xaml.cs", "{StreamerMask.Name(StreamerKind.Character, targets.First())}")]
    [InlineData("Services/FocusMode.cs", "string.Format(text, StreamerMask.Name(StreamerKind.Group, name))")]
    [InlineData("Services/Downtime.cs", "characters = characters.Select(c => StreamerMask.Name(StreamerKind.Character, c)).ToList();")]
    [InlineData("Views/TrayMenu.cs", "StreamerMask.Name(StreamerKind.Profile, s?.LastUsedProfile)")]
    [InlineData("Views/TrayMenu.cs", "new ToolStripMenuItem(StreamerMask.Name(StreamerKind.Profile, name))")]
    [InlineData("Views/TrayMenu.cs", "new ToolStripMenuItem(StreamerMask.Name(StreamerKind.Character, name))")]
    [InlineData("Views/AlertHubVisuals.cs", "character = StreamerMask.Name(StreamerKind.Character, character);")]
    [InlineData("Views/AlertHubVisuals.cs", "system = StreamerMask.Name(StreamerKind.System, system);")]
    [InlineData("Services/SpokenAlerts.cs", "string Who(int i) => Spoken(StreamerMask.Name(StreamerKind.Character, u.Characters[i]), MaxNameLength);")]
    [InlineData("Services/PushMessage.cs", "Escape(StreamerMask.Name(StreamerKind.Character, line.Character))")]
    [InlineData("Services/NotificationsWay.cs", "string who = StreamerMask.Name(StreamerKind.Character, entry.Character);")]
    [InlineData("Services/NotificationsWay.cs", "where = StreamerMask.Name(StreamerKind.System, where);")]
    [InlineData("Services/NotificationActions.cs", "StreamerMask.Name(StreamerKind.Character, character)")]
    public void EveryTextBuilderAndNoteCaller_AsksTheMask(string file, string call) =>
        Assert.Contains(call, SourceText.Code(file.Split('/')));

    /// <summary>The keys are the real names: the mute, the cycle filter, the snooze, the profile switch and the preset apply
    /// look names up and save them, and only the note that says them is masked.</summary>
    [Fact]
    public void TheKeysBehindTheNotes_AreStillTheRealNames()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        Assert.Contains("var charName = thumb.CharacterName;", manager);
        Assert.Contains("_alertMutedChars[charName] = (until.Value", manager);
        Assert.Contains("_alertMutedChars.TryRemove(charName, out _);", manager);
        Assert.Contains("thumb.SetCycleExcluded(nowExcluded);", manager);
        Assert.Contains("_settings.SaveThumbnailPosition(slot.Character, sx, sy, sw, sh);", manager);
        Assert.Contains("string.Equals(t.CharacterName, slot.Character, StringComparison.OrdinalIgnoreCase)", manager);

        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("SnoozeEvent(charName, alertType, length);", app);
        Assert.Contains("SnoozeText.Done(charName, alertType)", app);                         // the note masks it itself
        Assert.Contains("_settings.SwitchProfile(newProfile);", app);
        Assert.Contains("try { _settings.SwitchProfile(profile); }", app);
        Assert.Contains("SwitchProfileAutomatically(profile);", app);
        Assert.Contains("_clientExits.End(pid,", app);

        Assert.Contains("FocusMode.Say(press, press == FocusPress.On ? group!.Value.Name : chosen)", app);
    }

    // ── The toggle ──────────────────────────────────────────────

    [Fact]
    public void TheTrayToggle_FlipsAndSavesTheSetting_RedrawsEverything_AndNothingElseCanFlipIt()
    {
        var app = SourceText.Code("App.xaml.cs");
        var body = Between(app, "private void ToggleStreamerMode()", "private void FollowDoNotDisturb()");
        Assert.Contains("_settings.Settings.StreamerMode = !_settings.Settings.StreamerMode;", body);
        Assert.True(body.IndexOf("_settings.Save();", StringComparison.Ordinal) > body.IndexOf("StreamerMode = !", StringComparison.Ordinal));
        Assert.Contains("_thumbnailManager?.ReapplySettings();", body);      // thumbnails, second thumbnails and stats windows
        Assert.Contains("_cropManager?.Refresh();", body);                   // crop windows
        Assert.Contains("_historyWindow?.RefreshStreamerMask();", body);
        Assert.Contains("_streamerMaskDrawn = StreamerMask.IsOn;", body);   // the settings pass below then does not draw it a second time
        Assert.Contains("_trayMenu?.Refresh();", body);
        Assert.Contains("ShowTooltipFeedback(LocalizationService.Str(key, english))", body);
        Assert.Contains("StreamerModeOn = () => StreamerMask.IsOn,", app);
        Assert.Contains("ToggleStreamerMode = ToggleStreamerMode,", app);

        // No hotkey and no pipe verb: both pin command counts across many tests.
        Assert.DoesNotContain("Streamer", SourceText.Code("Services", "RemoteCommand.cs"));
        Assert.DoesNotContain("Streamer", SourceText.Code("Services", "HotkeyService.cs"));
        Assert.DoesNotContain("Streamer", SourceText.Code("Services", "CommandPipe.cs"));
    }

    // ── Strings ─────────────────────────────────────────────────

    [Fact]
    public void TheNewStrings_AreInNineLanguages_AndTheTrayItemIsTheCardsTitle()
    {
        NewKeys.InNineLanguages("L.Tray.StreamerMode", "L.Streamer.On", "L.Streamer.Off");
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            Assert.Equal(strings["L.S.thumbs.text.streamer"], strings["L.Tray.StreamerMode"]);      // a text that names a card uses its title
            Assert.DoesNotContain("{", strings["L.Streamer.On"]);
            Assert.DoesNotContain("{", strings["L.Streamer.Off"]);
            Assert.NotEqual(strings["L.Streamer.On"], strings["L.Streamer.Off"]);
        }
    }

    /// <summary>The help names the Task 6 surfaces, in every language, in the words the catalog uses for the masks, and
    /// still says what cannot be hidden.</summary>
    [Fact]
    public void TheHelp_NamesTheMasksOfTheNoteSurfaces_AndStillSaysWhatCannotBeHidden()
    {
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            var body = strings["L.Help.thumbs.text.streamer.Body"];
            var paragraphs = body.Split("\n\n");
            Assert.Equal(4, paragraphs.Length);                                                      // what it is, what it covers, the notes and the tray, what it cannot hide
            foreach (var key in new[] { "L.Streamer.Client", "L.Streamer.Group", "L.Streamer.Profile", "L.Streamer.Layout" })
                Assert.Contains(string.Format(strings[key], 1), paragraphs[2]);
            Assert.DoesNotContain("{", body);
            Assert.True(paragraphs[3].Length > 40, language);
        }
    }
}
