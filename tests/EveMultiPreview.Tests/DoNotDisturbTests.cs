using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #32: do-not-disturb mutes alert sounds, by a hotkey or by daily quiet hours, and by default lets a
/// critical alert through.</summary>
public class DoNotDisturbTests
{
    private static DateTime At(int hour, int minute = 0, int day = 11) => new(2026, 10, day, hour, minute, 0);

    private static AppSettings Quiet(string from = "23:00", string to = "07:00") =>
        new() { QuietHoursEnabled = true, QuietHoursFrom = from, QuietHoursTo = to };

    [Theory]
    [InlineData("23:00", 23 * 60)]
    [InlineData("7", 7 * 60)]
    [InlineData("07", 7 * 60)]
    [InlineData("7:30", (7 * 60) + 30)]
    [InlineData(" 0:05 ", 5)]
    [InlineData("23:59", (23 * 60) + 59)]
    public void ATimeOfDay_IsRead(string text, int minutes)
    {
        Assert.True(DoNotDisturb.TryParseTime(text, out var read));
        Assert.Equal(minutes, read);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("24:00")]
    [InlineData("7:60")]
    [InlineData("7:5")]
    [InlineData("-1:00")]
    [InlineData("seven")]
    [InlineData("7:30:00")]
    [InlineData("7 30")]
    [InlineData("7:3o")]         // a letter where the last digit stands
    [InlineData("007")]          // three digits are no hour
    [InlineData("012:30")]
    public void WhatIsNoTimeOfDay_IsNotRead(string? text) => Assert.False(DoNotDisturb.TryParseTime(text, out _));

    /// <summary>The same text as a Japanese or Chinese input method types it: full-width digits, a full-width colon and
    /// the wide space. Made from the code points, so no such character stands in this file.</summary>
    private static string Wide(string plain, bool colon = true, bool digits = true) => string.Concat(plain.Select(c =>
        c is >= '0' and <= '9' && digits ? (char)(0xFF10 + (c - '0'))
        : c == ':' && colon ? (char)0xFF1A
        : c == ' ' ? (char)0x3000
        : c));

    /// <summary>A time typed with an input method for Japanese or Chinese is the time it shows: nothing is refused
    /// with an example that looks like what was typed.</summary>
    [Theory]
    [InlineData("23:00", true, true, 23 * 60)]             // all of it full-width
    [InlineData("23:00", false, true, 23 * 60)]            // full-width digits round a plain colon
    [InlineData("23:00", true, false, 23 * 60)]            // plain digits round a full-width colon
    [InlineData(" 7:30 ", true, true, (7 * 60) + 30)]      // the wide space before and behind
    [InlineData("7", true, true, 7 * 60)]
    public void ATimeTypedFullWidth_IsRead(string plain, bool colon, bool digits, int minutes)
    {
        var typed = Wide(plain, colon, digits);
        Assert.NotEqual(plain, typed);
        Assert.True(DoNotDisturb.TryParseTime(typed, out var read), plain);
        Assert.Equal(minutes, read);
    }

    [Theory]
    [InlineData("24:00")]
    [InlineData("7:60")]
    [InlineData("007")]
    [InlineData("7:3")]
    [InlineData("7 30")]
    public void WhatIsNoTimeOfDay_IsNotReadFullWidthEither(string plain) => Assert.False(DoNotDisturb.TryParseTime(Wide(plain), out _));

    /// <summary>Plain digits and the full-width ones are the two an input method types into these boxes. The digits of
    /// another script are no time of day here: a time that mutes sounds is not guessed at. Arabic-Indic digits
    /// (U+0660 and the nine behind it) stand for all of them; made from the code points, so none stands in this file.</summary>
    [Theory]
    [InlineData("23:00", true, true)]        // every digit
    [InlineData("7:30", true, true)]
    [InlineData("7", true, true)]
    [InlineData("23:00", true, false)]       // only the hour
    [InlineData("23:00", false, true)]       // only the minutes
    public void ATimeInTheDigitsOfAnotherScript_IsNotRead(string plain, bool hour, bool minutes)
    {
        int colon = plain.IndexOf(':');
        var typed = string.Concat(plain.Select((c, i) =>
            c is >= '0' and <= '9' && (colon < 0 || i < colon ? hour : minutes) ? (char)(0x0660 + (c - '0')) : c));
        Assert.NotEqual(plain, typed);
        Assert.True(typed.Where((c, i) => plain[i] != c).All(char.IsDigit));     // digits they are, to .NET: just not ours
        Assert.True(DoNotDisturb.TryParseTime(plain, out _));
        Assert.False(DoNotDisturb.TryParseTime(typed, out _));
        Assert.False(DoNotDisturb.InQuietHours(Quiet(typed, "07:00"), At(3)));    // and such quiet hours mute nothing
        Assert.Equal("L.S.Err.Time", SettingsRegistry.Settings.Single(d => d.Id == "alerts.sounds.quietFrom").Validate!(typed));
    }

    [Fact]
    public void QuietHoursTypedFullWidth_FollowTheClock()
    {
        var s = Quiet(Wide("23:00"), Wide("07:00"));
        Assert.True(DoNotDisturb.InQuietHours(s, At(3)));
        Assert.False(DoNotDisturb.InQuietHours(s, At(12)));
        Assert.Null(SettingsRegistry.Settings.Single(d => d.Id == "alerts.sounds.quietFrom").Validate!(Wide("23:00")));
    }

    [Theory]
    [InlineData("23:00", "07:00", 22, 59, false)]
    [InlineData("23:00", "07:00", 23, 0, true)]      // over midnight: from late evening …
    [InlineData("23:00", "07:00", 3, 0, true)]
    [InlineData("23:00", "07:00", 6, 59, true)]
    [InlineData("23:00", "07:00", 7, 0, false)]      // … until the morning, to the minute
    [InlineData("13:00", "14:30", 13, 0, true)]      // within one day
    [InlineData("13:00", "14:30", 14, 29, true)]
    [InlineData("13:00", "14:30", 14, 30, false)]
    [InlineData("13:00", "14:30", 12, 59, false)]
    [InlineData("08:00", "08:00", 8, 0, false)]      // equal times: no quiet hours, not a whole day
    [InlineData("08:00", "08:00", 20, 0, false)]
    [InlineData("soon", "07:00", 3, 0, false)]       // a time that can't be read mutes nothing
    [InlineData("23:00", "", 3, 0, false)]
    public void QuietHours_FollowTheClock(string from, string to, int hour, int minute, bool quiet)
    {
        Assert.Equal(quiet, DoNotDisturb.InQuietHours(Quiet(from, to), At(hour, minute)));
        var off = Quiet(from, to);
        off.QuietHoursEnabled = false;
        Assert.False(DoNotDisturb.InQuietHours(off, At(hour, minute)));
    }

