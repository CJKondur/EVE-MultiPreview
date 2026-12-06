using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using EveMultiPreview.Interop;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Button = System.Windows.Controls.Button;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #42: a hotkey Windows refused is listed with what it is bound to, and told once in the tray. Only the
/// combination the player bound counts, not the modifier mixes around it.</summary>
public class HotkeyRefusalsTests
{
    private const uint Alt = 1, Ctrl = 2, Shift = 4, Win = 8;
    private static readonly RefusedHotkey F13 = new("F13", HotkeyRefusals.AlreadyRegistered);
    private static readonly RefusedHotkey CtrlF5 = new("^F5", HotkeyRefusals.AlreadyRegistered);

    [Theory]
    [InlineData(0u, 0u, true)]                      // F13 itself
    [InlineData(Win, 0u, false)]                    // Win + F13: one of the 15 slots around it
    [InlineData(Ctrl | Alt, 0u, false)]
    [InlineData(Ctrl, Ctrl, true)]                  // Ctrl + F5 itself
    [InlineData(Ctrl | Shift, Ctrl, false)]
    [InlineData(Ctrl | Alt | Shift | Win, Ctrl | Alt | Shift | Win, true)]
    [InlineData(Ctrl | 0x4000u, Ctrl, true)]        // MOD_NOREPEAT is no modifier key
    public void OnlyTheCombinationThePlayerBound_IsTold(uint slot, uint bound, bool told)
    {
        Assert.Equal(told, HotkeyRefusals.IsThePlayersOwn(slot, bound));
        Assert.Equal((Alt, Ctrl, Shift, Win), (User32.MOD_ALT, User32.MOD_CONTROL, User32.MOD_SHIFT, User32.MOD_WIN));
    }

    [Fact]
    public void TheReason_IsAnotherProgram_OnlyWhenWindowsSaysSo()
    {
        Assert.Equal(1409, HotkeyRefusals.AlreadyRegistered);
        Assert.True(F13.Taken);
        Assert.False(new RefusedHotkey("F13", 87).Taken);
    }

    private const uint VkPause = 0x13, VkF5 = 0x74, VkF13 = 0x7C;

    /// <summary>What a registration hands on: of every slot Windows refused, the combination the player bound, each
    /// with what Windows said about it, in the order they were asked for.</summary>
    [Fact]
    public void OfTheSlotsWindowsRefused_ThePlayersOwnCombinationsAreTold_EachWithWhatWindowsSaid()
    {
        var refused = new[]
        {
            new RefusedSlot("F13", Win, 0, VkF13, HotkeyRefusals.AlreadyRegistered),              // Win + F13: one of the 15 slots around F13
            new RefusedSlot("F13", 0, 0, VkF13, HotkeyRefusals.AlreadyRegistered),                // F13 itself
            new RefusedSlot("^F5", Ctrl | Shift, Ctrl, VkF5, HotkeyRefusals.AlreadyRegistered),
            new RefusedSlot("^F5", Ctrl, Ctrl, VkF5, 87),                                         // Ctrl + F5 itself, and not for another program
        };
        Assert.Equal(new[] { new RefusedHotkey("F13", HotkeyRefusals.AlreadyRegistered), new RefusedHotkey("^F5", 87) },
            HotkeyRefusals.Told(refused, pauseSlot: null));
        Assert.Empty(HotkeyRefusals.Told(Array.Empty<RefusedSlot>(), pauseSlot: null));
        Assert.Empty(HotkeyRefusals.Told(refused.Where(slot => slot.Modifiers != slot.BoundModifiers), pauseSlot: null));
    }

    /// <summary>The pause key is registered first and apart from the others. A second binding of its combination is
    /// refused with 1409 because MultiPreview itself has it: that is not "another program has it".</summary>
    [Fact]
    public void ARefusalOfTheSlotThePauseKeyHolds_IsNotTold()
    {
        var refused = new[]
        {
            new RefusedSlot("Pause", 0, 0, VkPause, HotkeyRefusals.AlreadyRegistered),            // a second binding of the pause key's combination
            new RefusedSlot("F13", 0, 0, VkF13, HotkeyRefusals.AlreadyRegistered),
            new RefusedSlot("^Pause", Ctrl, Ctrl, VkPause, HotkeyRefusals.AlreadyRegistered),     // the same key with Ctrl: another combination
        };
        string[] Told((uint Modifiers, uint VirtualKey)? pauseSlot) => HotkeyRefusals.Told(refused, pauseSlot).Select(r => r.Hotkey).ToArray();

        Assert.Equal(new[] { "F13", "^Pause" }, Told((0, VkPause)));
        Assert.Equal(new[] { "F13", "^Pause" }, Told((User32.MOD_NOREPEAT, VkPause)));            // MOD_NOREPEAT is no modifier key
        Assert.Equal(new[] { "Pause", "F13" }, Told((Ctrl, VkPause)));                            // the pause key is Ctrl + Pause
        Assert.Equal(new[] { "Pause", "F13", "^Pause" }, Told((0, VkF5)));                        // the pause key is another key
        Assert.Equal(new[] { "Pause", "F13", "^Pause" }, Told(null));                             // no pause key is registered: all three are news
    }

    [Fact]
    public void TheList_HoldsWhatTheLastRegistrationWasRefused_AndSaysWhenThatChanges()
    {
        var list = new RefusedHotkeyList();
        int changes = 0;
        list.Changed += () => changes++;
        Assert.False(list.Asked);
        Assert.Empty(list.Current);

        list.Registered(new[] { F13, CtrlF5, new RefusedHotkey("f13", HotkeyRefusals.AlreadyRegistered) });
        Assert.True(list.Asked);
        Assert.Equal(new[] { "F13", "^F5" }, list.Current.Select(r => r.Hotkey));       // each key once
        Assert.Equal(1, changes);
        list.Registered(new[] { F13, CtrlF5 });               // EVE came to the front again: the same answer
        Assert.Equal(1, changes);

        list.PauseKey(new RefusedHotkey("Pause", HotkeyRefusals.AlreadyRegistered));
        Assert.Equal(new[] { "Pause", "F13", "^F5" }, list.Current.Select(r => r.Hotkey));
        Assert.Equal(2, changes);
        list.PauseKey(null);
        Assert.Equal(3, changes);

        list.Registered(Array.Empty<RefusedHotkey>());        // the other program was closed
        Assert.Empty(list.Current);
        Assert.True(list.Asked);
        Assert.Equal(4, changes);
    }

    /// <summary>Where the hotkeys are released and no registration follows, nothing is known of them any more. That
    /// is said by nobody: there is nothing refused to tell, and the card looks again by itself.</summary>
    [Fact]
    public void ReleasingEveryHotkey_ForgetsWithoutSayingSo()
    {
        var list = new RefusedHotkeyList();
        int changes = 0;
        list.Changed += () => changes++;
        list.Registered(new[] { F13 });
        list.PauseKey(new RefusedHotkey("Pause", 5));
        list.Forget();
        Assert.Empty(list.Current);
        Assert.False(list.Asked);
        Assert.Equal(2, changes);
        list.PauseKey(null);                                  // the pause key registered again
        Assert.Equal(2, changes);
        list.Registered(new[] { F13 });
        Assert.Equal(3, changes);
        Assert.Equal("F13", list.Current.Single().Hotkey);
    }

