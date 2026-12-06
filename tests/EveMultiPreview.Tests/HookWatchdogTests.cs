using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using EveMultiPreview.Interop;
using EveMultiPreview.Services;
using Look = EveMultiPreview.Services.HookWatchdog.MouseLook;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #41: the watchdog that puts back a hook Windows silently removed. Its rules are pure and tested here
/// with made-up looks; no test installs a real hook (a HotkeyService that was never Initialize()d installs none).</summary>
public class HookWatchdogTests
{
    private const int T0 = 1_000_000;

    /// <summary>A look at T0 + seconds: the cursor at x, input at the given second, the hook last called at the given second.</summary>
    private static Look At(double seconds, int x, double? input, double called, int generation = 1, bool installed = true, bool inFront = true) =>
        new(T0 + (int)(seconds * 1000), installed, generation, T0 + (int)(called * 1000),
            input is double i ? T0 + (int)(i * 1000) : null, (x, 0), inFront, false, true);

    [Fact]
    public void AHookThatMissesTheMouse_TwiceInARow_IsPutBack()
    {
        var w = new HookWatchdog();
        Assert.False(w.MouseLooksDead(At(0, x: 10, input: 0, called: -1)));
        Assert.False(w.MouseLooksDead(At(2, x: 50, input: 1.9, called: -1)));     // moved, input, no call: once is not enough
        Assert.True(w.MouseLooksDead(At(4, x: 90, input: 3.9, called: -1)));      // twice: dead
        Assert.False(w.MouseLooksDead(At(6, x: 120, input: 5.9, called: -1)));    // the count starts over
    }

    [Fact]
    public void MouseWatchdog_IgnoresTypingIdleAndALiveHook()
    {
        var w = new HookWatchdog();
        w.MouseLooksDead(At(0, x: 10, input: 0, called: -1));
        for (int i = 1; i <= 5; i++)
            Assert.False(w.MouseLooksDead(At(2 * i, x: 10, input: 2 * i - 0.1, called: -1)));   // typing in chat: the cursor never moved
        for (int i = 6; i <= 10; i++)
            Assert.False(w.MouseLooksDead(At(2 * i, x: 10, input: 10, called: -1)));             // idle: no input at all
        for (int i = 11; i <= 15; i++)
            Assert.False(w.MouseLooksDead(At(2 * i, x: 10 * i, input: 2 * i - 0.1, called: 2 * i - 0.1)));   // moving, and called
    }

    [Fact]
    public void MouseWatchdog_IgnoresAMoveWithoutInput_AndTheLockScreen()
    {
        var w = new HookWatchdog();
        w.MouseLooksDead(At(0, x: 10, input: 0, called: -1));
        for (int i = 1; i <= 4; i++)
            Assert.False(w.MouseLooksDead(At(2 * i, x: 10 + i, input: 0, called: -1)));        // a program moved the cursor: no input
        for (int i = 5; i <= 8; i++)
            Assert.False(w.MouseLooksDead(At(2 * i, x: 10 + i, input: 2 * i - 0.1, called: -1, inFront: false)));   // lock screen, UAC, an elevated window
        Assert.False(w.MouseLooksDead(new Look(T0 + 18_000, true, 1, T0, T0 + 17_900, null, true, false, true)));             // cursor unknown
    }

    [Fact]
    public void MouseWatchdog_StartsOverOnEveryInstallOrRemove()
    {
        var w = new HookWatchdog();
        w.MouseLooksDead(At(0, x: 10, input: 0, called: -1));
        Assert.False(w.MouseLooksDead(At(2, x: 50, input: 1.9, called: -1)));                       // one suspicious look…
        Assert.False(w.MouseLooksDead(At(4, x: 90, input: 3.9, called: -1, generation: 2)));        // …then resume reinstalled it
        Assert.False(w.MouseLooksDead(At(6, x: 130, input: 5.9, called: -1, generation: 2)));       // one look on the new hook
        Assert.False(w.MouseLooksDead(At(8, x: 170, input: 7.9, called: -1, generation: 2, installed: false)));   // paused: none
        Assert.False(w.MouseLooksDead(At(10, x: 210, input: 9.9, called: -1, generation: 3)));
        Assert.False(w.MouseLooksDead(At(12, x: 250, input: 11.9, called: -1, generation: 3)));     // one look after the new start
        Assert.True(w.MouseLooksDead(At(14, x: 290, input: 13.9, called: -1, generation: 3)));
    }

