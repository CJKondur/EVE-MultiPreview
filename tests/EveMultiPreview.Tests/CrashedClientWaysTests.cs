using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using static EveMultiPreview.Tests.Waits;

namespace EveMultiPreview.Tests;

/// <summary>Plan 20, P118 and P119. A client that crashed has no window: its "Client closed unexpectedly" alert is spoken
/// and a Windows notification too (naming the character, with no "Switch to" button and nothing to click through to),
/// it enlarges nothing, and the gates (mute, snooze, group choice, do-not-disturb) apply to those two ways as to the
/// others. A crash seen before the straggler alerts exist at start-up is held and told once.</summary>
public class CrashedClientWaysTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two";
    private const string Closed = "client_closed";
    private static readonly DateTime Noon = new(2026, 10, 29, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Voice : ISpeaker
    {
        public readonly List<string> Said = new();
        public IReadOnlyList<SpeechVoice> Voices() => Array.Empty<SpeechVoice>();
        public SpeechVoice? DefaultVoice() => null;
        public Task SayAsync(string text, string voiceId, int volume, CancellationToken stop)
        {
            lock (Said) Said.Add(text);
            return Task.CompletedTask;
        }
    }

#pragma warning disable CS0067
    private sealed class Notifier : IToastNotifier
    {
        public readonly List<NotificationContent> Shown = new();
        public void Show(NotificationContent content) { lock (Shown) Shown.Add(content); }
        public void Remove(string tag) { }
        public void Clear() { }
        public bool Blocked() => false;
        public void Click(string arguments) => Clicked?.Invoke(arguments);
        public event Action<string>? Clicked;
        public event Action<string>? Dismissed;
        public event Action<int>? Failed;
    }
#pragma warning restore CS0067

    /// <summary>App's wiring of an alert to its ways, with recorders for the devices: the dispatcher's gates, App's
    /// "is that client in front" question, the character the crashed client's alert is raised for, and the three
    /// further ways that have something to do with a window (spoken, notification, enlarged).</summary>
    private sealed class Rig
    {
        public readonly Voice Speaker = new();
        public readonly Notifier Windows = new();
        public readonly AppSettings S = new()
        {
            SpeakAlerts = true, SpeakAlertsFrom = 2, WindowsNotifications = true, WindowsNotificationsFrom = 2,
            EnlargeOnAlert = true, EnlargeOnAlertFrom = 2, AlertHubEnabled = true, SuppressAlertHubToastForActiveClient = true,
        };
        public readonly AlertAttention Attention = new(() => Noon);
        public readonly AlertEnlarge Enlarge = new();
        public readonly List<string> Switched = new();
        public readonly List<Exception> Failed = new();
        public readonly HashSet<string> Muted = new(), Snoozed = new(), GroupOff = new();
        public bool SoundsHeld;     // do-not-disturb
        /// <summary>The voice's gather wait ends when this does: a test that must act between the alert and the voice's turn holds it.</summary>
        public Task Gate = Task.CompletedTask;
        public string? Closing;
        public int Toasts, Sounds;
        public DateTime Now = Noon;
        public readonly SpokenWay Spoken;
        public readonly NotificationsWay Notified;
        public readonly AlertTargets Targets;

        /// <summary>The windows of the clients that are open; a crashed client's is gone.</summary>
        public readonly Dictionary<string, IntPtr> Open = new() { [B] = (IntPtr)200 };

        public Rig()
        {
            S.SeverityTrayNotify["critical"] = true;
            var ways = new AlertWays(Failed.Add, () => Now);
            Spoken = new SpokenWay(Speaker, () => S, (_, _) => SoundsHeld, key => "event " + key, (_, english) => english, () => "en", Failed.Add,
                () => Now, (wait, stop) =>
                {
                    if (wait == SpokenWay.Longest) return Task.Delay(Timeout.Infinite, stop);    // the voice's longest time: never over here
                    return Gate.ContinueWith(_ => { Now += wait; }, TaskScheduler.Default);
                },
                stillWanted: alert => !Muted.Contains(alert.Character) && !Snoozed.Contains(alert.Character)
                    && AlertWays.StillUnseen(alert, Attention.Has));
            Notified = new NotificationsWay(Windows,
                e => NotificationsWay.Texts(e, key => "event " + key, (_, _) => null, (_, english) => english),
                who => Switched.Add(who), (_, _, _) => { }, action => action(), Failed.Add);
            ways.Add(Spoken);
            ways.Add(Notified);
            ways.Add(Enlarge);
            Targets = new AlertTargets
            {
                IsOn = (who, _) => !GroupOff.Contains(who),
                ActiveCharacters = () => ClientExits.WithClosing(Open.Keys, Closing),
                IsMuted = Muted.Contains,
                IsSnoozed = (who, _) => Snoozed.Contains(who),
                WindowOf = who => Open.GetValueOrDefault(who),
                ForegroundWindow = () => (IntPtr)999,
                Unseen = (who, type, severity) => ThumbnailManager.NoteUnseen(Attention, who, type, severity, Hwnd, () => (IntPtr)999),
                Toast = (_, _, _, _) => Toasts++,
                Sound = (_, _, _) => Sounds++,
                Ways = (who, type, severity, raised) => ways.Raised(S, who, type, severity,
                    () => ThumbnailManager.InFront(Hwnd(who), (IntPtr)999) || !Attention.Has(who), raised,
                    clientGone: type == Closed && ClientExits.IsClosing(Closing, who)),
            };
        }

        private IntPtr Hwnd(string who) => Open.GetValueOrDefault(who);

        public AlertOutcome Crash(string who)
        {
            Closing = who;
            try { return AlertDispatcher.Dispatch(S, Targets, who, Closed, "critical", Now); }
            finally { Closing = null; }
        }

        public AlertOutcome Alert(string who, string type = "attack") => AlertDispatcher.Dispatch(S, Targets, who, type, "critical", Now);

        public async Task Settle()
        {
            await Within(Spoken.Pump.Idle);
            await Within(Notified.Pump.Idle);
        }
    }

    // ── P118 ─────────────────────────────────────────────────────────────────

    /// <summary>The alert of a client whose window is gone: toast and sound once, spoken with the character's name, one
    /// notification naming it with no button, and nothing enlarged. No window handle, and nothing throws.</summary>
    [Fact]
    public async Task ACrashedClient_IsSpokenAndNotified_ByName_WithNoSwitchButton_AndEnlargesNothing()
    {
        var rig = new Rig();
        Assert.Equal(AlertOutcome.Shown, rig.Crash(A));
        await rig.Settle();

        Assert.Equal(1, rig.Toasts);
        Assert.Equal(1, rig.Sounds);
        Assert.Contains(A, Assert.Single(rig.Speaker.Said));
        var shown = Assert.Single(rig.Windows.Shown);
        Assert.Contains(A, shown.Xml);
        Assert.DoesNotContain("<action", shown.Xml);                 // no "Switch to", and no "Snooze": a notification with no action
        Assert.DoesNotContain("Switch to", shown.Xml);
        Assert.False(rig.Enlarge.Any);                               // nothing to enlarge
        Assert.False(rig.Enlarge.Holds(A));
        Assert.Empty(rig.Failed);
    }

    /// <summary>The same two ways for a client that is open still speak with a button on the notification: the test above
    /// is about the gone client and not about everything.</summary>
    [Fact]
    public async Task AnOpenClientInTheBackground_StillGetsItsButtons_AndItsEnlargement()
    {
        var rig = new Rig();
        Assert.Equal(AlertOutcome.Shown, rig.Alert(B));
        await rig.Settle();
        Assert.Contains(B, Assert.Single(rig.Speaker.Said));
        Assert.Contains("<action", Assert.Single(rig.Windows.Shown).Xml);
        Assert.True(rig.Enlarge.Holds(B));
    }

    /// <summary>Only the character whose client is being closed counts as gone: an alert of another character raised
    /// at the same time keeps its buttons, and the same character's later alert, once its client is open again.</summary>
    [Fact]
    public async Task GoneIsOnlyTheCharacterBeingClosed_AndOnlyWhileItsAlertIsRaised()
    {
        Assert.True(ClientExits.IsClosing("fixture alpha", A));       // case aside, as WithClosing
        Assert.False(ClientExits.IsClosing(null, A));
        Assert.False(ClientExits.IsClosing("", A));
        Assert.False(ClientExits.IsClosing(B, A));

        var rig = new Rig();
        rig.Open[A] = (IntPtr)100;                                // logged in again
        rig.Closing = B;
        rig.Alert(A);                                                 // raised while B's end is told: A is no gone client
        rig.Closing = null;
        await rig.Settle();
        Assert.Contains("<action", Assert.Single(rig.Windows.Shown).Xml);
        Assert.True(rig.Enlarge.Holds(A));
    }

    /// <summary>Final fix wave: a log alert of ANOTHER event for the character whose end is being told (it lands on the log
    /// thread in that instant and passes the same gate) is no gone client's alert: it keeps its button and its enlargement.</summary>
    [Fact]
    public async Task AnotherEventForTheClosingCharacter_IsNotGone()
    {
        var rig = new Rig();
        rig.Open[A] = (IntPtr)100;                                // the character is there (logged in again, or the alert is a log one)
        rig.Closing = A;
        rig.Alert(A, "attack");                                   // not the crash event
        rig.Closing = null;
        await rig.Settle();
        Assert.Contains("<action", Assert.Single(rig.Windows.Shown).Xml);
        Assert.True(rig.Enlarge.Holds(A));
    }

    /// <summary>The click on the body of a notification for a gone client switches to nothing; on a notification for an
    /// open client it switches, as it always did.</summary>
    [Fact]
    public async Task AClickOnAGoneClientsNotification_SwitchesToNothing()
    {
        var rig = new Rig();
        rig.Crash(A);
        rig.Alert(B);
        await rig.Settle();
        Assert.Equal(2, rig.Windows.Shown.Count);
        string gone = rig.Windows.Shown.Single(c => c.Xml.Contains(A)).Tag, open = rig.Windows.Shown.Single(c => c.Xml.Contains(B)).Tag;
        rig.Windows.Click("go:" + gone);
        Assert.Empty(rig.Switched);
        rig.Windows.Click("go:" + open);
        Assert.Equal(new[] { B }, rig.Switched);
    }

    /// <summary>Each gate that holds the alert's other ways holds these two: the dispatcher's (group choice, mute,
    /// snooze, no window and not closing) before any way, and do-not-disturb at the voice. Each case can fail: with
    /// the gate removed the voice or the notification would have something.</summary>
    [Theory]
    [InlineData("group")]
    [InlineData("mute")]
    [InlineData("snooze")]
    public async Task TheGates_HoldACrashedClientsAlert_AsTheyHoldAnyOther(string gate)
    {
        var rig = new Rig();
        switch (gate)
        {
            case "group": rig.GroupOff.Add(A); break;
            case "mute": rig.Muted.Add(A); break;
            default: rig.Snoozed.Add(A); break;
        }
        var outcome = rig.Crash(A);
        await rig.Settle();
        Assert.Equal(gate == "group" ? AlertOutcome.Off : gate == "mute" ? AlertOutcome.Muted : AlertOutcome.Snoozed, outcome);
        Assert.Empty(rig.Speaker.Said);
        Assert.Empty(rig.Windows.Shown);
        Assert.Equal(0, rig.Toasts + rig.Sounds);
    }

    [Fact]
    public async Task DoNotDisturb_SilencesTheVoice_ForACrashedClient()
    {
        var rig = new Rig { SoundsHeld = true };
        rig.Crash(A);
        await rig.Settle();
        Assert.Empty(rig.Speaker.Said);
    }

    /// <summary>Between the alert and the voice's turn the player may mute the character or snooze the event: a gone
    /// client's sentence is let go then too. (The voice asked "has the player looked at it", which is false for a
    /// client that has no window; for a gone client that question is no question.)</summary>
    [Fact]
    public async Task MutedBeforeTheVoicesTurn_TheCrashedClientsSentenceIsLetGo()
    {
        var hold = new TaskCompletionSource();
        var rig = new Rig { Gate = hold.Task };
        rig.Crash(A);
        rig.Muted.Add(A);
        hold.SetResult();
        await rig.Settle();
        Assert.Empty(rig.Speaker.Said);
    }

    /// <summary>Without the gone flag the attention table, which holds nothing for a client without a window, would let
    /// the voice drop the sentence: the helper App hands the voice reads the flag first.</summary>
    [Fact]
    public void StillUnseen_IsTrueForAGoneClient_AndAsksTheTableOtherwise()
    {
        var gone = new AlertNotice(Noon, A, Closed, "critical", false) { ClientGone = true };
        var open = new AlertNotice(Noon, A, "attack", "critical", false);
        Assert.True(AlertWays.StillUnseen(gone, _ => false));
        Assert.False(AlertWays.StillUnseen(open, _ => false));
        Assert.True(AlertWays.StillUnseen(open, who => who == A));
    }

    /// <summary>AlertWays does not ask the question "is that client in front" for a gone client (its answer, "no
    /// window, nothing unseen", reads as "in front"), and tells every way it is gone and not in front.</summary>
    [Fact]
    public void AlertWays_TellsAGoneClient_AsNotInFront_AndWithoutAskingTheQuestion()
    {
        var ways = new AlertWays(utcNow: () => Noon);
        var got = new List<AlertNotice>();
        ways.Add(new Recorder(got));
        int asked = 0;
        ways.Raised(new AppSettings(), A, Closed, "critical", () => { asked++; return true; }, clientGone: true);
        ways.Raised(new AppSettings(), A, "attack", "critical", () => { asked++; return true; });
        Assert.Equal(1, asked);
        Assert.True(got[0].ClientGone);
        Assert.False(got[0].ClientInFront);
        Assert.False(got[1].ClientGone);
        Assert.True(got[1].ClientInFront);
    }

    private sealed class Recorder : IAlertWay
    {
        private readonly List<AlertNotice> _got;
        public Recorder(List<AlertNotice> got) => _got = got;
        public bool IsOn(AppSettings s) => true;
        public void Raised(AlertNotice notice, AppSettings s) => _got.Add(notice);
    }

    /// <summary>App cannot run in a test: the lines that hand the flag and the question to the ways.</summary>
    [Fact]
    public void App_HandsTheClosingCharacterToTheWays_AndTheVoiceKeepsAGoneClientsSentence()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("clientGone: alertType == ClientWatch.ClosedEvent && ClientExits.IsClosing(_closingCharacter, charName)),", app);
        Assert.Contains("&& AlertWays.StillUnseen(alert, _thumbnailManager.Attention.Has));", app);
        var enlarge = SourceText.Code("Services", "AlertEnlarge.cs");
        Assert.Contains("notice.ClientGone", enlarge);              // a gone client's alert enlarges nothing, by its own rule
    }

    [Fact]
    public void ACrashedClient_NeverEnlargesAnything_EvenWhenEnlargingIsOn()
    {
        var rig = new Rig();
        rig.Enlarge.Raised(new AlertNotice(Noon, A, Closed, "critical", false) { ClientGone = true }, rig.S);
        Assert.False(rig.Enlarge.Any);
        rig.Enlarge.Raised(new AlertNotice(Noon, A, Closed, "critical", false), rig.S);   // the same alert of a client that is there
        Assert.True(rig.Enlarge.Any);
    }

    // ── P119 ─────────────────────────────────────────────────────────────────

    private sealed class Proc : IClientProcess
    {
        public bool Ended;
        public uint Code = 0xC0000005;
        public bool Exited(out uint exitCode) { exitCode = Code; return Ended; }
        public bool End() => false;
        public void Dispose() { }
    }

    /// <summary>A client that crashes after the probe has begun to hold it and before the straggler alerts exist is
    /// told once when they do (and not before, and not twice). The sequence is App's: each probe (ClientExits.Look)
    /// hands its exits to LookAtClients, which hands them to the backlog with whether the alerts exist yet.</summary>
    [Fact]
    public void ACrashBeforeTheAlertsExist_IsHeldAndToldOnce_WhenTheyDo()
    {
        var proc = new Proc();
        var exits = new ClientExits(_ => proc);
        var backlog = new ClientExitBacklog();
        var told = new List<ClientExit>();
        void Probe(bool alertsExist) => told.AddRange(backlog.Take(exits.Look(), alertsExist));

        exits.Track(4242, A);
        Probe(alertsExist: false);                  // 1 s: nothing has happened
        proc.Ended = true;                          // the client crashes in the first seconds
        Probe(alertsExist: false);                  // the alerts do not exist yet: held
        Assert.Empty(told);
        Assert.Equal(1, backlog.Held);
        Probe(alertsExist: true);                   // they do: told
        var one = Assert.Single(told);
        Assert.Equal(A, one.Character);
        Assert.True(one.Unexpected);
        Probe(alertsExist: true);
        Probe(alertsExist: true);
        Assert.Single(told);                        // once
        Assert.Equal(0, backlog.Held);
    }

    /// <summary>Once the alerts exist nothing is held: an exit is told by the probe that sees it, at once and once.</summary>
    [Fact]
    public void AfterTheAlertsExist_AnExitIsTold_ByTheProbeThatSeesIt()
    {
        var backlog = new ClientExitBacklog();
        var exit = new ClientExit(1, A, 0xC0000005, false);
        Assert.Equal(new[] { exit }, backlog.Take(new[] { exit }, alertsExist: true));
        Assert.Empty(backlog.Take(Array.Empty<ClientExit>(), alertsExist: true));
        Assert.Equal(0, backlog.Held);
    }

    /// <summary>Held exits come out before the ones a later probe saw, in the order they happened; a backlog is bounded.</summary>
    [Fact]
    public void TheBacklog_KeepsTheOrder_AndIsBounded()
    {
        var backlog = new ClientExitBacklog();
        for (int i = 1; i <= ClientExitBacklog.Most + 5; i++) backlog.Take(new[] { new ClientExit(i, "Fixture " + i, 1, false) }, alertsExist: false);
        Assert.Equal(ClientExitBacklog.Most, backlog.Held);
        var late = new ClientExit(999, B, 1, false);
        var told = backlog.Take(new[] { late }, alertsExist: true);
        Assert.Equal(ClientExitBacklog.Most + 1, told.Count);
        Assert.Equal(6, told[0].Pid);                // the five oldest were let go
        Assert.Equal(late, told[^1]);
    }

    /// <summary>Final fix wave: an exit that would not be told as a crash (a client the player quit, one MultiPreview ended,
    /// one that never had a character) is not held, so it takes none of the 32 places a crash needs.</summary>
    [Fact]
    public void TheBacklog_HoldsOnlyExitsThatAreToldAsACrash()
    {
        var backlog = new ClientExitBacklog();
        for (int i = 1; i <= ClientExitBacklog.Most * 2; i++)
            backlog.Take(new[] { new ClientExit(i, "Fixture " + i, 0, false) }, alertsExist: false);        // the player quit EVE
        backlog.Take(new[] { new ClientExit(900, A, 1, true) }, alertsExist: false);                       // MultiPreview ended it
        backlog.Take(new[] { new ClientExit(901, "", 1, false) }, alertsExist: false);                     // no character yet
        Assert.Equal(0, backlog.Held);

        var crash = new ClientExit(902, A, 0xC0000005, false);
        Assert.Equal(new[] { crash }, backlog.Take(new[] { crash }, alertsExist: false).Concat(backlog.Take(Array.Empty<ClientExit>(), alertsExist: true)));
        Assert.Equal(0, backlog.Held);
    }

    /// <summary>Final fix wave: a notification entry's Gone follows the alert that last touched it, through every branch of
    /// the ledger: new, counted on, and back after the player closed it. A crash alert has no button on any of them; an
    /// alert of an open client that counts the same entry on has its buttons again.</summary>
    [Fact]
    public void TheGoneFlag_FollowsTheLastAlert_ThroughTheEntryThatCountsOn_AndTheOneThatComesBack()
    {
        var n = new AlertNotifications();
        AlertNotice Alert(double seconds, bool gone) => new(Noon.AddSeconds(seconds), A, Closed, "critical", false) { ClientGone = gone };
        NotificationTexts Texts(AlertNotifications.Entry e) => new(e.Character, e.EventKey, null, "Switch to", "Snooze");
        string tag = "";
        string Raise(double seconds, bool gone)
        {
            Assert.True(n.Raised(Alert(seconds, gone), true, 0, Texts));
            string? xml = null;
            while (n.NextWork() is { } work)
                if (work.What == NotifierWork.Kind.Show) { xml = work.Content!.Xml; tag = work.Content.Tag; }
            return Assert.IsType<string>(xml);
        }

        Assert.DoesNotContain("<action", Raise(0, gone: true));                 // new
        Assert.DoesNotContain("<action", Raise(40, gone: true));                // counts on
        Assert.NotNull(n.Dismissed(tag));
        Assert.DoesNotContain("<action", Raise(80, gone: true));                // comes back
        Assert.Contains("<action", Raise(120, gone: false));                    // counts on, an open client's alert now
        Assert.NotNull(n.Dismissed(tag));
        Assert.DoesNotContain("<action", Raise(160, gone: true));               // comes back as a crash's
    }

    /// <summary>The whole way for the early crash: the alert reaches the toast and the sound exactly once, spoken and
    /// notified, with the window gone.</summary>
    [Fact]
    public async Task TheEarlyCrash_ReachesEveryWayExactlyOnce()
    {
        var rig = new Rig();
        var backlog = new ClientExitBacklog();
        var exit = new ClientExit(1, A, 0xC0000005, false);
        foreach (var e in backlog.Take(new[] { exit }, alertsExist: false)) rig.Crash(e.Character);
        Assert.Equal(0, rig.Toasts);
        foreach (var e in backlog.Take(Array.Empty<ClientExit>(), alertsExist: true)) rig.Crash(e.Character);
        foreach (var e in backlog.Take(Array.Empty<ClientExit>(), alertsExist: true)) rig.Crash(e.Character);
        await rig.Settle();
        Assert.Equal(1, rig.Toasts);
        Assert.Equal(1, rig.Sounds);
        Assert.Single(rig.Speaker.Said);
        Assert.Single(rig.Windows.Shown);
    }

    /// <summary>Read: LookAtClients hands the exits to the backlog before the check that the alerts exist.</summary>
    [Fact]
    public void App_HoldsTheExitsItCannotYetTell()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("private readonly ClientExitBacklog _exitBacklog = new();", app);
        int look = app.IndexOf("private void LookAtClients(", StringComparison.Ordinal);
        var body = app[look..app.IndexOf("\n    }", look, StringComparison.Ordinal)];
        int taken = body.IndexOf("var due = _exitBacklog.Take(exits, _stragglerAlerts != null);", StringComparison.Ordinal);
        Assert.True(taken > 0 && taken < body.IndexOf("if (_stragglerAlerts == null) return;", StringComparison.Ordinal));
        Assert.Contains("foreach (var exit in due)", body);
    }
}