    /// <summary>A settings change releases every hotkey and asks for them again within half a second. The list of the
    /// registration before stays until then, so the card never says "not checked yet" in between. It is forgotten
    /// only where no registration follows: while hotkeys are paused, or while no EVE client is running.</summary>
    [Theory]
    [InlineData(false, true, false)]        // running normally: the next registration replaces the list
    [InlineData(true, true, true)]          // paused
    [InlineData(false, false, true)]        // no EVE client
    [InlineData(true, false, true)]
    public void ASettingsChange_ForgetsTheList_OnlyWhereNoRegistrationFollows(bool paused, bool anyClient, bool forgotten) =>
        Assert.Equal(forgotten, HotkeyRefusals.ForgottenAtASettingsChange(paused, anyClient));

    /// <summary>Which tray balloon a click belongs to. Only the note about refused hotkeys opens the hotkeys page: a
    /// balloon shown after it ("Client positions saved") takes its place, and a click on that one opens nothing.</summary>
    [Fact]
    public void AClickOpensTheHotkeysPage_OnlyOnTheNoteAboutRefusedHotkeys()
    {
        var note = new RefusalNote();
        Assert.False(note.Clicked());                         // a click on some balloon before any note

        note.Shown(refusalNote: true);
        Assert.True(note.Up);
        Assert.True(note.Clicked());                          // opens the page …
        Assert.False(note.Up);
        Assert.False(note.Clicked());                         // … once

        note.Shown(refusalNote: true);
        note.Closed();                                        // it went away by itself
        Assert.False(note.Clicked());

        note.Shown(refusalNote: true);
        note.Shown(refusalNote: false);                       // another balloon took its place
        Assert.False(note.Up);
        Assert.False(note.Clicked());

        note.Shown(refusalNote: false);
        note.Shown(refusalNote: true);                        // and the other way round
        Assert.True(note.Clicked());
    }

    [Fact]
    public void EachRefusedHotkey_IsToldOnceASession()
    {
        var announcer = new RefusalAnnouncer();
        Assert.Equal(new[] { F13 }, announcer.New(new[] { F13 }));
        Assert.Empty(announcer.New(new[] { F13 }));                          // the next settings change: the same key
        Assert.Equal(new[] { CtrlF5 }, announcer.New(new[] { F13, CtrlF5 }));
        Assert.Empty(announcer.New(Array.Empty<RefusedHotkey>()));           // freed …
        Assert.Empty(announcer.New(new[] { new RefusedHotkey(" f13 ", 5) }));    // … and taken again: told already
    }

    private static RefusedHotkey Taken(string hotkey) => new(hotkey, HotkeyRefusals.AlreadyRegistered);

    /// <summary>"^!F5" and "!^F5" are one combination: the same key with the same modifiers, in whatever order and
    /// case they are written (the conflict check's own rule, HotkeyText.Clashes). The list holds it once, by the
    /// spelling it met first, and it is told once: one row on the card, one name in the tray's note. The same key
    /// with other modifiers is another key.</summary>
    [Fact]
    public void TwoSpellingsOfOneCombination_AreOneRefusedKey_ListedOnceAndToldOnce()
    {
        var list = new RefusedHotkeyList();
        list.Registered(new[] { Taken("^!F5"), Taken("!^F5"), Taken(" !^f5 "), Taken("^F5"), Taken("F5"), Taken("^!F6") });
        Assert.Equal(new[] { "^!F5", "^F5", "F5", "^!F6" }, list.Current.Select(r => r.Hotkey));

        list.PauseKey(Taken("!^F5"));                         // the pause key, spelled the other way round: no second row
        Assert.Equal(new[] { "!^F5", "^F5", "F5", "^!F6" }, list.Current.Select(r => r.Hotkey));

        var announcer = new RefusalAnnouncer();
        Assert.Equal(new[] { "^!F5" }, announcer.New(new[] { Taken("^!F5"), Taken("!^F5") }).Select(r => r.Hotkey));
        Assert.Empty(announcer.New(new[] { new RefusedHotkey(" !^f5 ", 5) }));       // spelled otherwise the next time: told already
        Assert.Equal(new[] { "^F5", "F5" }, announcer.New(new[] { Taken("!^F5"), Taken("^F5"), Taken("F5") }).Select(r => r.Hotkey));

        // What reaches the tray's note names the key once.
        var twice = new RefusedHotkeyList();
        twice.Registered(new[] { Taken("^!F5"), Taken("!^F5") });
        var note = HotkeyRefusals.Note(new RefusalAnnouncer().New(twice.Current));
        Assert.Equal(2, note.Split("Ctrl + Alt + F5").Length);
    }

    [Fact]
    public void TheTraysNote_NamesEachKeyAndWhatItIsBoundTo()
    {
        var ctrlAltF5 = new RefusedHotkey("^!F5", HotkeyRefusals.AlreadyRegistered);
        Assert.Contains("F13, Ctrl + Alt + F5", HotkeyRefusals.Note(new[] { F13, ctrlAltF5 }));             // as the settings show a key
        string? BoundTo(string hotkey) => hotkey == "F13" ? "Next client" : null;
        var named = HotkeyRefusals.Note(new[] { F13, ctrlAltF5 }, BoundTo);
        Assert.Contains("F13 (Next client), Ctrl + Alt + F5", named);
        Assert.DoesNotContain("{0}", named);

        var many = Enumerable.Range(13, 6).Select(n => new RefusedHotkey("F" + n, HotkeyRefusals.AlreadyRegistered)).ToList();
        var note = HotkeyRefusals.Note(many);
        Assert.Contains("F13, F14, F15, …", note);
        Assert.DoesNotContain("F16", note);

        // The "…" stands for keys that are not named: three keys are all named, the fourth is the first that is not.
        Assert.Equal(3, HotkeyRefusals.MaxNamed);
        var three = HotkeyRefusals.Note(many.Take(3).ToList());
        Assert.Contains("F13, F14, F15", three);
        Assert.DoesNotContain("…", three);
        Assert.Contains("F13, F14, F15, …", HotkeyRefusals.Note(many.Take(4).ToList()));
    }

