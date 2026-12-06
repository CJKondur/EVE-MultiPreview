using System.Collections.Concurrent;
using System.Reflection;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P97: the alert flash and the under-fire border counted their seconds on the local wall clock, which
/// steps back an hour when daylight saving time ends (2026-10-25 in the EU, 2026-11-01 in the US): a flash raised just
/// before the step stood as a steady border for an hour, and an under-fire border stayed lit as long. Both count in UTC
/// now, on a clock the manager is handed, and a moment that lies ahead of now ends them. No test here reads the PC's clock.</summary>
public class FlashClockTests
{
    private const string A = "Fixture Alpha";
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly DateTime Raised = new(2026, 10, 25, 0, 59, 50, DateTimeKind.Utc);   // ten seconds before the EU's clocks go back

    /// <summary>A manager that is built and never started, with a clock the test moves (as ClockSetBackTests' Muting).</summary>
    private sealed class Manager : IDisposable
    {
        private readonly TestSettings _t = new();
        public ThumbnailManager M { get; }
        public DateTime UtcNow { get; set; } = Raised;
        public Manager() => M = new ThumbnailManager(new WindowDiscoveryService(), _t.Service) { FlashClock = () => UtcNow };
        public AppSettings S => _t.Service.Settings;
        private ConcurrentDictionary<string, AlertFlashInfo> Flashes =>
            (ConcurrentDictionary<string, AlertFlashInfo>)typeof(ThumbnailManager).GetField("_alertFlashChars", Hidden)!.GetValue(M)!;
        private ConcurrentDictionary<string, DateTime> UnderFire =>
            (ConcurrentDictionary<string, DateTime>)typeof(ThumbnailManager).GetField("_underFireChars", Hidden)!.GetValue(M)!;
        public bool Flashing => Flashes.ContainsKey(A);
        public AlertFlashInfo Flash => Flashes[A];
        public bool Lit => UnderFire.ContainsKey(A);
        public void FlashTick() => typeof(ThumbnailManager).GetMethod("FlashAlertTick", Hidden)!.Invoke(M, null);
        public void FireTick() => typeof(ThumbnailManager).GetMethod("CheckUnderFireExpiry", Hidden)!.Invoke(M, null);
        public void Pass(double seconds) => UtcNow += TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));
        public void Dispose() { _t.Service.Dispose(); _t.Dispose(); }
    }

    [Fact]
    public void AFlash_LastsItsSeconds_AndBlinksAtItsRate_OnTheManagersClock() => Sta.Run(() =>
    {
        using var m = new Manager();
        m.S.AlertDurations["attack"] = 10;
        m.S.SeverityFlashRates["critical"] = 200;
        m.M.SetAlertFlash(A, "critical", "attack");
        Assert.Equal((Raised, Raised), (m.Flash.StartTime, m.Flash.LastToggleTime));
        Assert.Equal(DateTimeKind.Utc, m.Flash.StartTime.Kind);

        m.Pass(0.1);
        m.FlashTick();
        Assert.True(m.Flash.ShowFlash);                                  // 100 ms of 200: not yet
        m.Pass(0.1);
        m.FlashTick();
        Assert.False(m.Flash.ShowFlash);                                 // 200 ms: blinks
        Assert.Equal(m.UtcNow, m.Flash.LastToggleTime);

        m.Pass(9.7);
        m.FlashTick();
        Assert.True(m.Flashing);                                         // 9.9 s of 10
        m.Pass(0.1);
        m.FlashTick();
        Assert.False(m.Flashing);                                        // over
    });

    [Fact]
    public void TheUnderFireBorder_GoesOutAfterItsSeconds() => Sta.Run(() =>
    {
        using var m = new Manager();
        m.S.EnableUnderFireIndicator = true;
        m.S.UnderFireTimeoutSeconds = 5;
        m.M.SignalUnderFire(A);
        m.Pass(4.9);
        m.FireTick();
        Assert.True(m.Lit);
        m.Pass(0.1);
        m.FireTick();
        Assert.False(m.Lit);
    });

    /// <summary>The story of the finding, on a clock that did step back (a manual change, a time sync): a moment that
    /// lies ahead of now is no reason to keep a flash or a border up. Both end at the next tick.</summary>
    [Fact]
    public void AfterTheClockIsSetBack_TheFlashAndTheBorderEnd() => Sta.Run(() =>
    {
        using var m = new Manager();
        m.S.AlertDurations["attack"] = 600;
        m.S.EnableUnderFireIndicator = true;
        m.S.UnderFireTimeoutSeconds = 600;
        m.M.SetAlertFlash(A, "critical", "attack");
        m.M.SignalUnderFire(A);
        m.Pass(2);
        m.Pass(-3600);
        m.FlashTick();
        m.FireTick();
        Assert.False(m.Flashing);
        Assert.False(m.Lit);
    });

    /// <summary>The manager's own clock is UTC, and the four members ask it and no other clock: read from the source,
    /// because a clock a test hands in can't show that the real one is not the local wall clock.</summary>
    [Fact]
    public void TheFiveReads_AskTheManagersClock_WhichIsUtc() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        var own = manager.FlashClock;
        Assert.Equal(DateTimeKind.Utc, own().Kind);
        manager.FlashClock = null!;                                      // nothing instead of a clock changes nothing
        Assert.Same(own, manager.FlashClock);
        t.Service.Dispose();

        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        Assert.Contains("    private Func<DateTime> _flashClock = () => DateTime.UtcNow;\n", code);
        foreach (var member in new[]
                 {
                     "    public void SetAlertFlash(string characterName, string severity = \"critical\", string eventType = \"attack\")\n",
                     "    private void FlashAlertTick()\n",
                     "    public void SignalUnderFire(string characterName)\n",
                     "    private void CheckUnderFireExpiry()\n",
                 })
        {
            int start = code.IndexOf(member, StringComparison.Ordinal);
            Assert.True(start > 0, member.Trim());
            var body = code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
            Assert.Equal(1, body.Split("_flashClock()").Length - 1);
            Assert.DoesNotContain("DateTime.Now", body);
            Assert.DoesNotContain("DateTime.UtcNow", body);
        }
        Assert.Equal(4, code.Split("_flashClock()").Length - 1);         // asked in those four places, and nowhere else
    });
}
