namespace EveMultiPreview.Tests;

/// <summary>#120: with Shift+Mouse4 bound, a plain Mouse4 press reached EVE but the hook swallowed its release, so the
/// button stayed logically held (keyboard dead, clicks captured by EVE until Ctrl+Alt+Del). No test can drive a real
/// low-level hook, so these pin the pairing rule in the source: an UP is swallowed only when its DOWN was.</summary>
public class MouseHookPairingTests
{
    [Fact]
    public void TheUp_IsSwallowedOnlyWhenItsDownWas()
    {
        var code = SourceText.Code("Services", "HotkeyService.cs");
        Assert.Contains("return swallowedDown.Remove(buttonName)", code);
        Assert.DoesNotContain("return hasAnyBinding", code);
    }

    [Fact]
    public void TheDown_IsRecordedWhereItIsSwallowed()
    {
        var code = SourceText.Code("Services", "HotkeyService.cs");
        int add = code.IndexOf("swallowedDown.Add(buttonName);", StringComparison.Ordinal);
        Assert.True(add >= 0);
        Assert.StartsWith("return (IntPtr)1;", code[(add + "swallowedDown.Add(buttonName);".Length)..].TrimStart());
    }

    [Fact]
    public void TheSwallowedSet_IsLocalToEachHookThread()
    {
        var code = SourceText.Code("Services", "HotkeyService.cs");
        int proc = code.IndexOf("private void MouseHookThreadProc()", StringComparison.Ordinal);
        int local = code.IndexOf("var swallowedDown = new HashSet<string>();", StringComparison.Ordinal);
        int hook = code.IndexOf("User32.WH_MOUSE_LL,", StringComparison.Ordinal);
        Assert.True(proc >= 0 && local > proc && hook > local);
    }
}