    /// <summary>A sleep (or a stalled UI thread) between two looks proves nothing about the time in between: the count
    /// starts over, so the wake-up key and a cursor that moved meanwhile can't add up to a reinstall.</summary>
    [Fact]
    public void MouseWatchdog_StartsOverAfterASleep()
    {
        var w = new HookWatchdog();
        w.MouseLooksDead(At(0, x: 10, input: 0, called: -1));
        Assert.False(w.MouseLooksDead(At(2, x: 50, input: 1.9, called: -1)));                       // one suspicious look…
        Assert.False(w.MouseLooksDead(At(3600, x: 90, input: 3599.9, called: -1)));                 // …an hour asleep: not counted
        Assert.False(w.MouseLooksDead(At(3602, x: 130, input: 3601.9, called: -1)));                // one look after waking
        Assert.True(w.MouseLooksDead(At(3604, x: 170, input: 3603.9, called: -1)));                 // a second one: dead, for real
    }

    [Fact]
    public void KeyWatchdog_OnlyJudgesAQuietHook()
    {
        Assert.True(HookWatchdog.KeyHookMissedPress(now: T0 + 10_000, lastCallback: T0 + 5_000, installedAt: T0));
        Assert.False(HookWatchdog.KeyHookMissedPress(now: T0 + 10_000, lastCallback: T0 + 9_990, installedAt: T0));   // called just now: alive (an injected key)
        Assert.False(HookWatchdog.KeyHookMissedPress(now: T0 + 1_000, lastCallback: T0, installedAt: T0));             // just installed
    }

    [Fact]
    public void Reinstalls_AreLimited()
    {
        var w = new HookWatchdog();
        Assert.False(w.LimitReached);
        Assert.True(w.MayReinstall(T0));
        Assert.False(w.MayReinstall(T0 + 30_000));                     // once a minute
        Assert.False(w.LimitReached);                                   // a refusal for being too soon is not the limit
        Assert.True(w.MayReinstall(T0 + 61_000));
        for (int i = 2; i < HookWatchdog.MaxReinstallsPerSession; i++) Assert.True(w.MayReinstall(T0 + 61_000 * i));
        Assert.False(w.MayReinstall(T0 + 61_000 * 100));              // 20 a session
        Assert.Equal(HookWatchdog.MaxReinstallsPerSession, w.Reinstalls);
        Assert.True(w.LimitReached);
    }

    [Fact]
    public void TheClock_WrapsWithoutAFalseAlarm()
    {
        Assert.True(HookWatchdog.After(int.MinValue + 5, int.MaxValue - 5));     // 11 ms later, across the wrap
        Assert.False(HookWatchdog.After(int.MaxValue - 5, int.MinValue + 5));
        // One really suspicious look, then a look across the wrap where the hook WAS called. A plain "a > b" would call
        // that stamp old (a second suspicious look, so dead); the wrap-safe comparison sees the call.
        var w = new HookWatchdog();
        int m = int.MaxValue - 3000;
        Look L(int offset, int x, int input, int called) => new(unchecked(m + offset), true, 1, called, input, (x, 0), true, false, true);
        w.MouseLooksDead(L(0, 0, m, m - 5000));
        Assert.False(w.MouseLooksDead(L(2000, 50, m + 1900, m - 5000)));                              // suspicious, once
        Assert.False(w.MouseLooksDead(L(4000, 90, m + 2500, unchecked(m + 3500))));                  // across the wrap, called: alive
    }

