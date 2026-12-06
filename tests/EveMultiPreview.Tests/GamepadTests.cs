using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>A game pad for a test: what each slot holds (null: nothing plugged in), and how often each slot was asked.</summary>
public sealed class FakeGamepad : IGamepadSource
{
    private readonly ushort?[] _slots = new ushort?[GamepadButtons.Users];
    public int[] Reads { get; } = new int[GamepadButtons.Users];

    public void Hold(int user, params GamepadButton[] buttons) =>
        _slots[user] = (ushort)buttons.Aggregate(0, (bits, b) => bits | GamepadButtons.Mask(b));

    public void Unplug(int user) => _slots[user] = null;

    public GamepadState? Read(int user)
    {
        Reads[user]++;
        return _slots[user] is { } bits ? new GamepadState(bits) : null;
    }
}

/// <summary>IDEAS #43, a game pad that switches like a hotkey: which presses count (once per press, the first pad, no bounce),
/// which lines of the text become commands (the pipe's allow-list, nothing else), that the pad only ever reads, that App polls
/// it only while the switch is on and runs a command on the window's thread, and the key's whole trail. The real XInput is
/// never called here: every test hands in a fake pad.</summary>
public class GamepadTests
{
    private long _now = 1000;

    private (GamepadPoller Poller, FakeGamepad Pad) Make()
    {
        var pad = new FakeGamepad();
        return (new GamepadPoller(pad, () => _now), pad);
    }

    private static GamepadButton[] Press(GamepadPoller poller) => poller.Poll().ToArray();

    // ── the poller ──

    [Fact]
    public void Poll_FiresOncePerPress_AndNotWhileHeld()
    {
        var (poller, pad) = Make();
        pad.Hold(0);
        Assert.Empty(Press(poller));                                  // the pad is found
        pad.Hold(0, GamepadButton.A);
        _now += 50;
        Assert.Equal(new[] { GamepadButton.A }, Press(poller));      // pressed: once
        for (int i = 0; i < 100; i++)                                 // held for five seconds: nothing more
        {
            _now += 50;
            Assert.Empty(Press(poller));
        }
        pad.Hold(0);
        _now += 50;
        Assert.Empty(Press(poller));                                  // released
        pad.Hold(0, GamepadButton.A);
        _now += 50;
        Assert.Equal(new[] { GamepadButton.A }, Press(poller));      // pressed again: once again
    }

    [Fact]
    public void Poll_TwoButtonsAtOnce_FireBoth_InButtonOrder()
    {
        var (poller, pad) = Make();
        pad.Hold(0);
        Press(poller);
        pad.Hold(0, GamepadButton.DPadUp, GamepadButton.A);          // DPadUp has the lower bit, A comes first in the enum
        _now += 50;
        Assert.Equal(new[] { GamepadButton.A, GamepadButton.DPadUp }, Press(poller));
        pad.Hold(0, GamepadButton.DPadUp, GamepadButton.A, GamepadButton.RightThumb);   // a third while two stay held: only it fires
        _now += 50;
        Assert.Equal(new[] { GamepadButton.RightThumb }, Press(poller));
    }

    [Fact]
    public void Poll_ADisconnect_ClearsHeldState_NoFireOnReconnect()
    {
        var (poller, pad) = Make();
        pad.Hold(0);
        Press(poller);
        pad.Hold(0, GamepadButton.A);
        _now += 50;
        Assert.Single(Press(poller));
        pad.Unplug(0);                                                // unplugged while A is held
        _now += 50;
        Assert.Empty(Press(poller));
        pad.Hold(0, GamepadButton.A);                                 // plugged in again, A still down
        _now += GamepadPoller.ScanIntervalMs;
        Assert.Empty(Press(poller));                                  // found: what is down is not a press
        _now += 50;
        Assert.Empty(Press(poller));
        pad.Hold(0);
        _now += 50;
        Press(poller);
        pad.Hold(0, GamepadButton.B);
        _now += 50;
        Assert.Equal(new[] { GamepadButton.B }, Press(poller));      // and the pad works again
    }

