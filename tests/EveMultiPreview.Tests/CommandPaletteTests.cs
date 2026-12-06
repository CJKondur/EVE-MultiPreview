using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Input;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using ListBoxItem = System.Windows.Controls.ListBoxItem;
using MouseButton = System.Windows.Input.MouseButton;
using MouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #14: the type-to-switch command palette. Its key (unbound until the player sets one), the rows it offers
/// (the lists the remote commands' runner reads), and the window: typing filters, Enter runs the row through the runner it
/// was handed, Esc and a lost focus close it. The matching itself is PaletteMatcherTests.</summary>
public class CommandPaletteTests
{
    private static readonly string[] Keys =
    {
        "L.S.clients.hotkeys.commandPalette", "L.S.clients.hotkeys.commandPalette.Desc", "L.Palette.Title", "L.Palette.Placeholder", "L.Palette.None",
        "L.Palette.Kind.Character", "L.Palette.Kind.Label", "L.Palette.Kind.Group", "L.Palette.Kind.Profile",
        "L.Help.clients.hotkeys.palette.Title", "L.Help.clients.hotkeys.palette.Body",
    };

    // ── The key ──

    [Fact]
    public void TheKey_IsUnbound_HasACardAndAHelpTopic_AndAnOlderFileLoadsItUnbound()
    {
        Assert.Equal("", new AppSettings().CommandPaletteHotkey);
        var card = SettingsRegistry.Settings.Single(d => d.Id == "clients.hotkeys.commandPalette");
        Assert.Equal((SettingKind.Hotkey, "AppSettings.CommandPaletteHotkey"), (card.Kind, card.Binds.Single()));
        var topic = HelpTopics.ForSetting(card.Id);
        Assert.Equal((ClientsPages.HotkeysId, "palette"), (topic!.PageId, topic.Id));
        NewKeys.OlderFileLoads("CommandPaletteHotkey", s => s.CommandPaletteHotkey, "", s => s.CommandPaletteHotkey = "^F10", "^F10");
    }

    /// <summary>The stored action raises the event the same list the registration fills holds (nothing is registered with
    /// Windows: the hotkeys are only stored until ActivateHotkeys). Paused, it does nothing.</summary>
    [Fact]
    public void TheKey_IsRegisteredWithTheOthers_AndRaisesTheEvent() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var hotkeys = new HotkeyService();
        try
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var specs = typeof(HotkeyService).GetField("_storedSpecs", flags)!;
            var paused = typeof(HotkeyService).GetField("_suspended", flags)!;
            int asked = 0, opened = 0;
            hotkeys.CommandPaletteRequested += () => asked++;