    /// <summary>The same two suspicious looks, one on each side of the wrap, still add up.</summary>
    [Fact]
    public void TheClock_WrapsWithoutAMissedDeadHook()
    {
        var w = new HookWatchdog();
        int a = int.MaxValue - 1000;
        Look L(int offset, int x) => new(unchecked(a + offset), true, 1, a - 1000, unchecked(a + offset - 100), (x, 0), true, false, true);
        w.MouseLooksDead(L(0, 0));
        Assert.False(w.MouseLooksDead(L(2000, 50)));
        Assert.True(w.MouseLooksDead(L(4000, 90)));                               // the third look is past the wrap
    }

    /// <summary>A stamp in the very millisecond of the last look counts as a call, not as silence.</summary>
    [Fact]
    public void MouseWatchdog_ATieIsACall()
    {
        var w = new HookWatchdog();
        w.MouseLooksDead(At(0, x: 10, input: 0, called: -1));
        Assert.False(w.MouseLooksDead(At(2, x: 50, input: 1.9, called: 0)));     // stamped exactly at the last look
        Assert.False(w.MouseLooksDead(At(4, x: 90, input: 3.9, called: 2)));
    }

    /// <summary>A bound button that is down must not be stranded by a new hook swallowing its release: no verdict, and the
    /// next look with the button up acts.</summary>
    [Fact]
    public void MouseWatchdog_WaitsWhileABoundButtonIsDown()
    {
        var w = new HookWatchdog();
        w.MouseLooksDead(At(0, x: 10, input: 0, called: -1));
        Assert.False(w.MouseLooksDead(At(2, x: 50, input: 1.9, called: -1)));
        Assert.False(w.MouseLooksDead(At(4, x: 90, input: 3.9, called: -1) with { BoundButtonDown = true }));
        Assert.False(w.MouseLooksDead(At(6, x: 130, input: 5.9, called: -1) with { BoundButtonDown = true }));
        Assert.True(w.MouseLooksDead(At(8, x: 170, input: 7.9, called: -1)));
    }

    /// <summary>An elevated window under the cursor (on another monitor) gets input the hooks never see.</summary>
    [Fact]
    public void MouseWatchdog_IgnoresAnUnseeableWindowUnderTheCursor()
    {
        var w = new HookWatchdog();
        w.MouseLooksDead(At(0, x: 10, input: 0, called: -1));
        for (int i = 1; i <= 6; i++)
            Assert.False(w.MouseLooksDead(At(2 * i, x: 10 + 40 * i, input: 2 * i - 0.1, called: -1) with { CursorWindowVisible = false }));
        Assert.False(w.MouseLooksDead(At(14, x: 400, input: 13.9, called: -1)));   // the first look that can count: only one
        Assert.True(w.MouseLooksDead(At(16, x: 440, input: 15.9, called: -1)));
    }

    /// <summary>The mouse hook is only put back when it is the same one the look saw, and no hotkey capture or shutdown
    /// began in between. Each condition alone stops it.</summary>
    [Fact]
    public void MouseMayReinstall_EachGuardAloneStopsIt()
    {
        Assert.True(HookWatchdog.MouseMayReinstall(false, false, true, 3, 3));
        Assert.False(HookWatchdog.MouseMayReinstall(true, false, true, 3, 3));    // disposed
        Assert.False(HookWatchdog.MouseMayReinstall(false, true, true, 3, 3));    // capturing
        Assert.False(HookWatchdog.MouseMayReinstall(false, false, false, 3, 3));  // removed since the look
        Assert.False(HookWatchdog.MouseMayReinstall(false, false, true, 4, 3));   // removed and installed again since the look
    }