    [Fact]
    public void Poll_TwoPads_UsesTheFirstConnected()
    {
        var (poller, pad) = Make();
        pad.Hold(1);
        pad.Hold(2);
        Press(poller);                                                // slot 1 is the first one connected
        pad.Hold(2, GamepadButton.X);
        _now += 50;
        Assert.Empty(Press(poller));                                  // the other pad's buttons are not read
        pad.Hold(1, GamepadButton.Y);
        _now += 50;
        Assert.Equal(new[] { GamepadButton.Y }, Press(poller));
        pad.Hold(0);                                                  // a pad on slot 0 joins: the one in use stays
        pad.Hold(0, GamepadButton.A);
        _now += 50;
        Assert.Empty(Press(poller));
        pad.Unplug(1);                                                // the pad in use goes: the next scan takes slot 0
        _now += 50;
        Press(poller);
        _now += GamepadPoller.ScanIntervalMs;
        Press(poller);
        pad.Hold(0);
        _now += 50;
        Press(poller);
        pad.Hold(0, GamepadButton.B);
        _now += 50;
        Assert.Equal(new[] { GamepadButton.B }, Press(poller));
    }

    [Fact]
    public void Debounce_150ms()
    {
        var (poller, pad) = Make();
        pad.Hold(0);
        Press(poller);
        pad.Hold(0, GamepadButton.A);
        _now += 10;
        Assert.Single(Press(poller));                                 // fired at t
        pad.Hold(0);
        _now += 40;
        Press(poller);
        pad.Hold(0, GamepadButton.A);
        _now += 50;                                                   // 90 ms after the firing: contact bounce
        Assert.Empty(Press(poller));
        _now += 100;                                                  // held on: the bounce press is spent, it does not fire later
        Assert.Empty(Press(poller));
        pad.Hold(0);
        _now += 10;
        Press(poller);
        pad.Hold(0, GamepadButton.A);
        _now += 10;
        Assert.Single(Press(poller));                                 // well past 150 ms since the last firing

        // The line is 150 ms: 149 is bounce, 150 is a press.
        Assert.Equal(0, SecondPressFires(149));
        Assert.Equal(1, SecondPressFires(150));
        // Another button is not held back by the first one's bounce.
        var (other, otherPad) = Make();
        _now = 5000;
        otherPad.Hold(0);
        Press(other);
        otherPad.Hold(0, GamepadButton.B);
        Assert.Single(Press(other));
        otherPad.Hold(0, GamepadButton.B, GamepadButton.X);
        _now += 20;
        Assert.Equal(new[] { GamepadButton.X }, Press(other));
    }

    /// <summary>A press of B, a release 5 ms later and a second press <paramref name="gapMs"/> after the first: how often B fired the second time.</summary>
    private int SecondPressFires(long gapMs)
    {
        var (poller, pad) = Make();
        _now = 5000;
        pad.Hold(0);
        Press(poller);
        pad.Hold(0, GamepadButton.B);
        Assert.Single(Press(poller));
        pad.Hold(0);
        _now += 5;
        Press(poller);
        pad.Hold(0, GamepadButton.B);
        _now = 5000 + gapMs;
        return Press(poller).Length;
    }

    [Fact]
    public void EmptySlots_AreAskedRarely_AndAPadInUseIsTheOnlySlotAsked()
    {
        var (poller, pad) = Make();
        for (int i = 0; i < 40; i++)                                  // two seconds with no pad, polled every 50 ms
        {
            Press(poller);
            _now += 50;
        }
        Assert.True(pad.Reads.Sum() <= 2 * GamepadButtons.Users, "the slots asked: " + string.Join(",", pad.Reads));
        Assert.True(pad.Reads.All(r => r >= 1));                      // but every slot was looked at

        pad.Hold(2);
        _now += GamepadPoller.ScanIntervalMs;
        Press(poller);
        var before = pad.Reads.ToArray();
        for (int i = 0; i < 20; i++)
        {
            _now += 50;
            Press(poller);
        }
        Assert.Equal(before[0], pad.Reads[0]);                        // with a pad in use the empty slots are not asked at all
        Assert.Equal(before[1], pad.Reads[1]);
        Assert.Equal(before[3], pad.Reads[3]);
        Assert.Equal(before[2] + 20, pad.Reads[2]);
    }