    [Fact]
    public void WithoutQuietHours_TheHotkeySwitchesItOnAndOff_AndItStaysAsLeft()
    {
        var s = new AppSettings();
        var dnd = new DoNotDisturb();
        Assert.False(dnd.IsOn(s, At(12)));
        Assert.True(dnd.Toggle(s, At(12)));
        Assert.True(dnd.IsOn(s, At(12)));
        Assert.True(dnd.IsOn(s, At(4, day: 14)));             // days later, still on: nothing but the player ends it
        Assert.False(dnd.Toggle(s, At(5, day: 14)));
        Assert.False(dnd.IsOn(s, At(5, day: 14)));
        Assert.False(dnd.IsOn(null, At(12)));                 // before the settings are there
    }

    /// <summary>The hotkey flips what is in effect, and the clock decides again the next time the quiet hours begin
    /// or end: the sounds given back at 23:30 are muted again the next night, and a do-not-disturb switched on in the
    /// afternoon ends with the night's quiet hours.</summary>
    [Fact]
    public void TheHotkeysChoice_LastsUntilTheQuietHoursNextBeginOrEnd()
    {
        var s = Quiet();
        var night = new DoNotDisturb();
        Assert.True(night.IsOn(s, At(23, 30)));
        Assert.False(night.Toggle(s, At(23, 30)));            // inside quiet hours: the sounds are back
        Assert.False(night.IsOn(s, At(2, day: 12)));
        Assert.False(night.IsOn(s, At(7, day: 12)));          // the quiet hours ended; so does the choice
        Assert.False(night.IsOn(s, At(22, day: 12)));
        Assert.True(night.IsOn(s, At(23, day: 12)));          // the next night is quiet again

        var afternoon = new DoNotDisturb();
        Assert.True(afternoon.Toggle(s, At(15)));             // outside quiet hours: on
        Assert.True(afternoon.IsOn(s, At(22, 59)));
        Assert.True(afternoon.IsOn(s, At(23)));               // the quiet hours take over …
        Assert.True(afternoon.IsOn(s, At(6, day: 12)));
        Assert.False(afternoon.IsOn(s, At(7, day: 12)));      // … and end it in the morning
    }

    /// <summary>The choice ends at the next begin or end of the quiet hours whether or not anybody asked in between:
    /// the PC may have slept through the night, and a mute that outlives it is the one failure this may not have.</summary>
    [Fact]
    public void TheHotkeysChoice_EndsAtTheNextBeginOrEnd_AlsoWhenNobodyAskedInBetween()
    {
        var s = Quiet();                                      // 23:00 to 07:00
        var afternoon = new DoNotDisturb();
        Assert.True(afternoon.Toggle(s, At(15)));             // on at 15:00, and then nothing asks until …
        Assert.False(afternoon.IsOn(s, At(8, day: 12)));      // … 08:00 the next day: the night's quiet hours ended it

        var night = new DoNotDisturb();
        Assert.False(night.Toggle(s, At(23, 30)));            // the sounds given back at 23:30 …
        Assert.True(night.IsOn(s, At(23, 10, day: 12)));      // … are muted again the next night

        var daysOn = new DoNotDisturb();
        Assert.True(daysOn.Toggle(s, At(15)));
        Assert.False(daysOn.IsOn(s, At(15, day: 14)));        // three days later the clock decides: 15:00 is not quiet
        var daysOff = new DoNotDisturb();
        Assert.False(daysOff.Toggle(s, At(23, 30)));
        Assert.True(daysOff.IsOn(s, At(23, 30, day: 14)));    // and 23:30 is

        // Up to the minute: the begin itself ends an afternoon's choice, the minute before it does not.
        var edge = new DoNotDisturb();
        Assert.False(edge.Toggle(s, At(23, 30)));
        Assert.False(edge.IsOn(s, At(6, 59, day: 12)));
        Assert.False(edge.IsOn(s, At(22, 59, day: 12)));      // the end at 07:00 passed: the clock decides, and it is day
        Assert.True(edge.IsOn(s, At(23, day: 12)));
    }

    /// <summary>A press at the very instant the quiet hours begin (or end) is made with that begin already in effect:
    /// it is not "the next begin", and the choice is not undone a minute later. The next begin or end after the press
    /// ends it, as ever.</summary>
    [Fact]
    public void APressOnTheVeryInstantTheQuietHoursBeginOrEnd_IsNotUndoneByThatInstant()
    {
        var s = Quiet();                                      // 23:00 to 07:00
        var atTheBegin = new DoNotDisturb();
        Assert.False(atTheBegin.Toggle(s, At(23)));           // 23:00:00: quiet since this instant, and the sounds are given back
        Assert.False(atTheBegin.IsOn(s, At(23, 1)));          // a minute later they still are
        Assert.False(atTheBegin.IsOn(s, At(6, 59, day: 12)));
        Assert.False(atTheBegin.IsOn(s, At(7, day: 12)));     // the end: the clock decides again, and it is day
        Assert.True(atTheBegin.IsOn(s, At(23, day: 12)));     // the next night is quiet

        var atTheEnd = new DoNotDisturb();
        Assert.True(atTheEnd.Toggle(s, At(7)));               // 07:00:00: day since this instant, and do-not-disturb is switched on
        Assert.True(atTheEnd.IsOn(s, At(7, 1)));
        Assert.True(atTheEnd.IsOn(s, At(22, 59)));
        Assert.True(atTheEnd.IsOn(s, At(23)));                // the night's quiet hours take over …
        Assert.False(atTheEnd.IsOn(s, At(7, day: 12)));       // … and end it in the morning
    }

    /// <summary>What ends the choice is a begin or an end of the quiet hours. With the quiet hours switched off there
    /// is none, and a clock that was set back has passed none: the choice stays until the key is pressed again.</summary>
    [Fact]
    public void WithNoBeginOrEndPassed_TheChoiceStays()
    {
        var off = Quiet();
        off.QuietHoursEnabled = false;                        // the two times are still there, and mean nothing
        var dnd = new DoNotDisturb();
        Assert.True(dnd.Toggle(off, At(15)));
        Assert.True(dnd.IsOn(off, At(8, day: 12)));
        Assert.True(dnd.IsOn(off, At(8, day: 20)));

        var same = Quiet("08:00", "08:00");                   // equal times are no quiet hours
        var equal = new DoNotDisturb();
        Assert.True(equal.Toggle(same, At(15)));
        Assert.True(equal.IsOn(same, At(9, day: 13)));

        var unread = Quiet("soon", "07:00");                  // a time that can't be read ends nothing
        var typo = new DoNotDisturb();
        Assert.True(typo.Toggle(unread, At(15)));
        Assert.True(typo.IsOn(unread, At(9, day: 13)));

        var s = Quiet();
        var back = new DoNotDisturb();
        Assert.True(back.Toggle(s, At(15)));
        Assert.True(back.IsOn(s, At(14)));                    // the clock was set back one hour
        Assert.True(back.IsOn(s, At(15, 30)));
        Assert.True(back.IsOn(s, At(9, day: 9)));             // even by two days: no begin lies between then and now
        Assert.False(back.Toggle(s, At(16)));                 // until pressed again
        Assert.False(back.IsOn(s, At(16)));
    }

