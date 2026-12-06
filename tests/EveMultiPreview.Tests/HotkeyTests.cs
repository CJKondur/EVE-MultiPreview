using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class HotkeyTests
{
    [Theory]
    [InlineData(Key.F5, "F5")]
    [InlineData(Key.A, "a")]
    [InlineData(Key.D1, "1")]
    [InlineData(Key.NumPad3, "Numpad3")]
    [InlineData(Key.OemComma, ",")]
    public void KeyToAhkName_KeepsTheOldNames(Key key, string expected) =>
        Assert.Equal(expected, HotkeyText.KeyToAhkName(key));

    [Fact]
    public void ModifierPrefix_UsesTheFixedOrder() =>
        Assert.Equal("^!+#", HotkeyText.ModifierPrefix(ModifierKeys.Windows | ModifierKeys.Shift | ModifierKeys.Alt | ModifierKeys.Control));

    [Theory]
    [InlineData("^XButton1", "Ctrl + Mouse 4")]
    [InlineData("XButton2", "Mouse 5")]
    [InlineData("+!a", "Alt + Shift + A")]
    [InlineData("#MButton", "Win + Middle mouse")]
    [InlineData("F12", "F12")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void ToDisplay_ReadsLikeAKeyboard(string? ahk, string expected) =>
        Assert.Equal(expected, HotkeyText.ToDisplay(ahk));

    [Theory]
    [InlineData("a", "A", false, true)]
    [InlineData("a", "^a", false, false)]
    [InlineData("a", "^a", true, true)]       // wildcard: a bare key also claims its modifier combos
    [InlineData("^a", "!a", true, false)]
    [InlineData("^!a", "!^a", false, true)]   // modifier order doesn't matter
    [InlineData("XButton1", "xbutton1", false, true)]
    [InlineData("", "", false, false)]
    public void Clashes_FollowsWildcardRules(string a, string b, bool wildcard, bool expected) =>
        Assert.Equal(expected, HotkeyText.Clashes(a, b, wildcard));

    [Fact]
    public void CaptureModel_EscapeCancels()
    {
        var m = new HotkeyCaptureModel("F1", _ => new List<HotkeyUse>());
        Assert.True(m.OnKey(Key.Escape, ModifierKeys.None));
        Assert.True(m.Cancelled);
        Assert.Equal("F1", m.Candidate);
    }

    [Theory]
    [InlineData(Key.None)]
    [InlineData(Key.ImeProcessed)]
    [InlineData(Key.DeadCharProcessed)]
    public void CaptureModel_IgnoresUnresolvedKeys(Key key)
    {
        var m = new HotkeyCaptureModel("F1", _ => new List<HotkeyUse>());
        Assert.True(m.OnKey(key, ModifierKeys.None));
        Assert.Equal("F1", m.Candidate);
    }

    [Fact]
    public void CaptureModel_WaitsThroughModifierOnlyPresses()
    {
        var m = new HotkeyCaptureModel("", _ => new List<HotkeyUse>());
        Assert.True(m.OnKey(Key.LeftCtrl, ModifierKeys.Control));
        Assert.False(m.HasCandidate);
        m.OnKey(Key.F5, ModifierKeys.Control);
        Assert.Equal("^F5", m.Candidate);
        Assert.Equal("Ctrl + F5", m.Display);
    }

    [Fact]
    public void CaptureModel_TakesMiddleAndSideButtonsOnly()
    {
        var m = new HotkeyCaptureModel("", _ => new List<HotkeyUse>());
        Assert.False(m.OnMouse(MouseButton.Left, ModifierKeys.None));
        Assert.True(m.OnMouse(MouseButton.Middle, ModifierKeys.Shift));
        Assert.Equal("+MButton", m.Candidate);
    }

    [Fact]
    public void CaptureModel_ListsClashesForTheNewKey()
    {
        var m = new HotkeyCaptureModel("", k => k == "F2" ? new List<HotkeyUse> { new("x", "Pause hotkeys", "F2") } : new());
        m.OnKey(Key.F2, ModifierKeys.None);
        Assert.True(m.HasClashes);
        Assert.Equal("Pause hotkeys", m.Clashes.Single().Label);
    }

    [Fact]
    public void HotkeyUses_SkipsTheSettingBeingEdited()
    {
        var s = new AppSettings { SuspendHotkey = "F2", ClickThroughHotkey = "F2" };
        var settings = new[]
        {
            Setting.Hotkey("test.suspend", x => x.SuspendHotkey),
            Setting.Hotkey("test.clickThrough", x => x.ClickThroughHotkey),
        };
        var clashes = HotkeyUses.Clashes(s, settings, "F2", exceptId: HotkeyUses.IdOf(settings[0]));
        Assert.Equal(new[] { "AppSettings.ClickThroughHotkey" }, clashes.Select(c => c.Id));
    }

    [Theory]
    [InlineData("F5", true)]
    [InlineData("^a", true)]
    [InlineData("XButton1", true)]
    [InlineData("+MButton", true)]
    [InlineData("OEM102", true)]
    [InlineData("apps", false)]          // Key.Apps: the parser resolves it to VK 0
    [InlineData("browserback", false)]
    [InlineData("", false)]
    public void IsUsable_KnowsWhatTheRegistrarCanBind(string ahk, bool expected) =>
        Assert.Equal(expected, HotkeyText.IsUsable(ahk));

    [Fact]
    public void CaptureModel_RejectsKeysMultiPreviewCannotUse()
    {
        var m = new HotkeyCaptureModel("", _ => new List<HotkeyUse>());
        m.OnKey(Key.Apps, ModifierKeys.None);
        Assert.Equal("apps", m.Candidate);
        Assert.True(m.Unusable);
        Assert.False(m.CanAccept);
        m.OnKey(Key.F5, ModifierKeys.None);
        Assert.False(m.Unusable);
        Assert.True(m.CanAccept);
    }

    [Fact]
    public void HotkeyUses_CountsAPropertyOnce_AndSkipsHiddenCards()
    {
        var s = new AppSettings { SuspendHotkey = "F2", ClickThroughHotkey = "F3" };
        var settings = new[]
        {
            Setting.Hotkey("a.suspend", x => x.SuspendHotkey),
            Setting.Hotkey("b.suspend", x => x.SuspendHotkey),          // the same key shown on a second page
            Setting.Hotkey("c.clickThrough", x => x.ClickThroughHotkey) with { ShowIf = _ => false },
        };
        var uses = HotkeyUses.All(s, settings).Where(u => u.Id.StartsWith("AppSettings.", StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "AppSettings.SuspendHotkey" }, uses.Select(u => u.Id));
    }

    [Fact]
    public void LabelFor_NamesCardsCharactersAndGroups()
    {
        var s = new AppSettings();
        var settings = new[] { Setting.Hotkey("test.suspend", x => x.SuspendHotkey) };
        Assert.Equal(SettingsContext.Str("L.S.test.suspend"), HotkeyUses.LabelFor(s, settings, "AppSettings.SuspendHotkey"));
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Use.Character"), "Logi"), HotkeyUses.LabelFor(s, settings, HotkeyUses.CharacterId("Logi")));
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Use.GroupPrevious"), "Mining crew"),
            HotkeyUses.LabelFor(s, settings, HotkeyUses.GroupPreviousId("Mining crew")));
        Assert.True(HotkeyUses.TryParseGroup(HotkeyUses.GroupNextId("Mining crew"), out var group, out var next));
        Assert.Equal(("Mining crew", true), (group, next));
        Assert.Null(HotkeyUses.LabelFor(s, settings, "nothing.like.this"));
    }

    [Fact]
    public void HotkeyCard_CapturesUnderItsUseId()
    {
        using var t = new TestSettings();
        var vm = new SettingVM(Setting.Hotkey("test.suspend", s => s.SuspendHotkey), t.Ctx);
        t.Host.HotkeyAnswer = "F7";
        vm.CaptureHotkeyCommand.Execute(null);
        Assert.Equal(new[] { "AppSettings.SuspendHotkey" }, t.Host.Captures);
        Assert.Equal("F7", t.Service.Settings.SuspendHotkey);
    }

    [Fact]
    public void Dialog_LoadsItsXaml() => Sta.Run(() =>
    {
        var d = new HotkeyCaptureDialog("Pause hotkeys", "^F5", _ => new List<HotkeyUse>());
        Assert.Null(d.Result);
        d.Close();
    });

    /// <summary>Review Focus 2: hotkeys stay quiet while the settings window is in front, whatever language its title is
    /// in. Another program's "Settings" window doesn't block them.</summary>
    [Fact]
    public void HotkeysStayQuiet_WhileSettingsIsInFront()
    {
        var settings = new IntPtr(0x1234);
        Assert.True(HotkeyService.IsSettingsForeground(settings, settings, "EVE MultiPreview Einstellungen  ·  12:00  ·  EVE 10:00", "EVE MultiPreview"));
        Assert.True(HotkeyService.IsSettingsForeground(new IntPtr(7), IntPtr.Zero, "EVE MultiPreview — Settings | 12:00:00 Local", "EVE MultiPreview"));
        Assert.False(HotkeyService.IsSettingsForeground(new IntPtr(7), settings, "EVE - Logi", "exefile"));
        Assert.False(HotkeyService.IsSettingsForeground(new IntPtr(7), settings, "Settings - Discord", "Discord"));
        Assert.False(HotkeyService.IsSettingsForeground(IntPtr.Zero, IntPtr.Zero, null, null));
    }

    /// <summary>The check runs inside the keyboard and mouse hooks on every event: the process lookup (a system
    /// process snapshot) must only happen when the handle didn't match and the title says "Settings".</summary>
    [Fact]
    public void SettingsCheck_OnlyLooksUpTheProcessWhenTheTitleMatches()
    {
        var settings = new IntPtr(0x1234);
        int titleCalls = 0, processCalls = 0;
        Func<string?> title(string? t) => () => { titleCalls++; return t; };
        Func<string?> process = () => { processCalls++; return "EVE MultiPreview"; };

        Assert.True(HotkeyService.IsSettingsForegroundLazy(settings, settings, title("Einstellungen"), process));
        Assert.False(HotkeyService.IsSettingsForegroundLazy(IntPtr.Zero, IntPtr.Zero, title("Settings"), process));
        Assert.Equal(0, titleCalls);
        Assert.Equal(0, processCalls);

        Assert.False(HotkeyService.IsSettingsForegroundLazy(new IntPtr(7), settings, title("EVE - Logi"), process));
        Assert.False(HotkeyService.IsSettingsForegroundLazy(new IntPtr(7), settings, title(null), process));
        Assert.Equal(2, titleCalls);
        Assert.Equal(0, processCalls);

        Assert.True(HotkeyService.IsSettingsForegroundLazy(new IntPtr(7), settings, title("EVE MultiPreview - Settings"), process));
        Assert.Equal(1, processCalls);
    }

    /// <summary>IDEAS P23: the settings window's own dialogs (a question, the colour picker, the hotkey capture, a name
    /// box) have translated titles. Windows reports the settings window as their owner in every language, so hotkeys
    /// stay quiet over them too; a window settings doesn't own still lets them through.</summary>
    [Fact]
    public void HotkeysStayQuiet_WhileASettingsDialogIsInFront()
    {
        var settings = new IntPtr(0x1234);
        var dialog = new IntPtr(0x5678);
        int ownerCalls = 0, processCalls = 0;
        Func<IntPtr> ownedBy(IntPtr owner) => () => { ownerCalls++; return owner; };
        Func<string?> process = () => { processCalls++; return "EVE MultiPreview"; };

        Assert.True(HotkeyService.IsSettingsForegroundLazy(dialog, settings, () => "Gruppe löschen?", process, ownedBy(settings)));
        Assert.Equal(0, processCalls);                                   // the owner decided it: no process snapshot
        Assert.False(HotkeyService.IsSettingsForegroundLazy(dialog, settings, () => "Discord", process, ownedBy(dialog)));

        ownerCalls = 0;
        Assert.False(HotkeyService.IsSettingsForegroundLazy(dialog, IntPtr.Zero, () => "Discord", process, ownedBy(settings)));
        Assert.True(HotkeyService.IsSettingsForegroundLazy(settings, settings, () => "x", process, ownedBy(IntPtr.Zero)));
        Assert.Equal(0, ownerCalls);                                     // settings closed, or settings itself in front: never asked
    }

    // ── IDEAS P22: keys WPF can't name are captured by their Windows code ──

    [Theory]
    [InlineData(0x7C, "F13")]       // F13–F24 by name, as the parser already reads them
    [InlineData(0x87, "F24")]
    [InlineData(0xB3, "vkB3")]      // Play/Pause: WPF names it, the runtime doesn't
    [InlineData(0x88, "vk88")]      // an unassigned code a keyboard's software can send: WPF says Key.None
    [InlineData(0x08, "vk08")]
    [InlineData(0, null)]
    [InlineData(0x05, null)]        // a mouse button
    [InlineData(0x11, null)]        // Ctrl
    [InlineData(0xA4, null)]        // left Alt
    [InlineData(0xFF, null)]
    [InlineData(0xE5, null)]        // VK_PROCESSKEY (IME)
    [InlineData(0xE7, null)]        // VK_PACKET (injected text)
    public void VkToAhkName_GivesANameTheRuntimeReads(int vk, string? expected)
    {
        Assert.Equal(expected, HotkeyText.VkToAhkName(vk));
        if (expected != null) Assert.Equal((uint)vk, HotkeyService.ParseAhkHotkeyString(expected).VirtualKey);
    }

    [Theory]
    [InlineData("vkB3", 0u, 0xB3u)]
    [InlineData("^vk88", 0x2u, 0x88u)]          // MOD_CONTROL
    [InlineData("+!VK7c", 0x5u, 0x7Cu)]        // MOD_SHIFT | MOD_ALT, any case
    [InlineData("vk01", 0u, 0u)]               // the left mouse button is never a key
    [InlineData("vkZZ", 0u, 0u)]
    public void Parser_ReadsTheVkForm(string ahk, uint mods, uint vk) =>
        Assert.Equal((mods, vk), HotkeyService.ParseAhkHotkeyString(ahk));

    [Fact]
    public void CaptureModel_StoresAKeyWpfCantNameByItsCode()
    {
        var m = new HotkeyCaptureModel("", _ => new List<HotkeyUse>());
        m.OnKey(Key.None, ModifierKeys.Control, 0x88);
        Assert.Equal("^vk88", m.Candidate);
        Assert.True(m.CanAccept);
        Assert.Equal("Ctrl + vk88", m.Display);
        m.OnKey(Key.MediaPlayPause, ModifierKeys.None, 0xB3);   // named by WPF, not by the runtime
        Assert.Equal("vkB3", m.Candidate);
        Assert.True(m.CanAccept);
        m.OnKey(Key.F13, ModifierKeys.None, 0x7C);              // a key that already worked keeps its name
        Assert.Equal("F13", m.Candidate);
        m.OnKey(Key.None, ModifierKeys.None, 0x7D);             // F14 sent by keyboard software
        Assert.Equal("F14", m.Candidate);
    }

    [Theory]
    [InlineData(0x0100, 0x88, 0x88)]   // WM_KEYDOWN
    [InlineData(0x0104, 0x7C, 0x7C)]   // WM_SYSKEYDOWN (Alt held)
    [InlineData(0x0101, 0x88, null)]   // WM_KEYUP
    [InlineData(0x0200, 0x01, null)]   // WM_MOUSEMOVE
    public void Dialog_NotesTheCodeOfAKeyDown(int message, int wParam, int? expected) =>
        Assert.Equal(expected, HotkeyCaptureDialog.RawKeyOf(message, new IntPtr(wParam)));

    /// <summary>Each hook thread keeps its own delegate: a successor thread overwriting a shared field would let the OS call a collected one.</summary>
    [Fact]
    public void MouseHook_KeepsItsDelegateInTheThreadsOwnLocal()
    {
        var src = System.IO.File.ReadAllText(RepoPaths.File("Services", "HotkeyService.cs"));
        Assert.DoesNotContain("_mouseHookProc", src);
        Assert.Contains("GC.KeepAlive(mouseProc);", src);
    }
}
