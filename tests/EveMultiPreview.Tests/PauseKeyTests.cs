using System.Reflection;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P24: a pause key on a mouse button can resume. While paused, the mouse hook keeps that one button and
/// every other mouse binding goes back to Windows. The service is never Initialize()d: no window, and no real hook is
/// installed (HookedMouseButtons is what the hook would act on).</summary>
public class PauseKeyTests
{
    /// <summary>The pause key as RegisterFromSettings registers it (without a ThumbnailManager).</summary>
    private static void PauseKey(HotkeyService service, string key) =>
        typeof(HotkeyService).GetMethod("RegisterSuspendKey", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(service, new object[] { key });

    [Fact]
    public void APauseKeyOnAMouseButton_CanResume()
    {
        using var service = new HotkeyService();
        PauseKey(service, "XButton1");
        service.StoreAhkHotkey("XButton2", () => { });
        service.StoreAhkHotkey("^MButton", () => { });
        Assert.Equal(new[] { "XBUTTON1", "XBUTTON2", "MBUTTON" }, service.HookedMouseButtons);

        service.ToggleSuspend();
        Assert.True(service.IsSuspended);
        Assert.Equal(new[] { "XBUTTON1" }, service.HookedMouseButtons);   // Mouse 4 still reaches MultiPreview, to resume

        service.ToggleSuspend();
        Assert.False(service.IsSuspended);
        Assert.Equal(new[] { "XBUTTON1", "XBUTTON2", "MBUTTON" }, service.HookedMouseButtons);
    }

    /// <summary>Settings applied while paused register the keys again: the other buttons stay with Windows until resume.</summary>
    [Fact]
    public void BindingsAddedWhilePaused_WaitForResume()
    {
        using var service = new HotkeyService();
        service.ToggleSuspend();
        PauseKey(service, "XButton1");
        service.StoreAhkHotkey("XButton2", () => { });
        Assert.Equal(new[] { "XBUTTON1" }, service.HookedMouseButtons);
        service.ToggleSuspend();
        Assert.Equal(new[] { "XBUTTON1", "XBUTTON2" }, service.HookedMouseButtons);
    }

    /// <summary>Recording a hotkey releases every button; afterwards, a paused service gets its pause button back only.</summary>
    [Fact]
    public void CaptureWhilePaused_GivesBackThePauseButtonOnly()
    {
        using var service = new HotkeyService();
        PauseKey(service, "MButton");
        service.StoreAhkHotkey("XButton2", () => { });
        service.ToggleSuspend();
        service.BeginCapture();
        Assert.Empty(service.HookedMouseButtons);
        service.EndCapture();
        Assert.Equal(new[] { "MBUTTON" }, service.HookedMouseButtons);
    }

    /// <summary>A keyboard pause key (or none) keeps today's behaviour: paused, no mouse button is hooked.</summary>
    [Theory]
    [InlineData("Pause")]
    [InlineData("")]
    public void AKeyboardPauseKey_HooksNoButtonWhilePaused(string key)
    {
        using var service = new HotkeyService();
        PauseKey(service, key);
        service.StoreAhkHotkey("XButton2", () => { });
        service.ToggleSuspend();
        Assert.Empty(service.HookedMouseButtons);
        service.ToggleSuspend();
        Assert.Equal(new[] { "XBUTTON2" }, service.HookedMouseButtons);
    }

    /// <summary>Settings applied while paused clear every registration and register the keys again: only the new pause button stays.</summary>
    [Fact]
    public void ChangingThePauseKeyWhilePaused_HooksOnlyTheNewPauseButton()
    {
        using var service = new HotkeyService();
        PauseKey(service, "XButton1");
        service.StoreAhkHotkey("XButton2", () => { });
        service.ToggleSuspend();

        service.UnregisterAll();
        Assert.Empty(service.HookedMouseButtons);
        PauseKey(service, "MButton");
        service.StoreAhkHotkey("XButton2", () => { });
        Assert.Equal(new[] { "MBUTTON" }, service.HookedMouseButtons);

        service.ToggleSuspend();
        Assert.Equal(new[] { "MBUTTON", "XBUTTON2" }, service.HookedMouseButtons);
    }
}
