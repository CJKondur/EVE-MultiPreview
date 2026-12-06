using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #56: one hotkey toggles between the last two clients the player used. A client counts as used once
/// it has been in front for half a second, or when the key itself leaves it.</summary>
public class ClientHistoryTests
{
    private static readonly IntPtr A = new(0xA), B = new(0xB), C = new(0xC), D = new(0xD), Browser = new(0xBEEF);
    private static bool Alive(IntPtr _) => true;

    [Fact]
    public void TheKey_TogglesBetweenTheLastTwoClients()
    {
        var h = new ClientHistory();
        h.Front(A, 0);
        h.Front(B, 10_000);                                     // the player switched to B and stayed
        Assert.Equal(A, h.Target(B, 20_000, Alive));
        h.Front(A, 20_000);                                     // the switch the key made
        Assert.Equal(B, h.Target(A, 20_100, Alive));            // pressed again at once: back to B
        h.Front(B, 20_100);
        Assert.Equal(A, h.Target(B, 20_200, Alive));
    }

    /// <summary>A held cycle key passes over B and C in a tenth of a second each. They were not used.</summary>
    [Fact]
    public void TheStopsOfAHeldCycleKey_DoNotCount()
    {
        var h = new ClientHistory();
        h.Front(A, 0);
        h.Front(B, 5_000);
        h.Front(C, 5_100);
        h.Front(D, 5_200);
        Assert.Equal(A, h.Target(D, 8_000, Alive));
        Assert.Equal(new[] { D, A }, h.Used);
    }

    [Theory]
    [InlineData(ClientHistory.SettleMs - 1, false)]
    [InlineData(ClientHistory.SettleMs, true)]
    public void AClient_CountsAsUsed_OnceItHasBeenInFrontForHalfASecond(int inFrontMs, bool counts)
    {
        var h = new ClientHistory();
        h.Front(A, 0);
        h.Front(B, 1_000);
        h.Front(C, 1_000 + inFrontMs);                          // B was in front for inFrontMs
        Assert.Equal(counts ? B : A, h.Target(C, 9_000, Alive));
    }

    /// <summary>The key counts the client it leaves, however briefly that was in front: two quick presses toggle.</summary>
    [Fact]
    public void AClientLeftWithTheKey_Counts_HoweverBrieflyItWasInFront()
    {
        var h = new ClientHistory();
        h.Front(A, 0);
        h.Front(B, 5_000);
        h.Front(C, 5_050);                                      // C has been in front for 10 ms when the key is pressed
        Assert.Equal(A, h.Target(C, 5_060, Alive));
        h.Front(A, 5_060);
        Assert.Equal(C, h.Target(A, 5_070, Alive));             // and back to C, which the key left
    }

    [Fact]
    public void AClosedClient_IsSkipped()
    {
        var h = new ClientHistory();
        h.Front(A, 0);
        h.Front(B, 1_000);
        h.Front(C, 2_000);
        Assert.Equal(A, h.Target(C, 3_000, client => client != B));     // B's window is gone, whatever the list says
        h.Front(B, 4_000);
        h.Closed(B);                                                    // the client in front closed
        Assert.DoesNotContain(B, h.Used);
        Assert.Equal(C, h.Target(Browser, 5_000, Alive));
        h.Closed(C);
        h.Closed(A);
        Assert.Equal(IntPtr.Zero, h.Target(Browser, 6_000, Alive));
    }

    /// <summary>With a browser in front, "back" is the client the player was in last.</summary>
    [Fact]
    public void FromAnotherProgram_TheKeyGoesToTheClientUsedLast()
    {
        var h = new ClientHistory();
        h.Front(A, 0);
        h.Front(B, 10_000);
        Assert.Equal(B, h.Target(Browser, 60_000, Alive));
        Assert.Equal(B, h.Target(IntPtr.Zero, 60_000, Alive));          // nothing in front at all
    }

    [Fact]
    public void WithOneClient_OrNone_ThereIsNothingToGoBackTo()
    {
        var h = new ClientHistory();
        Assert.Equal(IntPtr.Zero, h.Target(IntPtr.Zero, 0, Alive));
        h.Front(A, 0);
        Assert.Equal(IntPtr.Zero, h.Target(A, 5_000, Alive));
        h.Front(IntPtr.Zero, 6_000);                                    // no window: ignored
        h.Front(A, 7_000);                                              // the same client again: ignored
        Assert.Equal(new[] { A }, h.Used);
    }

    [Fact]
    public void TheHistory_HoldsTheEightClientsUsedLast()
    {
        var h = new ClientHistory();
        for (int i = 1; i <= ClientHistory.Capacity + 3; i++) h.Front(new IntPtr(i), i * 1_000);
        h.Target(new IntPtr(ClientHistory.Capacity + 3), 99_000, Alive);
        Assert.Equal(ClientHistory.Capacity, h.Used.Count);
        Assert.Equal(new IntPtr(ClientHistory.Capacity + 3), h.Used[0]);
        Assert.DoesNotContain(new IntPtr(1), h.Used);
    }

