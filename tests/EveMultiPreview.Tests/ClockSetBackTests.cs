using System.Collections.Concurrent;
using System.Reflection;
using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>FY-I1: the local wall clock, in the two places besides the log reader's quiet time (RF-I1,
/// ReaderQuietTimeTests) where an alert depended on it. The wall clock steps back an hour when daylight saving time
/// ends (2026-10-25 in the EU, 2026-11-01 in the US), and a moment that was noted before the step then lies ahead of
/// "now":
/// <list type="bullet">
/// <item>an event's SOUND WAIT (Alerts › Sounds, the seconds of one event): an event that had played in the last hour
/// stayed without its sound until the clock had caught up, and its repeats waited with it;</item>
/// <item>a TIMED MUTE from a thumbnail's menu lasted an hour longer, and that character got nothing at all.</item>
/// </list>
/// Both are noted and compared in UTC now, which daylight saving time does not move. And where the clock itself is
/// set back, the player is told rather than not: a sound whose last play lies ahead of now plays, and a mute whose
/// end lies further ahead than the mute is long is over. No test here reads the PC's clock.</summary>
public class ClockSetBackTests
{
    private const string A = "Fixture Alpha";
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly DateTime Played = new(2026, 10, 25, 0, 59, 50, DateTimeKind.Utc);   // ten seconds before the EU's clocks go back

    // ── an event's sound wait ────────────────────────────────────────────────

    /// <summary>The ordinary wait is what it was, to the moment: the sound waits from the play on, until the event's
    /// seconds are over.</summary>
    [Theory]
    [InlineData(30)]
    [InlineData(5)]
    [InlineData(1)]
    public void TheSoundWait_IsUnchanged_WhileTheClockRunsOn(int seconds)
    {
        Assert.True(AlertSoundChoice.StillWaits(Played, Played, seconds));                          // at once
        Assert.True(AlertSoundChoice.StillWaits(Played, Played.AddSeconds(seconds - 0.001), seconds));
        Assert.False(AlertSoundChoice.StillWaits(Played, Played.AddSeconds(seconds), seconds));     // over: it plays
        Assert.False(AlertSoundChoice.StillWaits(Played, Played.AddSeconds(seconds + 1), seconds));
        Assert.False(AlertSoundChoice.StillWaits(Played, Played, 0));                               // no wait: every alert plays
    }

    /// <summary>The story of the finding: a sound wait of thirty seconds, a play, the clock set back one hour, and
    /// the same alert six seconds later. It plays (it was silent for an hour and twenty-four seconds). A moment that
    /// lies ahead of now is no reason for silence, however near it is.</summary>
    [Fact]
    public void AfterTheClockIsSetBack_TheSoundPlays_AndAfterItIsSetForwardToo()
    {
        var back = Played.AddHours(-1);
        Assert.False(AlertSoundChoice.StillWaits(Played, back.AddSeconds(6), 30));                  // set back an hour: plays
        Assert.False(AlertSoundChoice.StillWaits(Played, back.AddMinutes(30), 30));                 // and half an hour on
        Assert.False(AlertSoundChoice.StillWaits(Played, Played.AddSeconds(-2), 30));               // a time sync, two seconds back
        Assert.False(AlertSoundChoice.StillWaits(Played, Played.AddTicks(-1), 30));                 // the least step back there is
        Assert.False(AlertSoundChoice.StillWaits(Played, Played.AddHours(1).AddSeconds(6), 30));    // set forward an hour: plays
        // The play that follows is noted on the clock as it now is, and the wait counts from it.
        Assert.True(AlertSoundChoice.StillWaits(back.AddSeconds(6), back.AddSeconds(35.999), 30));
        Assert.False(AlertSoundChoice.StillWaits(back.AddSeconds(6), back.AddSeconds(36), 30));
    }