            var s = t.Service.Settings;
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => opened++);
            Assert.Empty(Fired(specs, hotkeys, "F10"));        // unbound: nothing stored for it

            s.CommandPaletteHotkey = "F10";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => opened++);
            var actions = Fired(specs, hotkeys, "F10");
            Assert.NotEmpty(actions);
            actions[0]();
            Assert.Equal((1, 0), (asked, opened));             // the palette's event, not the settings window's action

            paused.SetValue(hotkeys, true);
            actions[0]();
            Assert.Equal(1, asked);                            // paused: the key does nothing
            paused.SetValue(hotkeys, false);
            actions[0]();
            Assert.Equal(2, asked);

            s.CommandPaletteHotkey = "+XButton1";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });
            Assert.Equal(new[] { "XBUTTON1" }, hotkeys.HookedMouseButtons);
        }
        finally { t.Service.Dispose(); }
    });

    private static List<Action> Fired(FieldInfo specs, HotkeyService hotkeys, string hotkey)
    {
        var found = new List<Action>();
        foreach (var spec in (System.Collections.IEnumerable)specs.GetValue(hotkeys)!)
        {
            var type = spec.GetType();
            if ((string)type.GetProperty("Hotkey")!.GetValue(spec)! == hotkey)
                found.Add((Action)type.GetProperty("Action")!.GetValue(spec)!);
        }
        return found;
    }

    [Fact]
    public void TheKey_IsNotACycleKey_AndIsStoredLikeItsSiblings() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var hotkeys = new HotkeyService();
        try
        {
            var s = t.Service.Settings;
            s.CommandPaletteHotkey = "F10";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });
            Assert.DoesNotContain(0x79, EveMultiPreview.Interop.User32.CycleKeysToIgnore);      // F10
        }
        finally { t.Service.Dispose(); }

        var code = SourceText.Code("Services", "HotkeyService.cs");
        Assert.Contains("Action palette = () =>\n        {\n            if (_suspended) return;\n            CommandPaletteRequested?.Invoke();\n        };\n        _paletteKeyAction = palette;\n        StoreAhkHotkey(settings.CommandPaletteHotkey, palette);", code);
        Assert.Contains("public event Action? CommandPaletteRequested;", code);
        Assert.DoesNotContain("RegisterCycleKeyIgnore(settings.CommandPaletteHotkey)", code);
    });

    /// <summary>While the palette is the foreground window, the other global hotkeys stay quiet (a letter or a cycle key typed
    /// into it must not switch a client), as they do for the settings window; only the palette's own key still gets through, so it
    /// can close it. The messages are sent to the real handler with the actions put where registration puts them.</summary>
    [Fact]
    public void WhileThePaletteIsInFront_OnlyItsOwnKeyGetsThrough() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var hotkeys = new HotkeyService();
        try
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var specs = typeof(HotkeyService).GetField("_storedSpecs", flags)!;
            var actions = (Dictionary<int, System.Action>)typeof(HotkeyService).GetField("_hotkeyActions", flags)!.GetValue(hotkeys)!;
            var wndProc = typeof(HotkeyService).GetMethod("WndProc", flags)!;
            var s = t.Service.Settings;
            s.GlobalHotkeys = true;                             // the presses come from the test, not EVE: keep the EVE-only gate out of it
            s.CommandPaletteHotkey = "F10";
            s.DoNotDisturbHotkey = "F11";                       // stands for any other key (a cycle key, a letter)
            int palette = 0, other = 0;
            hotkeys.CommandPaletteRequested += () => palette++;
            hotkeys.DoNotDisturbToggled += () => other++;
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });
            var paletteKey = Fired(specs, hotkeys, "F10")[0];
            var otherKey = Fired(specs, hotkeys, "F11")[0];

            int nextId = 1000;
            // A WM_HOTKEY for the action, with a fresh id (a repeat of one id inside 30 ms is dropped on purpose) and the
            // "keystroke was hidden" mark so the keyboard-hook check does not look at the real hook.
            void Press(System.Action action)
            {
                int id = nextId++;
                actions[id] = action;
                wndProc.Invoke(hotkeys, new object[] { System.IntPtr.Zero, EveMultiPreview.Interop.User32.WM_HOTKEY, new System.IntPtr(id), new System.IntPtr(0x8000), false });
            }

            var front = new System.IntPtr(7);
            hotkeys.CommandPaletteWindowHandle = front;
            hotkeys.ForegroundWindow = () => front;             // the palette is the foreground window
            Press(otherKey);
            Assert.Equal(0, other);                             // blocked
            Press(paletteKey);
            Assert.Equal(1, palette);                           // its own key still closes it

            hotkeys.ForegroundWindow = () => new System.IntPtr(9);     // another window in front: nothing is blocked
            Press(otherKey);
            Assert.Equal(1, other);

            hotkeys.CommandPaletteWindowHandle = System.IntPtr.Zero;   // no palette open, nothing in front (zero equals zero): nothing is blocked
            hotkeys.ForegroundWindow = () => System.IntPtr.Zero;
            Press(otherKey);
            Assert.Equal(2, other);
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>The rule itself, and the mouse hook's use of it (that hook runs on its own thread, so the test reads its source).</summary>
    [Fact]
    public void TheGate_IsOneRule_AndTheMouseHookHonoursItToo()
    {
        Assert.True(HotkeyService.PaletteBlocks(paletteInFront: true, isPaletteKey: false));
        Assert.False(HotkeyService.PaletteBlocks(paletteInFront: true, isPaletteKey: true));
        Assert.False(HotkeyService.PaletteBlocks(paletteInFront: false, isPaletteKey: false));
        Assert.False(HotkeyService.PaletteBlocks(paletteInFront: false, isPaletteKey: true));

        var code = SourceText.Code("Services", "HotkeyService.cs");
        int mouse = code.IndexOf("PaletteBlocks(PaletteInFront(), ReferenceEquals(binding.Action, _paletteKeyAction))", StringComparison.Ordinal);
        Assert.True(mouse > 0);
        var slice = code[mouse..code.IndexOf("Fired: {buttonName}", mouse, StringComparison.Ordinal)];   // up to the line that fires the binding
        Assert.Contains("return User32.CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);", slice);   // passes the click on, as for settings
    }

    /// <summary>Plan 22 final review: Alt+F4 raises Closing, then Deactivated inside the close; the closed flag must already
    /// be set by Closing or Dismiss calls Close() again and WPF throws.</summary>
    [Fact]
    public void TheWindow_MarksItselfClosed_WhenItStartsClosing()
    {
        var code = SourceText.Code("Views", "CommandPaletteWindow.cs");
        Assert.Contains("Closing += (_, _) => _closed = true;", code);
    }

    /// <summary>App shows the palette from the key (one window: the key again closes the one that is open), builds its rows
    /// from the sources RunCommand's runner reads, runs the chosen row through RunCommand itself, and closes it on exit; the
    /// old window's conflict list holds the key under its card's name.</summary>
    [Fact]
    public void App_AndTheOldWindow_KnowTheKey()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("_hotkeyService.CommandPaletteRequested += ToggleCommandPalette;", app);
        Assert.Contains("_commandPalette?.Dismiss();", app);
        int toggle = app.IndexOf("private void ToggleCommandPalette()", StringComparison.Ordinal);
        var body = app[toggle..app.IndexOf("\n    }", toggle, StringComparison.Ordinal)];
        Assert.Contains("if (_commandPalette != null)", body);                      // a second press closes it ...
        Assert.Contains("open.Dismiss();\n                return;", body);          // ... and opens nothing
        Assert.Contains("CommandPalette.Entries(_thumbnailManager.GetActiveCharacterNames(), settings.Settings.ThumbnailAnnotations,", body);
        Assert.Contains("FocusMode.Groups(settings.Settings).Select(g => g.Name), settings.GetProfileNames());", body);
        Assert.Contains("new Views.CommandPaletteWindow(entries, command => RunCommand(command))", body);
        Assert.Contains("_hotkeyService.CommandPaletteWindowHandle = paletteHwnd;", body);                    // the other hotkeys stand down while it is in front
        Assert.Contains("if (_hotkeyService != null && _hotkeyService.CommandPaletteWindowHandle == paletteHwnd) _hotkeyService.CommandPaletteWindowHandle = IntPtr.Zero;", body);
        // The runner reads the same three lists.
        var run = app[app.IndexOf("private RemoteOutcome RunCommand(RemoteCommand command)", StringComparison.Ordinal)..];
        Assert.Contains("Running = () => thumbnails.GetActiveCharacterNames(),", run);
        Assert.Contains("Profiles = () => settings.GetProfileNames(),", run);
        Assert.Contains("Groups = () => FocusMode.Groups(settings.Settings).Select(g => g.Name),", run);

        var old = SourceText.Code("Views", "SettingsWindow.Panels2.cs");
        var en = TestStrings.English();
        Assert.Contains($"Add(EveMultiPreview.Services.LocalizationService.Str(\"L.S.clients.hotkeys.commandPalette\", \"{en["L.S.clients.hotkeys.commandPalette"]}\"), S.CommandPaletteHotkey);", old);
    }

    // ── The rows ──

    [Fact]
    public void TheRows_AreCharacters_TheirLabels_Groups_Profiles_InThatOrder_EachWithItsCommand()
    {
        var labels = new Dictionary<string, string> { ["Fixture Bravo"] = "Scout", ["Fixture Gone"] = "Not running", ["Fixture Alpha"] = "  " };
        var rows = CommandPalette.Entries(new[] { "Fixture Bravo", "Fixture Alpha", "fixture bravo", "" }, labels,
            new[] { "Miners" }, new[] { "Default", "Roam" });
        Assert.Equal(new[]
        {
            (PaletteKind.Character, "Fixture Bravo", new RemoteCommand(RemoteVerb.Focus, "Fixture Bravo")),
            (PaletteKind.Character, "Fixture Alpha", new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha")),
            (PaletteKind.Label, "Scout", new RemoteCommand(RemoteVerb.Focus, "Fixture Bravo")),             // a label focuses its character
            (PaletteKind.Group, "Miners", new RemoteCommand(RemoteVerb.CycleGroup, "Miners")),              // forward, like --cycle
            (PaletteKind.Profile, "Default", new RemoteCommand(RemoteVerb.Profile, "Default")),
            (PaletteKind.Profile, "Roam", new RemoteCommand(RemoteVerb.Profile, "Roam")),
        }, rows.Select(r => (r.Kind, r.Name!, r.Command)));
    }

    /// <summary>Streamer mode: the rows show and match the masked names, a label (hidden) makes no row, and every command
    /// still names the real character, group or profile.</summary>
    [Fact]
    public void StreamerMode_MasksTheNames_ButNotTheCommands()
    {
        StreamerMask.Reset();
        try
        {
            StreamerMask.Follow(() => true);
            var rows = CommandPalette.Entries(new[] { "Fixture Bravo" }, new Dictionary<string, string> { ["Fixture Bravo"] = "Scout" },
                new[] { "Miners" }, new[] { "Roam" });
            Assert.DoesNotContain(rows, r => r.Kind == PaletteKind.Label && !string.IsNullOrEmpty(r.Name));   // no text to show or to match
            Assert.Equal(new[] { "Client 1", "Group 1", "Profile 1" }, rows.Where(r => r.Kind != PaletteKind.Label).Select(r => r.Name));   // each kind masked
            Assert.Equal(new[] { "Group 1" }, PaletteMatcher.Match("group", rows).Select(r => r.Name));
            Assert.Equal(new[] { "Fixture Bravo", "Miners", "Roam" }, rows.Where(r => r.Kind != PaletteKind.Label).Select(r => r.Command.Argument));
            Assert.Empty(PaletteMatcher.Match("Scout", rows));
            Assert.Empty(PaletteMatcher.Match("Fixture", rows));                                           // the real name is not matched against
        }
        finally { StreamerMask.Reset(); }
    }

    // ── The window ──

    private static IReadOnlyList<PaletteEntry> Sample() => CommandPalette.Entries(
        new[] { "Fixture Alpha", "Fixture Bravo", "Fixture Charlie" },
        new Dictionary<string, string> { ["Fixture Charlie"] = "Logi" },
        new[] { "Miners" }, new[] { "Roam" });

    /// <summary>The window as the tests need it: its activation attempt (what Loaded asks the repo's activation helper) is
    /// handed in and says yes, so a test never takes the foreground from the person running it.</summary>
    private static CommandPaletteWindow Make(IReadOnlyList<PaletteEntry> entries, System.Action<RemoteCommand> run,
        System.Windows.Rect? area = null, System.Func<bool>? tryActivate = null) =>
        new(entries, run, area, tryActivate ?? (() => true));

    [Fact]
    public void Typing_FiltersTheRows_AndEnterRunsTheTopOne_ThenCloses() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var ran = new List<RemoteCommand>();
        var palette = h.Show(Make(Sample(), ran.Add));
        Assert.Equal(new[] { "Fixture Alpha", "Fixture Bravo", "Fixture Charlie" }, palette.Rows.Select(r => r.Name));   // nothing typed: the characters
        Assert.True(palette.PlaceholderShown);

        palette.Query = "br";
        Assert.Equal(new[] { "Fixture Bravo" }, palette.Rows.Select(r => r.Name));
        Assert.False(palette.PlaceholderShown);
        Assert.Equal(0, palette.SelectedIndex);

        TestKeyboard.Raise(palette, Key.Enter);
        Assert.Equal(new[] { new RemoteCommand(RemoteVerb.Focus, "Fixture Bravo") }, ran);
        Assert.False(palette.IsVisible);                                                                                  // closed by the Enter
    });

    [Fact]
    public void AGroupAProfileAndALabel_RunTheirOwnCommands() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var ran = new List<RemoteCommand>();
        foreach (var (typed, expected) in new[]
        {
            ("miners", new RemoteCommand(RemoteVerb.CycleGroup, "Miners")),
            ("roam", new RemoteCommand(RemoteVerb.Profile, "Roam")),
            ("logi", new RemoteCommand(RemoteVerb.Focus, "Fixture Charlie")),
        })
        {
            var palette = h.Show(Make(Sample(), ran.Add));
            palette.Query = typed;
            palette.Accept();
            Assert.Equal(expected, ran[^1]);
        }
        Assert.Equal(3, ran.Count);
    });

    [Fact]
    public void UpAndDown_MoveTheChosenRow_RoundTheEnds_AndEnterRunsThatRow() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var ran = new List<RemoteCommand>();
        var palette = h.Show(Make(Sample(), ran.Add));
        Assert.Equal(0, palette.SelectedIndex);
        TestKeyboard.Raise(palette, Key.Down);
        Assert.Equal(1, palette.SelectedIndex);
        TestKeyboard.Raise(palette, Key.Up);
        TestKeyboard.Raise(palette, Key.Up);
        Assert.Equal(2, palette.SelectedIndex);                                                                           // up from the first: the last
        TestKeyboard.Raise(palette, Key.Down);
        Assert.Equal(0, palette.SelectedIndex);                                                                           // down from the last: the first
        TestKeyboard.Raise(palette, Key.Down);
        TestKeyboard.Raise(palette, Key.Enter);
        Assert.Equal(new[] { new RemoteCommand(RemoteVerb.Focus, "Fixture Bravo") }, ran);
    });

    [Fact]
    public void Escape_ClosesWithoutRunning_AndSoDoesLosingTheFocus() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var ran = new List<RemoteCommand>();
        var first = h.Show(Make(Sample(), ran.Add));
        TestKeyboard.Raise(first, Key.Escape);
        Assert.False(first.IsVisible);

        var second = h.Show(Make(Sample(), ran.Add));
        // What Windows does to a window that is no longer active (the Deactivated event is raised by this protected method).
        typeof(System.Windows.Window).GetMethod("OnDeactivated", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(second, new object[] { EventArgs.Empty });
        Assert.False(second.IsVisible);
        second.Dismiss();                                                                                                 // closing twice is harmless
        Assert.Empty(ran);
    });

    [Fact]
    public void WithNothingMatching_ItSaysSo_AndEnterDoesNothing() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var ran = new List<RemoteCommand>();
        var palette = h.Show(Make(Sample(), ran.Add));
        Assert.False(palette.NoneShown);
        palette.Query = "zzzz";
        Assert.Empty(palette.Rows);
        Assert.True(palette.NoneShown);
        Assert.Equal(-1, palette.SelectedIndex);
        TestKeyboard.Raise(palette, Key.Enter);
        Assert.Empty(ran);
        Assert.True(palette.IsVisible);                                                                                   // it stays: the player may keep typing
        palette.Query = "";
        Assert.False(palette.NoneShown);
    });

    [Fact]
    public void ClickingARow_RunsIt() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var ran = new List<RemoteCommand>();
        var palette = h.Show(Make(Sample(), ran.Add));
        var item = SurfaceHarness.Descendants(palette).OfType<ListBoxItem>().ElementAt(2);
        Assert.False(item.Focusable);                                                                                     // the keyboard stays in the text box
        item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = System.Windows.UIElement.PreviewMouseLeftButtonUpEvent, Source = item });
        Assert.Equal(new[] { new RemoteCommand(RemoteVerb.Focus, "Fixture Charlie") }, ran);
        Assert.False(palette.IsVisible);
    });

    [Fact]
    public void AtMostTwelveRows_AndANameWithBracesIsShownAsTyped() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var many = CommandPalette.Entries(Enumerable.Range(0, 30).Select(i => "Fixture " + i), null, Array.Empty<string>(), Array.Empty<string>());
        var palette = h.Show(Make(many, _ => { }));
        Assert.Equal(PaletteMatcher.MaxResults, palette.Rows.Count);
        Assert.Equal(PaletteMatcher.MaxResults, SurfaceHarness.Descendants(palette).OfType<ListBoxItem>().Count());

        var odd = h.Show(Make(CommandPalette.Entries(new[] { "Fixture {0}{1}" }, new Dictionary<string, string> { ["Fixture {0}{1}"] = "{0}" },
            Array.Empty<string>(), Array.Empty<string>()), _ => { }));
        odd.Query = "fixture";
        Assert.Equal("Fixture {0}{1}", odd.Rows[0].Name);
        odd.Query = "{0}";
        Assert.Contains(odd.Rows, r => r.Caption == string.Format(TestStrings.English()["L.Palette.Kind.Label"], "Fixture {0}{1}"));   // the name is only an argument
    });

    [Fact]
    public void EachRowSaysWhatItIs()  => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var en = TestStrings.English();
        var palette = h.Show(Make(Sample(), _ => { }));
        palette.Query = "fixture charlie";
        Assert.Equal(en["L.Palette.Kind.Character"], palette.Rows.Single().Caption);
        palette.Query = "logi";
        Assert.Equal(string.Format(en["L.Palette.Kind.Label"], "Fixture Charlie"), palette.Rows.Single().Caption);
        palette.Query = "miners";
        Assert.Equal(en["L.Palette.Kind.Group"], palette.Rows.Single().Caption);
        palette.Query = "roam";
        Assert.Equal(en["L.Palette.Kind.Profile"], palette.Rows.Single().Caption);
    });

    [Fact]
    public void ItOpensInTheMiddleOfTheWorkAreaItIsGiven_Topmost_AndNotInTheTaskbar() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var area = new System.Windows.Rect(2000, 100, 1200, 800);                                                         // a second monitor
        var window = Make(Sample(), _ => { }, area);
        Assert.True(window.Topmost);
        Assert.False(window.ShowInTaskbar);
        Assert.Equal(area.Left + (area.Width - window.Width) / 2, window.Left, 3);
        Assert.InRange(window.Top, area.Top, area.Bottom - 50);
        Assert.True(window.MaxHeight <= area.Height * 0.9 + 0.5);
        Assert.True(window.Width <= area.Width * 0.9 + 0.5);
        h.Show(window);
    });

    /// <summary>The runner is called after the palette has closed (the client it brings forward must be the one in front, and
    /// the palette must not be visible and topmost over it): what the runner sees at call time, for Enter and for a click.</summary>
    [Fact]
    public void TheChosenCommand_RunsOnlyAfterThePaletteHasClosed() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var visibleAtCall = new List<bool>();
        CommandPaletteWindow? palette = null;
        palette = h.Show(Make(Sample(), _ => visibleAtCall.Add(palette!.IsVisible)));
        TestKeyboard.Raise(palette, Key.Enter);
        var clicked = h.Show(Make(Sample(), _ => visibleAtCall.Add(palette!.IsVisible)));
        palette = clicked;
        SurfaceHarness.Descendants(clicked).OfType<ListBoxItem>().First().RaiseEvent(
            new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = System.Windows.UIElement.PreviewMouseLeftButtonUpEvent });
        Assert.Equal(new[] { false, false }, visibleAtCall);
    });

    /// <summary>App forgets the palette once it is closed, by any road (Esc, a lost focus, a second key press), so the next press
    /// opens a fresh one instead of finding a dead window and closing that. The handler is pinned in App's source.</summary>
    [Fact]
    public void AfterItCloses_TheNextKeyPress_OpensAFreshPalette()
    {
        var app = SourceText.Code("App.xaml.cs");
        int toggle = app.IndexOf("private void ToggleCommandPalette()", StringComparison.Ordinal);
        var body = app[toggle..app.IndexOf("\n    }", toggle, StringComparison.Ordinal)];
        Assert.Contains("if (ReferenceEquals(_commandPalette, palette)) _commandPalette = null;", body);   // Closed: forgets only its own window
        Assert.Contains("palette.Closed += (_, _) =>", body);
        Assert.True(body.IndexOf("palette.Closed +=", StringComparison.Ordinal) < body.IndexOf("palette.Show();", StringComparison.Ordinal));   // hooked before it shows
        Assert.True(body.IndexOf("if (_commandPalette != null)", StringComparison.Ordinal) < body.IndexOf("palette.Closed +=", StringComparison.Ordinal));
    }

    // ── Getting the keyboard ──

    /// <summary>Show() does not always make the palette the foreground window (a key whose press was hidden from the clients, a
    /// mouse button). Loaded then asks once for the activation; a window that is still not in front is closed, because a
    /// topmost box that cannot take the keyboard would leave typing and Esc going to the game.</summary>
    [Fact]
    public void ANotActiveWindow_GetsOneAttempt_AndIsDismissedWhenItStillIsNotActive() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        int tries = 0;
        var palette = h.Show(Make(Sample(), _ => { }, tryActivate: () => { tries++; return false; }));
        palette.EnsureActive();                                      // Loaded asks this; a test asks it directly
        Assert.Equal(1, tries);
        Assert.False(palette.IsVisible);
        palette.EnsureActive();
        Assert.Equal(1, tries);                                      // one attempt, not a loop
    });

    [Fact]
    public void ANotActiveWindow_ThatTheAttemptBringsForward_Stays() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        int tries = 0;
        var palette = h.Show(Make(Sample(), _ => { }, tryActivate: () => { tries++; return true; }));
        Assert.True(palette.EnsureActive());
        Assert.Equal(1, tries);
        Assert.True(palette.IsVisible);
    });

    /// <summary>Loaded is what asks: the same dismissal happens by the real event, once the dispatcher has run it.</summary>
    [Fact]
    public void TheLoadedEvent_AsksForTheActivation() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        int tries = 0;
        var palette = h.Show(Make(Sample(), _ => { }, tryActivate: () => { tries++; return false; }));
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        Assert.Equal(1, tries);
        Assert.False(palette.IsVisible);
    });

    // ── Words, look, source ──

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(Keys);

    [Fact]
    public void TheWindowsEnglish_IsTheCatalogsEnglish()
    {
        var en = TestStrings.English();
        var code = SourceText.Code("Views", "CommandPaletteWindow.cs");
        foreach (var key in Keys.Where(k => k.StartsWith("L.Palette.", StringComparison.Ordinal)))
            Assert.Contains($"LocalizationService.Str(\"{key}\", \"{en[key]}\")", code);
        var card = HelpTopics.ForSetting("clients.hotkeys.commandPalette")!;
        Assert.Equal("palette", card.Id);
    }

    [Fact]
    public void TheLookReachesIt()
    {
        Assert.Contains("CommandPaletteWindow.cs", LookScanTests.StyledViewFiles);
        var code = SourceText.Code("Views", "CommandPaletteWindow.cs");
        Assert.Contains("UiStyles.Attach(this, StyledAs.Surface);", code);
        Assert.Contains("Deactivated += (_, _) => Dismiss();", code);
        Assert.DoesNotContain("SetWindowPos", code);                  // z-order by WPF's Topmost alone, as the wheel's
        Assert.DoesNotContain(".Activate()", code);                    // never WPF's Window.Activate: it fights the game for the foreground
        Assert.DoesNotContain("SetForegroundWindow", code);            // the one way to ask for the foreground is the repo's activation helper ...
        Assert.Contains("User32.ActivateWindow(", code);               // ... the one a client switch uses
        Assert.Contains("Loaded += (_, _) =>", code);
        Assert.Contains("EnsureActive()", code);
    }
}
