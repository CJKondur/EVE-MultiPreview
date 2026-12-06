using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using static EveMultiPreview.Tests.Waits;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #33, the second half: alerts as Windows notifications through a notifier behind a seam, a click
/// that switches or snoozes, and the registry key that follows the switch. No notification is shown and no registry
/// is touched: both are recorders here. No test waits for a time: the way's two limits (how long a call into
/// Windows may take, how long a clean-up waits for the pump) are in the test's hands, and a Windows that is slow is
/// one that waits for the test's signal.</summary>
public class NotificationsWayTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two";
    private static readonly DateTime Noon = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>A time that is never over by itself.</summary>
    private static Task Never() => new TaskCompletionSource().Task;

    /// <summary>An answer a test waits for, with the bound every wait of these tests has (Waits).</summary>
    private static async Task<bool> Answer(Task<bool> asked)
    {
        await Within(asked);
        return await asked;
    }

    /// <summary>The Windows of a test: it records what it is asked, in one list with the registry's, and a test
    /// raises its clicks. A line stands in the list when Windows has DONE the thing, so a call that is held (a slow
    /// Windows) is not there until the test lets it come back.</summary>
    private sealed class Windows : IToastNotifier
    {
        public readonly List<string> Log;
        public readonly List<NotificationContent> Contents = new();
        public volatile bool Throws;
        public volatile bool IsBlocked;
        /// <summary>The first call that starts like this ("show n2") does not come back until the test sets Release.</summary>
        public volatile string? HeldAt;
        public readonly TaskCompletionSource Entered = Signal();    // the held call is inside Windows
        public readonly ManualResetEventSlim Release = new();
        public volatile bool GaveUpWaiting;                          // the test never let the held call come back
        /// <summary>A Windows that answers nothing: every call is held until the test sets Release.</summary>
        public volatile bool NeverAnswers;
        /// <summary>Calls that are inside Windows and have not come back (a thread each).</summary>
        public int Inside;
        /// <summary>Let go once for each call that a Windows that never answers has taken.</summary>
        public readonly SemaphoreSlim Took = new(0);
        public Windows(List<string> log) => Log = log;
        public event Action<string>? Clicked;
        public event Action<string>? Dismissed;
        public event Action<int>? Failed;

        private void Ask(string what)
        {
            if (NeverAnswers)
            {
                Interlocked.Increment(ref Inside);
                Took.Release();
                if (!Release.Wait(Bound)) GaveUpWaiting = true;
                Interlocked.Decrement(ref Inside);
            }
            if (HeldAt is { } held && what.StartsWith(held, StringComparison.Ordinal))
            {
                HeldAt = null;
                Entered.TrySetResult();
                if (!Release.Wait(Bound)) GaveUpWaiting = true;
            }
            lock (Log) Log.Add(what);
            // As Windows refuses: an error with a code, and a text that can hold anything (here a character's name).
            if (Throws) throw new COMException("Windows said no to Fixture Alpha", unchecked((int)0x803E0105));
        }

        public void Show(NotificationContent content)
        {
            lock (Contents) Contents.Add(content);
            Ask((content.Banner ? "show " : "update ") + content.Tag);
        }

        public void Remove(string tag) => Ask("remove " + tag);
        public void Clear() => Ask("clear");

        public bool Blocked()
        {
            Ask("blocked?");
            return IsBlocked;
        }

        public void Click(string arguments) => Clicked?.Invoke(arguments);
        public void Dismiss(string tag) => Dismissed?.Invoke(tag);
        public void Fail(int code) => Failed?.Invoke(code);
    }

    /// <summary>The registry of a test: a set of keys, recording into the same list.</summary>
    private sealed class Reg : IUserRegistry
    {
        public readonly List<string> Log;
        public readonly HashSet<string> Keys = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
        public bool Refuses;        // a policy, a hive that can't be written: everything is refused
        public Reg(List<string> log) => Log = log;

        private void Ask()
        {
            if (Refuses) throw new UnauthorizedAccessException("the registry said no");
        }

        public bool Exists(string key) { Ask(); lock (Log) Log.Add("registry: exists?"); return Keys.Contains(key); }
        public string? Read(string key, string name) { Ask(); return _values.TryGetValue(key + "|" + name, out var v) ? v : null; }
        public void Write(string key, string name, string value) { Ask(); lock (Log) Log.Add("registry: write " + name); Keys.Add(key); _values[key + "|" + name] = value; }
        public void Delete(string key)
        {
            Ask();
            lock (Log) Log.Add("registry: delete");
            Keys.Remove(key);
            // FX-m9: the key's values go with it, as in the real registry: a key written again needs them again.
            foreach (var value in _values.Keys.Where(v => v.StartsWith(key + "|", StringComparison.OrdinalIgnoreCase)).ToList()) _values.Remove(value);
        }
        public void DeleteValue(string key, string name) => throw new NotSupportedException("the notification code never deletes a single value (IDEAS P16)");
    }

    private sealed class Rig
    {
        public readonly List<string> Log = new();
        public readonly Windows Windows;
        public readonly Reg Registry;
        public readonly NotificationRegistration Registration;
        public readonly NotificationsWay Way;
        public readonly AppSettings Settings = new() { WindowsNotifications = true, WindowsNotificationsFrom = 2 };
        public readonly List<string> Did = new();
        public readonly List<Exception> Failed = new();
        public Exception? SwitchThrows;
        public volatile bool ReporterThrows;
        public int Posted;
        /// <summary>When a time the way waits is over: (which time) to a task. By default no time is ever over by
        /// itself, so no test depends on how fast this PC is.</summary>
        public Func<TimeSpan, Task> Limit = _ => Never();
        /// <summary>A clean-up has begun to wait for the pump.</summary>
        public readonly TaskCompletionSource WaitsForThePump = Signal();

        public Rig()
        {
            Windows = new Windows(Log);
            Registry = new Reg(Log);
            Registration = new NotificationRegistration(Registry, () => null, Report);
            Way = new NotificationsWay(Windows,
                e => new NotificationTexts(e.Character, e.EventKey, null, "switch", "snooze"),
                who =>
                {
                    if (SwitchThrows != null) throw SwitchThrows;
                    Did.Add("switch to " + who);
                },
                (who, evt, length) => Did.Add($"snooze {evt} for {who} for {length.TotalMinutes} minutes"),
                action => { Posted++; action(); }, Report, Wait);
        }

        private void Report(Exception ex)
        {
            lock (Failed) Failed.Add(ex);
            if (ReporterThrows) throw new InvalidOperationException("the reporter fails too");
        }

        /// <summary>The way's waiting: it ends when the test says the time is over, or when the way stops waiting.</summary>
        private Task Wait(TimeSpan time, CancellationToken stop)
        {
            if (time == NotificationsWay.IdleLimit) WaitsForThePump.TrySetResult();
            return Task.WhenAny(Limit(time), Task.Delay(Timeout.Infinite, stop));
        }

        public AlertNotice Notice(string who, string evt, double seconds = 0, bool inFront = false, string severity = "critical") =>
            new(Noon.AddSeconds(seconds), who, evt, severity, inFront);

        public List<string> Shown() { lock (Log) return Log.Where(l => !l.StartsWith("registry")).ToList(); }

        /// <summary>The pump has nothing more to do. Bounded (Waits): a pump that lost its idle signal makes its test
        /// go red here instead of hanging the whole run; a passing test waits only for the signal.</summary>
        public Task Idle() => Within(Way.Pump.Idle);
    }

    [Fact]
    public async Task AnAlert_IsShownByWindows_OffTheCallersThread_AndANewerOneUpdatesIt()
    {
        var rig = new Rig();
        Assert.True(rig.Way.IsOn(rig.Settings));
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        rig.Way.Raised(rig.Notice(A, "attack", seconds: 5), rig.Settings);
        await rig.Idle();
        Assert.Equal(new[] { "show n1", "update n1" }, rig.Shown());
        Assert.True(rig.Way.Used);
        Assert.Empty(rig.Failed);
    }

    /// <summary>Review Focus 1: with the switch off the way is not asked at all (AlertWays), and asked anyway it
    /// shows nothing. An alert on the client in front shows nothing either, nor one below the severity the player
    /// chose.</summary>
    [Fact]
    public async Task SwitchedOff_OrOnTheClientInFront_WindowsIsNeverAsked()
    {
        var rig = new Rig();
        rig.Settings.WindowsNotifications = false;
        Assert.False(rig.Way.IsOn(rig.Settings));
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        rig.Settings.WindowsNotifications = true;
        rig.Way.Raised(rig.Notice(A, "attack", inFront: true), rig.Settings);
        rig.Settings.WindowsNotificationsFrom = 0;         // critical alerts only
        rig.Way.Raised(rig.Notice(A, "fleet_invite", severity: "info"), rig.Settings);
        rig.Way.Raised(rig.Notice(A, "mine_cargo_full", severity: "warning"), rig.Settings);
        await rig.Idle();
        Assert.Empty(rig.Log);
        Assert.False(rig.Way.Used);
        rig.Settings.WindowsNotificationsFrom = 1;         // critical and warning
        rig.Way.Raised(rig.Notice(A, "fleet_invite", severity: "info"), rig.Settings);
        rig.Way.Raised(rig.Notice(A, "mine_cargo_full", severity: "warning"), rig.Settings);
        await rig.Idle();
        Assert.Equal(new[] { "show n1" }, rig.Log);
    }

    [Fact]
    public async Task AClickOnTheNotification_OrItsFirstButton_SwitchesToThatClient_OnTheWindowsThread()
    {
        var rig = new Rig();
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        rig.Way.Raised(rig.Notice(B, "decloak"), rig.Settings);
        await rig.Idle();
        rig.Windows.Click("go:n2");
        Assert.Equal(new[] { "switch to " + B }, rig.Did);
        Assert.Equal(1, rig.Posted);                       // handed to the window's thread, not done on Windows' own
        rig.Windows.Click("go:n2");                        // a second click on the same one: nothing more
        Assert.Single(rig.Did);
        Assert.Equal(1, rig.Way.Ledger.Entries);
    }

    [Fact]
    public async Task TheSecondButton_SnoozesThatEventForThatCharacter_ForAQuarterOfAnHour()
    {
        var rig = new Rig();
        rig.Way.Raised(rig.Notice(A, "custom:ab12cd34"), rig.Settings);
        await rig.Idle();
        rig.Windows.Click("nap:n1");
        Assert.Equal(new[] { "snooze custom:ab12cd34 for " + A + " for 15 minutes" }, rig.Did);
        Assert.Equal(TimeSpan.FromMinutes(15), AlertNotifications.SnoozeFor);
    }

    /// <summary>What comes back from Windows is not trusted: words that are not MultiPreview's, a tag of another
    /// session, or a click after MultiPreview began to close do nothing at all.</summary>
    [Theory]
    [InlineData("go:n99")]
    [InlineData("go:Fixture Alpha")]
    [InlineData("launch:n1")]
    [InlineData("")]
    public async Task AClickThatIsNotThisSessions_DoesNothing(string arguments)
    {
        var rig = new Rig();
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        rig.Windows.Click(arguments);
        Assert.Empty(rig.Did);
        Assert.Equal(0, rig.Posted);
        Assert.Equal(1, rig.Way.Ledger.Entries);

        rig.Way.Stop();
        rig.Windows.Click("go:n1");
        Assert.Empty(rig.Did);
    }

    [Fact]
    public async Task WhenAClientIsLookedAt_OrThePlayerClosesANotification_ItIsGone()
    {
        var rig = new Rig();
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        rig.Way.Raised(rig.Notice(B, "attack"), rig.Settings);
        await rig.Idle();

        rig.Way.Looked(A);
        await rig.Idle();
        Assert.Equal(new[] { "show n1", "show n2", "remove n1" }, rig.Shown());

        rig.Windows.Dismiss("n2");                         // closed by hand: gone, and nothing is asked of Windows
        Assert.Equal(0, rig.Way.Ledger.Entries);
        Assert.Equal(3, rig.Shown().Count);
        rig.Way.Raised(rig.Notice(B, "attack", seconds: 3), rig.Settings);
        await rig.Idle();
        // T4-I2: another notification, but not the banner the player has just closed (that comes again half a minute
        // after it was shown, as for a notification that was not closed).
        Assert.Equal("update n3", rig.Shown().Last());
        rig.Way.Raised(rig.Notice(B, "attack", seconds: 31), rig.Settings);
        await rig.Idle();
        Assert.Equal("show n3", rig.Shown().Last());
    }

    /// <summary>AlertAttention says when a character's unseen alerts were taken off: that is "looked at".</summary>
    [Fact]
    public void AlertAttention_SaysWhenACharacterWasLookedAt_AndOnlyWhenThereWasSomething()
    {
        var attention = new AlertAttention(() => Noon);
        var looked = new List<string>();
        attention.Looked += looked.Add;
        attention.Seen(A);                                 // nothing unseen: nothing said
        attention.Raised(A, "attack", "critical", clientInFront: false);
        attention.Raised(B, "attack", "critical", clientInFront: false);
        attention.Seen(A);
        attention.Seen(A);
        attention.Gone(B);
        Assert.Equal(new[] { A, B }, looked);
    }

    // ── a notification Windows is being asked for this moment (T5-I1, T5-m4) ──

    /// <summary>T5-m4: the player clicks the banner on the screen while a newer picture of the same notification is
    /// on its way to Windows. The click has taken the entry away; the picture that arrives behind it would be a
    /// notification no click and no look could reach, so the way takes it away again.</summary>
    [Fact]
    public async Task AClickWhileANewerPictureIsOnItsWayToWindows_LeavesNoNotificationBehind()
    {
        var rig = new Rig();
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        rig.Windows.HeldAt = "update n1";
        try
        {
            rig.Way.Raised(rig.Notice(A, "attack", seconds: 1), rig.Settings);
            await Within(rig.Windows.Entered.Task);        // Windows has the newer picture and has not answered
            rig.Windows.Click("go:n1");
            Assert.Equal(new[] { "switch to " + A }, rig.Did);
        }
        finally { rig.Windows.Release.Set(); }
        await rig.Idle();
        Assert.Equal(new[] { "show n1", "update n1", "remove n1" }, rig.Shown());
        Assert.Equal(0, rig.Way.Ledger.Entries);
        Assert.False(rig.Windows.GaveUpWaiting);
    }

    /// <summary>T5-I1 (the plan's own test went red once in about 350 runs: the race is taken out of it here, by
    /// holding the Show). The feature is switched off while Windows is being asked to show a notification. That
    /// notification must not land behind the clean-up, where it would stay for twelve hours with buttons that do
    /// nothing: what waits is dropped, the pump is let finish, and only then MultiPreview's notifications are taken
    /// away, while Windows still knows whose they are; then the key is removed. Nothing waits for the pump
    /// afterwards.</summary>
    [Fact]
    public async Task SwitchedOff_TheNotificationsGoFirst_ThenTheKey()
    {
        var rig = new Rig();
        rig.Way.Follow(true, rig.Registration, starting: true);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        rig.Log.Clear();

        rig.Windows.HeldAt = "show n2";
        Task off;
        try
        {
            rig.Way.Raised(rig.Notice(B, "attack"), rig.Settings);
            await Within(rig.Windows.Entered.Task);        // Windows has B's notification and has not answered
            rig.Settings.WindowsNotifications = false;
            off = Task.Run(() => rig.Way.Follow(false, rig.Registration));
            // Until the settings change either waits for the pump or has come back without waiting.
            await Within(Task.WhenAny(off, rig.WaitsForThePump.Task));
        }
        finally { rig.Windows.Release.Set(); }             // now Windows answers
        await Within(off);
        await rig.Idle();
        // B's notification arrived, was taken away as one the ledger no longer holds, and then everything went.
        Assert.Equal(new[] { "show n2", "remove n2", "clear", "registry: exists?", "registry: delete" }, rig.Log);
        Assert.Empty(rig.Registry.Keys);
        Assert.Equal(0, rig.Way.Ledger.Entries);
        Assert.False(rig.Way.Used);

        rig.Log.Clear();
        rig.Way.Follow(false, rig.Registration);           // already off: nothing more, and Windows is not asked again
        Assert.Empty(rig.Log);
    }

    /// <summary>T5-I1 at exit (and when Windows ends the session): the notification Windows is being asked for lands
    /// before the clean-up, not after MultiPreview has gone.</summary>
    [Fact]
    public async Task AtExit_ANotificationWindowsIsBeingAskedFor_LandsBeforeTheCleanUp_NotBehindIt()
    {
        var rig = new Rig();
        rig.Windows.HeldAt = "show n1";
        Task stop;
        try
        {
            rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
            await Within(rig.Windows.Entered.Task);
            stop = Task.Run(rig.Way.Stop);
            await Within(Task.WhenAny(stop, rig.WaitsForThePump.Task));
        }
        finally { rig.Windows.Release.Set(); }
        await Within(stop);
        await rig.Idle();
        Assert.Equal(new[] { "show n1", "remove n1", "clear" }, rig.Log);
        Assert.False(rig.Way.Used);
    }

    /// <summary>The wait for the pump has a limit (two seconds): a Windows that never answers the Show does not hold
    /// the settings change, and so the window, for ever. When the time is over the clean-up goes on.</summary>
    [Fact]
    public async Task TheCleanUp_WaitsForThePumpNoLongerThanItsLimit()
    {
        var rig = new Rig();
        rig.Way.Follow(true, rig.Registration, starting: true);
        await rig.Idle();
        rig.Log.Clear();
        var over = Signal();
        rig.Limit = time => time == NotificationsWay.IdleLimit ? over.Task : Never();
        rig.Windows.HeldAt = "show n1";
        try
        {
            rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
            await Within(rig.Windows.Entered.Task);
            rig.Settings.WindowsNotifications = false;
            var off = Task.Run(() => rig.Way.Follow(false, rig.Registration));
            await Within(rig.WaitsForThePump.Task);
            Assert.False(off.IsCompleted);                 // it waits: the Show has not come back
            over.SetResult();                              // the two seconds are over
            await Within(off);
            Assert.Equal(new[] { "clear", "registry: exists?", "registry: delete" }, rig.Log);
        }
        finally { rig.Windows.Release.Set(); }
        await rig.Idle();
        Assert.False(rig.Windows.GaveUpWaiting);
        Assert.Equal(TimeSpan.FromSeconds(2), NotificationsWay.IdleLimit);
    }

    /// <summary>T5-I1, second half: every call into Windows has a limit (five seconds). A Windows that does not
    /// answer a Show costs that one call: it is given up, reported once with a text that holds no name, and the
    /// next alert is still shown. What the call does later is seen by nobody.</summary>
    [Fact]
    public async Task AWindowsThatDoesNotAnswer_IsGivenUpAfterTheLimit_ReportedOnce_AndTheNextAlertIsStillShown()
    {
        var rig = new Rig();
        var over = Signal();
        int calls = 0;
        rig.Limit = time => time == NotificationsWay.CallLimit && Interlocked.Increment(ref calls) == 1 ? over.Task : Never();
        rig.Windows.HeldAt = "show n1";
        try
        {
            rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
            await Within(rig.Windows.Entered.Task);        // Windows has the call and does not answer
            rig.Way.Raised(rig.Notice(B, "attack"), rig.Settings);
            over.SetResult();                              // the five seconds are over
            await rig.Idle();
            Assert.Equal(new[] { "show n2" }, rig.Shown());
            var reported = Assert.Single(rig.Failed);
            Assert.IsType<TimeoutException>(reported);
            Assert.DoesNotContain("Fixture", reported.ToString());
            Assert.True(rig.Way.Used);                     // the call that was given up may still show it: exit takes it away
        }
        finally { rig.Windows.Release.Set(); }
        Assert.False(rig.Windows.GaveUpWaiting);
        Assert.Equal(TimeSpan.FromSeconds(5), NotificationsWay.CallLimit);
    }

    /// <summary>The same limit holds for the call the clean-up makes from the window's thread: a Windows that does
    /// not answer "take everything away" holds the settings change five seconds, not for ever.</summary>
    [Fact]
    public async Task ACleanUpThatWindowsDoesNotAnswer_ComesBackAfterTheLimit()
    {
        var rig = new Rig();
        rig.Way.Follow(true, rig.Registration, starting: true);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        rig.Log.Clear();
        var over = Signal();
        rig.Limit = time => time == NotificationsWay.CallLimit ? over.Task : Never();
        rig.Windows.HeldAt = "clear";
        try
        {
            rig.Settings.WindowsNotifications = false;
            var off = Task.Run(() => rig.Way.Follow(false, rig.Registration));
            await Within(rig.Windows.Entered.Task);        // Windows has the clean-up and does not answer
            Assert.False(off.IsCompleted);
            over.SetResult();
            await Within(off);
            Assert.IsType<TimeoutException>(Assert.Single(rig.Failed));
            Assert.Equal(new[] { "registry: exists?", "registry: delete" }, rig.Log);
        }
        finally { rig.Windows.Release.Set(); }
        Assert.False(rig.Windows.GaveUpWaiting);
    }

    /// <summary>RC-m2: a Windows that never answers. Every call that is given up may leave a thread that Windows
    /// holds, and every one was reported. Now it is said once in a session, and after three calls in a row without an
    /// answer Windows is asked nothing more: no alert, not the card's question, not a clean-up (which would hold the
    /// window's thread five seconds for nothing). When the switch is followed again with the feature on (a settings
    /// change, and the card's button and question follow it first), Windows is asked again.</summary>
    [Fact]
    public async Task AWindowsThatNeverAnswers_IsReportedOnce_AndAskedNothingMoreAfterThreeCallsInARow_UntilTheSwitchIsFollowedAgain()
    {
        var rig = new Rig();
        int limits = 0;
        rig.Windows.NeverAnswers = true;
        // The five seconds of a call are over when Windows has taken the call (and does not answer it).
        rig.Limit = time =>
        {
            if (time != NotificationsWay.CallLimit) return Never();
            Interlocked.Increment(ref limits);
            return rig.Windows.Took.WaitAsync();
        };
        try
        {
            rig.Way.Follow(true, rig.Registration, starting: true);     // the first call: what an earlier session left
            await rig.Idle();
            for (int i = 1; i <= 8; i++)
            {
                rig.Way.Raised(rig.Notice("Fixture " + i, "attack"), rig.Settings);
                await rig.Idle();
            }
            Assert.Equal(3, NotificationsWay.MostGivenUp);
            Assert.Equal((3, 3), (Volatile.Read(ref rig.Windows.Inside), limits));      // nine things to ask, and three calls are out
            var told = Assert.IsType<TimeoutException>(Assert.Single(rig.Failed));      // said once
            Assert.DoesNotContain("Fixture", told.ToString());

            Assert.False(await Answer(rig.Way.BlockedAsync()));         // the card's question: not asked, and "not known to block"
            rig.Log.Clear();
            rig.Settings.WindowsNotifications = false;
            rig.Way.Follow(false, rig.Registration);                    // the clean-up asks nothing either, and the key still goes
            Assert.Equal(new[] { "registry: exists?", "registry: delete" }, rig.Log);
            Assert.Equal((3, 3), (Volatile.Read(ref rig.Windows.Inside), limits));

            rig.Settings.WindowsNotifications = true;                   // switched on again: Windows is asked again
            rig.Way.Follow(true, rig.Registration);
            await rig.Idle();
            rig.Way.Raised(rig.Notice(A, "attack", seconds: 60), rig.Settings);
            await rig.Idle();
            Assert.Equal((5, 5), (Volatile.Read(ref rig.Windows.Inside), limits));
            Assert.Single(rig.Failed);                                  // still said once: it is one session
        }
        finally { rig.Windows.Release.Set(); }
        Assert.False(rig.Windows.GaveUpWaiting);

        // "In a row": a Windows that answers now and then is asked on. Two calls without an answer, one with, twice over.
        var slow = new Rig();
        slow.Limit = time => time == NotificationsWay.CallLimit && slow.Windows.NeverAnswers ? slow.Windows.Took.WaitAsync() : Never();
        try
        {
            for (int i = 1; i <= 6; i++)
            {
                slow.Windows.NeverAnswers = i % 3 != 0;
                slow.Way.Raised(slow.Notice("Fixture " + i, "attack"), slow.Settings);
                await slow.Idle();
            }
            Assert.Equal(4, Volatile.Read(ref slow.Windows.Inside));
            Assert.Equal(new[] { "show n3", "show n6" }, slow.Shown());
        }
        finally { slow.Windows.Release.Set(); }
    }

    // ── the switch, the registry key and what is in the Notification Center ──

    /// <summary>Review Focus 4: a player who never switches the feature on. The registry is asked once whether an
    /// old key is there; nothing is written; Windows' notifications are never touched, not at the start, not at a
    /// settings change, not at exit.</summary>
    [Fact]
    public async Task NeverSwitchedOn_NothingIsWritten_AndWindowsIsNeverAsked()
    {
        var rig = new Rig();
        rig.Settings.WindowsNotifications = false;
        rig.Way.Follow(false, rig.Registration, starting: true);
        rig.Way.Follow(false, rig.Registration);
        rig.Way.Follow(false, rig.Registration);
        rig.Way.Stop();
        await rig.Idle();
        Assert.Equal(new[] { "registry: exists?" }, rig.Log);
        Assert.Empty(rig.Registry.Keys);
        Assert.False(rig.Way.Used);
    }

    [Fact]
    public async Task SwitchedOn_TheKeyIsWritten_AndWhatAnEarlierSessionLeftIsTakenAwayOnce()
    {
        var rig = new Rig();
        rig.Way.Follow(true, rig.Registration, starting: true);
        await rig.Idle();
        Assert.Equal(new[] { "registry: write DisplayName", "clear" }, rig.Log);
        Assert.Contains(NotificationRegistration.Key, rig.Registry.Keys);

        rig.Way.Follow(true, rig.Registration);            // every later settings change: nothing more
        rig.Way.Follow(true, rig.Registration);
        await rig.Idle();
        Assert.Equal(2, rig.Log.Count);

        // Off at the start and switched on later in the session: the key was not known to be there, so what an
        // earlier session left is taken away then.
        var later = new Rig();
        later.Way.Follow(false, later.Registration, starting: true);
        later.Way.Follow(true, later.Registration);
        await later.Idle();
        Assert.Equal(new[] { "registry: exists?", "registry: write DisplayName", "clear" }, later.Log);
    }

    /// <summary>Switched off with nothing shown in this session: the key is there, so an earlier session may have
    /// left something, and it is taken away all the same. And the other way round: something was shown although
    /// this session knows of no key (its settings could not be read at the start): taken away too.</summary>
    [Fact]
    public async Task SwitchedOff_WhatMayBeInWindowsIsTakenAway_WhetherThisSessionShowedItOrOnlyHasTheKey()
    {
        var keyOnly = new Rig();
        keyOnly.Way.Follow(true, keyOnly.Registration, starting: true);
        await keyOnly.Idle();
        keyOnly.Log.Clear();
        keyOnly.Settings.WindowsNotifications = false;
        keyOnly.Way.Follow(false, keyOnly.Registration);
        Assert.Equal(new[] { "clear", "registry: exists?", "registry: delete" }, keyOnly.Log);

        var shownOnly = new Rig();
        shownOnly.Way.Raised(shownOnly.Notice(A, "attack"), shownOnly.Settings);
        await shownOnly.Idle();
        shownOnly.Settings.WindowsNotifications = false;
        shownOnly.Way.Follow(false, shownOnly.Registration);
        Assert.Equal(new[] { "show n1", "clear", "registry: exists?" }, shownOnly.Log);
    }

    /// <summary>Switched on and off again while Windows is busy with a Show: the "take away what an earlier session
    /// left" that was waiting behind the Show is dropped with everything else. It must not be asked of Windows
    /// behind the key's removal.</summary>
    [Fact]
    public async Task SwitchedOnAndOffAgainWhileWindowsIsBusy_NothingIsAskedBehindTheKeysRemoval()
    {
        var rig = new Rig();
        rig.Windows.HeldAt = "show n1";
        Task off;
        try
        {
            rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
            await Within(rig.Windows.Entered.Task);
            rig.Way.Follow(true, rig.Registration);        // the key is written; the first taking away waits behind the Show
            rig.Settings.WindowsNotifications = false;
            off = Task.Run(() => rig.Way.Follow(false, rig.Registration));
            await Within(Task.WhenAny(off, rig.WaitsForThePump.Task));
        }
        finally { rig.Windows.Release.Set(); }
        await Within(off);
        await rig.Idle();
        Assert.Equal(new[] { "registry: write DisplayName", "show n1", "remove n1", "clear", "registry: exists?", "registry: delete" }, rig.Log);
    }

    /// <summary>T5-m6: the registry refuses the key (a policy), so Windows does not know MultiPreview. The way
    /// remembers that: it asks Windows nothing, instead of one failed Show (and one counted error) for every alert.
    /// When a later settings change gets the key written, alerts are shown again.</summary>
    [Fact]
    public async Task WhileTheKeyCouldNotBeWritten_WindowsIsAskedNothing()
    {
        var rig = new Rig();
        rig.Registry.Refuses = true;
        rig.Way.Follow(true, rig.Registration, starting: true);
        for (int i = 0; i < 60; i++) rig.Way.Raised(rig.Notice(A, "attack", seconds: i), rig.Settings);
        Assert.False(rig.Way.ShowTest(NotificationsWay.TestTexts((_, english) => english), Noon));
        Assert.False(await Answer(rig.Way.BlockedAsync()));
        await rig.Idle();
        Assert.Empty(rig.Log);                             // not a Show, not the first taking away, not a question
        // FY-m6: reported by its type and code (AlertWays.Failure), not as the registry's own exception.
        var refused = Assert.Single(rig.Failed);
        Assert.IsType<InvalidOperationException>(refused);
        Assert.Contains(nameof(UnauthorizedAccessException), refused.Message);
        Assert.Contains("0x80070005", refused.Message);
        Assert.DoesNotContain("the registry said no", refused.ToString());
        Assert.Equal((false, 0), (rig.Way.Used, rig.Way.Ledger.Entries));

        rig.Registry.Refuses = false;
        rig.Way.Follow(true, rig.Registration);
        rig.Way.Raised(rig.Notice(A, "attack", seconds: 61), rig.Settings);
        await rig.Idle();
        Assert.Equal(new[] { "registry: write DisplayName", "clear", "show n1" }, rig.Log);
    }

    /// <summary>T5-m7: Windows refuses the clean-up when the feature is switched off. It is asked once for that
    /// switching off, not again at every settings change (each of which runs on the window's thread). What may
    /// still be there is not forgotten: the exit tries once more.</summary>
    [Fact]
    public async Task ACleanUpThatWindowsRefuses_IsAskedOnceForASwitchingOff_NotAtEverySettingsChange()
    {
        var rig = new Rig();
        rig.Way.Follow(true, rig.Registration, starting: true);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        rig.Log.Clear();

        rig.Windows.Throws = true;
        rig.Settings.WindowsNotifications = false;
        for (int change = 0; change < 3; change++) rig.Way.Follow(false, rig.Registration);
        Assert.Equal(new[] { "clear", "registry: exists?", "registry: delete" }, rig.Log);
        Assert.Single(rig.Failed);
        Assert.True(rig.Way.Used);

        // Switched on again (this time the registry refuses the key) and off again: that is another switching off,
        // and it is asked once more, and once.
        rig.Log.Clear();
        rig.Registry.Refuses = true;
        rig.Settings.WindowsNotifications = true;
        rig.Way.Follow(true, rig.Registration);
        rig.Registry.Refuses = false;
        rig.Settings.WindowsNotifications = false;
        for (int change = 0; change < 3; change++) rig.Way.Follow(false, rig.Registration);
        Assert.Equal(new[] { "clear", "registry: exists?" }, rig.Log);

        rig.Log.Clear();
        rig.Windows.Throws = false;
        rig.Way.Stop();
        Assert.Equal(new[] { "clear" }, rig.Log);
    }

    [Fact]
    public async Task AtExit_WhatMultiPreviewShowedIsTakenAway_AndTheKeyStays()
    {
        var rig = new Rig();
        rig.Way.Follow(true, rig.Registration, starting: true);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        rig.Log.Clear();
        rig.Way.Stop();
        Assert.Equal(new[] { "clear" }, rig.Log);
        Assert.Contains(NotificationRegistration.Key, rig.Registry.Keys);     // the registration, while the feature is on
        rig.Way.Raised(rig.Notice(B, "attack"), rig.Settings);                // after the stop: nothing
        await rig.Idle();
        Assert.Single(rig.Log);
    }

    /// <summary>When Windows ends the session, what this session showed is taken away before the app closes (the
    /// exit may never get to run), and what Windows is being asked for at that moment lands before the clean-up.
    /// (WPF then closes MultiPreview, as nothing in it cancels the session's end: FX-I1. A shutdown cancelled
    /// afterwards finds it closed.) The way itself is not stopped by it, and works on as before: the next alert is a
    /// notification again, a click works, the test button and the card's question work, and switching the feature off
    /// still removes the key.</summary>
    [Fact]
    public async Task WhenWindowsEndsTheSession_WhatWasShownIsTakenAway_AndAfterACancelledShutdownTheWayStillWorks()
    {
        var rig = new Rig();
        rig.Way.Follow(true, rig.Registration, starting: true);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        rig.Log.Clear();

        rig.Way.SessionEnding();
        Assert.Equal(new[] { "clear" }, rig.Log);
        Assert.Equal((false, 0), (rig.Way.Used, rig.Way.Ledger.Entries));
        rig.Way.SessionEnding();                           // told a second time: nothing is there, and Windows is not asked again
        Assert.Single(rig.Log);

        // The way was not stopped. A minute later:
        rig.Log.Clear();
        rig.Way.Raised(rig.Notice(A, "attack", seconds: 60), rig.Settings);
        await rig.Idle();
        Assert.Equal(new[] { "show n2" }, rig.Log);        // a notification again, with its banner
        rig.Windows.Click("go:n2");
        Assert.Equal(new[] { "switch to " + A }, rig.Did);
        rig.Windows.IsBlocked = true;
        Assert.True(rig.Way.ShowTest(NotificationsWay.TestTexts((_, english) => english), Noon.AddSeconds(61)));
        await rig.Idle();
        Assert.True(await Answer(rig.Way.BlockedAsync()));
        Assert.Equal(new[] { "show n2", "show " + NotificationsWay.TestTag, "blocked?" }, rig.Log);

        rig.Log.Clear();
        rig.Settings.WindowsNotifications = false;         // and a later switching off takes everything away and removes the key
        rig.Way.Follow(false, rig.Registration);
        Assert.Equal(new[] { "clear", "registry: exists?", "registry: delete" }, rig.Log);
        Assert.Empty(rig.Registry.Keys);
        Assert.Empty(rig.Failed);

        // A notification Windows is being asked for when the session ends lands before the clean-up, as at exit.
        var busy = new Rig();
        busy.Windows.HeldAt = "show n1";
        Task ending;
        try
        {
            busy.Way.Raised(busy.Notice(A, "attack"), busy.Settings);
            await Within(busy.Windows.Entered.Task);
            ending = Task.Run(busy.Way.SessionEnding);
            await Within(Task.WhenAny(ending, busy.WaitsForThePump.Task));
        }
        finally { busy.Windows.Release.Set(); }
        await Within(ending);
        await busy.Idle();
        Assert.Equal(new[] { "show n1", "remove n1", "clear" }, busy.Log);

        // The exit itself stays final.
        busy.Way.Stop();
        busy.Way.Raised(busy.Notice(B, "attack"), busy.Settings);
        await busy.Idle();
        Assert.Equal(3, busy.Log.Count);
    }

    /// <summary>After the stop nothing is asked of anybody any more: the log reader is not joined at exit and may
    /// raise one more alert, a settings change may still be on its way, a click may still arrive. In particular a
    /// late "off" must not remove the key of a feature that is on.</summary>
    [Fact]
    public async Task AfterTheStop_AnAlert_ASettingsChange_ALookAndATest_DoNothing()
    {
        var rig = new Rig();
        rig.Way.Follow(true, rig.Registration, starting: true);
        await rig.Idle();
        rig.Way.Stop();
        rig.Log.Clear();

        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        Assert.Equal(0, rig.Way.Ledger.Entries);
        rig.Way.Follow(false, rig.Registration);
        rig.Way.Follow(true, rig.Registration, starting: true);
        rig.Way.Looked(A);
        Assert.False(rig.Way.ShowTest(NotificationsWay.TestTexts((_, english) => english), Noon));
        Assert.False(await Answer(rig.Way.BlockedAsync()));
        rig.Way.Stop();
        await rig.Idle();
        Assert.Empty(rig.Log);
        Assert.Contains(NotificationRegistration.Key, rig.Registry.Keys);
    }

    /// <summary>A Windows that refuses costs that one thing and is reported: by the type of what it threw and its
    /// error code, never by its message (RA-m5). App writes what it is told to error_log.txt, players post that
    /// file, and a message of Windows' can hold anything. The next thing is still asked.</summary>
    [Fact]
    public async Task AWindowsThatRefuses_IsReportedByItsTypeAndCodeAlone_AndTheNextThingIsStillAsked()
    {
        var rig = new Rig();
        rig.Windows.Throws = true;
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        var reported = Assert.Single(rig.Failed);
        Assert.Contains(nameof(COMException), reported.Message);
        Assert.Contains("0x803E0105", reported.Message);
        Assert.DoesNotContain("Fixture", reported.ToString());      // not in its message, and in nothing it carries
        rig.Windows.Throws = false;
        rig.Way.Raised(rig.Notice(B, "attack"), rig.Settings);
        await rig.Idle();
        Assert.Equal("show n2", rig.Shown().Last());
        rig.Windows.Throws = true;
        rig.Way.Stop();                                    // a refusal at exit is reported too, and nothing is thrown
        Assert.Equal(2, rig.Failed.Count);
        Assert.DoesNotContain("Fixture", rig.Failed[1].ToString());
    }

    /// <summary>The one Show of a session is refused. Windows may have shown the notification all the same, so the
    /// exit still takes everything away.</summary>
    [Fact]
    public async Task AShowThatWindowsRefused_MayHaveBeenShownAllTheSame_SoTheExitStillTakesEverythingAway()
    {
        var rig = new Rig();
        rig.Windows.Throws = true;
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        Assert.True(rig.Way.Used);
        rig.Windows.Throws = false;
        rig.Way.Stop();
        Assert.Equal(new[] { "show n1", "clear" }, rig.Log);
        Assert.False(rig.Way.Used);
    }

    /// <summary>A reporter that throws itself costs nothing: the next alert is still asked of Windows, and the stop
    /// never throws. App calls Stop at exit, and what stands below it there (the alert history's last write, the
    /// settings, the tray icon) must still run.</summary>
    [Fact]
    public async Task AReporterThatThrows_CostsNoAlert_AndTheStopNeverThrows()
    {
        var rig = new Rig { ReporterThrows = true };
        rig.Windows.Throws = true;
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        rig.Way.Raised(rig.Notice(B, "attack"), rig.Settings);
        await rig.Idle();
        Assert.Equal(new[] { "show n1", "show n2" }, rig.Shown());
        Assert.Equal(2, rig.Failed.Count);

        rig.Way.Stop();                                    // Windows refuses the clean-up and the reporter throws: nothing leaves
        Assert.Equal("clear", rig.Log.Last());
        rig.Windows.Fail(5);                               // nor on Windows' own thread, where nobody would catch it
        Assert.Equal(4, rig.Failed.Count);
    }

    /// <summary>RA-m5: what a click's own work throws is reported the same way: its type, never its message.</summary>
    [Fact]
    public async Task AClickThatFails_IsReportedByItsTypeAlone()
    {
        var rig = new Rig();
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        rig.SwitchThrows = new KeyNotFoundException("The given key 'Fixture Alpha' was not present in the dictionary.");
        rig.Windows.Click("go:n1");
        var reported = Assert.Single(rig.Failed);
        Assert.Contains(nameof(KeyNotFoundException), reported.Message);
        Assert.DoesNotContain("Fixture", reported.ToString());
    }

    // ── what Windows itself says: a notification it could not show, and notifications switched off (T5-I4) ──

    /// <summary>T5-I4 (a): Windows says with an error code why it could not show a notification. Each code is
    /// reported once in a session, and nothing but the code: with notifications blocked by a policy every alert
    /// fails the same way. And not without end.</summary>
    [Fact]
    public void ANotificationWindowsCouldNotShow_IsReportedOncePerErrorCode_ByTheCodeAlone()
    {
        var rig = new Rig();
        for (int i = 0; i < 3; i++) rig.Windows.Fail(unchecked((int)0x803E0111));
        rig.Windows.Fail(unchecked((int)0x80070490));
        rig.Windows.Fail(unchecked((int)0x803E0111));
        Assert.Equal(2, rig.Failed.Count);
        Assert.Contains("0x803E0111", rig.Failed[0].Message);
        Assert.Contains("0x80070490", rig.Failed[1].Message);
        Assert.DoesNotContain("0x80070490", rig.Failed[0].Message);

        for (int code = 1; code <= 1000; code++) rig.Windows.Fail(code);
        Assert.InRange(rig.Failed.Count, 3, 100);
    }

    /// <summary>T5-I4 (c) and C-c1: the card's test notification. It is shown by the pump as an alert's is, with a
    /// banner, titled with MultiPreview's name. It is no entry of the ledger, so a button could do nothing: it has
    /// none, a click on it means nothing, and a look takes nothing away. It goes by itself after one minute, and
    /// with everything else when the feature goes off or MultiPreview closes.</summary>
    [Fact]
    public async Task ATestNotification_IsShownThroughTheSameWay_HasNoButtons_AndGoesAfterAMinute()
    {
        var rig = new Rig();
        var texts = NotificationsWay.TestTexts((_, english) => english);
        Assert.Equal(NotificationRegistration.DisplayName, texts.Title);
        Assert.False(string.IsNullOrWhiteSpace(texts.Line));
        Assert.Null(texts.Detail);

        Assert.True(rig.Way.ShowTest(texts, Noon));
        await rig.Idle();
        Assert.Equal(new[] { "show " + NotificationsWay.TestTag }, rig.Log);
        var shown = Assert.Single(rig.Windows.Contents);
        Assert.Equal(TimeSpan.FromMinutes(1), NotificationsWay.TestKeep);
        Assert.Equal((NotificationsWay.TestTag, true, Noon + NotificationsWay.TestKeep), (shown.Tag, shown.Banner, shown.ExpiresUtc));
        var xml = XElement.Parse(shown.Xml);
        Assert.Equal(new[] { NotificationRegistration.DisplayName, texts.Line }, xml.Descendants("text").Select(t => t.Value));
        Assert.Empty(xml.Descendants("actions"));          // no buttons at all
        Assert.Empty(xml.Descendants("action"));
        Assert.Equal(0, rig.Way.Ledger.Entries);
        Assert.True(rig.Way.Used);

        // What a click on it says means nothing; neither does a look at a client.
        string click = xml.Attribute("launch")!.Value;
        Assert.Null(NotificationXml.Read(click));
        rig.Way.Looked(A);
        await rig.Idle();
        Assert.Single(rig.Log);

        // An alert's notification still has its two buttons, and is not disturbed by a test.
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        Assert.Equal(2, XElement.Parse(rig.Windows.Contents[1].Xml).Descendants("action").Count());
        Assert.Equal(AlertNotifications.Keep, rig.Windows.Contents[1].ExpiresUtc - Noon);

        rig.Way.Stop();
        Assert.Equal("clear", rig.Log.Last());
        Assert.Empty(rig.Did);
        Assert.Equal(0, rig.Posted);
        Assert.Empty(rig.Failed);
    }

    /// <summary>FX-m3 (it replaces C-c1's "one at a time", under which the button did nothing for a minute and said
    /// nothing): every press does something. A press while a test notification is out REPLACES it: it is shown
    /// again under the same tag, which Windows replaces, so there is one at most, with its minute counted anew. It
    /// still has no buttons. Presses that come faster than the pump asks Windows are one call: the last.</summary>
    [Fact]
    public async Task EveryPressOfTheTestButton_ReplacesTheTestNotificationThatIsOut()
    {
        var rig = new Rig();
        var texts = NotificationsWay.TestTexts((_, english) => english);
        int Tests() => rig.Shown().Count(line => line == "show " + NotificationsWay.TestTag);
        async Task<int> Press(double seconds)
        {
            Assert.True(rig.Way.ShowTest(texts, Noon.AddSeconds(seconds)));
            await rig.Idle();
            return Tests();
        }

        for (int press = 1; press <= 5; press++) Assert.Equal(press, await Press(press));
        Assert.All(rig.Windows.Contents, shown => Assert.Equal(NotificationsWay.TestTag, shown.Tag));   // one tag: Windows replaces
        Assert.Equal(Noon.AddSeconds(5) + NotificationsWay.TestKeep, rig.Windows.Contents.Last().ExpiresUtc);   // its minute anew
        Assert.All(rig.Windows.Contents, shown => Assert.Empty(XElement.Parse(shown.Xml).Descendants("action")));
        rig.Windows.Dismiss(NotificationsWay.TestTag);      // closed by hand: the next press shows one, as every press does
        Assert.Equal(6, await Press(6));
        Assert.Equal(7, await Press(-3600));                // the PC's clock was set back: a press still shows one
        Assert.Equal(Noon.AddSeconds(-3600) + NotificationsWay.TestKeep, rig.Windows.Contents.Last().ExpiresUtc);

        // Presses while Windows is being asked are one more call, for the last of them.
        rig.Windows.HeldAt = "show " + NotificationsWay.TestTag;
        Assert.True(rig.Way.ShowTest(texts, Noon.AddSeconds(10)));
        await Within(rig.Windows.Entered.Task);
        for (int press = 11; press <= 14; press++) Assert.True(rig.Way.ShowTest(texts, Noon.AddSeconds(press)));
        rig.Windows.Release.Set();
        await rig.Idle();
        Assert.Equal(9, Tests());
        Assert.Equal(Noon.AddSeconds(14) + NotificationsWay.TestKeep, rig.Windows.Contents.Last().ExpiresUtc);
        Assert.Empty(rig.Did);
        Assert.Equal(0, rig.Posted);
        Assert.Empty(rig.Failed);
    }

    /// <summary>T5-I4 (b), the way's part: "is Windows not showing MultiPreview's notifications" is asked on another
    /// thread (the card asks from the window's), under the limit of every call. A Windows that can't be asked is
    /// "not known to block": no line, and the failure is reported by its type.</summary>
    [Fact]
    public async Task WhetherWindowsBlocksNotifications_IsAskedOffTheCallersThread_UnderTheLimitOfEveryCall()
    {
        var rig = new Rig();
        rig.Windows.IsBlocked = true;
        rig.Windows.HeldAt = "blocked?";
        Task<bool> asked;
        try
        {
            asked = rig.Way.BlockedAsync();                // comes back while Windows has not answered: it is not asked on this thread
            await Within(rig.Windows.Entered.Task);
            Assert.False(asked.IsCompleted);
        }
        finally { rig.Windows.Release.Set(); }
        Assert.True(await Answer(asked));
        Assert.False(rig.Windows.GaveUpWaiting);
        rig.Windows.IsBlocked = false;
        Assert.False(await Answer(rig.Way.BlockedAsync()));
        Assert.Equal(new[] { "blocked?", "blocked?" }, rig.Log);
        Assert.False(rig.Way.Used);                        // a question shows nothing

        rig.Windows.IsBlocked = true;
        rig.Windows.Throws = true;                         // a Windows that can't be asked
        Assert.False(await Answer(rig.Way.BlockedAsync()));
        var reported = Assert.Single(rig.Failed);
        Assert.Contains(nameof(COMException), reported.Message);
        Assert.DoesNotContain("Fixture", reported.ToString());
        Assert.False(await Answer(rig.Way.BlockedAsync()));        // asked again at the next opening of the page: told once
        Assert.Single(rig.Failed);

        var slow = new Rig();                              // a Windows that does not answer: given up after the limit
        var over = Signal();
        slow.Limit = _ => over.Task;
        slow.Windows.IsBlocked = true;
        slow.Windows.HeldAt = "blocked?";
        try
        {
            var late = slow.Way.BlockedAsync();
            await Within(slow.Windows.Entered.Task);
            over.SetResult();
            Assert.False(await Answer(late));
            Assert.IsType<TimeoutException>(Assert.Single(slow.Failed));
        }
        finally { slow.Windows.Release.Set(); }
    }

    // ── what App hands the way (NotificationActions): a click's two buttons, the hop, the switch ──

    /// <summary>App as a test hands it in: recorders.</summary>
    private sealed class Hands
    {
        public bool ShuttingDown, Loaded = true, On = true, ClientRuns = true;
        /// <summary>What App's own work for a click throws (a table that misses the character). Null: nothing.</summary>
        public Func<string, Exception>? Throws;
        public readonly List<string> Did = new();
        public readonly List<Action> Posted = new();
        public readonly NotificationActions Actions;

        public Hands()
        {
            Actions = new NotificationActions(() => ShuttingDown, () => Loaded, () => On,
                who =>
                {
                    if (Throws != null) throw Throws(who);
                    Did.Add("switch to " + who);
                    return ClientRuns;
                },
                (who, evt, length) =>
                {
                    if (Throws != null) throw Throws(who);
                    Did.Add($"snooze {evt} for {who} for {length.TotalMinutes} minutes");
                },
                text => Did.Add("note: " + text), Posted.Add,
                (key, english) => key == "L.Hist.NotRunning" ? "<{0} is not running>" : english);
        }
    }

    /// <summary>"Switch to" brings that client to the front. A notification can outlive its client: when none is
    /// running the player is told so near the pointer (T5-m3), with the name as an argument of the text.</summary>
    [Fact]
    public void SwitchTo_BringsThatClientToTheFront_AndSaysSoWhenNoneIsRunning()
    {
        var app = new Hands();
        app.Actions.SwitchTo(A);
        Assert.Equal(new[] { "switch to " + A }, app.Did);

        app.Did.Clear();
        app.ClientRuns = false;
        app.Actions.SwitchTo("Fixture {0}");
        Assert.Equal(new[] { "switch to Fixture {0}", "note: <Fixture {0} is not running>" }, app.Did);
    }

    [Fact]
    public void Snooze_SnoozesThatEventForThatCharacter_AndSaysSoNearThePointer()
    {
        var app = new Hands();
        app.Actions.Snooze(A, "attack", TimeSpan.FromMinutes(15));
        Assert.Equal(new[] { "snooze attack for " + A + " for 15 minutes", "note: " + SnoozeText.Done(A, "attack") }, app.Did);
    }

    /// <summary>The hop: what a click means is handed to the window's thread and is not done where the click
    /// arrived; and it is not done at all once MultiPreview has begun to close.</summary>
    [Fact]
    public void TheHop_HandsTheWorkToTheWindowsThread_AndNothingIsDoneOnceMultiPreviewIsClosing()
    {
        var app = new Hands();
        int done = 0;
        app.Actions.OnWindowThread(() => done++);
        Assert.Equal((0, 1), (done, app.Posted.Count));     // handed on, not done here
        app.Posted[0]();
        Assert.Equal(1, done);

        app.Actions.OnWindowThread(() => done++);
        app.ShuttingDown = true;                            // by the time the window's thread gets to it
        app.Posted[1]();
        Assert.Equal(1, done);
    }

    /// <summary>The way and the actions together, as App puts them together: a click on "Switch to" and one on
    /// "Snooze", from Windows' thread to the window's.</summary>
    [Fact]
    public async Task AClick_ThroughTheWayAndTheActions_SwitchesOrSnoozes_OnTheWindowsThread()
    {
        var app = new Hands();
        var windows = new Windows(new List<string>());
        var way = new NotificationsWay(windows, e => new NotificationTexts(e.Character, e.EventKey, null, "switch", "snooze"),
            app.Actions.SwitchTo, app.Actions.Snooze, app.Actions.OnWindowThread, wait: (_, stop) => Task.Delay(Timeout.Infinite, stop));
        var s = new AppSettings { WindowsNotifications = true };
        way.Raised(new AlertNotice(Noon, A, "attack", "critical", false), s);
        way.Raised(new AlertNotice(Noon, B, "decloak", "critical", false), s);
        await Within(way.Pump.Idle);

        windows.Click("go:n1");
        windows.Click("nap:n2");
        Assert.Empty(app.Did);                              // nothing on Windows' thread
        foreach (var posted in app.Posted) posted();
        Assert.Equal(new[] { "switch to " + A, "snooze decloak for " + B + " for 15 minutes", "note: " + SnoozeText.Done(B, "decloak") }, app.Did);
    }

    /// <summary>RC-m1: in the app the hop only queues, so what a click means runs LATER, on the window's thread, with
    /// nothing of the way around it. What it throws there must not get to the app's line for errors nobody handled,
    /// which writes the message, and a table keyed by a character names the key it missed. So the work that is handed
    /// to the window's thread catches for itself, and reports the type and the error code, never the message.</summary>
    [Fact]
    public async Task WhatAClicksWorkThrowsOnTheWindowsThread_IsCaughtThere_AndReportedByItsTypeAndCodeAlone()
    {
        var app = new Hands { Throws = who => new KeyNotFoundException("The given key '" + who + "' was not present in the dictionary.") };
        var failed = new List<Exception>();
        var windows = new Windows(new List<string>());
        var way = new NotificationsWay(windows, e => new NotificationTexts(e.Character, e.EventKey, null, "switch", "snooze"),
            app.Actions.SwitchTo, app.Actions.Snooze, app.Actions.OnWindowThread, failed.Add, (_, stop) => Task.Delay(Timeout.Infinite, stop));
        var s = new AppSettings { WindowsNotifications = true };
        way.Raised(new AlertNotice(Noon, A, "attack", "critical", false), s);
        way.Raised(new AlertNotice(Noon, B, "decloak", "critical", false), s);
        await Within(way.Pump.Idle);

        windows.Click("go:n1");
        windows.Click("nap:n2");
        Assert.Equal((2, 0), (app.Posted.Count, failed.Count));     // handed on: nothing has run, and nothing has failed yet
        foreach (var posted in app.Posted) Assert.Null(Record.Exception(posted));      // later, on the window's thread: nothing leaves it
        Assert.Empty(app.Did);
        Assert.Equal(2, failed.Count);
        Assert.All(failed, reported =>
        {
            Assert.Contains("click", reported.Message);
            Assert.Contains(nameof(KeyNotFoundException), reported.Message);
            Assert.Contains("0x80131577", reported.Message);        // the error code of a key that was not found
            Assert.DoesNotContain("Fixture", reported.ToString());
        });
    }

    /// <summary>T5-m1 (story 03) and the shutting-down guard: the switch is followed at startup and after a settings
    /// change, but not while MultiPreview is closing, and not in a session whose settings could not be read. Such a
    /// session runs on default values, where the switch is off: it must not remove the key of a player who has the
    /// feature on.</summary>
    [Fact]
    public async Task TheSwitchIsFollowed_ButNotWhileClosing_AndNotInASessionWhoseSettingsCouldNotBeRead()
    {
        var rig = new Rig();
        rig.Registry.Keys.Add(NotificationRegistration.Key);        // the player's key, from the session before
        var app = new Hands { Loaded = false, On = false };
        app.Actions.Follow(rig.Way, rig.Registration, starting: true);
        app.Actions.Follow(rig.Way, rig.Registration);
        Assert.Empty(rig.Log);
        Assert.Contains(NotificationRegistration.Key, rig.Registry.Keys);

        app.Loaded = true;
        app.ShuttingDown = true;
        app.Actions.Follow(rig.Way, rig.Registration);
        Assert.Empty(rig.Log);

        app.ShuttingDown = false;
        app.Actions.Follow(rig.Way, rig.Registration, starting: true);     // read, and the switch is off: the key goes
        Assert.Equal(new[] { "registry: exists?", "registry: delete" }, rig.Log);

        rig.Log.Clear();
        app.On = true;
        app.Actions.Follow(rig.Way, rig.Registration);
        await rig.Idle();
        Assert.Equal(new[] { "registry: write DisplayName", "clear" }, rig.Log);
    }

    /// <summary>The card's button and the card's question, as App passes them on: only while the switch is on and
    /// MultiPreview is not closing, and the switch is followed first. The card appears the moment the switch goes
    /// on, a second before the settings change is applied, and Windows shows nothing (and answers nothing) for a
    /// program whose key is not there yet.</summary>
    [Fact]
    public async Task TheTestAndTheQuestion_FollowTheSwitchFirst_AndAskNothingWhileItIsOff()
    {
        var rig = new Rig();
        rig.Windows.IsBlocked = true;
        var app = new Hands { On = false };
        Assert.False(app.Actions.ShowTest(rig.Way, rig.Registration, Noon));
        Assert.False(await Answer(app.Actions.Blocked(rig.Way, rig.Registration)));
        app.On = true;
        app.ShuttingDown = true;
        Assert.False(app.Actions.ShowTest(rig.Way, rig.Registration, Noon));
        Assert.False(await Answer(app.Actions.Blocked(rig.Way, rig.Registration)));
        await rig.Idle();
        Assert.Empty(rig.Log);

        // RC-m5: a session whose settings could not be read follows no switch, so it writes no key, and Windows
        // shows nothing for a program it does not know. The test is not asked for then, and the answer says so.
        app.ShuttingDown = false;
        app.Loaded = false;
        Assert.False(app.Actions.ShowTest(rig.Way, rig.Registration, Noon));
        await rig.Idle();
        Assert.Empty(rig.Log);
        app.Loaded = true;
        // And when the registry refuses the key: not asked for either.
        rig.Registry.Refuses = true;
        Assert.False(app.Actions.ShowTest(rig.Way, rig.Registration, Noon));
        await rig.Idle();
        Assert.Empty(rig.Log);
        rig.Registry.Refuses = false;
        rig.Failed.Clear();

        app.ShuttingDown = false;
        Assert.True(app.Actions.ShowTest(rig.Way, rig.Registration, Noon));
        await rig.Idle();
        Assert.Equal(new[] { "registry: write DisplayName", "clear", "show " + NotificationsWay.TestTag }, rig.Log);
        Assert.Equal(NotificationRegistration.DisplayName, XElement.Parse(rig.Windows.Contents.Single().Xml).Descendants("text").First().Value);

        var asking = new Rig();
        asking.Windows.IsBlocked = true;
        Assert.True(await Answer(app.Actions.Blocked(asking.Way, asking.Registration)));
        await asking.Idle();
        Assert.Equal("registry: write DisplayName", asking.Log[0]);         // the key first
        Assert.Contains("blocked?", asking.Log);
    }

    // ── the card: a test notification, and the line when Windows blocks them ──

    /// <summary>The line of the card that says Windows is not showing MultiPreview's notifications is to be seen.</summary>
    private static bool LineShown(NotificationCheckEditor card) => LineShown(card, NotificationCheckEditor.BlockedKey);

    /// <summary>The card's line with this text is to be seen.</summary>
    private static bool LineShown(NotificationCheckEditor card, string key)
    {
        var text = Under<System.Windows.Controls.TextBlock>(card).Single(t => Loc.GetKey(t) == key);
        for (System.Windows.DependencyObject? at = text; at != null && at != card; at = System.Windows.LogicalTreeHelper.GetParent(at))
            if (at is System.Windows.UIElement { Visibility: not System.Windows.Visibility.Visible }) return false;
        return true;
    }

    private static IEnumerable<T> Under<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            if (child is T found) yield return found;
            foreach (var deeper in Under<T>(child)) yield return deeper;
        }
    }

    /// <summary>T5-I4 (b) and (c): the card shows ONE line when Windows says it is not showing MultiPreview's
    /// notifications. Windows is asked only while the switch is on; the line appears when the answer arrives, and it
    /// goes when a later answer says so. The button shows one test notification and asks again.</summary>
    [Fact]
    public void TheCard_SaysSoWhenWindowsIsNotShowingNotifications_AndAsksOnlyWhileTheSwitchIsOn() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var asked = new List<TaskCompletionSource<bool>>();
        int tests = 0;
        var failed = new List<Exception>();
        var ctx = new SettingsContext(t.Service, t.Applier, new AppServices
        {
            NotificationsBlocked = () =>
            {
                asked.Add(new TaskCompletionSource<bool>());
                return asked[^1].Task;
            },
            TestNotification = () => { tests++; return true; },
        }, t.Host);
        var card = new NotificationCheckEditor(ctx, failed.Add);
        card.Ask();
        Assert.Empty(asked);                                // the switch is off: Windows is asked nothing
        Assert.Equal((false, false), (card.SaysBlocked, LineShown(card)));

        t.Service.Settings.WindowsNotifications = true;
        card.Ask();
        Assert.Single(asked);
        Assert.False(LineShown(card));                      // not before the answer is here
        asked[0].SetResult(true);
        Assert.Equal((true, true), (card.SaysBlocked, LineShown(card)));

        card.Ask();                                         // the next opening of the page: it is no longer true
        Assert.True(LineShown(card));                       // the line stays until the answer is here
        asked[1].SetResult(false);
        Assert.Equal((false, false), (card.SaysBlocked, LineShown(card)));

        card.Ask();                                         // an answer that comes late does not overrule a later one
        card.Ask();
        asked[3].SetResult(false);
        asked[2].SetResult(true);
        Assert.False(LineShown(card));

        card.Ask();                                         // a question that fails: no line, and its type is reported
        asked[4].SetException(new COMException("no notifier for Fixture Alpha", unchecked((int)0x80070490)));
        Assert.False(LineShown(card));
        var reported = Assert.Single(failed);
        Assert.Contains(nameof(COMException), reported.Message);
        Assert.DoesNotContain("Fixture", reported.ToString());

        card.Test();                                        // the button: one test, and Windows is asked again
        Assert.Equal((1, 6), (tests, asked.Count));
        asked[5].SetResult(true);
        Assert.True(LineShown(card));

        t.Service.Settings.WindowsNotifications = false;    // the switch goes off: the line goes, nothing is asked
        card.Ask();
        Assert.Equal((false, 6), (LineShown(card), asked.Count));

        // A window opened without the app: nobody to ask and nothing to show, and the button does no harm.
        t.Service.Settings.WindowsNotifications = true;
        var bare = new NotificationCheckEditor(t.Ctx, failed.Add);
        bare.Ask();
        bare.Test();
        Assert.False(LineShown(bare));
        Assert.Single(failed);
    });

    /// <summary>RC-m5: a test notification that could not be shown (the registry refused the key, the settings could
    /// not be read, MultiPreview is closing) used to do nothing and say nothing. The app answers whether Windows was
    /// asked, and the card says so in ONE line when it was not; the line goes with the next press that works. What
    /// the button's work throws is the same to the player, and is reported by its type.</summary>
    [Fact]
    public void TheCard_SaysSoWhenTheTestNotificationCouldNotBeShown() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.WindowsNotifications = true;
        var failed = new List<Exception>();
        Func<bool> press = () => false;
        var ctx = new SettingsContext(t.Service, t.Applier, new AppServices
        {
            NotificationsBlocked = () => Task.FromResult(false),
            TestNotification = () => press(),
        }, t.Host);
        var card = new NotificationCheckEditor(ctx, failed.Add);
        const string line = NotificationCheckEditor.TestFailedKey;
        Assert.Equal((false, false), (card.SaysTestFailed, LineShown(card, line)));

        card.Test();
        card.Test();
        Assert.Equal((true, true), (card.SaysTestFailed, LineShown(card, line)));       // one line, however often it is pressed
        Assert.False(LineShown(card));                                                  // and it is not the line about Windows' own switch
        Assert.Empty(failed);

        press = () => true;
        card.Test();
        Assert.Equal((false, false), (card.SaysTestFailed, LineShown(card, line)));     // shown: the line goes

        press = () => throw new KeyNotFoundException("The given key 'Fixture Alpha' was not present in the dictionary.");
        card.Test();
        Assert.Equal((true, true), (card.SaysTestFailed, LineShown(card, line)));
        var reported = Assert.Single(failed);
        Assert.Contains(nameof(KeyNotFoundException), reported.Message);
        Assert.DoesNotContain("Fixture", reported.ToString());

        // A window opened without the app has nobody to ask: the button does nothing, and no line says it failed.
        var bare = new NotificationCheckEditor(t.Ctx, failed.Add);
        bare.Test();
        Assert.Equal((false, false), (bare.SaysTestFailed, LineShown(bare, line)));
    });

    /// <summary>On the page: the card is hidden while the switch is off (every player's start), and then Windows is
    /// asked nothing. It comes into view when the switch goes on, and Windows is asked then; again for every
    /// opening of the page. The line reads as the English strings have it, and the button is the card's own.</summary>
    [Fact]
    public void OnTheAlertHubPage_TheTestCardShowsOnlyWhileTheSwitchIsOn_AndWindowsIsAskedWhenItComesIntoView() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        int asked = 0, tests = 0;
        bool shows = true;
        var services = new AppServices
        {
            NotificationsBlocked = () => { asked++; return Task.FromResult(true); },
            TestNotification = () => { tests++; return shows; },
        };
        var english = ShellHarness.English();
        using var h = new ShellHarness(t.Service, english, t.Timer, services: services);
        h.Open(AlertsPages.HubId);
        var card = (EditorVM)h.Shell.Vm.Current!.Find(NotificationCheckEditor.ItemId)!;
        Assert.False(card.IsVisible);
        h.Open(HomePage.Id);
        h.Open(AlertsPages.HubId);                          // another page and back
        Assert.Equal(0, asked);

        ((SettingVM)h.Shell.Vm.Current!.Find("alerts.hub.notify")!).IsOn = true;
        h.Root.UpdateLayout();
        ShellHarness.Pump(50);
        card = (EditorVM)h.Shell.Vm.Current!.Find(NotificationCheckEditor.ItemId)!;
        Assert.True(card.IsVisible);
        Assert.Equal(1, asked);
        var editor = (NotificationCheckEditor)card.Element;
        Assert.True(editor.SaysBlocked);
        Assert.Contains(Under<System.Windows.Controls.TextBlock>(editor), line => line.IsVisible && line.Text == english[NotificationCheckEditor.BlockedKey]);

        var button = Under<System.Windows.Controls.Button>(editor).Single();
        Assert.Equal(AccessKeys.Strip(english[NotificationCheckEditor.ButtonKey]), AccessKeys.Strip(((System.Windows.Controls.AccessText)button.Content).Text));
        button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal((1, 2), (tests, asked));
        Assert.DoesNotContain(Under<System.Windows.Controls.TextBlock>(editor), line => line.IsVisible && line.Text == english[NotificationCheckEditor.TestFailedKey]);

        shows = false;                                      // RC-m5: Windows was not asked for the test: the card says so
        button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        h.Root.UpdateLayout();
        Assert.Equal((2, 3), (tests, asked));
        Assert.Contains(Under<System.Windows.Controls.TextBlock>(editor), line => line.IsVisible && line.Text == english[NotificationCheckEditor.TestFailedKey]);

        h.Open(HomePage.Id);
        h.Open(AlertsPages.HubId);
        Assert.Equal(4, asked);                             // asked again at the next opening of the page
    });

    // ── the texts ────────────────────────────────────────────────────────────

    [Fact]
    public void TheTexts_NameTheCharacter_TheEventWithItsCount_AndThePlace()
    {
        static string Str(string key, string english) => key == "L.Notify.Switch" ? "<{0}>" : english;
        var once = NotificationsWay.Texts(new AlertNotifications.Entry("n1", A, "attack", "critical", 1, Noon, Noon),
            key => "event " + key, (who, evt) => "Jita", Str);
        Assert.Equal((A, "event attack", "Jita", "<" + A + ">"), (once.Title, once.Line, once.Detail, once.SwitchLabel));
        Assert.False(string.IsNullOrWhiteSpace(once.SnoozeLabel));

        var thrice = NotificationsWay.Texts(new AlertNotifications.Entry("n1", "Fixture {0}", "attack", "critical", 3, Noon, Noon),
            key => "event {1}", (who, evt) => null, Str);
        Assert.StartsWith("event {1} ", thrice.Line);      // a name is an argument or a part, never a format
        Assert.EndsWith("3", thrice.Line);
        Assert.Null(thrice.Detail);
        Assert.Equal("<Fixture {0}>", thrice.SwitchLabel);
    }

    /// <summary>The button and the help name the numbers the rules use, in every language; the help names the test
    /// button by its own title; the test notification has its line; and the help no longer says that a notification
    /// names the solar system (T5-I3: it does only where that is the alert itself).</summary>
    [Fact]
    public void TheButtonAndTheHelp_NameTheNumbersOfTheRules_InEveryLanguage()
    {
        string minutes = ((int)AlertNotifications.SnoozeFor.TotalMinutes).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string seconds = ((int)AlertNotifications.BannerQuiet.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string most = AlertNotifications.MaxEntries.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string hours = ((int)AlertNotifications.Keep.TotalHours).ToString(System.Globalization.CultureInfo.InvariantCulture);
        // What each language's help called the solar system while it said that a notification names it.
        var system = new Dictionary<string, string>
        {
            ["en"] = "solar system", ["zh"] = "星系", ["ru"] = "звёздной систем", ["de"] = "Sonnensystem", ["fr"] = "système solaire",
            ["es"] = "sistema solar", ["ja"] = "星系", ["ko"] = "항성계", ["it"] = "sistema solare",
        };
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var strings = TestStrings.LoadLabels(lang);
            string help = strings["L.Help.alerts.hub.windows.Body"];
            Assert.Contains(minutes, strings["L.Notify.Snooze"]);
            Assert.Contains("{0}", strings["L.Notify.Switch"]);
            Assert.False(string.IsNullOrWhiteSpace(strings["L.Notify.TestLine"]), lang);
            Assert.False(string.IsNullOrWhiteSpace(strings[NotificationCheckEditor.BlockedKey]), lang);
            Assert.False(string.IsNullOrWhiteSpace(strings[NotificationCheckEditor.TestFailedKey]), lang);
            foreach (var number in new[] { minutes, seconds, most, hours }) Assert.Contains(number, help);
            Assert.Contains("**" + strings[NotificationCheckEditor.ButtonKey] + "**", help);
            Assert.Contains("**" + strings["L.S." + NotificationCheckEditor.ItemId] + "**", help);
            Assert.DoesNotContain(system[lang], help);
            // RC-m7: one alert's notification says more than "the character and the event", and the help names that
            // alert as the event table names it: "Left behind" also shows where the others went.
            Assert.True(help.Contains(strings["L.AlertEvt.straggler"], StringComparison.Ordinal), lang + ": the help does not name \"Left behind\"");
        }
    }

    /// <summary>What this round added to or changed in the texts of Windows notifications is in all nine languages,
    /// and the eight translations are marked as machine drafts.</summary>
    [Theory]
    [InlineData("L.S.Notify.TestFailed")]
    [InlineData("L.S.Notify.Blocked")]
    [InlineData("L.Notify.TestLine")]
    [InlineData("L.S.alerts.hub.notifyTest.Desc")]
    [InlineData("L.Help.alerts.hub.windows.Body")]
    public void TheTextsOfWindowsNotifications_AreInEveryLanguage_AndTheTranslationsAreMarkedAsDrafts(string key)
    {
        var english = TestStrings.English()[key];
        Assert.False(string.IsNullOrWhiteSpace(english));
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var line = File.ReadLines(RepoPaths.File("Resources", $"Strings.{lang}.xaml")).Single(l => l.Contains("x:Key=\"" + key + "\"", StringComparison.Ordinal));
            Assert.True(line.TrimEnd().EndsWith("</sys:String> <!-- draft -->", StringComparison.Ordinal) == (lang != "en"), lang + ": the draft mark");
            if (lang != "en") Assert.True(TestStrings.Load(lang)[key] != english, lang + ": still English");
        }
    }

    // ── the settings ─────────────────────────────────────────────────────────

    [Fact]
    public void TheTwoSettings_AreOffAndCriticalOnly_HaveCards_AndAnOlderFileLoadsThemOff()
    {
        var s = new AppSettings();
        Assert.Equal((false, 0), (s.WindowsNotifications, s.WindowsNotificationsFrom));
        var on = SettingsRegistry.Settings.Single(d => d.Id == "alerts.hub.notify");
        Assert.Equal((SettingKind.Toggle, "AppSettings.WindowsNotifications"), (on.Kind, on.Binds.Single()));
        var from = SettingsRegistry.Settings.Single(d => d.Id == "alerts.hub.notifyFrom");
        Assert.Equal((SettingKind.Choice, "AppSettings.WindowsNotificationsFrom"), (from.Kind, from.Binds.Single()));
        foreach (var id in new[] { on.Id, from.Id, NotificationCheckEditor.ItemId })
        {
            Assert.Equal(AlertsPages.HubId, SettingsRegistry.PageOf(id)!.Id);
            Assert.Equal("windows", HelpTopics.ForSetting(id)!.Id);
        }
        // The test card binds no setting and is shown only while the switch is on.
        var test = SettingsRegistry.Items.OfType<EditorItem>().Single(item => item.Id == NotificationCheckEditor.ItemId);
        Assert.Empty(test.Binds);
        Assert.False(test.ShowIf!(new AppSettings()));
        Assert.True(test.ShowIf!(new AppSettings { WindowsNotifications = true }));

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()), "\\s*\"WindowsNotifications(?:From)?\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("WindowsNotifications", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.False(first.Settings.WindowsNotifications);
        first.Settings.WindowsNotifications = true;
        first.Settings.WindowsNotificationsFrom = 1;
        first.Save();
        var second = new SettingsService(path);
        second.Load();
        Assert.Equal((true, 1), (second.Settings.WindowsNotifications, second.Settings.WindowsNotificationsFrom));
    }

    // ── the real pieces, as far as a test may go ─────────────────────────────

    /// <summary>The icon the registry key points at: a PNG in the folder it is handed, written once, and never
    /// through a link: not when the folder is one, and not when the file's own place is one. A temp folder here.</summary>
    [Fact]
    public void TheIcon_IsWrittenOnceIntoTheFolderItIsHanded_AndNeverThroughALink()
    {
        using var dir = new TempDir();
        var path = NotificationIcon.Ensure(dir.Path);
        Assert.Equal(dir.File(NotificationIcon.FileName), path);
        var bytes = File.ReadAllBytes(path!);
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, bytes.Take(4));

        File.WriteAllText(path!, "kept");                  // it is there: not written again
        Assert.Equal(path, NotificationIcon.Ensure(dir.Path));
        Assert.Equal("kept", File.ReadAllText(path!));

        using var linked = new TempDir();
        Assert.Null(NotificationIcon.Ensure(linked.Path, isLink: _ => true));
        Assert.Null(NotificationIcon.Ensure(linked.Path, isLink: place => place == linked.Path));                              // only the folder is a link
        Assert.Null(NotificationIcon.Ensure(linked.Path, isLink: place => place == linked.File(NotificationIcon.FileName)));    // only the file's place is
        Assert.Empty(Directory.GetFiles(linked.Path));
        Assert.Null(NotificationIcon.Ensure(Path.Combine(linked.Path, "no such folder")));
    }

    /// <summary>The real registry class names the current user's part of the registry and no other, and it writes
    /// and deletes one key: the notifications' (T5-m5; its delete removes a key with everything below it). Read: no
    /// test may run it, and none makes it or the real notifier.</summary>
    [Fact]
    public void TheRealRegistry_IsTheCurrentUsers_WritesAndDeletesOneKeyOnly_AndNoTestMakesIt()
    {
        // Without the lines that are only a comment, so a gate commented out is a gate gone (Plan 29 review, T1-I1).
        var code = SourceText.Code("Services", "WindowsToastNotifier.cs");
        Assert.Contains("Registry.CurrentUser", code);
        Assert.DoesNotContain("LocalMachine", code);
        Assert.DoesNotContain("ClassesRoot", code);
        // Every write and every delete goes through the one check, and there is one of each.
        Assert.Contains("Registry.CurrentUser.CreateSubKey(Only(key))", code);
        Assert.Contains("Registry.CurrentUser.DeleteSubKeyTree(Only(key), throwOnMissingSubKey: false)", code);
        Assert.Contains("key == NotificationRegistration.Key ? key : throw new ArgumentException(", code);
        Assert.Equal(1, code.Split("CreateSubKey(").Length - 1);
        Assert.Equal(1, code.Split("DeleteSubKey").Length - 1);
        Assert.Equal(1, code.Split(".SetValue(").Length - 1);
        // IDEAS P16: and ONE value delete, the clean uninstall's, behind a check of its own that names the two Run values of
        // "Start with Windows" and nothing else (the same strength: no other value, of any key, can be removed).
        Assert.Equal(1, code.Split(".DeleteValue(").Length - 1);
        // The gate is INSIDE the call that opens the key for writing, as Only(key) is inside CreateSubKey: it cannot be left
        // out without changing the pinned call, and the only writable open is that one.
        const string gatedOpen = "Registry.CurrentUser.OpenSubKey(OnlyValue(key, name), writable: true)";
        Assert.Contains(gatedOpen, code);
        Assert.Equal(1, code.Split(gatedOpen).Length - 1);
        Assert.Equal(1, code.Split("writable: true").Length - 1);
        Assert.True(code.IndexOf(gatedOpen, StringComparison.Ordinal) < code.IndexOf(".DeleteValue(", StringComparison.Ordinal), "the check comes before the delete");
        Assert.Contains("name == StartWithWindows.Name && (key == StartWithWindows.RunKey || key == StartWithWindows.ApprovedKey) ? key : throw new ArgumentException(", code);
        foreach (var test in Directory.GetFiles(RepoPaths.File("tests", "EveMultiPreview.Tests"), "*.cs"))
        {
            var text = File.ReadAllText(test);
            Assert.False(text.Contains("new User" + "Registry("), Path.GetFileName(test) + " makes the real registry");
            Assert.False(text.Contains("new WindowsToast" + "Notifier("), Path.GetFileName(test) + " makes the real notifier");
        }
    }

    /// <summary>T5-I2: App makes the real notifier at every start-up, also for a player who never switches
    /// notifications on. A field that names a type of Windows' own (or a constructor that does) makes that start-up
    /// load Windows' SDK, 24 MB that nothing else in the app loads then. Read from the type, which makes nothing.</summary>
    [Fact]
    public void TheRealNotifier_NamesNoTypeOfWindowsInAFieldOrInItsConstructor()
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var type = typeof(WindowsToastNotifier);
        var named = type.GetFields(all).Select(field => (What: "the field " + field.Name, Type: field.FieldType)).ToList();
        foreach (var made in type.GetConstructors(all))
        {
            named.AddRange(made.GetParameters().Select(p => (What: "the constructor's parameter " + p.Name, Type: p.ParameterType)));
            named.AddRange((made.GetMethodBody()?.LocalVariables ?? Array.Empty<LocalVariableInfo>())
                .Select(local => (What: "a local of the constructor", Type: local.LocalType)));
        }
        Assert.True(named.Count >= 6, "the class has its fields: the identity, the lock, the table, the notifier and three events");

        // RC-m3: and what runs at start-up names none in its CODE either. That is the constructor (the fields' own
        // initializers are part of it) and the three events' accessors, which the way calls when it is made. A type
        // named only inside a body (typeof, a cast, a call) is no field, no parameter and no local, and is loaded
        // all the same when the method is compiled. Read from the IL: every type, method and field a body names.
        var atStartUp = type.GetConstructors(all).Cast<MethodBase>()
            .Concat(type.GetEvents(all).SelectMany(e => new MethodBase?[] { e.AddMethod, e.RemoveMethod }).OfType<MethodBase>()).ToList();
        Assert.Equal(1 + 3 * 2, atStartUp.Count);
        int inTheConstructor = 0;
        foreach (var method in atStartUp)
            foreach (var member in NamedInTheCodeOf(method))
            {
                if (method.IsConstructor) inTheConstructor++;
                string where = "the code of " + (method.IsConstructor ? "the constructor" : method.Name);
                switch (member)
                {
                    case Type itsType:
                        named.Add((where, itsType));
                        break;
                    case FieldInfo field:
                        named.Add((where, field.DeclaringType!));
                        named.Add((where, field.FieldType));
                        break;
                    case MethodBase called:
                        named.Add((where, called.DeclaringType!));
                        named.AddRange(called.GetParameters().Select(p => (where, p.ParameterType)));
                        if (called is MethodInfo { ReturnType: var returned }) named.Add((where, returned));
                        if (called.IsGenericMethod) named.AddRange(called.GetGenericArguments().Select(argument => (where, argument)));
                        break;
                }
            }
        Assert.True(inTheConstructor >= 4, "the constructor's code was read: it makes the lock and the table and keeps the identity");

        foreach (var (what, itsType) in named)
            Assert.False(NamesWindows(itsType), what + " names " + itsType + ", a type of Windows' own");
    }

    /// <summary>A type of Windows' own: its namespace, its assembly, or a type it is made of.</summary>
    private static bool NamesWindows(Type t) =>
        (t.Namespace ?? "").StartsWith("Windows.", StringComparison.Ordinal)
        || t.Assembly.GetName().Name is "Microsoft.Windows.SDK.NET" or "WinRT.Runtime"
        || (t.IsGenericType && t.GetGenericArguments().Any(NamesWindows))
        || (t.HasElementType && NamesWindows(t.GetElementType()!));

    /// <summary>FY-m8: the same for the real voice, which App makes at every start-up too: no field, no constructor's
    /// parameter, local or code names a type of Windows' own. Its methods do (they are what speaks), and the check
    /// sees that: so it would see one in the constructor. Read from the type, which makes nothing.</summary>
    [Fact]
    public void TheRealVoice_NamesNoTypeOfWindowsInAFieldOrInItsConstructor()
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var type = typeof(WindowsSpeaker);
        var named = type.GetFields(all).Select(field => (What: "the field " + field.Name, Type: field.FieldType)).ToList();
        var made = type.GetConstructors(all);
        Assert.NotEmpty(made);
        int read = 0;
        foreach (var constructor in made)
        {
            named.AddRange(constructor.GetParameters().Select(p => (What: "the constructor's parameter " + p.Name, Type: p.ParameterType)));
            named.AddRange((constructor.GetMethodBody()?.LocalVariables ?? Array.Empty<LocalVariableInfo>())
                .Select(local => (What: "a local of the constructor", Type: local.LocalType)));
            foreach (var member in NamedInTheCodeOf(constructor))
            {
                read++;
                named.AddRange(TypesOf(member).Select(t => (What: "the code of the constructor", Type: t)));
            }
        }
        Assert.True(read >= 1, "the constructor's code was read: it calls object's");
        foreach (var (what, itsType) in named)
            Assert.False(NamesWindows(itsType), what + " names " + itsType + ", a type of Windows' own");

        // The check is not blind: the voices are read from Windows' own speech, in a method.
        var voices = type.GetMethod(nameof(WindowsSpeaker.Voices))!;
        Assert.Contains(NamedInTheCodeOf(voices).SelectMany(TypesOf), NamesWindows);
    }

    /// <summary>The types a member of a method's code names: itself, its declaring type, what it takes and gives.</summary>
    private static IEnumerable<Type> TypesOf(MemberInfo member)
    {
        switch (member)
        {
            case Type itsType:
                yield return itsType;
                break;
            case FieldInfo field:
                yield return field.DeclaringType!;
                yield return field.FieldType;
                break;
            case MethodBase called:
                yield return called.DeclaringType!;
                foreach (var p in called.GetParameters()) yield return p.ParameterType;
                if (called is MethodInfo { ReturnType: var returned }) yield return returned;
                if (called.IsGenericMethod) foreach (var argument in called.GetGenericArguments()) yield return argument;
                break;
        }
    }

    /// <summary>Every type, method and field the code of a method names: the metadata tokens of its IL, resolved.
    /// Nothing is run and nothing is made.</summary>
    private static IEnumerable<MemberInfo> NamedInTheCodeOf(MethodBase method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>();
        var short1 = new Dictionary<int, System.Reflection.Emit.OpCode>();
        var long2 = new Dictionary<int, System.Reflection.Emit.OpCode>();
        foreach (var field in typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var code = (System.Reflection.Emit.OpCode)field.GetValue(null)!;
            (code.Size == 1 ? short1 : long2)[code.Value & 0xFF] = code;
        }
        var typeArguments = method.DeclaringType!.IsGenericType ? method.DeclaringType.GetGenericArguments() : null;
        var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        for (int at = 0; at < il.Length;)
        {
            var code = il[at] == 0xFE ? long2[il[at + 1]] : short1[il[at]];
            at += code.Size;
            switch (code.OperandType)
            {
                case System.Reflection.Emit.OperandType.InlineNone:
                    break;
                case System.Reflection.Emit.OperandType.ShortInlineBrTarget:
                case System.Reflection.Emit.OperandType.ShortInlineI:
                case System.Reflection.Emit.OperandType.ShortInlineVar:
                    at += 1;
                    break;
                case System.Reflection.Emit.OperandType.InlineVar:
                    at += 2;
                    break;
                case System.Reflection.Emit.OperandType.InlineI8:
                case System.Reflection.Emit.OperandType.InlineR:
                    at += 8;
                    break;
                case System.Reflection.Emit.OperandType.InlineSwitch:
                    at += 4 + 4 * BitConverter.ToInt32(il, at);
                    break;
                case System.Reflection.Emit.OperandType.InlineField:
                case System.Reflection.Emit.OperandType.InlineMethod:
                case System.Reflection.Emit.OperandType.InlineTok:
                case System.Reflection.Emit.OperandType.InlineType:
                    yield return method.Module.ResolveMember(BitConverter.ToInt32(il, at), typeArguments, methodArguments)!;
                    at += 4;
                    break;
                default:        // a branch target, a number, a signature or a text: four bytes
                    at += 4;
                    break;
            }
        }
    }

    /// <summary>RC-m6: three lines of the real notifier that the rules lean on, and that only reading can hold (no
    /// test may run it). A notification pops up only when the ledger says so: without that, the banner rule (at most
    /// every half minute) would do nothing. It ends by itself at the time it is handed: without that, the twelve
    /// hours, and the test notification's one minute, would be for ever. And only a closing BY THE PLAYER is passed
    /// on as a closing: a banner that merely timed out has moved into the Notification Center and is still
    /// there.</summary>
    [Fact]
    public void TheRealNotifier_PopsUpOnlyWhenAsked_LetsANotificationEnd_AndPassesOnOnlyAClosingByThePlayer()
    {
        var code = SourceText.Code("Services", "WindowsToastNotifier.cs");
        Assert.Contains("            SuppressPopup = !content.Banner,\n", code);
        Assert.Contains("            ExpirationTime = new DateTimeOffset(DateTime.SpecifyKind(content.ExpiresUtc, DateTimeKind.Utc)),\n", code);
        int closing = code.IndexOf("private void OnDismissed(ToastNotification sender, ToastDismissedEventArgs args)", StringComparison.Ordinal);
        int reason = code.IndexOf("if (args.Reason != ToastDismissalReason.UserCanceled) return;", closing, StringComparison.Ordinal);
        int passedOn = code.IndexOf("if (LetGo(sender)) Dismissed?.Invoke(sender.Tag);", closing, StringComparison.Ordinal);
        Assert.True(closing > 0 && reason > closing && passedOn > reason, "a closing is passed on only behind the look at why it closed");
    }

    /// <summary>What the real notifier does with Windows' own events, as far as reading it can say (no test may run
    /// it). T5-m8: it lets go of a notification object only when that object is the one kept for its tag, so an
    /// event from a notification that a newer one replaced does not let go of the newer one. T5-I4 (a): a
    /// notification Windows could not show is passed on with its error code and nothing else.</summary>
    [Fact]
    public void TheRealNotifier_LetsGoOfANotificationByItsObject_AndPassesOnWhatWindowsCouldNotShow()
    {
        var code = SourceText.Code("Services", "WindowsToastNotifier.cs");
        Assert.Contains("if (!_shown.TryGetValue(tag, out var kept) || !ReferenceEquals(kept, toast)) return false;", code);
        Assert.Equal(3, code.Split("LetGo(sender)").Length - 1);            // a click, a closing, a failure
        Assert.DoesNotContain("_shown.Remove(sender.Tag)", code);
        Assert.Contains("if (LetGo(sender)) Dismissed?.Invoke(sender.Tag);", code);
        Assert.Contains("toast.Failed += OnFailed;", code);
        Assert.Contains("Failed?.Invoke(args.ErrorCode.HResult);", code);
        Assert.Contains("public bool Blocked() => Notifier().Setting != NotificationSetting.Enabled;", code);
        // FY-m7: Windows' notifier is made OUTSIDE the lock (Windows may be slow to answer, and an event of a
        // notification takes the lock on a thread of Windows'), and the first one published is kept.
        int made = code.IndexOf("    private ToastNotifier Notifier()\n", StringComparison.Ordinal);
        var notifier = code[made..code.IndexOf("\n    }\n", made, StringComparison.Ordinal)];
        Assert.Contains("\n        if (Volatile.Read(ref _notifier) is ToastNotifier made) return made;\n" +
            "        var mine = ToastNotificationManager.CreateToastNotifier(_appId);\n" +
            "        return (ToastNotifier)(Interlocked.CompareExchange(ref _notifier, mine, null) ?? mine);", notifier);
        Assert.DoesNotContain("lock (", notifier);
        Assert.Equal(1, code.Split("CreateToastNotifier(").Length - 1);
    }

    /// <summary>App makes the way and its actions at startup, in the one try of the three ways (FY-m3), tells the way
    /// when a client was looked at, follows the switch at startup, after every settings change and FIRST at the tray's
    /// Exit (FY-m9), stops the way at exit, and clears up when Windows ends the session. At exit and at the session's
    /// end the player's data comes first (FY-m1): the history is written before the voice and the notifications are
    /// stopped or cleared, which can take seconds. Read, because App can't run in a test: whole calls, so that no part
    /// of one can go missing, and the order where the order matters. Read without the lines that are only a comment
    /// (RC-m9): a call that is commented out is no call.</summary>
    [Fact]
    public void App_ShowsThroughItsWays_FollowsTheSwitch_AndStopsAtExit()
    {
        var app = SourceText.Code("App.xaml.cs");
        // What a click does, the hop, and the three things the switch needs to know: App's own parts.
        const string actions =
            "            _notificationActions = new NotificationActions(() => _isShuttingDown, () => _settings.LoadedSuccessfully,\n" +
            "                () => _settings.Settings.WindowsNotifications, SwitchToCharacter,\n" +
            "                (who, type, length) => SnoozeEvent(who, type, length), _thumbnailManager.ShowTooltipFeedback,\n" +
            "                action => Dispatcher.BeginInvoke(action), LocalizationService.Str);\n";
        // (The two names are put together here so that this file does not hold what the test above looks for.)
        const string registration =
            "            _notificationRegistration = new NotificationRegistration(new User" + "Registry(), () => NotificationIcon.Ensure(AppPaths.ConfigDir), LogError,\n" +
            "                () => NotificationIcon.Remove(AppPaths.ConfigDir));\n";
        // T5-I3: the place is "Left behind"'s own (where the others went) and nothing else: no system of the character.
        const string way =
            "            _notificationsWay = new NotificationsWay(new WindowsToast" + "Notifier(NotificationRegistration.AppId),\n" +
            "                entry => NotificationsWay.Texts(entry, AlertHub.EventDisplayName, (who, type) => _stragglerAlerts?.PlaceOf(who, type), LocalizationService.Str),\n" +
            "                _notificationActions.SwitchTo, _notificationActions.Snooze, _notificationActions.OnWindowThread, LogError);\n";
        // Added to the ways and told of looks and mutes BEFORE the switch is followed (the follow-up may show something).
        const string wiring =
            "            _alertWays.Add(_notificationsWay);\n" +
            "            _thumbnailManager.Attention.Looked += _notificationsWay.Looked;\n" +
            "            _thumbnailManager.AlertMuted += _notificationsWay.Muted;\n" +
            "            FollowNotifications(starting: true);\n";
        Assert.Contains(actions + registration + way + wiring, app);
        // FY-m3: the three ways are made in ONE try, which reports a failure by its type and lets the start-up go on.
        int tryAt = app.IndexOf("\n            try\n            {\n            _speaker = new WindowsSpeaker();\n", StringComparison.Ordinal);
        int made = app.IndexOf(actions + registration + way + wiring, StringComparison.Ordinal);
        int enlarge = app.IndexOf("\n            _alertWays.Add(_thumbnailManager.Enlarge);\n            }\n            catch (Exception ex)\n            {\n" +
            "                LogError(AlertWays.Failure(\"Alert ways: making them at start-up\", ex));\n            }\n", StringComparison.Ordinal);
        int handler = app.IndexOf("_logMonitor.AlertTriggered += (charName, alertType, severity) =>", StringComparison.Ordinal);
        Assert.True(tryAt > 0 && made > tryAt && enlarge > made && handler > enlarge, "the three ways stand in one try, before the alert handler");
        Assert.Equal(1, app.Split("_alertWays.Add(_thumbnailManager.Enlarge);").Length - 1);
        // FY-m1: at the session's end the history is written first, and the Notification Center cleared behind it.
        int historyAtEnd = app.IndexOf("            SessionEnding += (_, _) => _alertHistory?.Flush(TimeSpan.FromSeconds(2));\n", StringComparison.Ordinal);
        int clearAtEnd = app.IndexOf("            SessionEnding += (_, _) => _notificationsWay?.SessionEnding();\n", StringComparison.Ordinal);
        Assert.True(historyAtEnd > 0 && clearAtEnd > historyAtEnd, "at the session's end the history is written before the notifications are cleared");
        // P96: and the settings are written before the history (AppWiringTests holds the handler itself).
        int settingsAtEnd = app.IndexOf("            SessionEnding += (_, _) => _settings?.Flush();\n", StringComparison.Ordinal);
        Assert.True(settingsAtEnd > 0 && settingsAtEnd < historyAtEnd, "at the session's end the settings are written before the history");
        Assert.Equal(4, app.Split("SessionEnding += ").Length - 1);         // the run marker, the settings, the history, the notifications
        Assert.Equal(1, app.Split("_notificationsWay?.Stop();").Length - 1);       // the exit, and nowhere else

        Assert.Contains(
            "        if (_notificationsWay == null || _notificationRegistration == null) return;\n" +
            "        _notificationActions?.Follow(_notificationsWay, _notificationRegistration, starting);\n", app);
        int live = app.IndexOf("Action applyLiveSettings = () =>", StringComparison.Ordinal);
        Assert.Contains("FollowNotifications();", app[live..app.IndexOf("\n        };", live, StringComparison.Ordinal)]);

        // At exit: the history is written first (FY-m1); then the voice, then the notifications, and only then are
        // the log monitor and the thumbnails gone, whose alerts and looks the way is told of.
        int exit = app.IndexOf("protected override void OnExit(", StringComparison.Ordinal);
        int data = app.IndexOf("\n        _alertHistory?.Flush(TimeSpan.FromSeconds(2));\n", exit, StringComparison.Ordinal);
        int voice = app.IndexOf("_spokenWay?.Stop();", exit, StringComparison.Ordinal);
        int stop = app.IndexOf("_notificationsWay?.Stop();", exit, StringComparison.Ordinal);
        int monitor = app.IndexOf("_logMonitor?.Dispose();", exit, StringComparison.Ordinal);
        int thumbnails = app.IndexOf("_thumbnailManager?.Dispose();", exit, StringComparison.Ordinal);
        Assert.True(exit > 0 && exit < data && data < voice && voice < stop && stop < monitor && stop < thumbnails,
            "OnExit writes the history, stops the voice, then the notifications, and only then lets go of the log monitor and the thumbnails");
        // FY-m9: the tray's Exit follows the switch before anything else, while that is still allowed.
        Assert.Contains("    private void ExitApplication()\n    {\n        FollowNotifications();\n        _isShuttingDown = true;\n", app);

        // The settings window is handed the card's question and its test.
        Assert.Contains("                    NotificationsBlocked = NotificationsBlocked,\n", app);
        Assert.Contains("                    TestNotification = ShowTestNotification,\n", app);
        // RC-m5: and hands the card the answer, whether Windows was asked for the test.
        Assert.Contains("    private bool ShowTestNotification()\n", app);
        Assert.Contains("        return _notificationActions?.ShowTest(_notificationsWay, _notificationRegistration, DateTime.UtcNow) ?? false;\n", app);
        Assert.Contains("            ? _notificationActions.Blocked(_notificationsWay, _notificationRegistration)\n", app);

        Assert.DoesNotContain("_trayAlertChar", app);
        Assert.DoesNotContain("_trayAlertHwnd", app);
    }

    // ── a mute or a snooze takes a client's notifications away (IDEAS P86) ───

    /// <summary>A snooze of one event takes that client's notification of that event away from Windows, and only that
    /// one: the other event and the other client stay, and nothing is shown or snoozed by it.</summary>
    [Fact]
    public async Task ASnoozedEvent_TakesThatClientsNotificationOfThatEventAway_AndNothingElse()
    {
        var rig = new Rig();
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        rig.Way.Raised(rig.Notice(A, "decloak"), rig.Settings);
        rig.Way.Raised(rig.Notice(B, "attack"), rig.Settings);
        await rig.Idle();

        rig.Way.Snoozed(A.ToUpperInvariant(), "attack");
        await rig.Idle();
        Assert.Equal(new[] { "show n1", "show n2", "show n3", "remove n1" }, rig.Shown());
        Assert.Equal(2, rig.Way.Ledger.Entries);
        rig.Way.Snoozed(A, "attack");                           // nothing of it is left
        rig.Way.Snoozed("", "attack");
        await rig.Idle();
        Assert.Equal(4, rig.Shown().Count);
        Assert.Empty(rig.Did);                                  // the way snoozes nothing itself
        Assert.Empty(rig.Failed);

        // The pair comes again after its snooze ran out: a fresh notification, counted from one.
        rig.Way.Raised(rig.Notice(A, "attack", seconds: 900), rig.Settings);
        await rig.Idle();
        Assert.Equal("show n4", rig.Shown().Last());
    }

    /// <summary>A mute takes every notification of that client away, from the Notification Center too, and leaves the
    /// others'. A way that has stopped asks Windows nothing.</summary>
    [Fact]
    public async Task AMutedClient_LosesAllItsNotifications_AndTheOthersStay()
    {
        var rig = new Rig();
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        rig.Way.Raised(rig.Notice(A, "decloak"), rig.Settings);
        rig.Way.Raised(rig.Notice(B, "attack"), rig.Settings);
        await rig.Idle();

        rig.Way.Muted(A);
        await rig.Idle();
        Assert.Equal(new[] { "show n1", "show n2", "show n3", "remove n1", "remove n2" }, rig.Shown());
        Assert.Equal(1, rig.Way.Ledger.Entries);
        rig.Way.Muted(A);
        rig.Way.Muted("");
        await rig.Idle();
        Assert.Equal(5, rig.Shown().Count);                     // nothing more is asked of Windows

        rig.Way.Stop();
        int asked = rig.Shown().Count;
        rig.Way.Muted(B);
        rig.Way.Snoozed(B, "attack");
        await rig.Idle();
        Assert.Equal(asked, rig.Shown().Count);
        Assert.Empty(rig.Failed);
    }

    /// <summary>A notification that is still waiting for the pump when its client is muted is never shown.</summary>
    [Fact]
    public async Task AMuteBeforeWindowsWasAsked_ShowsNothingOfThatClient()
    {
        var rig = new Rig();
        rig.Windows.HeldAt = "show n1";                         // the pump is inside Windows with the first one
        rig.Way.Raised(rig.Notice(B, "attack"), rig.Settings);
        await Within(rig.Windows.Entered.Task);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);  // waits behind it
        rig.Way.Muted(A);
        rig.Windows.Release.Set();
        await rig.Idle();
        Assert.DoesNotContain("show n2", rig.Shown());
        Assert.False(rig.Windows.GaveUpWaiting);
    }

    /// <summary>The picture file goes after the key when the switch is off: key first, picture second, at the start
    /// and after every switching off, and not while the feature is on.</summary>
    [Fact]
    public async Task SwitchingOff_RemovesTheKeyAndThenThePicture()
    {
        var rig = new Rig();
        var registration = new NotificationRegistration(rig.Registry, () => "picture", removeIcon: () => { lock (rig.Log) rig.Log.Add("picture removed"); });
        rig.Way.Follow(true, registration);
        await rig.Idle();
        Assert.DoesNotContain("picture removed", rig.Log);
        rig.Way.Follow(false, registration);
        int key = rig.Log.IndexOf("registry: delete");
        Assert.True(key > 0);
        Assert.Equal("picture removed", rig.Log[key + 1]);
        rig.Way.Follow(false, registration);                    // a settings change with the switch still off
        Assert.Single(rig.Log, "picture removed");
    }

    /// <summary>The picture file is the one file of that name in the folder it is handed, taken away; nothing else of the
    /// folder, no folder of that name, and nothing through a link. A temp folder here.</summary>
    [Fact]
    public void TheIcon_IsTakenAway_AsTheOneFileOfThatName_AndNeverThroughALink()
    {
        using var dir = new TempDir();
        var path = NotificationIcon.Ensure(dir.Path)!;
        File.WriteAllText(dir.File("settings.json"), "kept");
        Directory.CreateDirectory(dir.File("Sounds"));
        File.WriteAllText(Path.Combine(dir.File("Sounds"), NotificationIcon.FileName), "kept, another folder's");
        Assert.True(NotificationIcon.Remove(dir.Path));
        Assert.False(File.Exists(path));
        Assert.Equal("kept", File.ReadAllText(dir.File("settings.json")));
        Assert.True(File.Exists(Path.Combine(dir.File("Sounds"), NotificationIcon.FileName)));
        Assert.False(NotificationIcon.Remove(dir.Path));        // nothing left to take

        Directory.CreateDirectory(path);                         // a FOLDER of that name is no picture
        Assert.False(NotificationIcon.Remove(dir.Path));
        Assert.True(Directory.Exists(path));

        using var linked = new TempDir();
        var inLinked = NotificationIcon.Ensure(linked.Path)!;
        Assert.False(NotificationIcon.Remove(linked.Path, isLink: _ => true));
        Assert.False(NotificationIcon.Remove(linked.Path, isLink: place => place == linked.Path));                              // only the folder is a link
        Assert.False(NotificationIcon.Remove(linked.Path, isLink: place => place == linked.File(NotificationIcon.FileName)));    // only the file's place is
        Assert.True(File.Exists(inLinked));
        Assert.False(NotificationIcon.Remove(Path.Combine(linked.Path, "no such folder")));
        Assert.False(NotificationIcon.Remove(""));
        Assert.True(NotificationIcon.Remove(linked.Path));       // and without a link it goes
        Assert.False(File.Exists(inLinked));
    }

    /// <summary>App tells the way of a snooze in the one place that snoozes (and by one wiring line for the settings page's Add row), and of a mute through the manager's event,
    /// with the way's own methods and no logic of its own; the registration is handed the picture's removal.</summary>
    [Fact]
    public void App_TellsTheWayOfASnoozeAndOfAMute_InOnePlaceEach()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("\n    private void SnoozeEvent(string character, string alertType, TimeSpan? length)\n    {\n" +
            "        _snoozes.Snooze(character, alertType, length);\n        _thumbnailManager?.PutBackForASnooze(character);\n" +
            "        _notificationsWay?.Snoozed(character, alertType);\n    }\n", app);
        Assert.Equal(1, app.Split("_snoozes.Snooze(").Length - 1);
        Assert.Equal(2, app.Split("_notificationsWay?.Snoozed(").Length - 1);       // SnoozeEvent, and the settings page's Add row (SnoozeStarted)
        Assert.Contains("                    SnoozeStarted = (who, type) => { _notificationsWay?.Snoozed(who, type); _thumbnailManager?.PutBackForASnooze(who); },\n", app);
        Assert.Equal(1, app.Split("_thumbnailManager.AlertMuted += _notificationsWay.Muted;").Length - 1);
        Assert.Equal(1, app.Split("NotificationIcon.Remove(").Length - 1);
        Assert.DoesNotContain("Ledger", app);                  // App holds none of the way's logic
    }
}