    private static HookWatchdog.KeyLook KeyAt(int ms, int stamp = T0, int generation = 1) =>
        new(T0 + ms, stamp, T0 - 100_000, generation, Installed: true, Suspended: false, Capturing: false, Disposed: false,
            SlotIsHidden: true, HeldKeyHidden: false, HooksSeeForeground: true, NoForeground: false);

    [Fact]
    public void KeyWatchdog_NeedsTwoStrikes_AtLeastTwoSecondsApart()
    {
        var w = new HookWatchdog();
        Assert.False(w.KeyHookLooksDead(KeyAt(5_000)));                   // the first strike
        Assert.False(w.KeyHookLooksDead(KeyAt(6_000)));                   // too soon after it: not a second one
        Assert.True(w.KeyHookLooksDead(KeyAt(7_500)));                    // 2.5 s after the first, same stamp: dead
        Assert.False(w.KeyHookLooksDead(KeyAt(8_000)));                   // the count starts over
    }

    [Fact]
    public void KeyWatchdog_AStampChangeOrAReinstallResetsTheStrike()
    {
        var w = new HookWatchdog();
        w.KeyHookLooksDead(KeyAt(5_000));
        Assert.False(w.KeyHookLooksDead(KeyAt(8_000, stamp: T0 + 1)));    // the hook was called in between: a new first strike
        Assert.True(w.KeyHookLooksDead(KeyAt(11_000, stamp: T0 + 1)));
        w = new HookWatchdog();
        w.KeyHookLooksDead(KeyAt(5_000));
        Assert.False(w.KeyHookLooksDead(KeyAt(8_000, generation: 2)));    // installed or removed in between
    }

    /// <summary>The judgement uses when the OS posted the hotkey, not when the UI thread got to it: a press stamped by a
    /// live hook 300 ms before its message is not silence, however late it is handled.</summary>
    [Fact]
    public void KeyWatchdog_JudgesAtMessageTime()
    {
        Assert.False(HookWatchdog.KeyHookMissedPress(now: T0 + 5_000, lastCallback: T0 + 4_700, installedAt: T0 - 100_000));   // message time
        Assert.True(HookWatchdog.KeyHookMissedPress(now: T0 + 8_000, lastCallback: T0 + 4_700, installedAt: T0 - 100_000));    // late dispatch: the false alarm
        var w = new HookWatchdog();
        Assert.False(w.KeyHookLooksDead(KeyAt(5_000, stamp: T0 + 4_700)));
        Assert.False(w.KeyHookLooksDead(KeyAt(5_400, stamp: T0 + 5_300)));   // a second press, stamped just before: still alive
        Assert.False(w.KeyHookLooksDead(KeyAt(8_000, stamp: T0 + 5_300)));   // one quiet look is only a first strike
    }

    /// <summary>Each condition alone, on the second strike, withholds the verdict: the hook is removed on purpose
    /// (suspended, capturing, disposed, not installed), the key isn't one it hides, a hidden key is still down, or the
    /// window in front is one the hooks can't see.</summary>
    [Theory]
    [InlineData("Suspended")]
    [InlineData("Capturing")]
    [InlineData("Disposed")]
    [InlineData("NotInstalled")]
    [InlineData("NotHidden")]
    [InlineData("HeldKeyHidden")]
    [InlineData("ForegroundUnseen")]
    [InlineData("NoForeground")]
    public void KeyWatchdog_EachGuardAloneWithholdsTheVerdict(string guard)
    {
        var baseline = new HookWatchdog();
        baseline.KeyHookLooksDead(KeyAt(5_000));
        Assert.True(baseline.KeyHookLooksDead(KeyAt(8_000)));              // without the guard it acts

        var w = new HookWatchdog();
        w.KeyHookLooksDead(KeyAt(5_000));
        var second = KeyAt(8_000);
        second = guard switch
        {
            "Suspended" => second with { Suspended = true },
            "Capturing" => second with { Capturing = true },
            "Disposed" => second with { Disposed = true },
            "NotInstalled" => second with { Installed = false },
            "NotHidden" => second with { SlotIsHidden = false },
            "HeldKeyHidden" => second with { HeldKeyHidden = true },
            "NoForeground" => second with { HooksSeeForeground = true, NoForeground = true },   // only the missing window withholds
            _ => second with { HooksSeeForeground = false },
        };
        Assert.False(w.KeyHookLooksDead(second));
    }