    /// <summary>App plays through that rule, and both of its moments are UTC: the one it compares with and the one it
    /// notes. Read from the source (App cannot run in a test). The one local time left in the method is
    /// do-not-disturb's, whose quiet hours ARE the wall clock's.</summary>
    [Fact]
    public void App_NotesAndComparesTheSoundWaitInUtc()
    {
        var app = SourceText.Code("App.xaml.cs");
        int start = app.IndexOf("    private SoundResult PlayAlertSound(string character, string alertType, string severity, int repeat, int? volume)\n", StringComparison.Ordinal);
        Assert.True(start > 0, "App has no PlayAlertSound");
        var play = app[start..app.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
        Assert.Contains("        if (soundCooldown > 0 && played)\n        {\n            if (AlertSoundChoice.StillWaits(lastPlay, DateTime.UtcNow, soundCooldown))\n", play);
        Assert.Contains("            var playedAt = DateTime.UtcNow;\n            lock (_soundCooldownLock) _soundCooldowns[cooldownKey] = playedAt;\n", play);
        Assert.Equal(1, play.Split("DateTime.Now").Length - 1);
        Assert.Contains("        if (_doNotDisturb.Silences(s, severity, DateTime.Now))\n", play);
        Assert.Equal(2, play.Split("DateTime.UtcNow").Length - 1);
    }

    // ── a timed mute ─────────────────────────────────────────────────────────

    /// <summary>A manager that is built and never started, with one thumbnail that is never shown (as in
    /// PipMenuTests), and a clock the test moves. The mute is asked for as the thumbnail's menu asks for it.</summary>
    private sealed class Muting : IDisposable
    {
        private readonly TestSettings _t = new();
        private readonly ThumbnailWindow _thumb = new();
        private readonly Delegate _menu;
        public ThumbnailManager Manager { get; }
        public DateTime UtcNow { get; set; } = Played;

        public Muting()
        {
            Manager = new ThumbnailManager(new WindowDiscoveryService(), _t.Service) { MuteClock = () => UtcNow };
            _thumb.Initialize(IntPtr.Zero, A, 200, 120, -10000, -10000);
            var pips = (ConcurrentDictionary<string, ThumbnailWindow>)typeof(ThumbnailManager).GetField("_secondaryThumbnails", Hidden)!.GetValue(Manager)!;
            pips[A] = _thumb;
            typeof(ThumbnailManager).GetMethod("WireMenu", Hidden)!.Invoke(Manager, new object[] { _thumb });
            _menu = (Delegate)typeof(ThumbnailWindow).GetField("AlertMuteRequested", Hidden)!.GetValue(_thumb)!;
        }

        /// <summary>Mute alerts › For so many minutes (0: Unmute; int.MaxValue: Until I unmute).</summary>
        public void Mute(int minutes) => _menu.DynamicInvoke(_thumb, minutes);
        public bool Muted => Manager.IsCharacterAlertMuted(A);
        public DateTime? ShownUntil => _thumb.AlertMutedUntil;
        /// <summary>The end the thumbnail's menu is handed when it opens (IDEAS P98 (4)).</summary>
        public DateTime? MenuUntil => _thumb.MutedUntilForMenu();
        public ThumbnailWindow Window => _thumb;
        public void Pass(double minutes) => UtcNow += TimeSpan.FromTicks((long)Math.Round(minutes * TimeSpan.TicksPerMinute));

        public void Dispose() { _thumb.Cleanup(); _thumb.Dispose(); _t.Service.Dispose(); _t.Dispose(); }
    }

    /// <summary>The ordinary mute is what it was: for its minutes, to the moment, and "until I unmute" for as long as
    /// that takes. The end the thumbnail's menu is handed is the same moment, in UTC.</summary>
    [Fact]
    public void ATimedMute_LastsItsMinutes_AndAnUntimedOneUntilItIsEnded() => Sta.Run(() =>
    {
        using var m = new Muting();
        Assert.False(m.Muted);
        m.Mute(10);
        Assert.True(m.Muted);
        Assert.Equal(Played.AddMinutes(10), m.ShownUntil);
        Assert.Equal(DateTimeKind.Utc, m.ShownUntil!.Value.Kind);
        m.Pass(9.9999);
        Assert.True(m.Muted);                                            // a moment before the ten minutes are over
        m.Pass(0.0001);
        Assert.False(m.Muted);                                           // over
        m.Pass(-5);
        Assert.False(m.Muted);                                           // and what is over stays over

        m.Mute(int.MaxValue);                                            // until I unmute
        Assert.True(m.Muted);
        Assert.Equal(DateTime.MaxValue, m.ShownUntil);
        m.Pass(600000);
        Assert.True(m.Muted);                                            // a year on
        m.Pass(-1200000);
        Assert.True(m.Muted);                                            // and with the clock a year back
        m.Mute(0);
        Assert.False(m.Muted);
        Assert.Null(m.ShownUntil);
    });

    /// <summary>The story of the finding: a mute for ten minutes, and two minutes later the clock is set back one
    /// hour. The mute lasted sixty-eight more minutes, in which that character raised no flash, no badge, no toast,
    /// no sound, nothing. A clock that stepped back must not make a mute longer: an end that lies further ahead than
    /// the mute is long cannot be the mute's own, and the mute is over.</summary>
    [Fact]
    public void AfterTheClockIsSetBack_AMuteLastsNoLongerThanItsOwnMinutes() => Sta.Run(() =>
    {
        using var m = new Muting();
        m.Mute(10);
        m.Pass(2);
        m.Pass(-60);                                                     // set back an hour: the end lies 68 minutes ahead
        Assert.False(m.Muted);                                           // over: alerts come again
        m.Pass(30);
        Assert.False(m.Muted);

        // A small step back (a time sync) leaves an end that could be the mute's own: it stays, and for no longer
        // than its minutes from now.
        m.Mute(10);
        m.Pass(2);
        m.Pass(-1);                                                      // the end lies nine minutes ahead
        Assert.True(m.Muted);
        m.Pass(8.9999);
        Assert.True(m.Muted);
        m.Pass(0.0001);
        Assert.False(m.Muted);

        // Set back by exactly as long as it has run: the end lies exactly its ten minutes ahead, as when it was made.
        m.Mute(10);
        m.Pass(3);
        m.Pass(-3);
        Assert.True(m.Muted);
        m.Pass(-0.0001);                                                 // a moment more
        Assert.False(m.Muted);
    });

    /// <summary>The clock set forward (daylight saving time begins, as a clock set forward shows it): the mute is
    /// over, as it always was.</summary>
    [Fact]
    public void AfterTheClockIsSetForward_AMuteIsOver() => Sta.Run(() =>
    {
        using var m = new Muting();
        m.Mute(10);
        m.Pass(2);
        m.Pass(60);
        Assert.False(m.Muted);
    });

    // ── IDEAS P98 (4): the menu says "muted" by the manager's rule ───────────

    /// <summary>The finding: after the clock is set back, the window's own copy of the end still lies ahead of the menu's
    /// "now", so the menu said "Alerts muted (n min left)" for a mute that is over (no alert was lost: the manager's rule
    /// is what holds alerts). The menu is handed the end only while the manager's rule counts the mute, and it asks the
    /// rule itself: nothing asks IsCharacterAlertMuted first here.</summary>
    [Fact]
    public void AfterTheClockIsSetBack_TheMenuIsNotHandedAMuteThatIsOver() => Sta.Run(() =>
    {
        using var m = new Muting();
        Assert.Null(m.MenuUntil);                                        // never muted
        m.Mute(10);
        m.Pass(2);
        Assert.Equal(Played.AddMinutes(10), m.MenuUntil);                // running on: the menu is handed the end, as it was
        m.Pass(-60);                                                     // set back an hour: the end lies 68 minutes ahead
        Assert.NotNull(m.ShownUntil);                                    // the window's own copy is stale ...
        Assert.Null(m.MenuUntil);                                        // ... and the menu is not handed it
        m.Pass(30);
        Assert.Null(m.MenuUntil);                                        // and what is over stays over

        m.Mute(10);
        m.Pass(10);
        Assert.Null(m.MenuUntil);                                        // over in the ordinary way too

        m.Mute(int.MaxValue);                                            // until I unmute
        Assert.Equal(DateTime.MaxValue, m.MenuUntil);
        m.Pass(-1200000);
        Assert.Equal(DateTime.MaxValue, m.MenuUntil);                    // however the clock moves
        m.Mute(0);
        Assert.Null(m.MenuUntil);
    });

    /// <summary>The window asks the rule by its own character's name, and a window that was never wired to a manager
    /// keeps handing the menu what it holds (the menu's own check against its "now" still applies there).</summary>
    [Fact]
    public void TheMenuAsksTheRuleByTheWindowsCharacter_AndAnUnwiredWindowHandsWhatItHolds() => Sta.Run(() =>
    {
        using var m = new Muting();
        Assert.NotNull(m.Window.MuteCheck);                              // the manager wired it (WireMenu)
        typeof(ThumbnailManager).GetMethod("UnwireMenu", Hidden)!.Invoke(m.Manager, new object[] { m.Window });
        Assert.Null(m.Window.MuteCheck);                                 // and takes it back with the menu

        var asked = new List<string>();
        var end = Played.AddMinutes(5);
        m.Window.AlertMutedUntil = end;
        Assert.Equal(end, m.Window.MutedUntilForMenu());                 // unwired: what it holds
        m.Window.MuteCheck = name => { asked.Add(name); return false; };
        Assert.Null(m.Window.MutedUntilForMenu());
        Assert.Equal(new[] { A }, asked);
        m.Window.MuteCheck = name => { asked.Add(name); return true; };
        Assert.Equal(end, m.Window.MutedUntilForMenu());
        m.Window.AlertMutedUntil = null;
        asked.Clear();
        Assert.Null(m.Window.MutedUntilForMenu());                       // not muted: the rule is not even asked
        Assert.Empty(asked);
    });

    /// <summary>Both kinds of thumbnail reach WireMenu (the main one in its creation, the second one in its own), and
    /// WireMenu hands the rule over as the manager's IsCharacterAlertMuted; UnwireMenu takes it back. Read: no test
    /// creates a real client thumbnail.</summary>
    [Fact]
    public void TheManager_HandsTheMenuItsMuteRule_ToMainAndSecondThumbnails()
    {
        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        int wire = code.IndexOf("    private void WireMenu(ThumbnailWindow thumb)\n", StringComparison.Ordinal);
        int unwire = code.IndexOf("    private void UnwireMenu(ThumbnailWindow thumb)\n", StringComparison.Ordinal);
        Assert.True(wire > 0 && unwire > wire, "WireMenu and UnwireMenu are there");
        Assert.Contains("        thumb.MuteCheck = IsCharacterAlertMuted;", code[wire..unwire]);
        Assert.Contains("        thumb.MuteCheck = null;", code[unwire..code.IndexOf("\n    }\n", unwire, StringComparison.Ordinal)]);
        Assert.Equal(1, code.Split("        WireMenu(thumbWindow);\n").Length - 1);   // the main thumbnail
        Assert.Equal(1, code.Split("            WireMenu(pip);\n").Length - 1);       // the second thumbnail
    }

    /// <summary>The manager's own clock, when no test hands one in, is UTC (only its kind is looked at), and the two
    /// places of the mute ask no other clock: read from the source, because a clock a test hands in can't show that
    /// the real one is not the local wall clock. The thumbnail's menu, which is handed the end to say how many
    /// minutes are left, counts from UTC as well.</summary>
    [Fact]
    public void TheManagersOwnClockForTheMute_IsUtc_AndTheMenuCountsTheMinutesLeftFromUtc() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        var own = manager.MuteClock;
        Assert.Equal(DateTimeKind.Utc, own().Kind);
        manager.MuteClock = null!;                                       // nothing instead of a clock changes nothing
        Assert.Same(own, manager.MuteClock);
        t.Service.Dispose();

        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        Assert.Contains("    private Func<DateTime> _muteClock = () => DateTime.UtcNow;\n", code);
        // IDEAS P129: the mute's body is the public SetCharacterAlertMute now (the menu's handler hands the thumbnail's name to
        // it, and so does the --mute command); the pin follows the body.
        foreach (var member in new[] { "    public bool IsCharacterAlertMuted(string characterName)\n", "    public void SetCharacterAlertMute(string charName, int minutes)\n" })
        {
            int start = code.IndexOf(member, StringComparison.Ordinal);
            Assert.True(start > 0, member.Trim());
            var body = code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
            Assert.Equal(1, body.Split("_muteClock()").Length - 1);
            Assert.DoesNotContain("DateTime.Now", body);
            Assert.DoesNotContain("DateTime.UtcNow", body);
        }
        Assert.Equal(2, code.Split("_muteClock()").Length - 1);          // asked in those two places, and nowhere else
        var handler = code.IndexOf("    private void OnAlertMuteRequested(ThumbnailWindow thumb, int minutes)\n", StringComparison.Ordinal);
        Assert.True(handler > 0, "the menu's handler is still there");
        Assert.Contains("SetCharacterAlertMute(charName, minutes);", code[handler..code.IndexOf("\n    }\n", handler, StringComparison.Ordinal)]);

        var window = SourceText.Code("Views", "ThumbnailWindow.cs");
        // IDEAS P98 (4): the menu is handed the end through the manager's rule (MutedUntilForMenu); same UTC "now".
        Assert.Contains("SystemLookup?.Invoke(CharacterName), MutedUntilForMenu(), AudioVolume, DateTime.UtcNow)\n", window);
        Assert.DoesNotContain("AlertMutedUntil, AudioVolume, DateTime.Now)", window);
        Assert.DoesNotContain("MutedUntilForMenu(), AudioVolume, DateTime.Now)", window);
        Assert.DoesNotContain("SystemLookup?.Invoke(CharacterName), AlertMutedUntil,", window);
    });
}