    [Fact]
    public void Buttons_AreXInputsBits()
    {
        var bits = new (GamepadButton, int)[]
        {
            (GamepadButton.A, 0x1000), (GamepadButton.B, 0x2000), (GamepadButton.X, 0x4000), (GamepadButton.Y, 0x8000),
            (GamepadButton.LeftShoulder, 0x0100), (GamepadButton.RightShoulder, 0x0200), (GamepadButton.Back, 0x0020), (GamepadButton.Start, 0x0010),
            (GamepadButton.DPadUp, 0x0001), (GamepadButton.DPadDown, 0x0002), (GamepadButton.DPadLeft, 0x0004), (GamepadButton.DPadRight, 0x0008),
            (GamepadButton.LeftThumb, 0x0040), (GamepadButton.RightThumb, 0x0080),
        };
        Assert.Equal(Enum.GetValues<GamepadButton>().Length, bits.Length);
        foreach (var (button, mask) in bits) Assert.Equal(mask, GamepadButtons.Mask(button));
        Assert.Equal(0xF3FF, bits.Aggregate(0, (all, b) => all | b.Item2));   // all different, none of the triggers' or the guide's
    }

    // ── the text ──

    [Fact]
    public void Parse_AcceptsTheAllowList_AndReportsTheRest()
    {
        var (bindings, errors) = GamepadMap.Parse(string.Join("\r\n", new[]
        {
            "A = cycle-all", "b = CYCLE-ALL-BACK", "  X  =  focus:Main Pilot  ", "Y = profile:Hunting", "LeftShoulder = cycle:Alts",
            "RightShoulder = cycle-back:Alts", "Back = previous-client", "Start = last-alert", "DPadUp = next-profile",
            "DPadDown = previous-profile", "", "   ",
        }));
        Assert.Empty(errors);
        Assert.Equal(10, bindings.Count);
        Assert.Equal(new RemoteCommand(RemoteVerb.CycleAll, ""), bindings[GamepadButton.A]);
        Assert.Equal(new RemoteCommand(RemoteVerb.CycleAllBack, ""), bindings[GamepadButton.B]);
        Assert.Equal(new RemoteCommand(RemoteVerb.Focus, "Main Pilot"), bindings[GamepadButton.X]);
        Assert.Equal(new RemoteCommand(RemoteVerb.Profile, "Hunting"), bindings[GamepadButton.Y]);
        Assert.Equal(new RemoteCommand(RemoteVerb.CycleGroup, "Alts"), bindings[GamepadButton.LeftShoulder]);
        Assert.Equal(new RemoteCommand(RemoteVerb.CycleGroupBack, "Alts"), bindings[GamepadButton.RightShoulder]);
        Assert.Equal(new RemoteCommand(RemoteVerb.PreviousClient, ""), bindings[GamepadButton.Back]);
        Assert.Equal(new RemoteCommand(RemoteVerb.LastAlert, ""), bindings[GamepadButton.Start]);
        Assert.Equal(new RemoteCommand(RemoteVerb.NextProfile, ""), bindings[GamepadButton.DPadUp]);
        Assert.Equal(new RemoteCommand(RemoteVerb.PreviousProfile, ""), bindings[GamepadButton.DPadDown]);

        // What is not a button of the list, or not a command of the list, is an error line and nothing runs.
        string[] refused =
        {
            "Escape = cycle-all", "A = SendInput", "Z = focus:X", "A = toggle-thumbnails", "A = do-not-disturb", "A = focus-mode",
            "A = state", "A = list-characters", "A = mute:Main Pilot", "A = focus", "A = profile:", "A = cycle-all:now", "A = previous-client:x",
            "A cycle-all", "= cycle-all", "A =", "1 = cycle-all", "A, B = cycle-all", "A = --focus", "A = cycle-all\u0000",
        };
        foreach (var line in refused)
        {
            var (none, why) = GamepadMap.Parse(line);
            Assert.True(none.Count == 0 && why.Count == 1, $"'{line.Replace("\u0000", "\\0")}' should be refused: {none.Count} bindings, {why.Count} errors");
        }

        // A good line beside bad ones still binds, the bad ones are counted by their line, and no error repeats what was typed.
        var (mixed, notes) = GamepadMap.Parse("Escape = cycle-all\nA = cycle-all\nB = SendInput\n\nX = previous-client");
        Assert.Equal(new[] { GamepadButton.A, GamepadButton.X }, mixed.Keys.OrderBy(k => k));
        Assert.Equal(2, notes.Count);
        Assert.StartsWith("line 1:", notes[0]);
        Assert.StartsWith("line 3:", notes[1]);
        Assert.DoesNotContain(notes, n => n.Contains("Escape") || n.Contains("SendInput"));

        // A button given twice keeps the last line and reports.
        var (twice, twiceErrors) = GamepadMap.Parse("A = cycle-all\nA = previous-client");
        Assert.Equal(new RemoteCommand(RemoteVerb.PreviousClient, ""), twice[GamepadButton.A]);
        Assert.Single(twiceErrors);
        Assert.StartsWith("line 2:", twiceErrors[0]);

        // Nothing written binds nothing and says nothing.
        foreach (var empty in new[] { "", "\n\n", "   ", null })
        {
            var (nothing, noErrors) = GamepadMap.Parse(empty);
            Assert.Empty(nothing);
            Assert.Empty(noErrors);
        }
    }