    // ── what the manager feeds it, without a window ──────────────────────────

    /// <summary>A client that came to the front before MultiPreview had a thumbnail for it (just started, or logged
    /// in again) was never noted. A press of the key notes the client it is pressed in before it asks where to go:
    /// that client is the one the key leaves, so the next press comes back to it.</summary>
    [Fact]
    public void AClientThatWasNeverNoted_IsNotedWhenTheKeyIsPressedInIt()
    {
        var h = new ClientHistory();
        h.Front(A, 0);
        // B has been in front for a minute, and nothing ever told the history.
        Assert.Equal(A, h.Back(B, activeIsClient: true, 60_000, Alive));
        Assert.Equal(new[] { B, A }, h.Used);
        h.Front(A, 60_000);                                              // the switch the key made
        Assert.Equal(B, h.Back(A, activeIsClient: true, 60_100, Alive)); // pressed again at once: back to B
        h.Front(B, 60_100);
        Assert.Equal(A, h.Back(B, activeIsClient: true, 60_200, Alive));
    }

    /// <summary>The client the key leaves is noted, and the one that was in front before it still counts when it
    /// was there for half a second: a press in a client nobody noted goes to the client used before it, not past it.</summary>
    [Theory]
    [InlineData(ClientHistory.SettleMs - 1, 0xA)]     // B was passed over: back to A
    [InlineData(ClientHistory.SettleMs, 0xB)]         // B was used
    public void NotingTheClientTheKeyLeaves_SettlesTheOneBeforeIt(int bInFrontMs, int expected)
    {
        var h = new ClientHistory();
        h.Front(A, 0);
        h.Front(B, 10_000);
        // C took the front bInFrontMs later and was never noted.
        Assert.Equal(new IntPtr(expected), h.Back(C, activeIsClient: true, 10_000 + bInFrontMs, Alive));
    }

    /// <summary>With another program in front the window in front is no client: it is not noted, and the key goes to
    /// the client used last.</summary>
    [Fact]
    public void AWindowThatIsNoClient_IsNotNotedByTheKey()
    {
        var h = new ClientHistory();
        h.Front(A, 0);
        h.Front(B, 10_000);
        Assert.Equal(B, h.Back(Browser, activeIsClient: false, 60_000, Alive));
        Assert.Equal(B, h.Back(IntPtr.Zero, activeIsClient: false, 60_000, Alive));
        Assert.Equal(new[] { B, A }, h.Used);
        Assert.Equal(B, h.Back(Browser, activeIsClient: false, 70_000, Alive));     // and B is still the client in front, for the history
    }

    /// <summary>A client that is in front already when its thumbnail is made is noted then (the focus sweep saw that
    /// window before it was a client, and does not look again until the window in front changes). Noted late is
    /// noted: it is the one the key goes back to.</summary>
    [Fact]
    public void AClientNotedWhenItsThumbnailIsMade_IsTheOneGoneBackTo()
    {
        var h = new ClientHistory();
        h.Front(A, 0);
        h.Front(B, 30_000);                                     // B took the front at 20 s; its thumbnail was made at 30 s
        h.Front(C, 40_000);                                     // the player clicked C's thumbnail
        Assert.Equal(B, h.Back(C, activeIsClient: true, 50_000, Alive));
    }

    // ── the key ──────────────────────────────────────────────────────────────