    /// <summary>Review Focus 3: do-not-disturb never swallows a critical alert's sound unless the player turned
    /// "Critical alerts still play" off. Warning and info are muted; nothing is muted while it is off.</summary>
    [Theory]
    [InlineData("critical", true, false)]
    [InlineData("CRITICAL", true, false)]
    [InlineData("critical", false, true)]
    [InlineData("warning", true, true)]
    [InlineData("info", true, true)]
    [InlineData("no such severity", true, true)]
    public void ACriticalAlert_StillPlays_UnlessThePlayerTurnedThatOff(string severity, bool criticalPlays, bool silenced)
    {
        var s = new AppSettings { DoNotDisturbCriticalPlays = criticalPlays };
        var dnd = new DoNotDisturb();
        Assert.False(dnd.Silences(s, severity, At(12)));       // off: nothing is muted, whatever the severity
        dnd.Toggle(s, At(12));
        Assert.Equal(silenced, dnd.Silences(s, severity, At(12)));

        var byClock = Quiet();
        byClock.DoNotDisturbCriticalPlays = criticalPlays;
        Assert.Equal(silenced, new DoNotDisturb().Silences(byClock, severity, At(3)));
        Assert.False(new DoNotDisturb().Silences(byClock, severity, At(12)));
    }

    // ── the settings ─────────────────────────────────────────────────────────

    [Fact]
    public void TheFiveSettings_HaveTheirDefaults_TheirCards_AndAnOlderFileLoadsThem()
    {
        var s = new AppSettings();
        Assert.Equal(("", false, "23:00", "07:00", true),
            (s.DoNotDisturbHotkey, s.QuietHoursEnabled, s.QuietHoursFrom, s.QuietHoursTo, s.DoNotDisturbCriticalPlays));
        foreach (var (id, bind, kind) in new[]
                 {
                     ("alerts.sounds.dndHotkey", "AppSettings.DoNotDisturbHotkey", SettingKind.Hotkey),
                     ("alerts.sounds.dndCritical", "AppSettings.DoNotDisturbCriticalPlays", SettingKind.Toggle),
                     ("alerts.sounds.quietHours", "AppSettings.QuietHoursEnabled", SettingKind.Toggle),
                     ("alerts.sounds.quietFrom", "AppSettings.QuietHoursFrom", SettingKind.Text),
                     ("alerts.sounds.quietTo", "AppSettings.QuietHoursTo", SettingKind.Text),
                 })
        {
            var card = SettingsRegistry.Settings.Single(d => d.Id == id);
            Assert.Equal((kind, bind), (card.Kind, card.Binds.Single()));
            Assert.Equal(AlertsPages.SoundsId, SettingsRegistry.PageOf(id)!.Id);
            Assert.Equal("dnd", HelpTopics.ForSetting(id)!.Id);
        }
        var from = SettingsRegistry.Settings.Single(d => d.Id == "alerts.sounds.quietFrom");
        Assert.False(from.ShowIf!(new AppSettings()));                       // shown with the quiet hours
        Assert.True(from.ShowIf!(Quiet()));
        Assert.Null(from.Validate!("6:45"));
        Assert.Equal("L.S.Err.Time", from.Validate!("25:00"));
        Assert.True(TestStrings.English().ContainsKey("L.S.Err.Time"));

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()),
            "\\s*\"(?:DoNotDisturbHotkey|QuietHoursEnabled|QuietHoursFrom|QuietHoursTo|DoNotDisturbCriticalPlays)\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("QuietHours", older);
        Assert.DoesNotContain("DoNotDisturb", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        var loaded = first.Settings;
        Assert.Equal(("", false, "23:00", "07:00", true),
            (loaded.DoNotDisturbHotkey, loaded.QuietHoursEnabled, loaded.QuietHoursFrom, loaded.QuietHoursTo, loaded.DoNotDisturbCriticalPlays));
        loaded.DoNotDisturbHotkey = "^F11";
        loaded.QuietHoursEnabled = true;
        loaded.QuietHoursFrom = "22:15";
        loaded.QuietHoursTo = "6";
        loaded.DoNotDisturbCriticalPlays = false;
        first.Save();
        var second = new SettingsService(path);
        second.Load();
        var again = second.Settings;
        Assert.Equal(("^F11", true, "22:15", "6", false),
            (again.DoNotDisturbHotkey, again.QuietHoursEnabled, again.QuietHoursFrom, again.QuietHoursTo, again.DoNotDisturbCriticalPlays));
    }

