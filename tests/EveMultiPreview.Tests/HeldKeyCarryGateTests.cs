using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using EveMultiPreview.Interop;

namespace EveMultiPreview.Tests;

/// <summary>Plan 41: the held-key carry and hide are back, each behind its own option, all off by default. With an
/// option off its lines (NoSyntheticGameInputTests.Carry) are never reached; with it on they are. Keys are "held" through
/// a handed-in key state, so no test reads or presses a real key, and no test calls a method that sends input.</summary>
public class HeldKeyCarryGateTests
{
    private const int Enter = 0x0D, F1 = 0x70, F5 = 0x74, A = 0x41, D = 0x44, Shift = 0x10, Ctrl = 0x11, Alt = 0x12;
    private const int MButton = 0x04, XButton1 = 0x05, XButton2 = 0x06;

    /// <summary>Every key and mouse button held at once.</summary>
    private static bool AllHeld(int vk) => true;

    private static readonly HashSet<int> NoSwitchingKeys = new();

    private static string User32Code => SourceText.Code("Interop", "User32.cs");

    /// <summary>The text of the method that starts at <paramref name="signature"/>, up to its closing brace at the
    /// signature's indent.</summary>
    private static string Body(string code, string signature)
    {
        int at = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, $"'{signature}' is gone");
        int indent = signature.Length - signature.TrimStart().Length;
        int end = code.IndexOf("\n" + new string(' ', indent) + "}", at, StringComparison.Ordinal);
        Assert.True(end > at, $"no end of '{signature}'");
        return code[at..end];
    }

    private static int At(string body, string text)
    {
        int at = body.IndexOf(text, StringComparison.Ordinal);
        Assert.True(at >= 0, $"'{text}' is gone");
        return at;
    }

    // ── PropagateHeldKeys ────────────────────────────────────────────────────────────────

    [Fact]
    public void CarryHeldKeys_Off_CarriesNothing_EvenWithEveryKeyHeld()
    {
        var plan = User32.PlanHeldCarry(carryKeys: false, carryModifiers: false, AllHeld, NoSwitchingKeys);
        Assert.Empty(plan.Keys);
        Assert.False(plan.Mouse1 || plan.Mouse2 || plan.Mouse3);
        Assert.False(plan.Any);   // FixTargetHeldKeys returns before its first send (FixTargetHeldKeys_SendsNothing_WithoutAPlan)
    }

    [Fact]
    public void CarryHeldKeys_On_CarriesTheHeldF1_AndTheHeldMouseButtons_ButNotASwitchingKey()
    {
        var held = new HashSet<int> { F1, F5, A, Enter, MButton, XButton2 };
        var plan = User32.PlanHeldCarry(carryKeys: true, carryModifiers: false, held.Contains, new HashSet<int> { F5 });
        Assert.True(plan.Any);
        Assert.Equal(new[] { Enter, A, F1 }, plan.Keys);      // F5 switched clients: not carried
        Assert.True(plan.Mouse1);
        Assert.False(plan.Mouse2);
        Assert.True(plan.Mouse3);
        Assert.Empty(plan.Modifiers);                          // modifiers have their own option
    }

    // ── PropagateHeldModifiers ───────────────────────────────────────────────────────────

    [Fact]
    public void CarryHeldModifiers_Off_CarriesNoModifier()
    {
        var plan = User32.PlanHeldCarry(carryKeys: false, carryModifiers: false, vk => vk is Shift or Ctrl or Alt, NoSwitchingKeys);
        Assert.Empty(plan.Modifiers);
        Assert.False(plan.Any);
    }

    [Fact]
    public void CarryHeldModifiers_On_CarriesTheHeldCtrl_ButNoOrdinaryKey()
    {
        var plan = User32.PlanHeldCarry(carryKeys: false, carryModifiers: true, vk => vk is Ctrl or D or MButton, NoSwitchingKeys);
        Assert.True(plan.Any);
        Assert.Equal(new[] { Ctrl }, plan.Modifiers);
        Assert.Empty(plan.Keys);                               // D needs the other option
        Assert.False(plan.Mouse1);

        var both = User32.PlanHeldCarry(carryKeys: false, carryModifiers: true, AllHeld, new HashSet<int> { Alt });
        Assert.Equal(new[] { Shift, Ctrl }, both.Modifiers);   // Alt is part of a switching key here: not carried
    }

    /// <summary>The settings each half reads, and nothing at all is sent without a plan: the return comes before every
    /// send, the poller start and the timed task.</summary>
    [Fact]
    public void FixTargetHeldKeys_SendsNothing_WithoutAPlan()
    {
        var body = Body(User32Code, "    public static void FixTargetHeldKeys(IntPtr hwnd)");
        int plan = At(body, "PlanHeldCarry(settings?.PropagateHeldKeys == true, settings?.PropagateHeldModifiers == true, IsKeyDown, CycleKeysToIgnore);");
        int gate = At(body, "if (!plan.Any) return;");
        Assert.True(plan < gate);
        foreach (var send in new[] { "PostMessage(", "SendInputScan(", "EnsureHeldKeyPoller(", "Task.Run(", "_lastInjectedHwnd = hwnd" })
            Assert.True(gate < At(body, send), $"'{send}' comes before the gate");
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(User32Code, @"\bEnsureHeldKeyPoller\(").Count);   // its definition and this one start
        Assert.Contains("private static uint SendInputScan(int vk, bool keyUp)", User32Code);                                 // no caller outside User32
    }

    // ── HideHeldKeysOnSwitch ─────────────────────────────────────────────────────────────

    [Fact]
    public void HideHeldKeys_Off_HidesNothing_EvenWithEveryKeyHeld() =>
        Assert.Empty(User32.HeldKeysToHide(ready: false, AllHeld, NoSwitchingKeys));

    [Fact]
    public void HideHeldKeys_On_HidesTheHeldA_ButNoModifierAndNoSwitchingKey()
    {
        var hidden = User32.HeldKeysToHide(ready: true, vk => vk is A or F5 or Ctrl, new HashSet<int> { F5 });
        Assert.Equal(new[] { A }, hidden);
    }

    /// <summary>"ready" is the option: HotkeyService sets it from HideHeldKeysOnSwitch alone, clears it with the hook, and
    /// otherwise only keeps it across a hook reinstall. HideHeldKeysBeforeSwitch sends nothing until it has keys to hide.</summary>
    [Fact]
    public void HideHeldKeys_IsReachedOnlyThroughTheOption()
    {
        var hotkeys = SourceText.Code("Services", "HotkeyService.cs");
        Assert.Contains("bool hideHeld = _appSettings?.HideHeldKeysOnSwitch == true;", hotkeys);
        var sets = System.Text.RegularExpressions.Regex.Matches(hotkeys, @"User32\.HeldKeyHidingReady\s*=(?!=)\s*([^;]+);")
            .Select(m => m.Groups[1].Value.Trim()).OrderBy(v => v, StringComparer.Ordinal);
        Assert.Equal(new[] { "false", "held", "hideHeld" }, sets);
        Assert.DoesNotContain("HeldKeyHidingReady =", User32Code.Replace("public static volatile bool HeldKeyHidingReady;", ""));

        var body = Body(User32Code, "    public static void HideHeldKeysBeforeSwitch()");
        int gate = At(body, "if (toHide.Count == 0) return;");
        Assert.True(At(body, "HeldKeysToHide(HeldKeyHidingReady, IsKeyDown, CycleKeysToIgnore)") < gate);
        Assert.True(gate < At(body, "SendInputScan("));
    }

    // ── The moment of the carry (36e8cfd's activation kept) ──────────────────────────────

    /// <summary>The hide runs before the switch, the carry after it is asked for; the carry's timed part starts only when
    /// the target is the window in front (the bridge's SetForegroundWindow has landed), then keeps its 20 ms.</summary>
    [Fact]
    public void TheCarry_StartsWhenTheTargetIsInFront()
    {
        var thumbnails = SourceText.Code("Services", "ThumbnailManager.cs");
        int hide = At(thumbnails, "Interop.User32.HideHeldKeysBeforeSwitch();");
        int activate = thumbnails.IndexOf("Interop.User32.ActivateWindow(hwnd);", hide, StringComparison.Ordinal);
        int carry = thumbnails.IndexOf("Interop.User32.FixTargetHeldKeys(hwnd);", hide, StringComparison.Ordinal);
        Assert.True(hide < activate && activate < carry, "ActivateEveWindow: hide, switch, carry");
        int login = At(thumbnails, "Interop.User32.ActivateWindow(targetHwnd);");
        Assert.True(login < At(thumbnails, "Interop.User32.FixTargetHeldKeys(targetHwnd);"));

        var body = Body(User32Code, "    public static void FixTargetHeldKeys(IntPtr hwnd)");
        int task = At(body, "Task.Run(async () =>");
        int wait = At(body, "await WaitUntilForeground(hwnd, GetForegroundWindow, () => Task.Delay(10));");
        int delay = At(body, "await Task.Delay(20);");
        Assert.True(task < wait && wait < delay && delay < At(body, "PostMessage("));
        Assert.True(At(body, "isFg = await WaitUntilForeground(hwnd, GetForegroundWindow, () => Task.Delay(10));") < At(body, "SendInputScan("));
    }

    // ── A key released during the waits is not pressed (M1) / a throw cannot leave a pulse down (M2) ──

    [Fact]
    public void AStickyKey_ReleasedBeforeItsDown_IsNotPressed()
    {
        var held = new HashSet<int> { A };            // D was held at switch time, and is released by now
        var pressed = new List<int>();
        User32.PressStickyKeys(new[] { A, D }, held.Contains, vk => pressed.Add(vk));
        Assert.Equal(new[] { A }, pressed);
    }

    [Fact]
    public void AStickyKey_ReleasedWhileAnotherIsBeingPressed_IsNotPressed()
    {
        var held = new HashSet<int> { A, D };
        var pressed = new List<int>();
        User32.PressStickyKeys(new[] { A, D }, held.Contains, vk => { pressed.Add(vk); held.Remove(D); });   // the user lets go of D during A's press
        Assert.Equal(new[] { A }, pressed);
    }

    [Fact]
    public void BothStickyHalves_AskForTheKeyStateBeforeEachDown()
    {
        var body = Body(User32Code, "    public static void FixTargetHeldKeys(IntPtr hwnd)");
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(body, @"PressStickyKeys\(letterKeys, IsKeyDown, vk =>").Count);
        int message = At(body, "PressStickyKeys(letterKeys, IsKeyDown, vk =>");
        int device = body.IndexOf("PressStickyKeys(letterKeys, IsKeyDown, vk =>", message + 1, StringComparison.Ordinal);
        Assert.True(message < At(body, "PostMessage(hwnd, WM_KEYDOWN, (IntPtr)vk, lParamDown);"));
        Assert.True(At(body, "isFg = await WaitUntilForeground(") < device);                 // the device half's check comes after the wait
        Assert.True(device < body.IndexOf("SendInputScan(vk, keyUp: false);", device, StringComparison.Ordinal));
        Assert.DoesNotContain("foreach (var vk in letterKeys)", body);                         // no press loop that skips the check
        Assert.Contains("if (!isDown(vk)) continue;", Body(User32Code, "    public static void PressStickyKeys(IEnumerable<int> keys, Func<int, bool> isDown, Action<int> press)"));
    }

    [Fact]
    public async Task APulseKey_WhoseHoldThrows_StillGetsItsUp()
    {
        var sent = new List<string>();
        var pulses = new (Action Down, Action Up)[]
        {
            (() => sent.Add("F1 down"), () => sent.Add("F1 up")),
            (() => sent.Add("mouse down"), () => sent.Add("mouse up")),
        };
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => User32.HoldPulse(pulses, () => throw new InvalidOperationException("hold failed")));
        Assert.Equal("hold failed", thrown.Message);                                         // the caller still sees it
        Assert.Equal(new[] { "F1 down", "mouse down", "F1 up", "mouse up" }, sent);
    }

    [Fact]
    public async Task APulseKey_WhoseNeighbourDownThrows_StillGetsItsUp()
    {
        var sent = new List<string>();
        var pulses = new (Action Down, Action Up)[]
        {
            (() => sent.Add("F1 down"), () => sent.Add("F1 up")),
            (() => throw new InvalidOperationException("down failed"), () => sent.Add("Enter up")),
            (() => sent.Add("never down"), () => sent.Add("never up")),
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => User32.HoldPulse(pulses, () => Task.CompletedTask));
        Assert.Equal(new[] { "F1 down", "F1 up", "Enter up" }, sent);                        // nothing is sent for a pulse never started
    }

    [Fact]
    public async Task APulse_WithoutAThrow_IsDownThenHoldThenUp()
    {
        var sent = new List<string>();
        await User32.HoldPulse(new (Action Down, Action Up)[] { (() => sent.Add("down"), () => sent.Add("up")) }, () => { sent.Add("hold"); return Task.CompletedTask; });
        Assert.Equal(new[] { "down", "hold", "up" }, sent);
    }

    [Fact]
    public void TheFireAndForgetCarry_LogsAThrow_AndSendsThePulsesThroughHoldPulse()
    {
        var body = Body(User32Code, "    public static void FixTargetHeldKeys(IntPtr hwnd)");
        int hold = At(body, "await HoldPulse(pulses, () => Task.Delay(30));");
        int run = At(body, "Task.Run(async () =>");
        int log = At(body, "[FixTargetHeldKeys] ❌ carry stopped");
        int fault = At(body, "TaskContinuationOptions.OnlyOnFaulted");
        Assert.True(run < hold && hold < log && log < fault);                                  // the log is the faulted continuation's body
        Assert.DoesNotContain("StackTrace", body);
    }

    [Fact]
    public async Task WaitUntilForeground_ReturnsWhenTheTargetComesToTheFront()
    {
        var target = new IntPtr(42);
        int looks = 0, ticks = 0;
        bool inFront = await User32.WaitUntilForeground(target, () => ++looks >= 3 ? target : new IntPtr(7), () => { ticks++; return Task.CompletedTask; });
        Assert.True(inFront);
        Assert.Equal(3, looks);
        Assert.Equal(2, ticks);
    }

    [Fact]
    public async Task WaitUntilForeground_GivesUpAfter15Looks()
    {
        int looks = 0, ticks = 0;
        bool inFront = await User32.WaitUntilForeground(new IntPtr(42), () => { looks++; return new IntPtr(7); }, () => { ticks++; return Task.CompletedTask; });
        Assert.False(inFront);
        Assert.Equal(15, looks);
        Assert.Equal(15, ticks);
    }

    // ── Settings: every option off by default ────────────────────────────────────────────

    [Fact]
    public void EveryCarryOption_IsOffByDefault()
    {
        var s = new EveMultiPreview.Models.AppSettings();
        Assert.False(s.PropagateHeldKeys);
        Assert.False(s.PropagateHeldModifiers);
        Assert.False(s.HideHeldKeysOnSwitch);
        Assert.False(s.ShowBroadcastKeyHud);
        Assert.False(s.EnableDebugLogging_Injection);
    }
}