    [Fact]
    public void TheKey_IsUnbound_HasACard_AndAnOlderFileLoadsItUnbound()
    {
        Assert.Equal("", new AppSettings().PreviousClientHotkey);
        var card = SettingsRegistry.Settings.Single(s => s.Id == "clients.hotkeys.backToPrevious");
        Assert.Equal((SettingKind.Hotkey, "AppSettings.PreviousClientHotkey"), (card.Kind, card.Binds.Single()));
        Assert.Equal(ClientsPages.HotkeysId, SettingsRegistry.PageOf(card.Id)!.Id);
        var topic = HelpTopics.ForSetting(card.Id);
        Assert.Equal((ClientsPages.HotkeysId, "back"), (topic!.PageId, topic.Id));

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()), "\\s*\"PreviousClientHotkey\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("PreviousClientHotkey", older);           // what every release up to 2.3.42 wrote
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.Equal("", first.Settings.PreviousClientHotkey);
        first.Settings.PreviousClientHotkey = "^F9";
        first.Save();
        var second = new SettingsService(path);
        second.Load();
        Assert.Equal("^F9", second.Settings.PreviousClientHotkey);
    }

    /// <summary>The key is registered with the others, and it is a key that switches clients: while it is still held
    /// it must not be pressed again in the client it switched to (HotkeyService's CycleKeysToIgnore, issue #112).</summary>
    [Fact]
    public void TheKey_IsRegisteredWithTheOthers_AndIsNotCarriedIntoTheClientItSwitchesTo() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var hotkeys = new HotkeyService();
        try
        {
            var s = t.Service.Settings;
            s.PreviousClientHotkey = "XButton1";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });
            Assert.Equal(new[] { "XBUTTON1" }, hotkeys.HookedMouseButtons);

            s.PreviousClientHotkey = "F9";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });
            Assert.Empty(hotkeys.HookedMouseButtons);
            Assert.Contains(0x78, EveMultiPreview.Interop.User32.CycleKeysToIgnore);      // F9

            s.PreviousClientHotkey = "";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });
            Assert.DoesNotContain(0x78, EveMultiPreview.Interop.User32.CycleKeysToIgnore);
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>Where the manager notes a client in front and forgets a closed one, and what the hotkey calls. A real
    /// switch needs a real client, so these lines are read.</summary>
    [Fact]
    public void TheManager_NotesEveryClientThatComesToTheFront_AndForgetsAClosedOne()
    {
        var manager = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs")).Replace("\r\n", "\n");
        Assert.Contains("            _lastActiveEveHwnd = hwnd;\n            NoteClientInFront(hwnd);", manager);
        Assert.Contains("        _lastActiveEveHwnd = fgHwnd;\n        NoteClientInFront(fgHwnd);", manager);
        // A client that is in front before its thumbnail exists: noted where the thumbnail is made.
        Assert.Contains("        _thumbnails[window.Hwnd] = thumbWindow;\n        if (InFront(window.Hwnd, Interop.User32.GetForegroundWindow())) NoteClientInFront(window.Hwnd);", manager);
        Assert.Equal(4, manager.Split("NoteClientInFront(").Length - 1);                 // the three calls and the method
        Assert.Contains("if (_thumbnails.ContainsKey(hwnd)) _clientHistory.Front(hwnd, Environment.TickCount64);", manager);
        Assert.Contains("_clientHistory.Closed(window.Hwnd);", manager);
        Assert.Contains("hwnd != IntPtr.Zero && _thumbnails.ContainsKey(hwnd) && Interop.User32.IsWindow(hwnd);", manager);
        // The key notes the client it is pressed in (when it is one) before it asks where to go: ClientHistory.Back.
        Assert.Contains("var active = ActiveClient();\n        var target = _clientHistory.Back(active, _thumbnails.ContainsKey(active), Environment.TickCount64, ClientAlive);", manager);
        Assert.DoesNotContain("_clientHistory.Target(", manager);

        var hotkeys = File.ReadAllText(RepoPaths.File("Services", "HotkeyService.cs")).Replace("\r\n", "\n");
        Assert.Contains("StoreAhkHotkey(settings.PreviousClientHotkey, () =>\n        {\n            if (_suspended) return;\n            thumbnailManager.SwitchToPreviousClient();\n        });", hotkeys);
        Assert.Contains("RegisterCycleKeyIgnore(settings.PreviousClientHotkey);", hotkeys);
    }

    /// <summary>The old settings window keeps a conflict list of its own. The three hotkeys this batch added are in
    /// it, under the names their cards have, so a key bound twice shows there as well. (That window is read: it
    /// can't be made without the app.)</summary>
    [Fact]
    public void TheOldSettingsWindowsConflictList_HoldsTheThreeHotkeysOfThisBatch()
    {
        var code = File.ReadAllText(RepoPaths.File("Views", "SettingsWindow.Panels2.cs")).Replace("\r\n", "\n");
        int start = code.IndexOf("CollectBindings()\n    {", StringComparison.Ordinal);
        Assert.True(start > 0);
        var body = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        var en = TestStrings.English();
        foreach (var (key, setting) in new[]
                 {
                     ("L.S.clients.hotkeys.backToPrevious", "S.PreviousClientHotkey"),
                     ("L.S.clients.hotkeys.lastAlert", "S.GoToLastAlertHotkey"),
                     ("L.S.alerts.sounds.dndHotkey", "S.DoNotDisturbHotkey"),
                 })
            Assert.Contains($"Add(EveMultiPreview.Services.LocalizationService.Str(\"{key}\", \"{en[key]}\"), {setting});", body);
    }

    /// <summary>What the help of the key says, in every language, held by the names it shares with the window and
    /// not by its sentences: "from another program" is true of a keyboard key only where hotkeys work everywhere,
    /// and the help names that card and that choice. And the English no longer promises that a held cycle key's
    /// stops never count: with a cycle delay of half a second or more each of them does.</summary>
    [Fact]
    public void TheHelp_NamesTheCardThatDecidesWhetherAKeyboardKeyWorksFromAnotherProgram()
    {
        var en = TestStrings.English();
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var catalog = lang == "en" ? en : TestStrings.Load(lang);
            var body = catalog["L.Help.clients.hotkeys.back.Body"];
            Assert.True(body.Contains("**" + catalog["L.S.clients.hotkeys.scope"] + "**"), lang + ": the card");
            Assert.True(body.Contains("**" + catalog["L.S.Opt.ScopeEverywhere"] + "**"), lang + ": the choice");
        }
        Assert.DoesNotContain("passes over don't count", en["L.Help.clients.hotkeys.back.Body"]);
    }
}