    /// <summary>The key is registered with the others. It switches no client, so it is not one of the keys that are
    /// kept out of the client a switch lands on.</summary>
    [Fact]
    public void TheHotkey_IsRegisteredWithTheOthers_AndIsNotAClientSwitchingKey() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var hotkeys = new HotkeyService();
        try
        {
            var s = t.Service.Settings;
            s.DoNotDisturbHotkey = "+XButton2";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });
            Assert.Equal(new[] { "XBUTTON2" }, hotkeys.HookedMouseButtons);
            s.DoNotDisturbHotkey = "F11";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });
            Assert.DoesNotContain(0x7A, EveMultiPreview.Interop.User32.CycleKeysToIgnore);      // F11
        }
        finally { t.Service.Dispose(); }

        var code = File.ReadAllText(RepoPaths.File("Services", "HotkeyService.cs")).Replace("\r\n", "\n");
        Assert.Contains("StoreAhkHotkey(settings.DoNotDisturbHotkey, () =>\n        {\n            if (_suspended) return;\n            DoNotDisturbToggled?.Invoke();\n        });", code);
        Assert.DoesNotContain("RegisterCycleKeyIgnore(settings.DoNotDisturbHotkey)", code);
    });

    // ── the tray ─────────────────────────────────────────────────────────────

    [Fact]
    public void TheTrayItem_ShowsWhetherItIsOn_AndSwitchesIt() => Sta.Run(() =>
    {
        bool on = false;
        var settings = new AppSettings { DoNotDisturbHotkey = "^F11" };
        using var tray = new TrayMenu(new TrayMenuActions
        {
            Settings = () => settings,
            DoNotDisturbOn = () => on,
            ToggleDoNotDisturb = () => on = !on,
        });
        var item = tray.Find(TrayCommands.DoNotDisturb);
        Assert.False(item.Checked);
        Assert.False(item.CheckOnClick);                       // only the live state sets the mark
        Assert.Equal("Ctrl + F11", item.ShortcutKeyDisplayString);
        item.PerformClick();
        Assert.True(on);
        tray.Refresh();
        Assert.True(tray.Find(TrayCommands.DoNotDisturb).Checked);
    });

    /// <summary>The tip says so while it is on, and still fits Windows' 127 characters in every language with the
    /// pause mark and the longest error count beside it (NotifyIcon.Text throws past that).</summary>
    [Fact]
    public void TheTrayTip_SaysSoWhileItIsOn_AndStillFits() => Sta.Run(() =>
    {
        var before = LocalizationService.DetachedStrings;
        try
        {
            LocalizationService.DetachedStrings = _ => null;                       // the English fallbacks
            Assert.Equal("EVE MultiPreview", TrayMenu.TooltipText(false, 0, false));
            Assert.Equal("EVE MultiPreview\nDo not disturb: on", TrayMenu.TooltipText(false, 0, true));
            Assert.Equal(TrayMenu.TooltipText(true, 3), TrayMenu.TooltipText(true, 3, false));     // two arguments: as before

            using var icon = new NotifyIcon();
            foreach (var lang in new[] { "pseudo" }.Concat(LocalizationConsistencyTests.Languages))
            {
                var catalog = SurfaceHarness.Catalog(lang);
                LocalizationService.DetachedStrings = key => catalog.TryGetValue(key, out var text) ? text : null;
                var tip = TrayMenu.UncutTooltipText(true, int.MaxValue, true);     // the longest, before the cut
                Assert.True(tip.Length <= TrayMenu.TooltipMax, lang + ": " + tip.Length);
                // It says so either way: in this language's words, or with the crossed bell where the words don't fit.
                Assert.True(tip.Contains(catalog["L.Tray.DndOn"]) || tip.Contains(TrayMenu.DoNotDisturbMark), lang);
                Assert.Contains(catalog["L.Tray.DndOn"], TrayMenu.UncutTooltipText(false, 0, true));
                icon.Text = TrayMenu.TooltipText(true, int.MaxValue, true);
            }
            // The pseudo-locale is the long one: paused, with the longest error line, the bell stands in for the words.
            var pseudo = SurfaceHarness.Catalog("pseudo");
            LocalizationService.DetachedStrings = key => pseudo.TryGetValue(key, out var text) ? text : null;
            Assert.Contains(TrayMenu.DoNotDisturbMark, TrayMenu.UncutTooltipText(true, int.MaxValue, true));
            Assert.DoesNotContain(TrayMenu.DoNotDisturbMark, TrayMenu.UncutTooltipText(false, 0, true));
        }
        finally { LocalizationService.DetachedStrings = before; }
    });

    // ── a press, and what is shown ───────────────────────────────────────────

    /// <summary>One press of the key or of the tray item flips do-not-disturb once, and the note near the cursor says
    /// what it is now. App shows the note the press hands it: it decides nothing itself.</summary>
    [Fact]
    public void OnePress_FlipsItOnce_AndTheNoteSaysWhatItIsNow()
    {
        var en = TestStrings.English();
        var s = new AppSettings();
        var dnd = new DoNotDisturb();

        var first = dnd.Press(s, At(12));
        Assert.True(dnd.IsOn(s, At(12)));                      // flipped once: two flips would leave it off
        Assert.Equal(("L.Dnd.On", en["L.Dnd.On"]), first);     // and the note says on, in the catalog's own English
        var second = dnd.Press(s, At(12, 1));
        Assert.False(dnd.IsOn(s, At(12, 1)));
        Assert.Equal(("L.Dnd.Off", en["L.Dnd.Off"]), second);
        Assert.NotEqual(first, second);

        Assert.Equal(first, DoNotDisturb.Note(true));
        Assert.Equal(second, DoNotDisturb.Note(false));

        var night = new DoNotDisturb();                        // inside the quiet hours a press gives the sounds back
        Assert.Equal("L.Dnd.Off", night.Press(Quiet(), At(23, 30)).Key);
        Assert.False(night.IsOn(Quiet(), At(23, 31)));
    }

    /// <summary>The tray's tip says while do-not-disturb is on. App asks twice a second whether that changed, and
    /// writes the tip only when it did: once per change, however it came about.</summary>
    [Fact]
    public void WhatTheTrayShows_HasChanged_OncePerChange()
    {
        var s = Quiet();
        var dnd = new DoNotDisturb();
        Assert.False(dnd.ChangedSinceShown(s, At(12)));        // off, as the tip was made
        Assert.False(dnd.ChangedSinceShown(s, At(12, 1)));
        dnd.Toggle(s, At(12, 2));
        Assert.True(dnd.ChangedSinceShown(s, At(12, 2)));      // a press: once …
        Assert.False(dnd.ChangedSinceShown(s, At(12, 3)));     // … and not again at every look
        Assert.False(dnd.ChangedSinceShown(s, At(23)));        // the quiet hours take over: still on, nothing to write
        Assert.True(dnd.ChangedSinceShown(s, At(7, day: 12)));     // they end, and nobody pressed anything
        Assert.False(dnd.ChangedSinceShown(s, At(7, 1, day: 12)));
        Assert.True(dnd.ChangedSinceShown(s, At(23, day: 12)));    // and begin again
        Assert.False(dnd.ChangedSinceShown(s, At(23, 1, day: 12)));
        Assert.True(dnd.ChangedSinceShown(null, At(23, 2, day: 12)));      // without settings it is off
        Assert.False(dnd.ChangedSinceShown(null, At(23, 3, day: 12)));
    }

    // ── Alerts › Sounds says so ──────────────────────────────────────────────

    private static System.Windows.Controls.TextBlock LiveLine(System.Windows.DependencyObject root)
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            if (child is System.Windows.Controls.TextBlock text
                && System.Windows.Automation.AutomationProperties.GetLiveSetting(text) == System.Windows.Automation.AutomationLiveSetting.Polite)
                return text;
            if (LiveLine(child) is { } found) return found;
        }
        return null!;
    }

    /// <summary>A player who hears nothing finds out why where the sounds are set: Alerts › Sounds has a line while
    /// do-not-disturb is on right now, whoever switched it on, and none while it is off. The answer is App's, handed in.</summary>
    [Fact]
    public void TheSoundsPage_SaysSoWhileItIsOn_AndShowsNothingWhileItIsOff() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        bool on = false;
        var ctx = new SettingsContext(t.Service, t.Applier, new AppServices { DoNotDisturbOn = () => on }, t.Host);
        var editor = new DoNotDisturbStateEditor(ctx);
        var line = LiveLine(editor);
        Assert.NotNull(line);                                                  // a live region: a screen reader is told
        Assert.Null(editor.ShownKey);
        Assert.Equal(System.Windows.Visibility.Collapsed, editor.Visibility);
        Assert.Null(System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(line));   // nothing was said yet

        on = true;                                                             // the key, the tray or the quiet hours
        editor.Refresh();
        Assert.Equal(DoNotDisturbStateEditor.OnCriticalKey, editor.ShownKey);  // "Critical alerts still play" is on at first
        Assert.Equal(System.Windows.Visibility.Visible, editor.Visibility);
        Assert.Equal(DoNotDisturbStateEditor.OnCriticalKey, Loc.GetKey(line));
        Assert.NotNull(System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(line));   // announced as it appeared

        t.Service.Settings.DoNotDisturbCriticalPlays = false;                  // complete silence
        editor.Refresh();
        Assert.Equal(DoNotDisturbStateEditor.OnKey, editor.ShownKey);
        Assert.Equal(DoNotDisturbStateEditor.OnKey, Loc.GetKey(line));

        on = false;
        editor.Refresh();
        Assert.Null(editor.ShownKey);
        Assert.Equal(System.Windows.Visibility.Collapsed, editor.Visibility);
        Assert.False(t.Timer.Armed);                                           // it shows the app's state: nothing is saved

        // A window opened without the app has nobody to ask: no line.
        var alone = new DoNotDisturbStateEditor(t.Ctx);
        Assert.Null(alone.ShownKey);
        Assert.Equal(System.Windows.Visibility.Collapsed, alone.Visibility);

        var en = TestStrings.English();
        Assert.Contains("critical", en[DoNotDisturbStateEditor.OnCriticalKey]);
        Assert.DoesNotContain("critical", en[DoNotDisturbStateEditor.OnKey]);
        foreach (var lang in LocalizationConsistencyTests.Languages)
        {
            var catalog = TestStrings.Load(lang);
            Assert.False(string.IsNullOrWhiteSpace(catalog[DoNotDisturbStateEditor.OnKey]), lang);
            Assert.True(catalog[DoNotDisturbStateEditor.OnCriticalKey].Length > catalog[DoNotDisturbStateEditor.OnKey].Length, lang);
        }
    });

    /// <summary>P113: do-not-disturb holds the alerts sent to Discord too (Plan 11), so the hotkey's note, the page's
    /// line and the descriptions of the hotkey and of "Critical alerts still play" name Discord in every language, and the line with "Critical alerts still play" names it again: a critical
    /// alert still goes there.</summary>
    [Fact]
    public void TheNoteAndTheLine_NameDiscord_InEveryLanguage()
    {
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var catalog = TestStrings.Load(lang);
            foreach (var key in new[] { "L.Dnd.On", DoNotDisturbStateEditor.OnKey, "L.S.alerts.sounds.dndHotkey.Desc", "L.S.alerts.sounds.dndCritical.Desc" })
                Assert.True(catalog[key].Contains("Discord", StringComparison.Ordinal), lang + ": " + key + " does not name Discord");
            var critical = catalog[DoNotDisturbStateEditor.OnCriticalKey];
            Assert.True(critical.IndexOf("Discord", StringComparison.Ordinal) != critical.LastIndexOf("Discord", StringComparison.Ordinal),
                lang + ": the critical line does not say critical alerts still go to Discord");
        }
    }

    /// <summary>The line in the real settings window, in the section it belongs to: there with its text while
    /// do-not-disturb is on, in the long pseudo-locale and at the window's smallest width too, and gone while it is off.</summary>
    [Theory]
    [InlineData("en", 1240)]
    [InlineData("pseudo", 960)]
    [InlineData("ja", 960)]
    public void TheLineOnTheSoundsPage_IsThereWithItsText_AndFits(string lang, double width) => Sta.Run(() =>
    {
        using var t = new TestSettings();
        bool on = true;
        var catalog = SurfaceHarness.Catalog(lang);
        using var h = new ShellHarness(t.Service, catalog, width: width, fontLanguage: lang == "ja" ? lang : null,
            services: new AppServices { DoNotDisturbOn = () => on });
        h.Open(AlertsPages.SoundsId);

        var editor = (DoNotDisturbStateEditor)((EditorVM)h.Shell.Vm.Current!.Find(DoNotDisturbStateEditor.ItemId)!).Element;
        Assert.Contains(catalog[DoNotDisturbStateEditor.OnCriticalKey], SurfaceHarness.Texts(editor).Select(x => x.Text));
        Assert.True(editor.ActualHeight > 0);
        Assert.Empty(h.LayoutProblems());
        Assert.Empty(h.RawKeys());

        on = false;
        editor.Refresh();
        h.Root.UpdateLayout();
        Assert.Empty(SurfaceHarness.Texts(editor));
        Assert.Equal(0, editor.ActualHeight);
        Assert.Empty(h.LayoutProblems());
    });

    /// <summary>The line is an item of the do-not-disturb section and binds no setting. It is not the section's first
    /// item: a search for the section lands on a card that is always there.</summary>
    [Fact]
    public void TheLine_BelongsToTheDoNotDisturbSection_AndIsNoSetting()
    {
        var item = SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == DoNotDisturbStateEditor.ItemId);
        Assert.Empty(item.Binds);
        Assert.Null(item.ShowIf);
        var section = SettingsRegistry.Page(AlertsPages.SoundsId)!.Sections.Single(s => s.Id == "alerts.sounds.dnd");
        Assert.Contains(item, section.Items);
        Assert.Equal("alerts.sounds.dndHotkey", section.Items[0].Id);
        Assert.Equal("dnd", HelpTopics.ForSetting(DoNotDisturbStateEditor.ItemId)!.Id);

        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs"));
        Assert.Equal(2, app.Split(" DoNotDisturbOn = () => DoNotDisturbOn,").Length - 1);      // the tray menu, and the settings window (not RunCommand's IsDoNotDisturbOn, P127)
        var editor = File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "Alerts", "DoNotDisturbStateEditor.cs"));
        Assert.Contains("LiveRefresh.Attach(this, Refresh, seconds: 1);", editor);              // looked at again while shown, as the snooze card is
    }

    /// <summary>IDEAS P76: the cycle keys' wrap-around sound is no alert and MultiPreview starts it on its own, so
    /// do-not-disturb holds it, critical alerts or not. It is asked by the property (not by Silences, which would
    /// let it through while "Critical alerts still play" is on) and before any file is looked for or played. App
    /// can't run in a test: read from the source.</summary>
    [Fact]
    public void TheWrapAroundSound_IsHeldByDoNotDisturb_AlertOrNot_BeforeAFileIsLookedFor()
    {
        var app = SourceText.Code("App.xaml.cs");
        int start = app.IndexOf("_thumbnailManager.CycleWrapped += () =>", StringComparison.Ordinal);
        Assert.True(start > 0, "the wrap-around handler");
        var wrap = app[start..app.IndexOf("\n            };", start, StringComparison.Ordinal)];
        int enabled = wrap.IndexOf("!s.CycleWrapSoundEnabled", StringComparison.Ordinal);
        int held = wrap.IndexOf("if (DoNotDisturbOn) return;", StringComparison.Ordinal);
        int file = wrap.IndexOf("AlertSoundChoice.WrapSound(s)", StringComparison.Ordinal);
        int play = wrap.IndexOf("SoundPlayback.Play(wrap, ", StringComparison.Ordinal);
        Assert.True(enabled >= 0 && held > enabled && file > held && play > file, "the switch, do-not-disturb, the file, then the sound");
        Assert.DoesNotContain("_doNotDisturb.Silences(", wrap);
    }

    /// <summary>IDEAS P76: a Windows notification never makes Windows' own sound (MultiPreview plays the alert's
    /// sound itself, and do-not-disturb holds that one), with its buttons and without (the card's test).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANotification_NeverPlaysWindowsOwnSound(bool buttons)
    {
        var xml = System.Xml.Linq.XElement.Parse(NotificationXml.Build(
            new NotificationTexts("Fixture Alpha", "Warp scrambled", null, "Switch", "Snooze"), "n1", buttons));
        Assert.Equal("true", xml.Element("audio")!.Attribute("silent")!.Value);
        Assert.Single(xml.Elements("audio"));
    }

    /// <summary>IDEAS P76: the help no longer promises "complete silence". In every language it says the wrap-around
    /// sound is held, and what still plays - the ▶ buttons, the voice's Try (named by its own title) and the tray's
    /// notes with Windows' sound.</summary>
    [Fact]
    public void TheHelp_SaysWhatIsHeld_AndWhatStillPlays()
    {
        var en = TestStrings.English();
        Assert.DoesNotContain("complete silence", en["L.Help.alerts.sounds.dnd.Body"]);
        Assert.Contains("wrap-around", en["L.Help.alerts.sounds.dnd.Body"]);
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var catalog = lang == "en" ? en : TestStrings.Load(lang);
            var help = catalog["L.Help.alerts.sounds.dnd.Body"];
            Assert.Contains("▶", help);
            Assert.Contains("**" + catalog["L.S.Speech.Try"] + "**", help);
            Assert.Contains("**" + catalog["L.S.clients.hotkeys.wrapSoundFile"] + "**", help);   // the wrap-around sound, by its own title
        }
    }

    /// <summary>"11:00" meant as eleven at night would be twenty quiet hours: the From card says which clock it is.
    /// And the help says what the same time in both boxes means, naming both cards by their own titles.</summary>
    [Fact]
    public void TheFromCard_SaysWhichClock_AndTheHelpSaysWhatTheSameTimeInBothMeans()
    {
        var en = TestStrings.English();
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var catalog = lang == "en" ? en : TestStrings.Load(lang);
            var desc = catalog["L.S.alerts.sounds.quietFrom.Desc"];
            Assert.True(desc.Contains("24") && desc.Contains("23:00"), lang + ": the clock, and an example");
            var help = catalog["L.Help.alerts.sounds.dnd.Body"];
            foreach (var card in new[] { "L.S.alerts.sounds.quietFrom", "L.S.alerts.sounds.quietTo" })
                Assert.True(help.Split("**" + catalog[card] + "**").Length - 1 >= 2, lang + ": " + card + " with the example night, and with the same time in both");
        }
        Assert.Contains("same time", en["L.Help.alerts.sounds.dnd.Body"]);
    }

    /// <summary>P81 (1): the three strings of the mark are in all nine languages, and the history window's help names the
    /// mark by this language's own words (so a player can find it in the column) in bold. The dnd help says the toast
    /// has a crossed bell. The column header and the mark are one word in each language.</summary>
    [Fact]
    public void TheHeldMark_HasItsStrings_AndTheHelpNamesItByItsOwnWords()
    {
        NewKeys.InNineLanguages("L.Hist.SoundHeld", "L.Hist.Csv.SoundHeld", "L.Hist.Csv.Yes");
        var en = TestStrings.English();
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var catalog = lang == "en" ? en : TestStrings.Load(lang);
            Assert.Equal(catalog["L.Hist.SoundHeld"], catalog["L.Hist.Csv.SoundHeld"]);
            Assert.Contains("**" + catalog["L.Hist.SoundHeld"] + "**", catalog["L.Help.alerts.hub.historyWindow.Body"]);
            Assert.NotEqual(catalog["L.Hist.SoundHeld"], catalog["L.Hist.Outcome.Muted"]);          // not mistaken for a muted character
            // The history window's help names the Outcome column as the window and the file head it.
            Assert.Contains(catalog["L.Hist.Csv.Outcome"], catalog["L.Help.alerts.hub.historyWindow.Body"]);
        }
        Assert.Contains("crossed bell", en["L.Help.alerts.sounds.dnd.Body"]);
        Assert.Equal("Sound held", AlertHistoryCsv.Columns[9]);                                       // the English the window falls back to
    }

    // ── Daylight saving (P81 4) ──────────────────────────────────────────────

    /// <summary>A zone with the United States' rules, made here so no test depends on the PC's own zone: 02:00 jumps to
    /// 03:00 on the second Sunday of March (2026-03-08) and 02:00 daylight time falls back to 01:00 on the first Sunday of
    /// November (2026-11-01).</summary>
    private static readonly TimeZoneInfo EasternLike = TimeZoneInfo.CreateCustomTimeZone("test-east", TimeSpan.FromHours(-5), "test-east", "EST", "EDT",
        new[]
        {
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday)),
        });

    /// <summary>One real minute at a time from the wall-clock time <paramref name="from"/> up to <paramref name="until"/>
    /// (both as the PC's clock showed them; neither is in an hour that does not exist), what the PC's clock showed then,
    /// handed to <see cref="DoNotDisturb.IsOn"/> as the app hands it (DateTime.Now: a wall-clock time).</summary>
    private static List<(DateTime Wall, bool On)> Walk(DoNotDisturb dnd, AppSettings s, DateTime from, DateTime until,
        Action<DoNotDisturb, DateTime>? atMinute = null)
    {
        var walk = new List<(DateTime, bool)>();
        var end = TimeZoneInfo.ConvertTimeToUtc(until, EasternLike);
        for (var utc = TimeZoneInfo.ConvertTimeToUtc(from, EasternLike); utc < end; utc = utc.AddMinutes(1))
        {
            var wall = TimeZoneInfo.ConvertTimeFromUtc(utc, EasternLike);
            atMinute?.Invoke(dnd, wall);
            walk.Add((wall, dnd.IsOn(s, wall)));
        }
        return walk;
    }

    /// <summary>Runs of "on" in a walk: the wall-clock time each began at and how many real minutes it lasted.</summary>
    private static List<(DateTime Began, int Minutes)> Runs(List<(DateTime Wall, bool On)> walk)
    {
        var runs = new List<(DateTime, int)>();
        for (int i = 0; i < walk.Count; i++)
        {
            if (!walk[i].On) continue;
            if (i > 0 && walk[i - 1].On) { runs[^1] = (runs[^1].Item1, runs[^1].Item2 + 1); continue; }
            runs.Add((walk[i].Wall, 1));
        }
        return runs;
    }

    /// <summary>The quiet hours of a night that holds the jump are the clock's: 23:00 to 07:00 on the wall, however long
    /// that is in real time. One run, no gap at the jump, no second start when an hour is played twice. (Documented: the
    /// night is seven real hours long in spring and nine in autumn.)</summary>
    [Theory]
    [InlineData(2026, 3, 7, 7 * 60)]      // spring forward: the hour between 02:00 and 03:00 does not exist
    [InlineData(2026, 10, 31, 9 * 60)]    // fall back: the hour between 01:00 and 02:00 is played twice
    [InlineData(2026, 5, 15, 8 * 60)]     // an ordinary night, for comparison
    public void AnOvernightQuietSpan_IsOneRunOnTheWallClock_AcrossTheJump(int year, int month, int day, int realMinutes)
    {
        var from = new DateTime(year, month, day, 22, 0, 0);
        var walk = Walk(new DoNotDisturb(), Quiet(), from, from.AddHours(10));
        var run = Assert.Single(Runs(walk));
        Assert.Equal(from.AddHours(1), run.Began);                 // 23:00
        Assert.Equal(realMinutes, run.Minutes);
        Assert.DoesNotContain(walk, m => m.On && m.Wall >= from.AddHours(9));        // from 07:00 on the wall it is not quiet
    }

    /// <summary>A span that begins inside the hour that does not exist begins at the first minute the clock shows after
    /// it, 03:00, and ends on the clock's own 03:30: half an hour. A span that lies wholly inside that hour is never
    /// on, and the clock never shows a time in it.</summary>
    [Fact]
    public void ASpanInTheHourThatSpringForwardSkips_BeginsWhenTheClockShowsTheNextTime_OrNeverHappens()
    {
        var from = new DateTime(2026, 3, 8, 1, 0, 0);
        var begins = Runs(Walk(new DoNotDisturb(), Quiet("02:30", "03:30"), from, from.AddHours(3)));
        Assert.Equal(new[] { (new DateTime(2026, 3, 8, 3, 0, 0), 30) }, begins);

        Assert.Empty(Runs(Walk(new DoNotDisturb(), Quiet("02:15", "02:45"), from, from.AddHours(3))));
    }

    /// <summary>A span inside the hour that falls back is on in each pass of the hour that it covers: the wall clock
    /// shows 01:30 to 02:00 twice. So it is on for the second half of the first pass, off for the first half of the second,
    /// and on again from the middle of the second pass to its end (documented, not changed).</summary>
    [Fact]
    public void ASpanInTheHourThatFallBackRepeats_IsOnInEachPassOfIt()
    {
        var from = new DateTime(2026, 11, 1, 0, 30, 0);
        var runs = Runs(Walk(new DoNotDisturb(), Quiet("01:30", "02:30"), from, from.AddHours(3)));
        Assert.Equal(new[] { (new DateTime(2026, 11, 1, 1, 30, 0), 30), (new DateTime(2026, 11, 1, 1, 30, 0), 60) }, runs);
    }

    /// <summary>The hotkey's choice during an overnight span lasts to the span's end, also when the clock is put back by
    /// the autumn jump while it holds: a clock that was set back has passed nothing (<see cref="DoNotDisturb"/> says so),
    /// and the repeated hour is not a new start of the span.</summary>
    [Fact]
    public void AChoiceMadeBeforeTheFallBackJump_HoldsThroughTheRepeatedHour_ToTheEndOfTheSpan()
    {
        var s = Quiet();
        var dnd = new DoNotDisturb();
        var from = new DateTime(2026, 10, 31, 23, 30, 0);
        bool pressed = false;
        var walk = Walk(dnd, s, from, from.AddHours(9), (d, wall) =>
        {
            // 01:30 on the wall, the first time the clock shows it: sounds given back. (ConvertTimeToUtc takes an
            // ambiguous time for standard time, the second pass, so the first pass is found by walking to it.)
            if (pressed || wall != new DateTime(2026, 11, 1, 1, 30, 0)) return;
            pressed = true;
            Assert.False(d.Toggle(s, wall));
        });
        Assert.True(pressed);
        var givenBack = walk.SkipWhile(m => m.Wall != new DateTime(2026, 11, 1, 1, 30, 0)).ToList();      // from the press on
        Assert.True(walk.TakeWhile(m => m.Wall != new DateTime(2026, 11, 1, 1, 30, 0)).All(m => m.On));    // muted by the clock until the press
        Assert.Contains(givenBack, m => m.Wall == new DateTime(2026, 11, 1, 1, 0, 0));                       // the repeated hour is in the walk after the press
        Assert.All(givenBack.TakeWhile(m => m.Wall < new DateTime(2026, 11, 1, 7, 0, 0)), m => Assert.False(m.On));   // sounds stay given back to 07:00
        Assert.False(dnd.IsOn(s, new DateTime(2026, 11, 1, 7, 0, 0)));                                      // and the span's end ends the choice
        Assert.True(dnd.IsOn(s, new DateTime(2026, 11, 1, 23, 0, 0)));                                      // the next span is the clock's again
    }

    /// <summary>The same press, in a span that is the repeated hour itself: the clock leaves it and enters it again, so
    /// the choice ends with the clock's change and the second pass is muted as the clock says. This is what quiet
    /// hours "on the PC's clock" come to on that one day (documented in IDEAS P81 4).</summary>
    [Fact]
    public void AChoiceMadeInsideTheRepeatedHour_EndsWhenTheClockLeavesTheSpan()
    {
        var s = Quiet("01:30", "02:30");
        var dnd = new DoNotDisturb();
        var first = new DateTime(2026, 11, 1, 1, 45, 0);                  // first pass, quiet
        Assert.True(dnd.IsOn(s, first));
        Assert.False(dnd.Toggle(s, first));                               // sounds given back
        Assert.False(dnd.IsOn(s, new DateTime(2026, 11, 1, 1, 59, 0)));   // still, up to the jump
        Assert.False(dnd.IsOn(s, new DateTime(2026, 11, 1, 1, 0, 0)));    // clock put back: not quiet any more, so the clock decides
        Assert.True(dnd.IsOn(s, new DateTime(2026, 11, 1, 1, 30, 0)));    // and it is quiet again at 01:30 on the wall
    }

    /// <summary>A press made before the spring jump, with the span wholly inside the skipped hour: the clock passes the
    /// span's start without ever showing it, and a choice ends when the quiet hours next begin, also when the PC slept
    /// through that moment.</summary>
    [Fact]
    public void AChoiceMadeBeforeTheSpringJump_EndsWhenTheSkippedSpanIsPassed()
    {
        var s = Quiet("02:15", "02:45");
        var dnd = new DoNotDisturb();
        var from = new DateTime(2026, 3, 8, 1, 45, 0);
        var walk = Walk(dnd, s, from, new DateTime(2026, 3, 8, 3, 45, 0), (d, wall) =>
        {
            if (wall == from) Assert.True(d.Toggle(s, wall));            // muted by hand at 01:45
        });
        Assert.True(walk.TakeWhile(m => m.Wall < new DateTime(2026, 3, 8, 2, 0, 0)).All(m => m.On));
        Assert.False(walk.First(m => m.Wall >= new DateTime(2026, 3, 8, 3, 0, 0)).On);       // 03:00: the span has gone by
    }

    // ── App ──────────────────────────────────────────────────────────────────

    /// <summary>P81: the answer the toast and the history take is asked once per alert, in the dispatcher, with the sound
    /// switch first (with the sounds off nothing is held by do-not-disturb: nothing would play), and App hands the one answer on
    /// to the history entry. The sound keeps its own gate (the pin below).</summary>
    [Fact]
    public void App_HandsTheOneHeldAnswerOn_ToTheToastAndTheHistory()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        Assert.Contains("SoundHeld = severity => _settings.Settings.EnableAlertSounds && _doNotDisturb.Silences(_settings.Settings, severity, DateTime.Now),", app);
        Assert.Contains("severity, raised, out bool soundHeld);", app);
        Assert.Contains("outcome, rule, matched, soundHeld));", app);
        var dispatcher = File.ReadAllText(RepoPaths.File("Services", "AlertDispatcher.cs"));
        Assert.Equal(1, dispatcher.Split("to.SoundHeld(").Length - 1);                      // one question per alert
        Assert.True(dispatcher.IndexOf("to.SoundHeld(", StringComparison.Ordinal) < dispatcher.IndexOf("to.Toast(", StringComparison.Ordinal));
        Assert.True(dispatcher.IndexOf("to.Toast(", StringComparison.Ordinal) < dispatcher.IndexOf("to.Sound(", StringComparison.Ordinal));
        var stragglers = File.ReadAllText(RepoPaths.File("Services", "StragglerAlerts.cs"));
        Assert.Contains("out bool soundHeld);", stragglers);                                // "Left behind" marks its entry as well
        Assert.Contains("soundHeld: soundHeld));", stragglers);
    }

    /// <summary>App.xaml.cs can't run in a test. The sound is the only thing do-not-disturb gates: the question is
    /// asked inside PlayAlertSound, after the master switch and before any file is looked for.</summary>
    [Fact]
    public void App_AsksAtTheSound_AndOnlyThere_AndKeepsTheTrayTipTrue()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        int start = app.IndexOf("private void PlayAlertSound(", StringComparison.Ordinal);
        var play = app[start..app.IndexOf("\n    }", start, StringComparison.Ordinal)];
        int master = play.IndexOf("!s.EnableAlertSounds", StringComparison.Ordinal);
        int asked = play.IndexOf("if (_doNotDisturb.Silences(s, severity, DateTime.Now))", StringComparison.Ordinal);
        int file = play.IndexOf("AlertSoundChoice.FileToPlay(", StringComparison.Ordinal);
        Assert.True(master > 0 && asked > master && file > asked, "the master switch, do-not-disturb, then the sound file");
        Assert.Equal(5, app.Split("_doNotDisturb.Silences(").Length - 1);      // the sound itself, the one-second look that lets a repeat wait (IDEAS #29), speech, which is a sound too (IDEAS #26), the push way (IDEAS #2), and the held answer the toast and the history take (P81)
        Assert.DoesNotContain("_doNotDisturb", File.ReadAllText(RepoPaths.File("Services", "AlertDispatcher.cs")));

        Assert.Equal(3, app.Split("TrayMenu.TooltipText(").Length - 1);                          // still the three places
        Assert.Equal(3, app.Split("ErrorLog.Shared.Count, DoNotDisturbOn, _focusModeOn)").Length - 1);         // and each says it (and, since IDEAS P124, whether focus mode is on)
        Assert.Contains("_hotkeyService.DoNotDisturbToggled += ToggleDoNotDisturb;", app);
        Assert.Contains("DoNotDisturbOn = () => DoNotDisturbOn,", app);
        Assert.Contains("ToggleDoNotDisturb = ToggleDoNotDisturb,", app);
        int timer = app.IndexOf("hotkeyToggleTimer.Tick += (_, _) =>", StringComparison.Ordinal);
        Assert.Contains("FollowDoNotDisturb();", app[timer..app.IndexOf("hotkeyToggleTimer.Start();", timer, StringComparison.Ordinal)]);

        // A press is one call, and its note is the one the press hands back (OnePress_FlipsItOnce_AndTheNoteSaysWhatItIsNow).
        Assert.Equal(1, app.Split("_doNotDisturb.Press(").Length - 1);
        Assert.DoesNotContain("_doNotDisturb.Toggle(", app);
        int toggle = app.IndexOf("private void ToggleDoNotDisturb()", StringComparison.Ordinal);
        var toggleBody = app[toggle..app.IndexOf("\n    }", toggle, StringComparison.Ordinal)];
        Assert.Contains("var (key, english) = _doNotDisturb.Press(_settings.Settings, DateTime.Now);", toggleBody);
        Assert.Contains("ShowTooltipFeedback(LocalizationService.Str(key, english));", toggleBody);
        // The tip is written when the answer changed, and only then (WhatTheTrayShows_HasChanged_OncePerChange).
        int followTip = app.IndexOf("private void FollowDoNotDisturb()", StringComparison.Ordinal);
        var followBody = app[followTip..app.IndexOf("\n    }", followTip, StringComparison.Ordinal)];
        Assert.Contains("if (_doNotDisturb.ChangedSinceShown(_settings?.Settings, DateTime.Now)) QueueTrayText();", followBody);
        Assert.Equal(1, followBody.Split("QueueTrayText();").Length - 1);

        // This plan's code writes no character's name to a log: the line of a held sound names the event and nobody.
        var held = play.Split('\n').Single(line => line.Contains("GATED do-not-disturb"));
        Assert.Contains("{alertType}", held);
        Assert.DoesNotContain("character", held);
    }
}
