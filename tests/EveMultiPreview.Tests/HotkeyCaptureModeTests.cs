using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Capture mode is testable without real hooks: a HotkeyService that was never
/// Initialize()d has no window, registers nothing and installs no hook.</summary>
public class HotkeyCaptureModeTests
{
    [Fact]
    public void Capture_NestsAndEndsCleanly()
    {
        using var service = new HotkeyService();
        service.BeginCapture();
        service.BeginCapture();
        service.EndCapture();
        Assert.True(service.IsCapturing);
        service.EndCapture();
        Assert.False(service.IsCapturing);
        service.EndCapture();                       // an extra End is harmless
        Assert.False(service.IsCapturing);
    }

    [Fact]
    public void Capture_EndsEvenWhenTheDialogThrows()
    {
        using var service = new HotkeyService();
        Assert.Throws<InvalidOperationException>(() =>
            HotkeyCapture.Run(service, () => throw new InvalidOperationException("dialog crashed")));
        Assert.False(service.IsCapturing);
    }

    [Fact]
    public void Capture_IsOnOnlyWhileTheDialogIsOpen()
    {
        using var service = new HotkeyService();
        var during = false;
        var result = HotkeyCapture.Run(service, () => { during = service.IsCapturing; return "^F5"; });
        Assert.True(during);
        Assert.False(service.IsCapturing);
        Assert.Equal("^F5", result);
        Assert.Null(HotkeyCapture.Run(null, () => null));   // no hotkey service yet (early startup, tests): just the dialog
    }

    [Theory]
    [InlineData(true, false, true, false, true, HotkeyService.RegistrationStep.Leave)]        // paused: ToggleSuspend owns it
    [InlineData(false, true, true, false, true, HotkeyService.RegistrationStep.Leave)]        // capturing: EndCapture restores
    [InlineData(false, false, false, false, true, HotkeyService.RegistrationStep.Deactivate)] // no EVE client tracked
    [InlineData(false, false, true, false, false, HotkeyService.RegistrationStep.Activate)]   // global scope
    [InlineData(false, false, true, true, true, HotkeyService.RegistrationStep.Activate)]     // EVE-only, EVE or this app in front
    [InlineData(false, false, true, true, false, HotkeyService.RegistrationStep.Deactivate)]  // EVE-only, another app in front
    [InlineData(false, false, true, true, null, HotkeyService.RegistrationStep.Leave)]        // EVE-only, no window in front mid-switch (#118)
    public void Registration_FollowsTheRule(bool suspended, bool capturing, bool hasWindows, bool eveOnly, bool? eveInFront,
        HotkeyService.RegistrationStep expected) =>
        Assert.Equal(expected, HotkeyService.DecideRegistration(suspended, capturing, () => hasWindows, eveOnly, () => eveInFront));

    /// <summary>#118: a held key's repeats must post the slot's CURRENT ID. The key-down's ID dies when the hotkeys are
    /// registered afresh mid-hold, and posting it stopped the cycle until the key was pressed again.</summary>
    [Fact]
    public void HeldKeyRepeat_LooksUpTheSlotAgain_NotTheKeyDownsId()
    {
        var code = SourceText.Code("Services", "HotkeyService.cs");
        Assert.Contains("_keyHookMap is { } now && now.TryGetValue((heldMods, vk), out var held) && held.Repeat", code);
        Assert.Contains("hiddenDown[vk] = mods;", code);
        Assert.DoesNotContain("hiddenDown[vk] = slot;", code);
    }

    /// <summary>#118: no foreground window (mid-switch) is not "EVE lost focus" for the thumbnails.</summary>
    [Fact]
    public void ThumbnailSweep_SkipsTheMidSwitchGap()
    {
        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        int fg = code.IndexOf("var fgHwnd = Interop.User32.GetForegroundWindow();", StringComparison.Ordinal);
        Assert.True(fg >= 0);
        int skip = code.IndexOf("if (fgHwnd == IntPtr.Zero) return;", fg, StringComparison.Ordinal);
        int focused = code.IndexOf("bool eveFocused = Interop.User32.IsEveOrAppProcess(fgProc);", fg, StringComparison.Ordinal);
        Assert.True(skip > fg && skip < focused);
    }

    /// <summary>#118 on Linux: _NET_ACTIVE_WINDOW reading None mid-switch keeps the last window in front, before the
    /// key scope and the thumbnails' focus hiding read it.</summary>
    [Fact]
    public void LinuxTick_KeepsTheLastFrontThroughNone()
    {
        var code = SourceText.Code("Linux", "Program.cs");
        int keep = code.IndexOf("if (active == 0) active = _lastFront; else _lastFront = active;", StringComparison.Ordinal);
        int scope = code.IndexOf("bool inScope = S.GlobalHotkeys || _thumbs.ContainsKey(active)", StringComparison.Ordinal);
        Assert.True(keep >= 0 && keep < scope);
    }
}