    [Fact]
    public void Parse_NamesAreOnlyEverCompared()
    {
        string[] refused =
        {
            "X = focus:<b>Main</b>", "X = profile:<script>", "X = cycle:Alts>", "X = focus:" + new string('a', 300), "X = focus:" + new string('a', 65),
            "X = focus:Main\tPilot", "X = focus:Main\u0007Pilot", "X = focus:Main\u2028Pilot", "X = focus:\ud800", "X = focus:--cycle-all",
        };
        foreach (var line in refused)
        {
            var (none, why) = GamepadMap.Parse(line);
            Assert.True(none.Count == 0 && why.Count == 1, $"refused: {line.Length} characters, {none.Count} bindings, {why.Count} errors");
        }
        Assert.Equal(new RemoteCommand(RemoteVerb.Focus, new string('a', 64)), GamepadMap.Parse("X = focus:" + new string('a', 64)).Bindings[GamepadButton.X]);
        // A name keeps its colons and its case; it is handed on as it was written (trimmed), to be compared with the names that exist.
        Assert.Equal(new RemoteCommand(RemoteVerb.CycleGroup, "Alts: Main"), GamepadMap.Parse("X = cycle:Alts: Main").Bindings[GamepadButton.X]);
        Assert.Equal(new RemoteCommand(RemoteVerb.Focus, "{0} %s"), GamepadMap.Parse("X = focus:{0} %s").Bindings[GamepadButton.X]);
        // The text is bounded.
        var (huge, tooLong) = GamepadMap.Parse(string.Concat(Enumerable.Repeat("A = cycle-all\n", 400)));
        Assert.Empty(huge);
        Assert.Single(tooLong);
    }

    [Fact]
    public void Parse_TheWordsTaken_AreTenOfTheCommandListAndNoQuery()
    {
        Assert.Equal(
            new[] { "cycle", "cycle-all", "cycle-all-back", "cycle-back", "focus", "last-alert", "next-profile", "previous-client", "previous-profile", "profile" },
            GamepadMap.AllowedWords.OrderBy(w => w, StringComparer.Ordinal));
    }

    // ── the pad is only ever read ──

    private static string[] PadSources() =>
        new[] { RepoPaths.File("Interop", "XInput.cs") }
            .Concat(Directory.GetFiles(RepoPaths.File("Services"), "Gamepad*.cs")).ToArray();

    [Fact]
    public void Source_PinsOnlyXInputGetState()
    {
        var files = PadSources();
        Assert.Equal(3, files.Length);                                // XInput.cs, GamepadMap.cs, GamepadPoller.cs
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            foreach (var banned in new[]
            {
                "XInputSetState", "XInputEnable", "XInputGetCapabilities", "XInputGetKeystroke", "XInputGetBatteryInformation",
                "SendInput", "keybd_event", "mouse_event", "SetKeyboardState", "SendKeys", "InputSimulator", "GetProcAddress", "NativeLibrary",
                "SendMessage", "PostMessage", "SetForegroundWindow", "User32", "Process.Start", "HttpClient",
            })
                Assert.False(text.Contains(banned, StringComparison.Ordinal), $"{Path.GetFileName(file)} names {banned}");
        }