    /// <summary>The app's own vk0xE8 activation hotkey is unmarked and not a hidden slot: with a dead hook it must not wipe
    /// a strike a real hotkey gave. A stamp change still does.</summary>
    [Fact]
    public void KeyWatchdog_ANotHiddenHotkeyLeavesAStrikeAlone()
    {
        var w = new HookWatchdog();
        w.KeyHookLooksDead(KeyAt(5_000));                                            // strike 1
        Assert.False(w.KeyHookLooksDead(KeyAt(6_000) with { SlotIsHidden = false })); // the activation bridge: no evidence
        Assert.True(w.KeyHookLooksDead(KeyAt(7_500)));                               // strike 2 still stands

        w = new HookWatchdog();
        w.KeyHookLooksDead(KeyAt(5_000));
        Assert.False(w.KeyHookLooksDead(KeyAt(6_000, stamp: T0 + 1) with { SlotIsHidden = false }));   // alive (it stamped)
        Assert.False(w.KeyHookLooksDead(KeyAt(8_000, stamp: T0 + 1)));               // only a first strike again
    }

    /// <summary>An elevated window in front clears the strike: two races with only a mouse return between them can't add up.</summary>
    [Fact]
    public void KeyWatchdog_AnUnseeableForegroundClearsTheStrike()
    {
        var w = new HookWatchdog();
        w.KeyHookLooksDead(KeyAt(5_000));
        Assert.False(w.KeyHookLooksDead(KeyAt(6_000) with { HooksSeeForeground = false }));
        Assert.False(w.KeyHookLooksDead(KeyAt(8_000)));                              // starts over: a first strike
        Assert.True(w.KeyHookLooksDead(KeyAt(10_500)));
    }

    /// <summary>For a moment during a switch Windows has no foreground window at all. That is no elevated window: it
    /// proves nothing, so the verdict is withheld and a strike from before stays, where a window the hooks can't see
    /// (the test above) clears it.</summary>
    [Fact]
    public void KeyWatchdog_NoForegroundWindow_WithholdsTheVerdictButKeepsTheStrike()
    {
        var none = KeyAt(8_000) with { HooksSeeForeground = false, NoForeground = true };
        var w = new HookWatchdog();
        w.KeyHookLooksDead(KeyAt(5_000));                                            // strike 1
        Assert.False(w.KeyHookLooksDead(none));                                      // would have been strike 2: withheld…
        Assert.True(w.KeyHookLooksDead(KeyAt(8_500)));                               // …and strike 1 still stands: dead

        w = new HookWatchdog();
        Assert.False(w.KeyHookLooksDead(none with { MessageTime = T0 + 5_000 }));    // it is no strike itself either
        Assert.False(w.KeyHookLooksDead(KeyAt(8_000)));                              // so this is only the first
        Assert.True(w.KeyHookLooksDead(KeyAt(10_500)));
    }