    /// <summary>A balloon holds 255 characters. A note that is too long gives up the names of what the keys are bound
    /// to one at a time, from the last key named, until it fits: the first key keeps its name the longest. Asked in
    /// every language's own wording: the long ones (fr, es, ru) leave the least room.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("ru")]
    [InlineData("de")]
    [InlineData("it")]
    [InlineData("zh")]
    [InlineData("ja")]
    [InlineData("ko")]
    public void ANoteTooLongForABalloon_GivesUpActionNamesFromTheEnd_UntilItFits(string lang)
    {
        var format = TestStrings.Load(lang)["L.Tray.KeysRefused"];
        var keys = new[] { F13, new RefusedHotkey("F14", HotkeyRefusals.AlreadyRegistered), new RefusedHotkey("F15", HotkeyRefusals.AlreadyRegistered) };
        const string Bare = "F13, F14, F15";
        int room = HotkeyRefusals.MaxNoteLength - (format.Length - "{0}".Length);      // what the keys and their names may take
        Assert.True(room >= Bare.Length + 3 * 12, $"{lang}: the note's own words leave {room} characters for the keys");

        // Each key's action is named by the key's last digit, as often as asked: "F13 (333)". A name costs its
        // length and three characters more.
        string Name(char digit, int length) => new string(digit, length);
        string Note(int length) => HotkeyRefusals.NoteIn(format, keys, hotkey => Name(hotkey[^1], length));

        int allFit = (room - Bare.Length) / 3 - 3;
        Assert.Equal(string.Format(format, $"F13 ({Name('3', allFit)}), F14 ({Name('4', allFit)}), F15 ({Name('5', allFit)})"), Note(allFit));

        int twoFit = (room - Bare.Length) / 2 - 3;                                      // three such names are too long, two fit
        Assert.Equal(string.Format(format, $"F13 ({Name('3', twoFit)}), F14 ({Name('4', twoFit)}), F15"), Note(twoFit));

        int oneFits = room - Bare.Length - 3;                                           // one such name fills the balloon to its last character
        var one = Note(oneFits);
        Assert.Equal(string.Format(format, $"F13 ({Name('3', oneFits)}), F14, F15"), one);
        Assert.Equal(HotkeyRefusals.MaxNoteLength, one.Length);
        Assert.Equal(255, one.Length);                                                  // what a balloon holds, by number: not whatever the constant says

        Assert.Equal(string.Format(format, Bare), Note(oneFits + 1));                   // one character more: the keys alone
    }

