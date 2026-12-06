using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>P47: a closed client was noticed at the next poll, not at once. A destroyed window reports process 0, which
/// Windows names "Idle", so the wake filter dropped the destroy event as "not EVE". A window already known as an EVE
/// window now always wakes the loop.</summary>
public class WindowDiscoveryWakeTests
{
    [Fact]
    public void AKnownEveWindow_AlwaysWakes_EvenWhenWindowsNamesItIdle()
        => Assert.True(WindowDiscoveryService.WakesFor(knownEveWindow: true, processName: "Idle"));

    [Fact]
    public void AnUnknownWindowOfAnotherProgram_DoesNotWake()
        => Assert.False(WindowDiscoveryService.WakesFor(knownEveWindow: false, processName: "notepad"));

    [Fact]
    public void AnUnknownEveWindow_Wakes()
        => Assert.True(WindowDiscoveryService.WakesFor(knownEveWindow: false, processName: "exefile"));

    [Fact]
    public void AnUnreadableProcessName_Wakes()
        => Assert.True(WindowDiscoveryService.WakesFor(knownEveWindow: false, processName: null));

    /// <summary>Guard: the known-window check must come before the process-name read, and the name is read only
    /// for a window not known yet (a destroyed one would report "Idle").</summary>
    [Fact]
    public void OnWindowEvent_ChecksTheKnownWindowsFirst()
    {
        var code = SourceText.Code("Services", "WindowDiscoveryService.cs");
        int start = code.IndexOf("private void OnWindowEvent(IntPtr hwnd)", StringComparison.Ordinal);
        Assert.True(start > 0);
        var body = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        int known = body.IndexOf("_windows.ContainsKey(hwnd)", StringComparison.Ordinal);
        int name = body.IndexOf("User32.GetProcessName(hwnd)", StringComparison.Ordinal);
        int wake = body.IndexOf("WakesFor(known,", StringComparison.Ordinal);
        Assert.True(known > 0 && name > known && wake > name);
    }
}
