using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P82 (1): each repeat of a critical alert flashes the client's border again, with the flash the alert
/// raised. The question of when (<see cref="ThumbnailManager.RepeatFlashes"/>) is pure; the entry
/// (<see cref="ThumbnailManager.FlashAgain(string, string, string, IntPtr)"/>) is run on a manager that is built and
/// never started, with thumbnails off-screen and a clock the test moves. AlertEscalationTests holds the other half: which
/// repeats tell the flash (the tick's seam).</summary>
public class RepeatFlashTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo";
    private static readonly IntPtr ClientA = (IntPtr)1001, ClientB = (IntPtr)1002, Elsewhere = (IntPtr)9999;
    private static readonly DateTime T0 = new(2026, 11, 2, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Rig : IDisposable
    {
        private readonly TestSettings _t = new();
        private readonly List<ThumbnailWindow> _windows = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, ThumbnailWindow> _thumbs;
        public readonly ThumbnailManager Manager;
        public DateTime Now = T0;
        public AppSettings S => _t.Service.Settings;

        public Rig()
        {
            Manager = new ThumbnailManager(new WindowDiscoveryService(), _t.Service) { FlashClock = () => Now };
            _thumbs = (System.Collections.Concurrent.ConcurrentDictionary<IntPtr, ThumbnailWindow>)typeof(ThumbnailManager)
                .GetField("_thumbnails", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(Manager)!;
        }

        public void Add(string who, IntPtr hwnd)
        {
            var thumb = new ThumbnailWindow();
            thumb.Initialize(hwnd, who, 200, 120, -20000, -20000);
            _windows.Add(thumb);
            _thumbs[hwnd] = thumb;
        }

        public AlertFlashInfo? Flash(string who) => Manager.TryGetFlash(who, out var info) ? info : null;

        public void Dispose()
        {
            foreach (var w in _windows) { w.Cleanup(); w.Dispose(); }
            _t.Service.Dispose();
            _t.Dispose();
        }
    }

    [Theory]
    [InlineData(3, 1001, 9999, true)]       // a client behind the one in front, the border on
    [InlineData(3, 1001, 1001, false)]      // the client in front: the player is looking at it
    [InlineData(3, 1001, 0, true)]          // no window in front at all
    [InlineData(3, 0, 0, false)]            // no client: nothing to flash, and zero is not "in front" of zero
    [InlineData(0, 1001, 9999, false)]      // the border flash is switched off (a border width of 0)
    [InlineData(-1, 1001, 9999, false)]
    [InlineData(1, 1001, 9999, true)]
    public void ARepeatFlashesOnlyForAClientBehindTheOneInFront_WithTheBorderFlashOn(int thickness, int client, int foreground, bool flashes) =>
        Assert.Equal(flashes, ThumbnailManager.RepeatFlashes(thickness, (IntPtr)client, (IntPtr)foreground));

    [Fact]
    public void ARepeat_RaisesTheFlashOfTheAlert_WithItsSeverityAndEvent_OnTheManagersClock() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Add(A, ClientA);
        rig.Add(B, ClientB);
        Assert.Null(rig.Flash(A));

        Assert.True(rig.Manager.FlashAgain(A, "critical", "attack", Elsewhere));

        var flash = rig.Flash(A)!;
        Assert.Equal(("critical", "attack", true), (flash.Severity, flash.EventType, flash.ShowFlash));
        Assert.Equal((T0, T0), (flash.StartTime, flash.LastToggleTime));         // the event's duration counts from the repeat
        Assert.Equal(DateTimeKind.Utc, flash.StartTime.Kind);
        Assert.Null(rig.Flash(B));                                              // another client's border is its own
    });

    /// <summary>One active flash per client: a repeat while the flash of the last one is still on renews that flash
    /// (it starts counting its seconds again, and shows) and puts no second one beside it. There is no timer of its
    /// own either: the one flash timer walks the table.</summary>
    [Fact]
    public void ARepeat_RenewsTheFlashThatIsOn_AndNeverStacksAnother() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Add(A, ClientA);
        rig.Manager.SetAlertFlash(A, "critical", "attack");
        var first = rig.Flash(A)!;
        first.ShowFlash = false;                                                 // in the dark phase of its blinking

        rig.Now = T0.AddSeconds(30);
        Assert.True(rig.Manager.FlashAgain(A, "critical", "attack", Elsewhere));
        Assert.True(rig.Manager.FlashAgain(A, "critical", "attack", Elsewhere));

        var now = rig.Flash(A)!;
        Assert.NotSame(first, now);                                              // replaced, not added to
        Assert.Equal((T0.AddSeconds(30), true), (now.StartTime, now.ShowFlash));

        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        Assert.Equal(1, code.Split("_alertFlashChars[").Length - 1);             // the table is written in one place
    });

    [Fact]
    public void NoFlash_WhenTheClientIsInFront_OrTheBorderFlashIsOff_OrThereIsNoClient() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Add(A, ClientA);

        Assert.False(rig.Manager.FlashAgain(A, "critical", "attack", ClientA));    // in front
        Assert.Null(rig.Flash(A));

        rig.S.AlertBorderThickness = 0;                                         // "0 disables the nested band entirely"
        Assert.False(rig.Manager.FlashAgain(A, "critical", "attack", Elsewhere));
        Assert.Null(rig.Flash(A));

        rig.S.AlertBorderThickness = 3;
        Assert.False(rig.Manager.FlashAgain("Fixture Nobody", "critical", "attack", Elsewhere));   // no client
        Assert.False(rig.Manager.FlashAgain("", "critical", "attack", Elsewhere));
        Assert.Null(rig.Flash("Fixture Nobody"));
    });

    /// <summary>A refused repeat leaves a flash that is on exactly as it was: it does not end it either.</summary>
    [Fact]
    public void ARefusedRepeat_LeavesTheFlashThatIsOnAlone() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Add(A, ClientA);
        rig.Manager.SetAlertFlash(A, "critical", "attack");
        var before = rig.Flash(A)!;
        rig.Now = T0.AddSeconds(5);

        Assert.False(rig.Manager.FlashAgain(A, "critical", "attack", ClientA));

        Assert.Same(before, rig.Flash(A));
        Assert.Equal(T0, rig.Flash(A)!.StartTime);
    });

    /// <summary>A repeat of an old critical alert must not overwrite the newer flash of ANOTHER event on the same client
    /// while that flash is still on (a warning's "until you switch" flash, or a timed one inside its seconds). Once the
    /// other flash has run its course the repeat flashes again. Mutants "no check", "check ignores whether it is still on".</summary>
    [Fact]
    public void ARepeat_LeavesTheStillRunningFlashOfAnotherEventAlone() => Sta.Run(() =>
    {
        using var rig = new Rig();
        rig.Add(A, ClientA);
        rig.S.AlertDurations["system_change"] = 0;                               // until the player switches to that client
        rig.Manager.SetAlertFlash(A, "warning", "system_change");
        var warning = rig.Flash(A)!;

        rig.Now = T0.AddSeconds(30);
        Assert.False(rig.Manager.FlashAgain(A, "critical", "attack", Elsewhere));
        Assert.Same(warning, rig.Flash(A));                                      // untouched: same event, same start

        rig.S.AlertDurations["system_change"] = 60;                              // a timed flash inside its seconds is as good
        Assert.False(rig.Manager.FlashAgain(A, "critical", "attack", Elsewhere));
        Assert.Same(warning, rig.Flash(A));

        rig.Now = T0.AddSeconds(61);                                             // the warning has run its course (no timer tick yet)
        Assert.True(rig.Manager.FlashAgain(A, "critical", "attack", Elsewhere));
        var now = rig.Flash(A)!;
        Assert.Equal(("critical", "attack", T0.AddSeconds(61)), (now.Severity, now.EventType, now.StartTime));

        // The repeat's own event is the flash it renews, whatever the seconds.
        rig.S.AlertDurations["attack"] = 0;
        Assert.True(rig.Manager.FlashAgain(A, "critical", "attack", Elsewhere));
    });

    /// <summary>The public entry asks the real foreground window, and a repeat writes no line that names the character
    /// (IDEAS P82 (9b), Review Focus 5): read from the source, since neither can be seen from outside.</summary>
    [Fact]
    public void TheEntry_AsksTheRealForeground_AndWritesNoLine()
    {
        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        Assert.Contains("FlashAgain(characterName, severity, eventType, Interop.User32.GetForegroundWindow());", code);
        foreach (var (member, end) in new[] { ("    public bool FlashAgain(string characterName, string severity, string eventType, IntPtr foreground)\n", "\n    }\n"),
                                              ("    private void StartFlash(string characterName, string severity, string eventType, DateTime now) =>\n", ";\n") })
        {
            int start = code.IndexOf(member, StringComparison.Ordinal);
            Assert.True(start > 0, member.Trim());
            var body = code[start..code.IndexOf(end, start, StringComparison.Ordinal)];
            Assert.DoesNotContain("Debug.", body);
            Assert.DoesNotContain("Log", body);
            Assert.DoesNotContain("$\"", body);
        }
        // The flash starts on the clock the manager is handed, read through the public property: the private field is
        // read in the four places FlashClockTests counts and nowhere else.
        Assert.Contains("        var now = FlashClock();\n", code);
        Assert.Contains("StartFlash(characterName, severity, eventType, now);", code);
    }
}