    [Fact]
    public void TheLikelyOwners_AreTheKnownProgramsThatAreRunning()
    {
        Assert.Equal(new[] { "AMD Software", "ShareX", "Greenshot", "AutoHotkey" },
            HotkeyRefusals.Suspects(new[] { "explorer", "autohotkey64", "GREENSHOT.EXE", "AutoHotkeyU32", "sharex", "AMDRSServ", "exefile", "", " " }));
        Assert.Equal(new[] { "EVE-O Preview" }, HotkeyRefusals.Suspects(new[] { "EVE-O Preview.exe", "exefile" }));    // another preview tool left running
        Assert.Empty(HotkeyRefusals.Suspects(new[] { "explorer", "exefile", "notepad" }));
        Assert.Empty(HotkeyRefusals.Suspects(Array.Empty<string>()));
        Assert.All(HotkeyRefusals.Known, known => Assert.False(known.Process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain(HotkeyRefusals.Known, known => known.Process.Contains("exefile", StringComparison.OrdinalIgnoreCase));    // never EVE itself
    }

    /// <summary>Windows answers 1409 only when a program took the combination with RegisterHotKey. A program that
    /// reads keys another way (a keyboard hook, or asking for the key's state) cannot be the owner, however often it
    /// runs beside EVE: naming it would send the player to the wrong program.</summary>
    [Fact]
    public void AProgramThatDoesNotRegisterHotkeys_IsNeverNamedAsAnOwner()
    {
        var bystanders = new[]
        {
            "Discord", "DiscordPTB", "DiscordCanary", "obs64", "obs32", "steam", "GameOverlayUI", "ts3client_win64", "TeamSpeak", "mumble",
        };
        Assert.Empty(HotkeyRefusals.Suspects(bystanders));
        foreach (var gone in new[] { "Discord", "OBS", "Steam", "TeamSpeak", "Mumble" })
            Assert.DoesNotContain(HotkeyRefusals.Known, known => known.Name.Contains(gone, StringComparison.OrdinalIgnoreCase));

        // Every build of AutoHotkey is one program to the player.
        foreach (var build in new[] { "AutoHotkey", "AutoHotkey32", "AutoHotkey64", "AutoHotkeyA32", "AutoHotkeyU32", "AutoHotkeyU64" })
            Assert.Equal(new[] { "AutoHotkey" }, HotkeyRefusals.Suspects(new[] { build + ".exe" }));
    }

    /// <summary>Xbox Game Bar's keys are combinations with the Win key, and for those the card names Windows itself
    /// (below): it is not on the list of programs. AMD's program has one name, whichever of its processes runs.</summary>
    [Fact]
    public void XboxGameBar_IsNotOnTheList_AndAmdsProgramHasOneName()
    {
        Assert.Empty(HotkeyRefusals.Suspects(new[] { "GameBar", "GameBar.exe", "GameBarFTServer", "XboxGameBar" }));
        Assert.DoesNotContain(HotkeyRefusals.Known, known =>
            known.Name.Contains("Game Bar", StringComparison.OrdinalIgnoreCase) || known.Process.Contains("GameBar", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(new[] { "AMD Software" }, HotkeyRefusals.Suspects(new[] { "RadeonSoftware.exe", "AMDRSServ" }));
        Assert.Equal(new[] { "AMD Software" },
            HotkeyRefusals.Known.Where(known => known.Name.Contains("AMD", StringComparison.Ordinal)).Select(known => known.Name).Distinct());
    }

    /// <summary>What the card and the help say about the usual owners follows the list, in every language: the
    /// programs that left it are not named any more, and the ones on it are named as the list names them (a product
    /// name is not translated).</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("zh")]
    [InlineData("ru")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("ja")]
    [InlineData("ko")]
    [InlineData("it")]
    public void TheUsualOwners_AreNamedAsTheListHasThem_InEveryLanguage(string lang)
    {
        var strings = TestStrings.Load(lang);
        var usual = new[] { "NVIDIA", "AMD Software", "ShareX", "Greenshot", "AutoHotkey", "PowerToys" };
        foreach (var named in usual)
            Assert.Contains(HotkeyRefusals.Known, known => known.Name.Contains(named, StringComparison.Ordinal));
        foreach (var key in new[] { "L.S.Refused.Usual", "L.Help.clients.hotkeys.refused.Body" })
        {
            foreach (var gone in new[] { "Discord", "OBS", "Steam", "TeamSpeak", "Mumble", "Game Bar" })
                Assert.False(strings[key].Contains(gone, StringComparison.Ordinal), $"{lang} {key} still names {gone}");
            foreach (var named in usual)
                Assert.True(strings[key].Contains(named, StringComparison.Ordinal), $"{lang} {key} does not name {named}");
        }
        // The line for a key bound with the Win key names who has it then, and no program of the list.
        Assert.True(strings[WinKeyLine].Contains("Windows", StringComparison.Ordinal), $"{lang} {WinKeyLine} does not name Windows");
        foreach (var program in HotkeyRefusals.Known.Select(known => known.Name).Distinct())
            Assert.False(strings[WinKeyLine].Contains(program, StringComparison.Ordinal), $"{lang} {WinKeyLine} names {program}");
    }

    // ── the card ─────────────────────────────────────────────────────────────

    [Fact]
    public void TheCard_SaysNotCheckedYet_ThenAllAccepted_ThenWhatWasRefusedAndByWhom() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var hotkeys = new HotkeyService();
        try
        {
            var s = t.Service.Settings;
            s.GlobalCycleForwardHotkey = "F13";
            s.DoNotDisturbHotkey = "^F5";
            var ctx = new SettingsContext(t.Service, t.Applier, new AppServices { Hotkeys = hotkeys }, t.Host);
            var running = new List<string> { "explorer", "exefile" };
            var card = new RefusedHotkeysEditor(ctx, () => running);

            Assert.Equal("L.S.Refused.NotYet", card.Summary);              // no language is loaded in a test: the key is the text
            Assert.Empty(card.Rows);
            Assert.Null(card.Running);

            hotkeys.Refused.Registered(Array.Empty<RefusedHotkey>());
            card.Refresh();
            Assert.Equal("L.S.Refused.None", card.Summary);
            Assert.Null(card.Running);                                     // nobody is asked who has what nobody has

            hotkeys.Refused.Registered(new[] { F13, new RefusedHotkey("^F5", 87) });
            card.Refresh();
            Assert.Equal("L.S.Refused.Count", card.Summary);
            Assert.Equal(new[] { "F13", "Ctrl + F5" }, card.Rows.Select(r => r.KeyText));
            Assert.Equal(new[] { "L.S.Refused.Taken", "L.S.Refused.Error" }, card.Rows.Select(r => r.Reason));
            Assert.Equal("AppSettings.GlobalCycleForwardHotkey", card.Rows[0].Uses.Single().Id);      // a use is named by its setting
            Assert.Equal("AppSettings.DoNotDisturbHotkey", card.Rows[1].Uses.Single().Id);
            Assert.Empty(card.Running!);                                   // none of the known programs runs: the usual ones are named
            Assert.Equal("L.S.Refused.Usual", card.Owners);

            card.Open(card.Rows[1].Uses.Single());
            Assert.Equal((AlertsPages.SoundsId, (string?)"alerts.sounds.dndHotkey"), t.Host.Navigations.Single());

            running.AddRange(new[] { "ShareX", "greenshot.exe", "Discord" });
            card.Refresh();
            Assert.Equal(new[] { "ShareX", "Greenshot" }, card.Running);
            Assert.Equal("L.S.Refused.Running", card.Owners);
            Assert.False(t.Timer.Armed);                                   // the card shows the app's state: it saves nothing
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>"Who may have it" is a question only for a key another program took (1409). For any other refusal
    /// nobody is asked, and no program is named as the owner.</summary>
    [Fact]
    public void TheOwnersLine_ShowsOnlyForAKeyAnotherProgramHas() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var hotkeys = new HotkeyService();
        try
        {
            var ctx = new SettingsContext(t.Service, t.Applier, new AppServices { Hotkeys = hotkeys }, t.Host);
            int asked = 0;
            var card = new RefusedHotkeysEditor(ctx, () => { asked++; return new[] { "ShareX" }; });

            hotkeys.Refused.Registered(new[] { new RefusedHotkey("^F5", 87) });      // refused, but not because it is taken
            card.Refresh();
            Assert.Equal("L.S.Refused.Error", card.Rows.Single().Reason);
            Assert.Equal("", card.Owners);
            Assert.Null(card.Running);
            Assert.Equal(0, asked);

            hotkeys.Refused.Registered(new[] { new RefusedHotkey("^F5", 87), F13 });
            card.Refresh();
            Assert.Equal("L.S.Refused.Running", card.Owners);
            Assert.Equal(new[] { "ShareX" }, card.Running);
            Assert.Equal(1, asked);

            hotkeys.Refused.Registered(new[] { new RefusedHotkey("^F5", 5) });        // the taken key was freed; the other is still refused
            card.Refresh();
            Assert.Equal("", card.Owners);
            Assert.Null(card.Running);
        }
        finally { t.Service.Dispose(); }
    });

    private const string WinKeyLine = "L.S.Refused.WinKey";

    /// <summary>Windows keeps many combinations with the Win key for itself (Win + L, Win + G …). When it refuses a
    /// hotkey the player bound WITH Win, the owner is most likely Windows: the owners line says so first. A program
    /// may have it all the same (PowerToys and AutoHotkey hold Win combinations mostly), so the known programs that
    /// are running are named under it, as for any taken key. Win is a modifier only in front of a key: "#" alone is
    /// the key of that name.</summary>
    [Theory]
    [InlineData("#F5", true)]
    [InlineData("^#F5", true)]
    [InlineData(" !#f5 ", true)]
    [InlineData("#g", true)]
    [InlineData("+^!#F12", true)]
    [InlineData("^F5", false)]
    [InlineData("F13", false)]
    [InlineData("#", false)]            // the key "#", with no modifier
    [InlineData("^#", false)]           // Ctrl + the key "#"
    public void ForAKeyBoundWithWin_TheOwnersLineNamesWindowsItself_AndTheKnownProgramsThatAreRunning(string hotkey, bool win) => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var hotkeys = new HotkeyService();
        try
        {
            var ctx = new SettingsContext(t.Service, t.Applier, new AppServices { Hotkeys = hotkeys }, t.Host);
            int asked = 0;
            var card = new RefusedHotkeysEditor(ctx, () => { asked++; return new[] { "PowerToys", "AutoHotkey64" }; });
            hotkeys.Refused.Registered(new[] { Taken(hotkey) });
            card.Refresh();

            Assert.Equal("L.S.Refused.Taken", card.Rows.Single().Reason);      // the row says what Windows said
            Assert.Equal(win ? new[] { WinKeyLine, "L.S.Refused.Running" } : new[] { "L.S.Refused.Running" }, card.Owners.Split('\n'));
            Assert.Equal(1, asked);
            Assert.Equal(new[] { "AutoHotkey", "PowerToys" }, card.Running);
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>The usual programs are a guess for a key without Win. Under the line that names Windows they are not
    /// listed: with none of the known programs running, a Win combination has Windows alone on its owners line.</summary>
    [Fact]
    public void ForAKeyBoundWithWin_WhileNoKnownProgramRuns_TheOwnersLineNamesWindowsAlone() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var hotkeys = new HotkeyService();
        try
        {
            var ctx = new SettingsContext(t.Service, t.Applier, new AppServices { Hotkeys = hotkeys }, t.Host);
            var running = new List<string> { "explorer", "exefile" };
            int asked = 0;
            var card = new RefusedHotkeysEditor(ctx, () => { asked++; return running; });
            hotkeys.Refused.Registered(new[] { Taken("#F5") });
            card.Refresh();
            Assert.Equal(WinKeyLine, card.Owners);
            Assert.Empty(card.Running!);                                       // asked, and none of them runs
            Assert.Equal(1, asked);

            running.Add("PowerToys");                                          // one is started: named at the next look
            card.Refresh();
            Assert.Equal(new[] { WinKeyLine, "L.S.Refused.Running" }, card.Owners.Split('\n'));
            Assert.Equal(new[] { "PowerToys" }, card.Running);
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>With a Win combination and another key both taken, both lines are said: Windows for the one, the
    /// programs for the other. A Win combination refused for another reason than "taken" names nobody, like any key.</summary>
    [Fact]
    public void AWinKeyBesideAnotherTakenKey_SaysBoth_AndOneRefusedForAnotherReason_NamesNobody() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var hotkeys = new HotkeyService();
        try
        {
            var ctx = new SettingsContext(t.Service, t.Applier, new AppServices { Hotkeys = hotkeys }, t.Host);
            var running = new List<string> { "ShareX" };
            int asked = 0;
            var card = new RefusedHotkeysEditor(ctx, () => { asked++; return running; });

            hotkeys.Refused.Registered(new[] { Taken("#F5"), F13 });
            card.Refresh();
            Assert.Equal(new[] { WinKeyLine, "L.S.Refused.Running" }, card.Owners.Split('\n'));
            Assert.Equal(new[] { "ShareX" }, card.Running);
            Assert.Equal(1, asked);

            running.Clear();                                                   // none of the known programs runs: the usual ones
            card.Refresh();
            Assert.Equal(new[] { WinKeyLine, "L.S.Refused.Usual" }, card.Owners.Split('\n'));

            hotkeys.Refused.Registered(new[] { new RefusedHotkey("#F5", 87), new RefusedHotkey("^F5", 87) });
            card.Refresh();
            Assert.Equal("", card.Owners);
            Assert.Null(card.Running);
            Assert.Equal(2, asked);

            hotkeys.Refused.Registered(new[] { new RefusedHotkey("#F5", 87), F13 });      // only the key without Win is taken
            card.Refresh();
            Assert.Equal("L.S.Refused.Usual", card.Owners);
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>"^!F5" and "!^F5" are one key. A use belongs to a refused key by the rule the conflict check has
    /// (HotkeyText.Clashes), not by how the two are spelled; and a bare key is not that key with a modifier.</summary>
    [Fact]
    public void AUseBelongsToARefusedKey_HoweverItsModifiersAreWritten() => Sta.Run(() =>
    {
        var uses = new[]
        {
            new HotkeyUse("a", "Alpha", "!^F5"), new HotkeyUse("b", "Bravo", " ^!f5 "), new HotkeyUse("c", "Charlie", "^F5"),
            new HotkeyUse("d", "Delta", "F5"), new HotkeyUse("e", "Echo", "^!F6"),
        };
        Assert.Equal(new[] { "a", "b" }, RefusedHotkeysEditor.UsesOf("^!F5", uses).Select(u => u.Id));
        Assert.Equal(new[] { "a", "b" }, RefusedHotkeysEditor.UsesOf("!^f5", uses).Select(u => u.Id));
        Assert.Equal(new[] { "d" }, RefusedHotkeysEditor.UsesOf("F5", uses).Select(u => u.Id));
        Assert.Empty(RefusedHotkeysEditor.UsesOf("F13", uses));

        // The card's row, and the name the tray's note gives the key (the first use).
        using var t = new TestSettings();
        using var hotkeys = new HotkeyService();
        try
        {
            t.Service.Settings.DoNotDisturbHotkey = "!^F5";
            var ctx = new SettingsContext(t.Service, t.Applier, new AppServices { Hotkeys = hotkeys }, t.Host);
            hotkeys.Refused.Registered(new[] { new RefusedHotkey("^!F5", HotkeyRefusals.AlreadyRegistered) });
            var card = new RefusedHotkeysEditor(ctx, () => Array.Empty<string>());
            Assert.Equal("AppSettings.DoNotDisturbHotkey", card.Rows.Single().Uses.Single().Id);
        }
        finally { t.Service.Dispose(); }

        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        int action = app.IndexOf("private string? ActionOfHotkey(string hotkey)", StringComparison.Ordinal);
        var body = app[action..app.IndexOf(";\n", action, StringComparison.Ordinal)];
        Assert.Contains("SettingsUi.RefusedHotkeysEditor.UsesOf(hotkey,", body);
        Assert.Contains(".FirstOrDefault()?.Label", body);
    });

    private const string AgainKey = "L.S.Refused.Again";

    /// <summary>Every button inside the card, in the order shown: the links of the rows, then "Check again".</summary>
    private static List<Button> Buttons(DependencyObject root)
    {
        var found = new List<Button>();
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is Button button) found.Add(button);
            found.AddRange(Buttons(child));
        }
        return found;
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    /// <summary>With hotkeys that work everywhere, a key is asked for once and stays registered: a key the player has
    /// just freed in the other program would stay listed, and dead, until some setting changes. "Check again" asks
    /// Windows once more and shows the answer at once. It is there only while a key is refused.</summary>
    [Fact]
    public void CheckAgain_IsOfferedWhileAKeyIsRefused_AsksTheApp_AndShowsTheAnswer() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var hotkeys = new HotkeyService();
        try
        {
            t.Service.Settings.GlobalCycleForwardHotkey = "F13";
            int asked = 0;
            var services = new AppServices
            {
                Hotkeys = hotkeys,
                // The app asks Windows again and has the answer when it returns. Here the key was freed meanwhile.
                CheckHotkeysAgain = () => { asked++; hotkeys.Refused.Registered(Array.Empty<RefusedHotkey>()); },
            };
            var card = new RefusedHotkeysEditor(new SettingsContext(t.Service, t.Applier, services, t.Host), () => Array.Empty<string>());
            var again = Buttons(card).Single(b => ButtonKeys.Of(b) == AgainKey);
            Assert.Equal(Visibility.Collapsed, again.Visibility);                      // nothing was asked yet: nothing to check again

            hotkeys.Refused.Registered(Array.Empty<RefusedHotkey>());
            card.Refresh();
            Assert.Equal(Visibility.Collapsed, again.Visibility);                      // every key accepted

            hotkeys.Refused.Registered(new[] { F13 });
            card.Refresh();
            Assert.Equal(Visibility.Visible, again.Visibility);
            Assert.Equal(0, asked);

            Click(again);
            Assert.Equal(1, asked);
            Assert.Equal("L.S.Refused.None", card.Summary);                            // shown at once, not at the card's next look
            Assert.Empty(card.Rows);
            Assert.Equal(Visibility.Collapsed, again.Visibility);
            Assert.False(t.Timer.Armed);                                               // asking again saves nothing and applies nothing
            Assert.Empty(t.Calls);

            // A window that has the list but nobody to ask (no app behind it) offers no button that would do nothing.
            hotkeys.Refused.Registered(new[] { F13 });
            var bare = new RefusedHotkeysEditor(new SettingsContext(t.Service, t.Applier, new AppServices { Hotkeys = hotkeys }, t.Host), () => Array.Empty<string>());
            Assert.Single(bare.Rows);
            Assert.Equal(Visibility.Collapsed, Buttons(bare).Single(b => ButtonKeys.Of(b) == AgainKey).Visibility);
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>A held Enter clicks "Check again" at the keyboard's repeat rate, about 30 times a second, and every
    /// check releases and registers every hotkey. A click within half a second of the click before it is ignored, so
    /// a held key checks once. The card is handed its clock: milliseconds that only go forward.</summary>
    [Fact]
    public void CheckAgain_IgnoresAClickWithinHalfASecondOfTheClickBefore() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var hotkeys = new HotkeyService();
        try
        {
            int asked = 0;
            long now = 0;                                                              // a clock that starts at nothing: the first click is taken all the same
            var services = new AppServices { Hotkeys = hotkeys, CheckHotkeysAgain = () => asked++ };      // the key stays refused
            var card = new RefusedHotkeysEditor(new SettingsContext(t.Service, t.Applier, services, t.Host), () => Array.Empty<string>(), () => now);
            hotkeys.Refused.Registered(new[] { F13 });
            card.Refresh();
            var again = Buttons(card).Single(b => ButtonKeys.Of(b) == AgainKey);
            Assert.Equal(500, RefusedHotkeysEditor.AgainEveryMs);

            Click(again);
            Assert.Equal(1, asked);
            for (int i = 0; i < 60; i++)                                               // Enter held for two seconds: a click every 33 ms
            {
                now += 33;
                Click(again);
            }
            Assert.Equal(1, asked);
            now += 499;
            Click(again);
            Assert.Equal(1, asked);                                                    // 499 ms after the last click
            now += 500;
            Click(again);
            Assert.Equal(2, asked);                                                    // half a second without a click: taken
            now += 500;
            Click(again);
            Assert.Equal(3, asked);
            Assert.Equal(Visibility.Visible, again.Visibility);                        // still refused: the button stays
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>Everything of one type inside the card, in the order shown.</summary>
    private static IEnumerable<T> Inside<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T hit) yield return hit;
            foreach (var deeper in Inside<T>(child)) yield return deeper;
        }
    }

    /// <summary>After a good check the button goes away. Where the keyboard was on it, the keyboard goes to the card's
    /// summary line, which says what the check found, and not to the window. Where the keyboard is asked of the
    /// card's own focus scope: what the window gives the keyboard to, and gives it back to when it comes to the
    /// front again. No window and no real keyboard is needed to see it. The summary line takes the keyboard only
    /// this way: it is no stop for the Tab key.</summary>
    [Fact]
    public void WhenCheckAgainGoesAway_TheKeyboardStaysInTheCard_OnTheSummaryLine() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var hotkeys = new HotkeyService();
        try
        {
            bool freed = false;
            long now = 0;
            var services = new AppServices
            {
                Hotkeys = hotkeys,
                CheckHotkeysAgain = () => { if (freed) hotkeys.Refused.Registered(Array.Empty<RefusedHotkey>()); },
            };
            var card = new RefusedHotkeysEditor(new SettingsContext(t.Service, t.Applier, services, t.Host), () => Array.Empty<string>(), () => now);
            var again = Buttons(card).Single(b => ButtonKeys.Of(b) == AgainKey);
            var summary = Inside<TextBlock>(card).Single(text => text.Text == card.Summary);
            var scope = System.Windows.Input.FocusManager.GetFocusScope(again);
            object? Focused() => System.Windows.Input.FocusManager.GetFocusedElement(scope);
            void Refuse()
            {
                hotkeys.Refused.Registered(new[] { F13 });
                card.Refresh();
                Assert.Equal(Visibility.Visible, again.Visibility);
            }

            // The keyboard is somewhere else: the button goes away, and nothing is moved.
            Refuse();
            freed = true;
            Click(again);
            Assert.Equal(Visibility.Collapsed, again.Visibility);
            Assert.Null(Focused());

            // The keyboard is on the button, and the key is still refused: the button stays, and so does the keyboard.
            Refuse();
            System.Windows.Input.FocusManager.SetFocusedElement(scope, again);
            freed = false;
            now += 1000;
            Click(again);
            Assert.Equal(Visibility.Visible, again.Visibility);
            Assert.Same(again, Focused());

            // The key was freed: the button goes away, and the keyboard is on the summary line, which says so.
            freed = true;
            now += 1000;
            Click(again);
            Assert.Equal(Visibility.Collapsed, again.Visibility);
            Assert.Same(summary, Focused());
            Assert.Equal("L.S.Refused.None", summary.Text);
            Assert.Equal(card.Summary, summary.Text);

            // The same when the card finds the key freed by itself (its look every two seconds).
            Refuse();
            System.Windows.Input.FocusManager.SetFocusedElement(scope, again);
            hotkeys.Refused.Registered(Array.Empty<RefusedHotkey>());
            card.Look();
            Assert.Equal(Visibility.Collapsed, again.Visibility);
            Assert.Same(summary, Focused());

            Assert.True(summary.Focusable);
            Assert.False(System.Windows.Input.KeyboardNavigation.GetIsTabStop(summary));       // not one more stop for the Tab key
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>A key's uses are buttons that open the card where the key is set. Two rows can show the same label
    /// ("Next client" of two groups): a screen reader hears the key first. A use nothing in the window sets has
    /// nowhere to go, and its button is dead.</summary>
    [Fact]
    public void AUsesButton_IsNamedByItsKeyAndItsLabel_AndIsDeadWhereNothingSetsTheUse() => Sta.Run(() =>
    {
        var stringsBefore = LocalizationService.DetachedStrings;
        Func<AppSettings, IEnumerable<HotkeyUse>> nowhere = _ => new[] { new HotkeyUse("fixture:nowhere", "Fixture Nowhere", "^F5") };
        using var t = new TestSettings();
        using var hotkeys = new HotkeyService();
        try
        {
            var en = TestStrings.English();
            LocalizationService.DetachedStrings = key => en.TryGetValue(key, out var text) ? text : null;
            HotkeyUses.Sources.Add(nowhere);
            t.Service.Settings.DoNotDisturbHotkey = "^F5";
            hotkeys.Refused.Registered(new[] { CtrlF5 });
            var card = new RefusedHotkeysEditor(new SettingsContext(t.Service, t.Applier, new AppServices { Hotkeys = hotkeys }, t.Host), () => Array.Empty<string>());

            var uses = card.Rows.Single().Uses;
            Assert.Equal(new[] { "AppSettings.DoNotDisturbHotkey", "fixture:nowhere" }, uses.Select(u => u.Id));
            var links = Buttons(card).Where(b => ButtonKeys.Of(b) != AgainKey).ToList();
            Assert.Equal(2, links.Count);
            Assert.Equal(string.Format(en["L.S.A11y.ForName"], "Ctrl + F5", uses[0].Label), AutomationProperties.GetName(links[0]));
            Assert.Equal(string.Format(en["L.S.A11y.ForName"], "Ctrl + F5", "Fixture Nowhere"), AutomationProperties.GetName(links[1]));
            Assert.Contains("Ctrl + F5", AutomationProperties.GetName(links[0]));
            Assert.Equal("Fixture Nowhere", ((TextBlock)links[1].Content).Text);       // what is shown stays the label alone

            Assert.True(links[0].IsEnabled);
            Assert.False(links[1].IsEnabled);
            Click(links[0]);
            Assert.Equal((AlertsPages.SoundsId, (string?)"alerts.sounds.dndHotkey"), t.Host.Navigations.Single());
        }
        finally
        {
            HotkeyUses.Sources.Remove(nowhere);
            LocalizationService.DetachedStrings = stringsBefore;
            t.Service.Dispose();
        }
    });

    /// <summary>The card shows the app's state, which changes without the window: it looks again every two seconds
    /// while shown, and is built again only when what it shows is not what it was.</summary>
    [Fact]
    public void TheCard_LooksAgainByItself_AndIsBuiltAgainOnlyWhenSomethingChanged() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        using var hotkeys = new HotkeyService();
        try
        {
            var s = t.Service.Settings;
            var card = new RefusedHotkeysEditor(new SettingsContext(t.Service, t.Applier, new AppServices { Hotkeys = hotkeys }, t.Host), () => Array.Empty<string>());
            var rows = card.Rows;
            card.Look();
            Assert.Same(rows, card.Rows);                                              // nothing changed: nothing is built again

            hotkeys.Refused.Registered(new[] { F13 });
            Assert.Equal("L.S.Refused.NotYet", card.Summary);                          // not before it looks
            card.Look();
            Assert.Equal("L.S.Refused.Count", card.Summary);
            Assert.Empty(card.Rows.Single().Uses);
            rows = card.Rows;
            card.Look();
            Assert.Same(rows, card.Rows);

            s.GlobalCycleForwardHotkey = "F13";                                        // what the key is bound to is part of what is shown
            card.Look();
            Assert.NotSame(rows, card.Rows);
            Assert.Equal("AppSettings.GlobalCycleForwardHotkey", card.Rows.Single().Uses.Single().Id);

            hotkeys.Refused.Registered(new[] { new RefusedHotkey("F13", 87) });       // the same key for another reason
            card.Look();
            Assert.Equal("L.S.Refused.Error", card.Rows.Single().Reason);

            hotkeys.Refused.Registered(Array.Empty<RefusedHotkey>());
            card.Look();
            Assert.Equal("L.S.Refused.None", card.Summary);
            hotkeys.Refused.Forget();                                                  // "all accepted" and "not asked" both show no rows
            card.Look();
            Assert.Equal("L.S.Refused.NotYet", card.Summary);
        }
        finally { t.Service.Dispose(); }
        Assert.Contains("LiveRefresh.Attach(this, Look, seconds: 2);",
            File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "Clients", "RefusedHotkeysEditor.cs")));
    });

    [Fact]
    public void AWindowWithoutTheApp_ShowsNotCheckedYet_AndReadsNoProcessList() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var card = new RefusedHotkeysEditor(t.Ctx, () => throw new InvalidOperationException("nothing is refused: nobody is asked"));
        Assert.Equal("L.S.Refused.NotYet", card.Summary);
        Assert.Empty(card.Rows);
    });

    [Fact]
    public void TheCard_IsUnderTheConflictCheck_WithItsHelpAndItsStrings()
    {
        var page = SettingsRegistry.Pages.Single(p => p.Id == ClientsPages.HotkeysId);
        var section = page.Sections.Single(s => s.Id == "clients.hotkeys.check");
        Assert.Equal(new[] { "clients.hotkeys.conflicts", RefusedHotkeysEditor.ItemId }, section.Items.Select(i => i.Id));
        Assert.Equal("refused", HelpTopics.ForSetting(RefusedHotkeysEditor.ItemId)!.Id);
        var en = TestStrings.LabelsEnglish();
        foreach (var key in new[]
                 {
                     "L.S.clients.hotkeys.refused", "L.S.clients.hotkeys.refused.Desc", "L.S.Refused.NotYet", "L.S.Refused.None", "L.S.Refused.Count",
                     "L.S.Refused.Taken", "L.S.Refused.Error", "L.S.Refused.Running", "L.S.Refused.Usual", WinKeyLine, "L.Tray.KeysRefused",
                     "L.Help.clients.hotkeys.refused.Title", "L.Help.clients.hotkeys.refused.Body", AgainKey,
                 })
            Assert.True(en.ContainsKey(key), key);
        // The help names the button by its own label (in the other languages LocalizationConsistencyTests holds them
        // to it), and "not checked yet" also names the other reason for it: hotkeys are paused.
        Assert.Contains("**" + en[AgainKey] + "**", en["L.Help.clients.hotkeys.refused.Body"]);
        Assert.Contains("paused", en["L.S.Refused.NotYet"]);
        Assert.Contains("paused", en["L.Help.clients.hotkeys.refused.Body"]);
        // The note's fallback in the code is the catalog's English text.
        Assert.Contains("\"" + en["L.Tray.KeysRefused"] + "\"", File.ReadAllText(RepoPaths.File("Services", "HotkeyRefusals.cs")));
    }

    // ── HotkeyService and App ────────────────────────────────────────────────

    /// <summary>A service that was never initialised has no window: nothing is asked of Windows, so nothing is
    /// refused. A settings change keeps what the last registration was refused (the registration that follows
    /// replaces it); while hotkeys are paused none follows, and the list is forgotten without raising the event.</summary>
    [Fact]
    public void TheHotkeyService_KeepsTheListOverASettingsChange_AndForgetsItQuietlyWhilePaused() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var hotkeys = new HotkeyService();
        try
        {
            var s = t.Service.Settings;
            s.SuspendHotkey = "Pause";
            s.GlobalCycleForwardHotkey = "F13";
            int changes = 0;
            hotkeys.Refused.Changed += () => changes++;
            hotkeys.Refused.Registered(new[] { F13 });                    // what ActivateHotkeys reports
            Assert.Equal(1, changes);

            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });
            Assert.Equal("F13", hotkeys.Refused.Current.Single().Hotkey);     // still listed: no "not checked yet" in between
            Assert.True(hotkeys.Refused.Asked);
            Assert.Equal(1, changes);

            hotkeys.ToggleSuspend();                                      // pausing itself forgets nothing
            Assert.True(hotkeys.IsSuspended);
            Assert.Equal("F13", hotkeys.Refused.Current.Single().Hotkey);
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });      // a settings change while paused
            Assert.Empty(hotkeys.Refused.Current);
            Assert.False(hotkeys.Refused.Asked);
            Assert.Equal(1, changes);
        }
        finally { t.Service.Dispose(); }
    });

    [Fact]
    public void HotkeyService_ReportsWhereAKeyIsRegistered_AndNowhereElse()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "HotkeyService.cs")).Replace("\r\n", "\n");
        int activate = code.IndexOf("public void ActivateHotkeys()", StringComparison.Ordinal);
        var body = code[activate..code.IndexOf("\n    }", activate, StringComparison.Ordinal)];
        int asked = body.IndexOf("if (User32.RegisterHotKey(_hwndSource.Handle, id, finalMods, spec.VirtualKey))", StringComparison.Ordinal);
        int error = body.IndexOf("int error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();", StringComparison.Ordinal);
        Assert.True(asked > 0 && error > asked, "the error is read in the branch of the refusal");
        Assert.Contains("else\n            {\n                int error = ", body);      // and first in it: the next call to Windows replaces it
        // The count of refused slots that the performance log line gives is kept where it was: in that same branch,
        // once for every slot Windows refused, whether the slot is told or not.
        int counted = body.IndexOf("fail++;", StringComparison.Ordinal);
        Assert.True(counted > error && counted < body.IndexOf("refusedNow.Add(", StringComparison.Ordinal), "the refused slot is counted in the branch of the refusal");
        Assert.Equal(1, code.Split("fail++").Length - 1);
        Assert.Contains("({fail} failed,", body);
        // Every refused slot goes, with its error, to the rule that picks what is told (HotkeyRefusals.Told, tested
        // above), together with the slot the pause key holds while it is registered. The list is made, filled and
        // handed over: nothing else touches it.
        Assert.Contains("refusedNow.Add(new RefusedSlot(spec.Hotkey, spec.Modifiers, spec.BaseModifiers, spec.VirtualKey, error));", body);
        Assert.Contains("Refused.Registered(HotkeyRefusals.Told(refusedNow, _suspendHotkeyId > 0 ? _suspendSlot : null));", body);
        Assert.Equal(3, code.Split("refusedNow").Length - 1);
        int note = code.IndexOf("private void NoteSuspendKey()", StringComparison.Ordinal);
        var noted = code[note..code.IndexOf("\n    }", note, StringComparison.Ordinal)];
        Assert.Contains("var pause = ParseAhkHotkeyString(_suspendAhk ?? \"\");\n        _suspendSlot = _suspendHotkeyId > 0 ? pause : null;", noted);
        Assert.Equal(3, code.Split("_suspendSlot").Length - 1);                   // declared, set where the pause key is noted, read at the hand-over

        Assert.Equal(2, code.Split("priority, ahkKeyString));").Length - 1);       // both ways a key is stored keep its text
        Assert.Equal(2, code.Split("NoteSuspendKey();").Length - 1);               // the pause key: at a settings change, and after a capture
        // The list is forgotten in one place: at a settings change, by the rule tested above (paused, or no EVE
        // client), after every hotkey was released and before the pause key is noted again (forgetting drops the
        // pause key's refusal too). Releasing the hotkeys does not forget by itself.
        int settings = code.IndexOf("public void RegisterFromSettings(", StringComparison.Ordinal);
        var applied = code[settings..code.IndexOf("\n    }", settings, StringComparison.Ordinal)];
        int released = applied.IndexOf("UnregisterAll();", StringComparison.Ordinal);
        int forgotten = applied.IndexOf(
            "if (HotkeyRefusals.ForgottenAtASettingsChange(_suspended, _hasWindowsProvider?.Invoke() ?? true)) Refused.Forget();", StringComparison.Ordinal);
        int pauseNoted = applied.IndexOf("NoteSuspendKey();", StringComparison.Ordinal);
        Assert.True(released > 0 && forgotten > released && pauseNoted > forgotten, "released, then forgotten by the rule, then the pause key noted");
        Assert.Equal(1, code.Split("Refused.Forget()").Length - 1);
        Assert.Equal(1, code.Split("Refused.Registered(").Length - 1);
    }

    [Fact]
    public void App_TellsANewRefusalOnceInTheTray_AndAClickOpensTheHotkeysPage()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        Assert.Contains("_hotkeyService.Refused.Changed += () => Dispatcher.BeginInvoke(new Action(TellRefusedHotkeys));", app);
        int tell = app.IndexOf("private void TellRefusedHotkeys()", StringComparison.Ordinal);
        var body = app[tell..app.IndexOf("\n    }", tell, StringComparison.Ordinal)];
        int tray = body.IndexOf("_trayIcon == null) return;", StringComparison.Ordinal);
        int fresh = body.IndexOf("var fresh = _refusalAnnouncer.New(_hotkeyService.Refused.Current);", StringComparison.Ordinal);
        Assert.True(tray > 0 && fresh > tray, "nothing counts as told before there is a tray icon to tell it with");
        Assert.Contains("ShowBalloon(8000, HotkeyRefusals.Note(fresh, ActionOfHotkey), ToolTipIcon.Warning, refusalNote: true);", body);
        Assert.Contains("SettingsUi.HotkeyUses.All(_settings.Settings, SettingsUi.SettingsRegistry.Settings, masked: true)", app);   // IDEAS #19: a balloon is shared

        // Every tray balloon is shown in one place, which first says which balloon is up now (RefusalNote, tested
        // above): a click on "Client positions saved" must not open the hotkeys page because a note stood there before.
        Assert.Equal(1, app.Split("ShowBalloonTip(").Length - 1);
        int show = app.IndexOf("private void ShowBalloon(", StringComparison.Ordinal);
        var shown = app[show..app.IndexOf("\n    }", show, StringComparison.Ordinal)];
        int said = shown.IndexOf("_refusalNote.Shown(refusalNote);", StringComparison.Ordinal);
        Assert.True(said > 0 && shown.IndexOf("ShowBalloonTip(", StringComparison.Ordinal) > said);
        Assert.Contains("bool refusalNote = false)", shown);                       // a balloon is another one unless it says otherwise
        // One balloon says it is the note, and the two about client positions are among the others.
        Assert.Equal(1, app.Split("refusalNote: true").Length - 1);
        foreach (var positions in new[] { "L.Tray.PosSaved", "L.Tray.PosRestored" })
        {
            var line = app.Split('\n').Single(l => l.Contains("ShowBalloon(", StringComparison.Ordinal) && l.Contains("\"" + positions + "\"", StringComparison.Ordinal));
            Assert.EndsWith("ToolTipIcon.Info);", line.TrimEnd());
        }
        int click = app.IndexOf("_trayIcon.BalloonTipClicked += (_, _) =>", StringComparison.Ordinal);
        var clicked = app[click..app.IndexOf("\n        };", click, StringComparison.Ordinal)];
        Assert.Contains("if (_refusalNote.Clicked())", clicked);
        Assert.Contains("pageId: SettingsUi.ClientsPages.HotkeysId", clicked);
        Assert.Contains("_trayIcon.BalloonTipClosed += (_, _) => _refusalNote.Closed();", app);

        // At startup the pause key was refused before the tray icon existed, and the other keys are asked for half a
        // second later. Told at once, the pause key's note would be replaced by the second one: a one-shot timer of
        // a second tells both in one note.
        int wired = app.IndexOf("_hotkeyService.Refused.Changed += () =>", StringComparison.Ordinal);
        var startup = app[wired..app.IndexOf("// Initialize sound player", wired, StringComparison.Ordinal)];
        Assert.Contains("var refusedAtStartup = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };", startup);
        Assert.Contains("refusedAtStartup.Stop();\n                TellRefusedHotkeys();", startup);
        Assert.Contains("refusedAtStartup.Start();", startup);
        Assert.DoesNotContain("\n            TellRefusedHotkeys();", startup);     // no tell at once

        // "Check again": the app asks Windows for every hotkey the way a settings change does, and has the answer
        // before it returns (the half-second poll's own call, made at once).
        Assert.Contains("CheckHotkeysAgain = CheckHotkeysAgain,", app);
        int again = app.IndexOf("private void CheckHotkeysAgain()", StringComparison.Ordinal);
        var asks = app[again..app.IndexOf("\n    }", again, StringComparison.Ordinal)];
        int registers = asks.IndexOf("_hotkeyService.RegisterFromSettings(_settings.Settings, _settings.CurrentProfile, _thumbnailManager, OpenSettings);", StringComparison.Ordinal);
        int evaluates = asks.IndexOf("_hotkeyService.EvaluateRegistration();", StringComparison.Ordinal);
        Assert.True(registers > 0 && evaluates > registers);
        Assert.DoesNotContain("Save", asks);                                       // it asks Windows: the settings file is not written, now or delayed
    }
}