    /// <summary>The service tells the two apart: zero from GetForegroundWindow is "no window", anything else is asked
    /// whether the hooks can see it.</summary>
    [Fact]
    public void TheKeyLook_IsToldWhenThereIsNoForegroundWindow()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "HotkeyService.cs")).Replace("\r\n", "\n");
        int start = code.IndexOf("private void CheckKeyHook(int id, int messageTime)", StringComparison.Ordinal);
        var body = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        Assert.Contains("var foreground = User32.GetForegroundWindow();", body);
        Assert.Contains("ForegroundHooksSeeInput(foreground), foreground == IntPtr.Zero);", body);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(body, "GetForegroundWindow"));   // one read: both answers are about the same window
    }

    [Theory]
    [InlineData("MBUTTON", 0x04)]
    [InlineData("XBUTTON1", 0x05)]
    [InlineData("XBUTTON2", 0x06)]
    [InlineData("LBUTTON", 0)]
    [InlineData("", 0)]
    public void BoundButtons_MapToTheirVirtualKeys(string button, int vk) =>
        Assert.Equal(vk, HotkeyService.MouseButtonVirtualKey(button));

    /// <summary>The mouse look gets every input (a forgotten one can't be silently permissive: the record has no defaults),
    /// reads the time first and the hook's stamp last, and the keyboard look gets the real installed state.</summary>
    [Fact]
    public void TheLooks_AreFedTheirRealInputs_InTheRightOrder()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "HotkeyService.cs")).Replace("\r\n", "\n");
        string Body(string signature)
        {
            int start = code.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start > 0, signature);
            return code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        }
        int Idx(string text, string needle) { int i = text.IndexOf(needle, StringComparison.Ordinal); Assert.True(i >= 0, needle); return i; }
        var mouse = Body("private void CheckMouseHook()");
        Assert.Contains("bool buttonDown = BoundMouseButtonDown();", mouse);
        Assert.Contains("bool seeUnderCursor = gotCursor && CursorWindowHooksSeeInput(cursor);", mouse);
        Assert.Contains("seeForeground, buttonDown, seeUnderCursor);", mouse);
        Assert.True(Idx(mouse, "int now = Environment.TickCount;") < Idx(mouse, "User32.GetCursorPos")
            && Idx(mouse, "User32.GetCursorPos") < Idx(mouse, "User32.LastInputTick()")
            && Idx(mouse, "User32.LastInputTick()") < Idx(mouse, "int stamp = _mouseHookTick;"));
        var key = Body("private void CheckKeyHook(int id, int messageTime)");
        Assert.Contains("_keyHookGeneration, _keyHookThread != null,", key);
        Assert.DoesNotContain(typeof(HookWatchdog.MouseLook).GetConstructors(),
            c => c.GetParameters().Any(p => p.HasDefaultValue));
    }

    /// <summary>ReinstallKeyHook puts back the same keys to hide and the held-key setting, whatever the remove and install
    /// do in between (here stubs that act like RemoveKeyHook: no hook is installed).</summary>
    [Fact]
    public void ReinstallKeyHook_RestoresTheKeysToHideAndTheHeldKeySetting()
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        using var service = new HotkeyService();
        var mapField = typeof(HotkeyService).GetField("_keyHookMap", flags)!;
        var map = Activator.CreateInstance(mapField.FieldType)!;
        mapField.SetValue(service, map);
        bool heldBefore = User32.HeldKeyHidingReady;
        try
        {
            User32.HeldKeyHidingReady = true;
            int calls = 0;
            Action remove = () => { mapField.SetValue(service, null); User32.HeldKeyHidingReady = false; calls++; };
            Action ensure = () => calls += 10;
            typeof(HotkeyService).GetMethod("ReinstallKeyHook", flags, new[] { typeof(Action), typeof(Action) })!
                .Invoke(service, new object[] { remove, ensure });
            Assert.Equal(11, calls);
            Assert.Same(map, mapField.GetValue(service));
            Assert.True(User32.HeldKeyHidingReady);
        }
        finally { User32.HeldKeyHidingReady = heldBefore; }
    }

    /// <summary>Pinned by structure (installing needs a real hook): the generation bumps sit in the install and remove
    /// paths, and the checks go through the pure rules before they spend a reinstall.</summary>
    [Fact]
    public void TheGenerationBumps_AndTheRuleCalls_AreWhereTheyMustBe()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "HotkeyService.cs")).Replace("\r\n", "\n");
        string Body(string signature)
        {
            int start = code.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start > 0, signature);
            return code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        }
        int Idx(string text, string needle) { int i = text.IndexOf(needle, StringComparison.Ordinal); Assert.True(i >= 0, needle); return i; }
        var ensureMouse = Body("private void EnsureMouseHook()");
        Assert.True(Idx(ensureMouse, "_mouseHookGeneration++") < Idx(ensureMouse, "new System.Threading.Thread"));
        Assert.Contains("_mouseHookGeneration++", Body("private void RemoveMouseHook()"));
        Assert.Contains("_keyHookGeneration++", Body("private void EnsureKeyHook()"));
        Assert.Contains("_keyHookGeneration++", Body("private void RemoveKeyHook()"));
        var mouse = Body("private void CheckMouseHook()");
        Assert.True(Idx(mouse, "MouseLooksDead(look)") < Idx(mouse, "MouseMayReinstall(")
            && Idx(mouse, "MouseMayReinstall(") < Idx(mouse, ".MayReinstall(")
            && Idx(mouse, ".MayReinstall(") < Idx(mouse, "ReinstallMouseBindings();"));
        var key = Body("private void CheckKeyHook(int id, int messageTime)");
        Assert.True(Idx(key, "KeyHookLooksDead(look)") < Idx(key, ".MayReinstall(")
            && Idx(key, ".MayReinstall(") < Idx(key, "ReinstallKeyHook();"));
        Assert.Contains("CheckKeyHook(id, User32.GetMessageTime())", code);
    }

    /// <summary>Removing a (fake, never started) installed hook bumps its generation, without touching Windows.</summary>
    [Fact]
    public void Removing_AnInstalledHook_BumpsItsGeneration()
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        using var service = new HotkeyService();
        int Get(string f) => (int)typeof(HotkeyService).GetField(f, flags)!.GetValue(service)!;
        var idle = new Thread(() => { });   // never started; the thread ids stay 0, so nothing is posted
        typeof(HotkeyService).GetField("_mouseHookThread", flags)!.SetValue(service, idle);
        typeof(HotkeyService).GetField("_keyHookThread", flags)!.SetValue(service, idle);
        int mouse = Get("_mouseHookGeneration"), key = Get("_keyHookGeneration");
        typeof(HotkeyService).GetMethod("RemoveMouseHook", flags)!.Invoke(service, null);
        typeof(HotkeyService).GetMethod("RemoveKeyHook", flags)!.Invoke(service, null);
        Assert.Equal(mouse + 1, Get("_mouseHookGeneration"));
        Assert.Equal(key + 1, Get("_keyHookGeneration"));
    }

    /// <summary>The hook callbacks gain one timestamp each and nothing else; the checks run off the hook threads.</summary>
    [Fact]
    public void TheHookCallbacks_OnlyGainAStamp()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "HotkeyService.cs"));
        string Body(string signature)
        {
            int start = code.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start > 0, signature);
            return code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        }
        var mouse = Body("private IntPtr MouseHookCallback(HashSet<string> swallowedDown, int nCode, IntPtr wParam, IntPtr lParam)");
        var key = Body("private IntPtr KeyHookCallback(");
        Assert.Contains("{\r\n        _mouseHookTick = Environment.TickCount;", mouse.Replace("\r\n", "\n").Replace("\n", "\r\n"));
        Assert.Contains("{\r\n        _keyHookTick = Environment.TickCount;", key.Replace("\r\n", "\n").Replace("\n", "\r\n"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(mouse, "TickCount"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(key, "TickCount"));
        Assert.DoesNotContain("Watchdog", mouse);
        Assert.DoesNotContain("Watchdog", key);
        Assert.DoesNotContain("ErrorLog", mouse);
        Assert.DoesNotContain("ErrorLog", key);
    }

    /// <summary>P42: the mouse hook ran on every button press and built its cycling log text (a Count over the bindings,
    /// two interpolations) even with that log off, because LogCycling checks the flag only after its argument exists.
    /// Every hook-thread call is now behind one flag read at the top. (The calls inside the BeginInvoke lambda run on
    /// the UI thread and are not counted.)</summary>
    [Fact]
    public void TheMouseHook_BuildsItsCyclingLogText_OnlyWhenThatLogIsOn()
    {
        var code = SourceText.Code("Services", "HotkeyService.cs");
        int start = code.IndexOf("private IntPtr MouseHookCallback(HashSet<string> swallowedDown, int nCode, IntPtr wParam, IntPtr lParam)", StringComparison.Ordinal);
        Assert.True(start > 0);
        var body = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        var hookThread = body[..body.IndexOf("BeginInvoke(() =>", StringComparison.Ordinal)];

        Assert.Matches(@"bool logCycling = (EveMultiPreview\.Services\.)?DiagnosticsService\.GlobalSettings\?\.EnableDebugLogging_Cycling == true;", hookThread);
        int calls = 0;
        for (int at = hookThread.IndexOf("DiagnosticsService.LogCycling(", StringComparison.Ordinal); at >= 0;
             at = hookThread.IndexOf("DiagnosticsService.LogCycling(", at + 1, StringComparison.Ordinal))
        {
            calls++;
            Assert.Matches(@"if \(logCycling\)\s*\{?\s*$", hookThread[..at].Replace("EveMultiPreview.Services.", ""));
        }
        Assert.True(calls >= 2, "both hook-thread LogCycling calls are expected");
    }

    /// <summary>A service that was never Initialize()d (every test) has no watchdog timer and no hook thread, and a look
    /// reads nothing and installs nothing.</summary>
    [Fact]
    public void WithoutInitialize_ThereIsNoTimerAndNothingToPutBack()
    {
        using var service = new HotkeyService();
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        object? Field(string name) => typeof(HotkeyService).GetField(name, flags)!.GetValue(service);
        Assert.Null(Field("_watchdogTimer"));
        typeof(HotkeyService).GetMethod("CheckMouseHook", flags)!.Invoke(service, null);         // never throws, installs nothing
        typeof(HotkeyService).GetMethod("CheckKeyHook", flags)!.Invoke(service, new object[] { 1, Environment.TickCount });
        Assert.Null(Field("_mouseHookThread"));
        Assert.Null(Field("_keyHookThread"));
    }

    /// <summary>A key still being hidden after a switch must not be stranded by a keyboard hook reinstall: the hook check
    /// reads the flag, and reads it before it counts a reinstall against the session's allowance.</summary>
    [Fact]
    public void KeyWatchdog_WaitsWhileAKeyIsHiddenAfterASwitch()
    {
        var held = (ConcurrentDictionary<uint, byte>)typeof(User32)
            .GetField("_hiddenHeldKeys", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        Assert.False(User32.HasHiddenHeldKeys);
        held[0xFE] = 0;
        try { Assert.True(User32.HasHiddenHeldKeys); }
        finally { held.TryRemove(0xFE, out _); }
        Assert.False(User32.HasHiddenHeldKeys);

        var code = File.ReadAllText(RepoPaths.File("Services", "HotkeyService.cs"));
        int start = code.IndexOf("private void CheckKeyHook(int id, int messageTime)", StringComparison.Ordinal);
        var body = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        Assert.True(body.IndexOf("HasHiddenHeldKeys", StringComparison.Ordinal) is var h and > 0
            && h < body.IndexOf("MayReinstall", StringComparison.Ordinal));
        Assert.True(body.IndexOf("ForegroundHooksSeeInput", StringComparison.Ordinal) is var f and > 0
            && f < body.IndexOf("MayReinstall", StringComparison.Ordinal));
    }

    /// <summary>No window in front (the lock screen, a UAC prompt) is never "a window whose input the hooks see".</summary>
    [Fact]
    public void NoWindowInFront_MeansTheHooksAreExpectedToBeSilent()
    {
        Assert.False(User32.HooksSeeInputFor(IntPtr.Zero));
    }
}