        // The one import: XInputGetState, from a library named in place, and no other import in the pad's files.
        var xinput = File.ReadAllText(RepoPaths.File("Interop", "XInput.cs"));
        var imports = Regex.Matches(xinput, @"\[\s*(?:DllImport|LibraryImport)\s*\([^\]]*\]");
        Assert.Single(imports);
        Assert.Equal("[DllImport(\"xinput1_4.dll\")]", imports[0].Value);
        Assert.Single(Regex.Matches(xinput, @"\bextern\b"));
        Assert.Matches(@"static extern uint XInputGetState\(uint dwUserIndex, out XINPUT_STATE pState\);", xinput);
        var names = files.SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\bXInput\w*").Select(m => m.Value)).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "XInput", "XInputGetState", "XInputSource" }, names);   // the class, the one call, the source that makes it
        foreach (var file in files.Where(f => !f.EndsWith("XInput.cs", StringComparison.Ordinal)))
            Assert.DoesNotContain("DllImport", File.ReadAllText(file));
    }

    // ── the app's side ──

    private static string Body(string code, string signature)
    {
        int at = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, signature);
        return code[at..code.IndexOf("\n    }\n", at, StringComparison.Ordinal)];
    }

    [Fact]
    public void AppRunsACommandOnTheWindowThread()
    {
        var app = SourceText.Code("App.xaml.cs");
        var tick = Body(app, "private void GamepadTick()");
        Assert.Contains("_gamepadPoller.Poll()", tick);
        Assert.Contains("RunCommand(command)", tick);                 // the entry point the pipe and the palette use
        // The pad follows the hotkeys' rules: suspended, or held back by the shared predicate (EVE-only scope, settings window, palette); no service, no command.
        Assert.Contains("if (pressed.Count == 0 || _hotkeyService is not { } hk || hk.IsSuspended || hk.InputBlocked()) return;", tick);
        Assert.True(tick.IndexOf("hk.InputBlocked()", StringComparison.Ordinal) < tick.IndexOf("RunCommand(command)", StringComparison.Ordinal));
        foreach (var offThread in new[] { "Task.Run", "ThreadPool", "new Thread", "ConfigureAwait", "await ", "Dispatcher.Invoke" })
            Assert.DoesNotContain(offThread, tick);                   // the timer ticks on the window's thread and the tick stays there
        Assert.Contains("catch (Exception ex) { StopGamepad(); LogError(ex); }", tick);   // a failing pad is logged once, not at 20 Hz

        var follow = Body(app, "private void FollowGamepad()");
        Assert.Contains("_settings?.Settings.GamepadEnabled != true", follow);   // the live reader of the key
        Assert.Contains("GamepadMap.Parse(_settings.Settings.GamepadBindings).Bindings", follow);
        Assert.Contains("new GamepadPoller(new XInputSource(), () => Environment.TickCount64)", follow);
        Assert.Contains("new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(GamepadPollMs) }", follow);
        Assert.Contains("private const int GamepadPollMs = 50;", app);
        Assert.Contains("if (_isShuttingDown || _settings?.Settings.GamepadEnabled != true) { StopGamepad(); return; }", follow);
        Assert.Contains("if (_gamepadTimer != null) return;", follow);   // one timer, however often settings apply
        Assert.Single(Regex.Matches(app, @"new DispatcherTimer\s*\{\s*Interval = TimeSpan\.FromMilliseconds\(GamepadPollMs\)"));

        var stop = Body(app, "private void StopGamepad()");
        Assert.Contains("_gamepadTimer?.Stop();", stop);
        Assert.Contains("_gamepadTimer = null;", stop);
        Assert.Contains("_gamepadPoller = null;", stop);

        // Followed at start-up, whenever settings apply, and let go at exit.
        Assert.Contains("FollowGamepad();", app[app.IndexOf("FollowCommandServer();   // IDEAS #39\n", StringComparison.Ordinal)..][..120]);
        int applied = app.IndexOf("Action applyLiveSettings = () =>", StringComparison.Ordinal);
        Assert.Contains("FollowGamepad();", app[applied..app.IndexOf("Window? opened = null;", applied, StringComparison.Ordinal)]);
        Assert.Contains("StopGamepad();", app[app.IndexOf("protected override void OnExit", StringComparison.Ordinal)..]);

        // A button reaches nothing but RunCommand: no second table of actions in App for the pad.
        Assert.DoesNotContain("ActivateEveWindow", follow + tick);
    }

    // ── the key ──

    [Fact]
    public void TheKeys_AreGlobal_OffAndEmptyByDefault_AndHaveTheirCards()
    {
        var defaults = new AppSettings();
        Assert.False(defaults.GamepadEnabled);
        Assert.Equal("", defaults.GamepadBindings);
        Assert.Null(typeof(Profile).GetProperty("GamepadEnabled"));   // one pad for the whole app, not per profile
        Assert.Null(typeof(Profile).GetProperty("GamepadBindings"));
        NewKeys.OlderFileLoads("GamepadEnabled", s => s.GamepadEnabled, false, s => s.GamepadEnabled = true, true);
        NewKeys.OlderFileLoads("GamepadBindings", s => s.GamepadBindings, "", s => s.GamepadBindings = "A = cycle-all\r\nX = focus:Main Pilot", "A = cycle-all\r\nX = focus:Main Pilot");
        var canonical = SettingsService.Canonical(new AppSettings());
        Assert.Contains("\"GamepadEnabled\": 0,", canonical);
        Assert.Contains("\"GamepadBindings\": \"\",", canonical);

        var toggle = SettingsRegistry.Settings.Single(s => s.Id == "clients.hotkeys.gamepad");
        Assert.Equal(SettingKind.Toggle, toggle.Kind);
        Assert.Contains("AppSettings.GamepadEnabled", toggle.Binds);
        var lines = SettingsRegistry.Settings.Single(s => s.Id == "clients.hotkeys.gamepadBindings");
        Assert.Equal(SettingKind.Text, lines.Kind);
        Assert.True(lines.MultiLine);
        Assert.Contains("AppSettings.GamepadBindings", lines.Binds);
        Assert.Equal("clients.hotkeys", SettingsRegistry.PageOf("clients.hotkeys.gamepad")!.Id);
        Assert.Equal("clients.hotkeys", SettingsRegistry.PageOf("clients.hotkeys.gamepadBindings")!.Id);
        var off = new AppSettings();
        Assert.False(lines.ShowIf!(off));                             // the lines show while the pad is on
        off.GamepadEnabled = true;
        Assert.True(lines.ShowIf!(off));
        Assert.Contains(ClientsPages.Help, t => t.PageId == ClientsPages.HotkeysId && t.SettingIds.Contains("clients.hotkeys.gamepad") && t.SettingIds.Contains("clients.hotkeys.gamepadBindings"));
    }

    [Fact]
    public void TheLinesCard_RefusesTextWithABadLine_ButTakesGoodTextAndNone()
    {
        var lines = SettingsRegistry.Settings.Single(s => s.Id == "clients.hotkeys.gamepadBindings");
        Assert.Null(lines.Validate!(""));
        Assert.Null(lines.Validate!("A = cycle-all\r\nX = focus:Main Pilot\r\n"));
        Assert.Equal("L.S.Err.GamepadBindings", lines.Validate!("A = cycle-all\r\nEscape = cycle-all"));
        Assert.Equal("L.S.Err.GamepadBindings", lines.Validate!("A = SendInput"));
        Assert.Null(lines.Validate!(null));                           // not a string: nothing bound, nothing to refuse
    }

    [Fact]
    public void TheWords_AreInNineLanguages() => NewKeys.InNineLanguages("L.S.Sec.clients.hotkeys.gamepad", "L.S.clients.hotkeys.gamepad",
        "L.S.clients.hotkeys.gamepad.Desc", "L.S.clients.hotkeys.gamepadBindings", "L.S.clients.hotkeys.gamepadBindings.Desc",
        "L.S.Err.GamepadBindings", "L.Help.clients.hotkeys.gamepad.Title", "L.Help.clients.hotkeys.gamepad.Body");

    [Fact]
    public void TheHelp_SaysTheButtonsOnlySwitch_InEveryLanguage()
    {
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            var body = strings["L.Help.clients.hotkeys.gamepad.Body"];
            foreach (var word in GamepadMap.AllowedWords) Assert.Contains(word, body);          // every command the player may write
            foreach (var button in Enum.GetNames<GamepadButton>()) Assert.Contains(button, body);   // every button, by its written name
            Assert.Contains("A = cycle-all", body);                                              // the line format, with an example
            Assert.Contains("X = focus:", body);
            // The last bullet is the promise: it names the app and is the last line of the help, whatever the language.
            var last = body.Split((char)10)[^1];
            Assert.Contains("MultiPreview", last);
            Assert.DoesNotContain("A = cycle-all", last);
        }
        // English, word for word: the pad never sends keys or clicks; and it follows the rules of the hotkeys.
        var en = TestStrings.Load("en")["L.Help.clients.hotkeys.gamepad.Body"];
        Assert.EndsWith("- Buttons only switch and cycle: MultiPreview never sends keys or clicks to the game.", en);
        Assert.Contains("The pad follows the same rules as your hotkeys", en);
        Assert.Contains("or a button written twice, is refused", en);                            // a duplicate is an error, and the help says so
    }

    // ── the pad follows the hotkeys' rules ──

    [Fact]
    public void InputBlocked_IsTheThreeGuards_OnTheInjectedForegroundWindow() => Sta.Run(() =>
    {
        using var hotkeys = new HotkeyService();
        var scope = typeof(HotkeyService).GetField("_eveOnlyScope", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var window = new System.Windows.Window();
        try
        {
            var own = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();   // a real window of this process: not EVE, but "us"
            var other = new IntPtr(9);                                                         // a handle that belongs to nobody
            hotkeys.ForegroundWindow = () => other;
            Assert.False(hotkeys.InputBlocked());                                              // no guard on: nothing is held back

            scope.SetValue(hotkeys, true);                                                     // EVE only: another program in front blocks
            Assert.True(hotkeys.InputBlocked());
            Assert.True(hotkeys.InputBlocked(isPaletteKey: true));                             // the palette's own key is not an exception to this one
            hotkeys.ForegroundWindow = () => own;
            Assert.False(hotkeys.InputBlocked());                                              // this app's own process counts as EVE or app
            scope.SetValue(hotkeys, false);

            hotkeys.SettingsWindowHandle = other;                                              // the settings window in front blocks
            hotkeys.ForegroundWindow = () => other;
            Assert.True(hotkeys.InputBlocked());
            hotkeys.ForegroundWindow = () => own;
            Assert.False(hotkeys.InputBlocked());
            hotkeys.SettingsWindowHandle = IntPtr.Zero;

            hotkeys.CommandPaletteWindowHandle = other;                                        // the palette in front blocks, but not its own key
            hotkeys.ForegroundWindow = () => other;
            Assert.True(hotkeys.InputBlocked());
            Assert.False(hotkeys.InputBlocked(isPaletteKey: true));
            hotkeys.ForegroundWindow = () => own;
            Assert.False(hotkeys.InputBlocked());

            // Fail open: a foreground window that cannot be read blocks nothing, even with every guard on.
            scope.SetValue(hotkeys, true);
            hotkeys.SettingsWindowHandle = own;
            hotkeys.CommandPaletteWindowHandle = own;
            hotkeys.ForegroundWindow = () => throw new InvalidOperationException("no foreground window");
            Assert.False(hotkeys.InputBlocked());
        }
        finally { window.Close(); }
    });

    [Fact]
    public void WndProc_AndThePad_ShareOnePredicate()
    {
        var code = SourceText.Code("Services", "HotkeyService.cs");
        Assert.Contains("public bool InputBlocked(bool isPaletteKey = false) => BlockedBecause(isPaletteKey) != null;", code);
        int proc = code.IndexOf("private IntPtr WndProc(", StringComparison.Ordinal);
        var wnd = code[proc..code.IndexOf("const long RepeatDedupMs = 30;", proc, StringComparison.Ordinal)];
        Assert.Contains("if (!isActivationHotkey)", wnd);                                      // the activation bridge is never held back
        Assert.Contains("BlockedBecause(paletteKey) is { } why", wnd);
        foreach (var copy in new[] { "IsEveOrAppProcess", "SettingsInFront(", "PaletteInFront" })
            Assert.DoesNotContain(copy, wnd);                                                  // no second copy of a guard in the handler
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(code, @"IsEveOrAppProcess\(").Count);   // the predicate's, and the "EVE is in front" query at registration
    }
}
