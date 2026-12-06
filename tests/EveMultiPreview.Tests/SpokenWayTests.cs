using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using static EveMultiPreview.Tests.Waits;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #26, the voice: spoken alerts are said by a voice behind a seam, one at a time, off the thread that
/// raised the alert; the settings, the voice for each severity and the card. Nothing is spoken by a test.</summary>
public class SpokenWayTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two";
    private static readonly DateTime Noon = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);

    private static readonly SpeechVoice David = new("voice:en-david", "Fixture Voice One", "en-US");
    private static readonly SpeechVoice Zira = new("voice:en-zira", "Fixture Voice Two", "en-US");
    private static readonly SpeechVoice Hedda = new("voice:de-hedda", "Fixture Stimme", "de-DE");

    /// <summary>The voice of a test: it records and makes no sound.</summary>
    private sealed class Recorder : ISpeaker
    {
        public List<SpeechVoice> Installed = new() { David, Zira };
        /// <summary>Windows' default voice. Null: Windows can't say which it is.</summary>
        public SpeechVoice? Default;
        public readonly List<(string Text, string Voice, int Volume)> Said = new();
        /// <summary>What the next SayAsync answers with: null finishes at once.</summary>
        public Func<CancellationToken, Task>? Answer;
        /// <summary>What Windows does when it is asked for its voices: null answers at once.</summary>
        public Func<IReadOnlyList<SpeechVoice>>? OnVoices;
        /// <summary>What SayAsync throws before it hands back a task, as a device that is not there does. Null: nothing.</summary>
        public Exception? Refuses;
        public int AtOnce, Most, Listed, DefaultsAsked;

        public IReadOnlyList<SpeechVoice> Voices()
        {
            Interlocked.Increment(ref Listed);
            return OnVoices?.Invoke() ?? Installed;
        }

        public SpeechVoice? DefaultVoice()
        {
            Interlocked.Increment(ref DefaultsAsked);
            return Default;
        }

        public Task SayAsync(string text, string voiceId, int volume, CancellationToken stop)
        {
            if (Refuses != null) throw Refuses;
            return Say(text, voiceId, volume, stop);
        }

        private async Task Say(string text, string voiceId, int volume, CancellationToken stop)
        {
            lock (Said) Said.Add((text, voiceId, volume));
            Most = Math.Max(Most, Interlocked.Increment(ref AtOnce));
            try
            {
                if (Answer != null) await Answer(stop);
            }
            finally { Interlocked.Decrement(ref AtOnce); }
        }
    }

    /// <summary>The longest time one utterance may take, as most tests have it: it never ends by itself. It ends
    /// when the voice has finished, or when MultiPreview closes.</summary>
    private static Task Never(CancellationToken stop) => Task.Delay(Timeout.Infinite, stop);

    /// <summary>A way with a recorder for a voice and a clock the test owns. The wait for an utterance that is still
    /// gathering passes at once and moves the clock on by what was waited for. The wait for the longest time one
    /// utterance may take is <see cref="Limit"/>: it never ends by itself unless a test hands in one that does, and
    /// then the test says when the twenty seconds are over.</summary>
    private sealed class Rig
    {
        public readonly Recorder Voice = new();
        public readonly AppSettings Settings = new() { SpeakAlerts = true, SpeakAlertsFrom = 2 };
        public readonly List<Exception> Failed = new();
        public DateTime Now = Noon;
        public bool Held;
        /// <summary>Do-not-disturb, asked as App asks it: (settings, severity). Null: <see cref="Held"/> for every severity.</summary>
        public Func<AppSettings, string, bool>? HeldBy;
        public Func<CancellationToken, Task> Limit = Never;
        /// <summary>While set, the wait for a sentence that is still gathering does not end: alerts raised meanwhile
        /// arrive "in the same instant" (<see cref="Together"/>).</summary>
        public TaskCompletionSource? Gate;
        /// <summary>How often the longest time was started.</summary>
        public int Limits;
        /// <summary>"Still wanted?", asked when a sentence's turn comes. Null: yes.</summary>
        public Func<AlertNotice, bool>? StillWanted;
        public readonly List<AlertNotice> AskedAbout = new();
        public bool ReporterThrows;
        public string Language = "en";
        public readonly SpokenWay Way;

        public Rig()
        {
            Way = new SpokenWay(Voice, () => Settings, (s, severity) => HeldBy?.Invoke(s, severity) ?? Held, key => "event " + key, (_, english) => english,
                () => Language,
                ex =>
                {
                    lock (Failed) Failed.Add(ex);
                    if (ReporterThrows) throw new InvalidOperationException("the reporter threw");
                },
                () => Now, (wait, stop) =>
                {
                    if (wait == SpokenWay.Longest)
                    {
                        Interlocked.Increment(ref Limits);
                        return Limit(stop);
                    }
                    var gate = Gate;
                    if (gate != null) return gate.Task.ContinueWith(_ => { Now += wait; }, TaskScheduler.Default);
                    Now += wait;
                    return Task.CompletedTask;
                },
                alert =>
                {
                    lock (AskedAbout) AskedAbout.Add(alert);
                    return StillWanted?.Invoke(alert) ?? true;
                });
        }

        public AlertNotice Notice(string who, string evt, string severity = "critical") => new(Now, who, evt, severity, false);

        /// <summary>The pump has come to rest. No test waits for a time, but the wait is bounded (Waits.Within), so
        /// that a pump that never comes to rest is a red test and not a run that hangs.</summary>
        public Task Idle() => Within(Way.Pump.Idle);
    }

    /// <summary>The voice is the one of the sentence's own severity, Automatic follows MultiPreview's language (and
    /// Windows' default voice where that speaks it), and the volume is the voice volume.</summary>
    [Fact]
    public async Task AnAlert_IsSaid_WithTheVoiceAndTheVolumeOfTheSettings()
    {
        var rig = new Rig { Language = "de" };
        rig.Voice.Installed = new List<SpeechVoice> { David, Zira, Hedda };
        rig.Settings.SpeechVolume = 80;
        rig.Settings.SpeechVoices = SpeechVoiceChoice.Set("", "warning", Zira.Id);
        Assert.True(rig.Way.IsOn(rig.Settings));
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);                      // critical: Automatic, which follows the language
        await rig.Idle();
        rig.Way.Raised(rig.Notice(B, "fleet_invite", "warning"), rig.Settings);     // warning: the voice chosen for warnings
        await rig.Idle();
        Assert.Equal(new[] { (A + ", event attack", Hedda.Id, 80), (B + ", event fleet_invite", Zira.Id, 80) }, rig.Voice.Said);

        rig.Language = "en";
        rig.Voice.Default = Zira;                                                   // Windows' own default voice speaks English too
        rig.Way.Raised(rig.Notice(A, "regroup", "info"), rig.Settings);
        await rig.Idle();
        Assert.Equal((A + ", event regroup", Zira.Id, 80), rig.Voice.Said[^1]);
        Assert.Empty(rig.Failed);
    }

    [Fact]
    public async Task SwitchedOff_NothingIsSaid_AndWhatWaitedIsLetGo()
    {
        var rig = new Rig();
        rig.Settings.SpeakAlerts = false;
        Assert.False(rig.Way.IsOn(rig.Settings));
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        Assert.Empty(rig.Voice.Said);

        // Switched off while an utterance waits: the voice's loop drops it, however the switch was flipped.
        rig.Settings.SpeakAlerts = true;
        rig.Way.Spoken.Raised(rig.Notice(B, "decloak"), SpeechOptions.Of(rig.Settings), 0, false);
        rig.Settings.SpeakAlerts = false;
        rig.Way.Pump.Wake();
        await rig.Idle();
        Assert.Empty(rig.Voice.Said);
        Assert.Equal(0, rig.Way.Spoken.Waiting);
    }

    /// <summary>Review Focus 1: speech is a sound. While do-not-disturb holds an alert's sound, the alert is not
    /// spoken either, and it is not kept for later.</summary>
    [Fact]
    public async Task DoNotDisturb_HoldsSpeech_AsItHoldsTheSound()
    {
        var rig = new Rig { Held = true };
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        Assert.Empty(rig.Voice.Said);
        rig.Held = false;
        rig.Now = Noon.AddMinutes(5);
        rig.Way.Pump.Wake();
        await rig.Idle();
        Assert.Empty(rig.Voice.Said);                       // nothing from the quiet time is said afterwards
    }

    /// <summary>Only one thing is said at a time, whatever arrives meanwhile, and nothing is said on the thread that
    /// raised the alert.</summary>
    [Fact]
    public async Task TwoSentences_AreNeverSaidAtOnce_AndNeverOnTheCallersThread()
    {
        var rig = new Rig();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var speaking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int caller = Environment.CurrentManagedThreadId, speaker = -1;
        rig.Voice.Answer = async _ =>
        {
            speaker = Environment.CurrentManagedThreadId;
            speaking.TrySetResult();
            await release.Task;
        };
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await Within(speaking.Task);                                // the first sentence is being said
        rig.Way.Raised(rig.Notice(A, "decloak"), rig.Settings);
        rig.Way.Raised(rig.Notice(B, "warp_scramble"), rig.Settings);
        Assert.Single(rig.Voice.Said);
        release.SetResult();
        await rig.Idle();
        Assert.Equal(3, rig.Voice.Said.Count);
        Assert.Equal(1, rig.Voice.Most);
        Assert.NotEqual(caller, speaker);
    }

    /// <summary>The last word of a chain of repeats (AlertEscalation.HandOff): the alert is said once more, although
    /// it was said less than half a minute ago.</summary>
    [Fact]
    public async Task TheLastWordOfAChainOfRepeats_IsSaidOnceMore()
    {
        var rig = new Rig();
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        rig.Now = Noon.AddSeconds(10);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);          // within the half minute: not again
        await rig.Idle();
        Assert.Single(rig.Voice.Said);

        rig.Way.HandedOff(new UnseenAlert(Noon, A, "attack", "critical"));
        await rig.Idle();
        Assert.Equal(2, rig.Voice.Said.Count);

        // Not with spoken alerts off, and not through do-not-disturb.
        rig.Held = true;
        rig.Way.HandedOff(new UnseenAlert(Noon, A, "attack", "critical"));
        rig.Held = false;
        rig.Settings.SpeakAlerts = false;
        rig.Way.HandedOff(new UnseenAlert(Noon, A, "attack", "critical"));
        await rig.Idle();
        Assert.Equal(2, rig.Voice.Said.Count);
    }

    /// <summary>What the voice threw is reported and costs that sentence. What is reported is the TYPE of what was
    /// thrown, never its message: the voice was handed a character's name, a message can repeat what it was handed,
    /// App writes what it is told to error_log.txt, and players post that file. The sentence was never heard, so
    /// the same alert is not held as "said a moment ago": it is said the next time it comes.</summary>
    [Fact]
    public async Task AVoiceThatFails_IsReportedByItsTypeAlone_AndTheNextAlertIsStillSaid()
    {
        var rig = new Rig();
        rig.Voice.Answer = _ => throw new FormatException("could not say 'Fixture Alpha, event attack'");
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        var reported = Assert.Single(rig.Failed);
        Assert.Contains(nameof(FormatException), reported.Message);
        Assert.DoesNotContain("Fixture", reported.ToString());                      // neither its message nor anything it carries

        rig.Voice.Answer = null;
        rig.Way.Raised(rig.Notice(B, "decloak"), rig.Settings);
        await rig.Idle();
        Assert.Equal(2, rig.Voice.Said.Count);
        Assert.Single(rig.Failed);

        rig.Now = Noon.AddSeconds(5);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);                      // the alert the voice failed on, five seconds later
        rig.Way.Raised(rig.Notice(B, "decloak"), rig.Settings);                     // the one that was said: not again
        await rig.Idle();
        Assert.Equal(new[] { A + ", event attack", B + ", event decloak", A + ", event attack" }, rig.Voice.Said.Select(s => s.Text));
    }

    /// <summary>A voice that never finishes must not end speech for the session: after the longest time one
    /// utterance may take it is given up, told to stop, and reported; the next alert is said. What is reported names
    /// no character. The sentence was never finished, so the same alert is said when it comes again.</summary>
    [Fact]
    public async Task AVoiceThatHangs_IsGivenUp_AndTheNextAlertIsStillSaid()
    {
        var rig = new Rig();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken told = default;
        rig.Voice.Answer = stop =>
        {
            told = stop;
            asked.TrySetResult();
            return new TaskCompletionSource().Task;        // never finishes
        };
        rig.Limit = _ => asked.Task;                        // the twenty seconds are over: the voice was asked and has not finished
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        var failure = Assert.IsType<TimeoutException>(Assert.Single(rig.Failed));
        Assert.DoesNotContain("Fixture", failure.Message);
        Assert.True(told.IsCancellationRequested);
        Assert.Equal(TimeSpan.FromSeconds(20), SpokenWay.Longest);

        rig.Voice.Answer = null;
        rig.Limit = Never;
        rig.Way.Raised(rig.Notice(B, "decloak"), rig.Settings);
        await rig.Idle();
        Assert.Equal(2, rig.Voice.Said.Count);

        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);                      // the alert the voice hung on, in the same second
        await rig.Idle();
        Assert.Equal(new[] { A + ", event attack", B + ", event decloak", A + ", event attack" }, rig.Voice.Said.Select(s => s.Text));
    }

    /// <summary>Which voices Windows has is asked for every sentence, and a Windows that does not answer must cost
    /// that sentence and not the pump: the longest time one utterance may take covers the question too. Otherwise
    /// the pump would be busy for ever, every later alert would only queue, and nothing would be reported.</summary>
    [Fact]
    public async Task AVoiceListThatDoesNotAnswer_IsGivenUp_AsAVoiceThatHangsIs()
    {
        var rig = new Rig();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var over = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        rig.Voice.OnVoices = () =>
        {
            entered.TrySetResult();
            release.Wait();                                 // Windows does not answer
            return rig.Voice.Installed;
        };
        rig.Limit = _ => over.Task;
        try
        {
            rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
            await Within(entered.Task);                     // the voice list is being asked
            Assert.Equal(1, rig.Limits);                    // and the twenty seconds are running
            over.SetResult();                               // now they are over
            await rig.Idle();                               // the pump is free again
            Assert.IsType<TimeoutException>(Assert.Single(rig.Failed));
            Assert.Empty(rig.Voice.Said);
        }
        finally
        {
            rig.Voice.OnVoices = null;
            release.Set();                                  // the test leaves no thread waiting
        }
        rig.Limit = Never;
        rig.Way.Raised(rig.Notice(B, "decloak"), rig.Settings);
        await rig.Idle();
        Assert.Equal(B + ", event decloak", Assert.Single(rig.Voice.Said).Text);
    }

    /// <summary>RB-m2: a voice that never answers. Every sentence that is given up leaves its ask of the voice out,
    /// and behind an ask may be a thread that Windows holds. So the way counts the asks it gave up that have not come
    /// back: while three are out it asks nothing more, and a sentence whose turn comes is given up at once, without
    /// the twenty seconds. That is said once, with a fixed text; what was given up was never said, so the same alert
    /// is taken afresh; and when an ask comes back, the voice is asked again.</summary>
    [Fact]
    public async Task AVoiceThatNeverAnswers_IsAskedNoMoreWhileThreeAsksAreOut_AndAgainWhenOneComesBack()
    {
        var rig = new Rig();
        var asks = new List<TaskCompletionSource>();        // each ask's own answer: none, until the test gives one
        var asked = new SemaphoreSlim(0);
        rig.Voice.Answer = _ =>
        {
            var mine = new TaskCompletionSource();
            lock (asks) asks.Add(mine);
            asked.Release();
            return mine.Task;
        };
        rig.Limit = _ => asked.WaitAsync();                 // the twenty seconds are over: the voice was asked and has not answered
        for (int i = 1; i <= 8; i++)
        {
            rig.Way.Raised(rig.Notice("Fixture " + i, "attack"), rig.Settings);
            await rig.Idle();
        }
        Assert.Equal(3, SpokenWay.MostAsksOut);
        Assert.Equal((3, 3, 3), (asks.Count, rig.Voice.AtOnce, rig.Limits));        // eight alerts, and three asks are out
        Assert.Equal(0, rig.Way.Spoken.Waiting);
        // Three sentences given up after their twenty seconds, and ONE line for all that were given up at once.
        Assert.All(rig.Failed, report => Assert.IsType<TimeoutException>(report));
        Assert.Equal(new[] { 3, 1 }, rig.Failed.GroupBy(report => report.Message).Select(same => same.Count()));
        Assert.All(rig.Failed, report => Assert.DoesNotContain("Fixture", report.ToString()));

        // One ask comes back at last. (Finished on a pool thread, as a voice finishes: what follows from it there has
        // run when this line is over.)
        await Within(Task.Run(() => asks[0].SetResult()));
        Assert.Equal(2, rig.Voice.AtOnce);
        rig.Voice.Answer = null;                            // and the voice speaks again
        rig.Limit = Never;
        rig.Way.Raised(rig.Notice("Fixture 8", "attack"), rig.Settings);            // given up at once a moment ago: never said, so taken afresh
        rig.Way.Raised(rig.Notice("Fixture 1", "decloak"), rig.Settings);
        await rig.Idle();
        Assert.Equal(new[] { "Fixture 8, event attack", "Fixture 1, event decloak" }, rig.Voice.Said.Skip(3).Select(s => s.Text));
        Assert.Equal(4, rig.Failed.Count);                  // nothing more was reported
    }

    /// <summary>A reporter that throws must not end the voice's loop: the sentence that waited behind the failed one
    /// is said in the same run, and the failure is reported once.</summary>
    [Fact]
    public async Task AReporterThatThrows_DoesNotEndTheLoop()
    {
        var rig = new Rig { ReporterThrows = true };
        var speaking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int call = 0;
        rig.Voice.Answer = async _ =>
        {
            if (Interlocked.Increment(ref call) > 1) return;
            speaking.TrySetResult();
            await release.Task;
            throw new InvalidOperationException("no audio device");
        };
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await Within(speaking.Task);
        rig.Way.Raised(rig.Notice(B, "decloak"), rig.Settings);                     // waits behind the sentence that will fail
        release.SetResult();
        await rig.Idle();
        Assert.Equal(new[] { A + ", event attack", B + ", event decloak" }, rig.Voice.Said.Select(s => s.Text));
        Assert.Contains(nameof(InvalidOperationException), Assert.Single(rig.Failed).Message);
    }

    /// <summary>FX-m4: a voice that hung three times was not asked again for the rest of the session. Switching "Speak
    /// alerts" off and on again counts the asks anew: the voice is asked again. A settings change that leaves the
    /// switch on changes nothing, and an ask of before that comes back late is not taken off the new count.</summary>
    [Fact]
    public async Task AVoiceThatHungThreeTimes_IsAskedAgain_AfterSpeakAlertsIsSwitchedOffAndOn()
    {
        var rig = new Rig();
        var asks = new List<TaskCompletionSource>();
        var asked = new SemaphoreSlim(0);
        rig.Voice.Answer = _ =>
        {
            var mine = new TaskCompletionSource();
            lock (asks) asks.Add(mine);
            asked.Release();
            return mine.Task;
        };
        rig.Limit = _ => asked.WaitAsync();                 // the twenty seconds are over: the voice was asked and has not answered
        try
        {
            async Task Hit(int i)
            {
                rig.Way.Raised(rig.Notice("Fixture " + i, "attack"), rig.Settings);
                await rig.Idle();
            }
            for (int i = 1; i <= 4; i++) await Hit(i);
            Assert.Equal(3, asks.Count);                    // the fourth was given up at once
            rig.Way.Follow(true);                           // a settings change, the switch still on
            await Hit(5);
            Assert.Equal(3, asks.Count);

            rig.Way.Follow(false);                          // off, and on again
            rig.Way.Follow(true);
            await Hit(6);
            Assert.Equal(4, asks.Count);                    // asked again

            await Within(Task.Run(() => asks[0].SetResult()));    // an ask of before comes back late
            for (int i = 7; i <= 9; i++) await Hit(i);
            Assert.Equal(6, asks.Count);                    // three of the new count are out: the ninth was given up at once
        }
        finally
        {
            lock (asks) foreach (var ask in asks) ask.TrySetResult();   // the test leaves no ask waiting
        }
    }

    /// <summary>FY-n1 (the owner's decision): the voice is for the clients the player is NOT looking at, as the
    /// notification and the growing thumbnail are. An alert whose client was in front when the ways were told of it
    /// is not spoken (its sound plays, as it always did); the same alert on a client that is not in front is.</summary>
    [Fact]
    public async Task AnAlertOnTheClientInFront_IsNotSpoken_AndOnAClientThatIsNotInFrontItIs()
    {
        var rig = new Rig();
        rig.Way.Raised(new AlertNotice(rig.Now, A, "attack", "critical", true), rig.Settings);
        await rig.Idle();
        Assert.Empty(rig.Voice.Said);
        Assert.Equal(0, rig.Way.Spoken.Waiting);

        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);                      // the player has gone to another client
        await rig.Idle();
        Assert.Equal(new[] { A + ", event attack" }, rig.Voice.Said.Select(s => s.Text));   // the one in front left no "not again"
    }

    /// <summary>FY-n2: a look at a client forgets what the voice holds against saying its alerts again. Hit, looked
    /// at, left, and hit again eight seconds after the first hit: spoken, as the notification is shown and the
    /// thumbnail grows afresh. A look at another client changes nothing for it.</summary>
    [Fact]
    public async Task AfterALookAtItsClient_ACharactersNextAlertIsSpokenAgain_WithinTheHalfMinute()
    {
        var rig = new Rig();
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        rig.Now = Noon.AddSeconds(8);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        Assert.Single(rig.Voice.Said);                                              // within the half minute: not again
        rig.Way.Looked(B);
        rig.Now = Noon.AddSeconds(9);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        Assert.Single(rig.Voice.Said);
        rig.Way.Looked(A.ToUpperInvariant());                                       // the player looked at Alpha's client
        rig.Now = Noon.AddSeconds(10);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        Assert.Equal(new[] { A + ", event attack", A + ", event attack" }, rig.Voice.Said.Select(s => s.Text));
    }

    // ── asked again when a sentence's turn comes ─────────────────────────────

    /// <summary>A way whose first sentence is being said, so that what is raised next waits behind it.</summary>
    private static async Task<(Rig Rig, TaskCompletionSource Release)> WithASentenceBeingSaid()
    {
        var rig = new Rig();
        var speaking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int call = 0;
        rig.Voice.Answer = async _ =>
        {
            if (Interlocked.Increment(ref call) > 1) return;
            speaking.TrySetResult();
            await release.Task;
        };
        rig.Way.Raised(rig.Notice("Fixture Echo", "regroup", "info"), rig.Settings);
        await Within(speaking.Task);
        return (rig, release);
    }

    private static IEnumerable<string> Texts(Rig rig) => rig.Voice.Said.Skip(1).Select(s => s.Text);

    /// <summary>Review Focus 1. A sentence may wait ten seconds, and the player may switch do-not-disturb on
    /// meanwhile: when the sentence's turn comes do-not-disturb is asked again, with that sentence's severity, as
    /// the alert sound asks. So "Critical alerts still play" keeps a critical sentence, and no other sentence
    /// starts. What is let go was never said, and the loop goes on to the next sentence.</summary>
    [Fact]
    public async Task DoNotDisturbSwitchedOn_WhileSentencesWait_HoldsThemToo_AsItHoldsTheSound()
    {
        var (rig, release) = await WithASentenceBeingSaid();
        var dnd = new DoNotDisturb();
        var local = new DateTime(2026, 10, 11, 12, 0, 0);
        rig.HeldBy = (s, severity) => dnd.Silences(s, severity, local);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        rig.Way.Raised(rig.Notice(B, "fleet_invite", "warning"), rig.Settings);
        rig.Way.Raised(rig.Notice(A, "mine_cargo_full", "info"), rig.Settings);
        Assert.Equal(3, rig.Way.Spoken.Waiting);
        Assert.True(dnd.Toggle(rig.Settings, local));                               // the hotkey: on, while three sentences wait
        release.SetResult();
        await rig.Idle();
        Assert.Equal(new[] { A + ", event attack" }, Texts(rig));                   // "Critical alerts still play" is on
        Assert.Equal(0, rig.Way.Spoken.Waiting);
        Assert.Empty(rig.Failed);

        // Off again: what was let go was never said, so the same alerts are taken the next time, seconds later.
        Assert.False(dnd.Toggle(rig.Settings, local));
        rig.Now = Noon.AddSeconds(5);
        rig.Way.Raised(rig.Notice(B, "fleet_invite", "warning"), rig.Settings);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);                      // this one was said: not again
        await rig.Idle();
        Assert.Equal(new[] { A + ", event attack", B + ", event fleet_invite" }, Texts(rig));
    }

    [Fact]
    public async Task DoNotDisturbWithoutTheCriticalException_LetsNoWaitingSentenceStart_AndOneSeverityHeldDoesNotEndTheLoop()
    {
        var (rig, release) = await WithASentenceBeingSaid();
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        rig.Way.Raised(rig.Notice(B, "fleet_invite", "warning"), rig.Settings);
        rig.Held = true;                                                            // do-not-disturb, and critical alerts do not play
        release.SetResult();
        await rig.Idle();
        Assert.Empty(Texts(rig));

        // Whatever is held, the sentence behind it still has its turn: the loop does not end at one it lets go.
        (rig, release) = await WithASentenceBeingSaid();
        rig.Way.Raised(rig.Notice(B, "fleet_invite", "warning"), rig.Settings);
        rig.Way.Raised(rig.Notice(A, "mine_cargo_full", "info"), rig.Settings);
        rig.HeldBy = (_, severity) => severity == "warning";
        release.SetResult();
        await rig.Idle();
        Assert.Equal(new[] { A + ", event mine_cargo_full" }, Texts(rig));
    }

    /// <summary>"Speak which alerts" is asked again too: a sentence of a severity the player has just switched off is
    /// not said ten seconds later.</summary>
    [Fact]
    public async Task SpeakWhichAlertsChanged_WhileSentencesWait_IsFollowedAtTheirTurn()
    {
        var (rig, release) = await WithASentenceBeingSaid();
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        rig.Way.Raised(rig.Notice(B, "fleet_invite", "warning"), rig.Settings);
        rig.Way.Raised(rig.Notice(A, "mine_cargo_full", "info"), rig.Settings);
        rig.Settings.SpeakAlertsFrom = 0;                                           // critical only, from now on
        release.SetResult();
        await rig.Idle();
        Assert.Equal(new[] { A + ", event attack" }, Texts(rig));

        rig.Settings.SpeakAlertsFrom = 2;
        rig.Now = Noon.AddSeconds(5);
        rig.Way.Raised(rig.Notice(B, "fleet_invite", "warning"), rig.Settings);     // never said: taken afresh
        await rig.Idle();
        Assert.Equal(new[] { A + ", event attack", B + ", event fleet_invite" }, Texts(rig));
    }

    /// <summary>When a sentence's turn comes each of its alerts is asked about once more: an alert the player has
    /// dealt with since (looked at the client, muted the character, snoozed the event) leaves the sentence, and a
    /// sentence nobody is left in is not said. What left was never said.</summary>
    [Fact]
    public async Task AnAlertThePlayerHasDealtWith_LeavesItsSentence_WhenTheSentencesTurnComes()
    {
        var (rig, release) = await WithASentenceBeingSaid();
        rig.Way.Raised(rig.Notice(A, "decloak"), rig.Settings);
        rig.Way.Raised(rig.Notice(B, "decloak"), rig.Settings);                     // joins Alpha's sentence
        rig.Way.Raised(new AlertNotice(rig.Now, "Fixture Delta", "warp_scramble", "critical", false), rig.Settings);
        rig.StillWanted = alert => alert.Character == A;                            // the player went to Bravo and to Delta meanwhile
        release.SetResult();
        await rig.Idle();
        Assert.Equal(new[] { A + ", event decloak" }, Texts(rig));
        Assert.Equal(new[] { (A, "decloak", false), (B, "decloak", false), ("Fixture Delta", "warp_scramble", false) },
            rig.AskedAbout.Skip(1).Select(a => (a.Character, a.EventKey, a.ClientInFront)));
        Assert.Empty(rig.Failed);

        rig.StillWanted = null;
        rig.Now = Noon.AddSeconds(5);
        rig.Way.Raised(rig.Notice(A, "decloak"), rig.Settings);                     // said five seconds ago: not again
        rig.Way.Raised(rig.Notice(B, "decloak"), rig.Settings);                     // never said: taken afresh
        await rig.Idle();
        Assert.Equal(new[] { A + ", event decloak", B + ", event decloak" }, Texts(rig));
    }

    /// <summary>The last word of a chain of repeats is for an alert nobody has looked at. It goes through the same
    /// question: once the player is on that client it has nothing more to say.</summary>
    [Fact]
    public async Task TheLastWordOfAChain_IsNotSaid_OnceThePlayerHasLooked()
    {
        var (rig, release) = await WithASentenceBeingSaid();
        rig.Way.HandedOff(new UnseenAlert(Noon, A, "attack", "critical"));
        rig.Way.HandedOff(new UnseenAlert(Noon, B, "decloak", "critical"));
        rig.StillWanted = alert => alert.Character != A;                            // the player brings Alpha's client to the front
        release.SetResult();
        await rig.Idle();
        Assert.Equal(new[] { "Still: " + B + ", event decloak" }, Texts(rig));         // it is the last word of a chain, and says so
    }

    /// <summary>A question that throws must not cost the alert its voice: the alert counts as still wanted, and what
    /// is reported is the type of what was thrown, never its message (a table keyed by a character names the key
    /// it missed).</summary>
    [Fact]
    public async Task WhenAskingWhetherAnAlertIsStillWantedThrows_ItIsSaid_AndTheTypeIsReported()
    {
        var rig = new Rig { StillWanted = alert => throw new KeyNotFoundException("The given key '" + alert.Character + "' was not present in the dictionary.") };
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        Assert.Equal(A + ", event attack", Assert.Single(rig.Voice.Said).Text);
        var reported = Assert.Single(rig.Failed);
        Assert.Contains(nameof(KeyNotFoundException), reported.ToString());
        Assert.DoesNotContain("Fixture", reported.ToString());
    }

    /// <summary>RB-m4: do-not-disturb is asked again when a sentence's turn comes, and that question can throw too.
    /// It costs that one sentence: nothing of it is said, so the same alert is taken afresh, the failure is reported
    /// by its type, and the sentence BEHIND it is still spoken. (Asked outside the loop's own try, "something is
    /// being said" would never end: nothing would be spoken again until MultiPreview is restarted.)</summary>
    [Fact]
    public async Task WhenDoNotDisturbCannotBeAskedAtASentencesTurn_ThatSentenceIsNotSaid_AndTheNextOneIs()
    {
        var (rig, release) = await WithASentenceBeingSaid();
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        rig.Way.Raised(rig.Notice(B, "fleet_invite", "warning"), rig.Settings);
        int asked = 0;
        rig.HeldBy = (_, severity) => severity == "critical" && Interlocked.Increment(ref asked) == 1
            ? throw new KeyNotFoundException("The given key 'Fixture Alpha' was not present in the dictionary.")
            : false;
        release.SetResult();
        await rig.Idle();
        Assert.Equal(new[] { B + ", event fleet_invite" }, Texts(rig));             // the sentence behind it has its turn
        var reported = Assert.Single(rig.Failed);
        Assert.Contains(nameof(KeyNotFoundException), reported.Message);
        Assert.DoesNotContain("Fixture", reported.ToString());
        Assert.Single(rig.AskedAbout.Skip(1));                                      // and nobody was asked about the sentence that was let go

        rig.Now = Noon.AddSeconds(5);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);                      // never said: taken afresh, and the voice still speaks
        await rig.Idle();
        Assert.Equal(new[] { B + ", event fleet_invite", A + ", event attack" }, Texts(rig));
        Assert.Single(rig.Failed);
    }

    [Fact]
    public async Task AfterStop_NothingIsSaid_AndWhatIsBeingSaidIsToldToStop()
    {
        var rig = new Rig();
        var speaking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Voice.Answer = async stop =>
        {
            speaking.TrySetResult();
            await Task.Delay(Timeout.Infinite, stop);       // ends only when it is told to stop
        };
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await Within(speaking.Task);
        rig.Way.Stop();
        await rig.Idle();
        rig.Way.Raised(rig.Notice(B, "decloak"), rig.Settings);
        await rig.Idle();
        Assert.Single(rig.Voice.Said);
        Assert.Empty(rig.Failed);                           // stopping is no failure
    }

    /// <summary>Stop is the first thing App does at exit, before the alert history is written and the settings and
    /// the tray icon are closed. Whatever the voice does when it is told to stop runs inside Stop: if that throws,
    /// Stop must not, or nothing below it would run. It is reported by its type, and the rest of Stop is done.</summary>
    [Fact]
    public async Task Stop_NeverThrows_WhateverTheVoiceDoesWhenItIsToldToStop()
    {
        var rig = new Rig();
        var speaking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Voice.Answer = stop =>
        {
            var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            stop.Register(() =>
            {
                never.TrySetCanceled(stop);
                throw new InvalidOperationException("the device threw for Fixture Alpha");
            });
            speaking.TrySetResult();
            return never.Task;
        };
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await Within(speaking.Task);
        rig.Way.Raised(rig.Notice(B, "warp_scramble"), rig.Settings);               // one more waits behind the sentence being said
        Assert.Null(Record.Exception(() => rig.Way.Stop()));
        await rig.Idle();
        Assert.Equal(0, rig.Way.Spoken.Waiting);                                    // the rest of Stop was done
        rig.Way.Raised(rig.Notice(B, "decloak"), rig.Settings);
        await rig.Idle();
        Assert.Single(rig.Voice.Said);                                              // and nothing more is said
        var reported = Assert.Single(rig.Failed);
        Assert.Contains(nameof(InvalidOperationException), reported.Message);
        Assert.DoesNotContain("Fixture", reported.ToString());
    }

    /// <summary>A table whose read throws, as a dictionary read does while another thread is writing it. It can be
    /// filled first and made to throw afterwards.</summary>
    private sealed class Torn : IEqualityComparer<string>
    {
        public bool Now;
        public bool Equals(string? x, string? y) => Now ? throw new InvalidOperationException("the table is being written") : x == y;
        public int GetHashCode(string text) => Now ? throw new InvalidOperationException("the table is being written") : text.GetHashCode();
    }

    /// <summary>An event's sound quiet time reaches speech (it is the longer of that and half a minute), and a table
    /// that can't be read counts as no quiet time.</summary>
    [Fact]
    public async Task TheEventsSoundQuietTime_ReachesSpeech()
    {
        var rig = new Rig();
        rig.Settings.SoundCooldowns["attack"] = 300;
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        rig.Now = Noon.AddSeconds(120);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        Assert.Single(rig.Voice.Said);
        rig.Now = Noon.AddSeconds(301);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        Assert.Equal(2, rig.Voice.Said.Count);

        rig.Settings.SoundCooldowns = null!;
        rig.Now = Noon.AddSeconds(400);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        Assert.Equal(3, rig.Voice.Said.Count);
        Assert.Empty(rig.Failed);

        // The window may be saving the table this moment: a read that is torn by it counts as no quiet time too.
        var torn = new Torn();
        rig.Settings.SoundCooldowns = new Dictionary<string, int>(torn) { ["attack"] = 300 };
        torn.Now = true;
        rig.Now = Noon.AddSeconds(500);
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        Assert.Equal(4, rig.Voice.Said.Count);
        Assert.Empty(rig.Failed);
    }

    // ── which voice ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData("de-DE", "de", true)]
    [InlineData("DE-at", "de", true)]
    [InlineData("de", "de", true)]
    [InlineData("den-XX", "de", false)]
    [InlineData("en-US", "de", false)]
    [InlineData("zh-CN", "zh", true)]
    [InlineData("", "de", false)]
    [InlineData(null, "de", false)]
    [InlineData("de-DE", "", false)]
    public void AVoiceSpeaksALanguage_ByItsLanguageTag(string? voiceLanguage, string appLanguage, bool speaks) =>
        Assert.Equal(speaks, SpeechVoiceChoice.Speaks(voiceLanguage, appLanguage));

    /// <summary>Automatic: Windows' own default voice when that speaks MultiPreview's language; else the voice of the
    /// language's usual region; else the first installed voice of the language; none: Windows' default voice ("").
    /// A voice the player chose wins while Windows still has it, and falls back to Automatic when it is gone.</summary>
    [Fact]
    public void TheVoice_FollowsTheLanguage_UnlessThePlayerChoseOne()
    {
        var installed = new[] { David, Hedda, Zira };
        Assert.Equal(Hedda, SpeechVoiceChoice.Automatic(installed, "de"));
        Assert.Equal(David, SpeechVoiceChoice.Automatic(installed, "en"));
        Assert.Null(SpeechVoiceChoice.Automatic(installed, "ja"));
        Assert.Null(SpeechVoiceChoice.Automatic(Array.Empty<SpeechVoice>(), "en"));

        // Windows' default voice first, when it speaks the language: it is the voice the player set Windows to.
        Assert.Equal(Zira, SpeechVoiceChoice.Automatic(installed, "en", Zira));
        Assert.Equal(Hedda, SpeechVoiceChoice.Automatic(installed, "de", Zira));    // the default speaks another language
        Assert.Null(SpeechVoiceChoice.Automatic(installed, "ja", Zira));
        Assert.Equal(Zira.Id, SpeechVoiceChoice.For("critical", "", installed, "en", Zira));

        // No default voice of the language: the usual region, before whatever Windows happens to list first.
        SpeechVoice hongKong = new("voice:zh-HK", "Fixture Cantonese", "zh-HK"), taiwan = new("voice:zh-TW", "Fixture Taiwan", "zh-TW"),
            mainland = new("voice:zh-CN", "Fixture Mainland", "zh-CN");
        Assert.Equal(mainland, SpeechVoiceChoice.Automatic(new[] { hongKong, taiwan, mainland }, "zh", David));
        Assert.Equal(hongKong, SpeechVoiceChoice.Automatic(new[] { hongKong, taiwan }, "zh"));   // none of the usual region: the first of the language
        Assert.Equal(taiwan, SpeechVoiceChoice.Automatic(new[] { hongKong, taiwan, mainland }, "zh", taiwan));   // the player's own default wins

        Assert.Equal(Hedda.Id, SpeechVoiceChoice.For("critical", "", installed, "de"));
        Assert.Equal("", SpeechVoiceChoice.For("critical", "", installed, "ja"));

        var chosen = SpeechVoiceChoice.Set("", "warning", Zira.Id);
        Assert.Equal(Zira.Id, SpeechVoiceChoice.For("warning", chosen, installed, "de"));
        Assert.Equal(Hedda.Id, SpeechVoiceChoice.For("critical", chosen, installed, "de"));   // another severity: still automatic
        Assert.Equal(Hedda.Id, SpeechVoiceChoice.For("warning", chosen, new[] { David, Hedda }, "de"));   // the chosen voice is gone
    }

    /// <summary>The usual region of each of the nine languages MultiPreview has: with "zh" a Cantonese voice listed
    /// first must not read Simplified Chinese, and with "en" an Indian English one need not read English.</summary>
    [Theory]
    [InlineData("zh", "zh-CN", "zh-HK")]
    [InlineData("en", "en-US", "en-IN")]
    [InlineData("es", "es-ES", "es-MX")]
    [InlineData("fr", "fr-FR", "fr-CA")]
    [InlineData("de", "de-DE", "de-AT")]
    [InlineData("it", "it-IT", "it-CH")]
    [InlineData("ja", "ja-JP", "ja")]
    [InlineData("ko", "ko-KR", "ko-KP")]
    [InlineData("ru", "ru-RU", "ru-BY")]
    public void Automatic_PrefersTheUsualRegionOfTheLanguage(string language, string usual, string other)
    {
        SpeechVoice first = new("voice:other", "Fixture Other", other), second = new("voice:usual", "Fixture Usual", usual.ToLowerInvariant());
        Assert.Equal(second, SpeechVoiceChoice.Automatic(new[] { first, second }, language));
        Assert.Equal(first, SpeechVoiceChoice.Automatic(new[] { first }, language));
    }

    /// <summary>The choices are one line of JSON text in one settings key. What is not that is read as "nothing
    /// chosen": a hand-edited or planted value never throws and never names a voice.</summary>
    [Fact]
    public void TheChoices_AreOneLineOfText_AndAnythingElseIsNothingChosen()
    {
        var text = SpeechVoiceChoice.Set(SpeechVoiceChoice.Set("", "info", David.Id), "critical", Hedda.Id);
        Assert.DoesNotContain("\n", text);
        Assert.Equal(new Dictionary<string, string> { ["critical"] = Hedda.Id, ["info"] = David.Id }, SpeechVoiceChoice.Read(text));
        Assert.Equal("", SpeechVoiceChoice.Set(SpeechVoiceChoice.Set(text, "info", null), "critical", ""));   // nothing chosen is the empty text

        foreach (var bad in new[] { null, "", "   ", "not json", "[1,2]", "{\"critical\":5}", "{\"emergency\":\"voice:x\"}", "{\"critical\":\"\"}",
                     "{\"critical\":\"" + new string('x', 500) + "\"}", new string(' ', 5000) })
            Assert.Empty(SpeechVoiceChoice.Read(bad));

        // A text that could be read, and is longer than any choice can be: not read at all.
        string choice = "{\"critical\":\"" + David.Id + "\"}";
        Assert.Equal(David.Id, SpeechVoiceChoice.Read(choice + new string(' ', 1000))["critical"]);
        Assert.Empty(SpeechVoiceChoice.Read(choice + new string(' ', 5000)));
    }

    // ── the settings ─────────────────────────────────────────────────────────

    [Fact]
    public void TheFourSettings_HaveTheirDefaults_TheirCards_AndAnOlderFileLoadsThem()
    {
        var s = new AppSettings();
        Assert.Equal((false, 0, 100, ""), (s.SpeakAlerts, s.SpeakAlertsFrom, s.SpeechVolume, s.SpeechVoices));
        Assert.Equal(new SpeechOptions(false, 0, 100), SpeechOptions.Of(s));
        Assert.Equal(100, SpeechOptions.Of(new AppSettings { SpeechVolume = 900 }).Volume);     // a hand-edited number is held to 0 to 100
        Assert.Equal(0, SpeechOptions.Of(new AppSettings { SpeechVolume = -5 }).Volume);

        foreach (var (id, kind, bind) in new[]
                 {
                     ("alerts.sounds.speak", SettingKind.Toggle, "AppSettings.SpeakAlerts"),
                     ("alerts.sounds.speakFrom", SettingKind.Choice, "AppSettings.SpeakAlertsFrom"),
                     ("alerts.sounds.speechVolume", SettingKind.Slider, "AppSettings.SpeechVolume"),
                 })
        {
            var card = SettingsRegistry.Settings.Single(d => d.Id == id);
            Assert.Equal((kind, bind), (card.Kind, card.Binds.Single()));
            Assert.Equal(AlertsPages.SoundsId, SettingsRegistry.PageOf(id)!.Id);
            Assert.Equal("speech", HelpTopics.ForSetting(id)!.Id);
        }
        var voices = SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == SpeechVoicesEditor.ItemId);
        Assert.Equal("AppSettings.SpeechVoices", voices.Binds.Single());
        Assert.Equal("speech", HelpTopics.ForSetting(SpeechVoicesEditor.ItemId)!.Id);
        Assert.Equal(new object[] { 0, 1, 2 }, AlertsPages.FromOptions.Select(o => o.Value));

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()), "\\s*\"(?:SpeakAlerts|SpeakAlertsFrom|SpeechVolume|SpeechVoices)\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("Speak", older);
        Assert.DoesNotContain("Speech", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.Equal(new SpeechOptions(false, 0, 100), SpeechOptions.Of(first.Settings));
        first.Settings.SpeakAlerts = true;
        first.Settings.SpeakAlertsFrom = 1;
        first.Settings.SpeechVolume = 60;
        first.Settings.SpeechVoices = SpeechVoiceChoice.Set("", "critical", David.Id);
        first.Save();
        var second = new SettingsService(path);
        second.Load();
        Assert.Equal(new SpeechOptions(true, 1, 60), SpeechOptions.Of(second.Settings));
        Assert.Equal(David.Id, SpeechVoiceChoice.Read(second.Settings.SpeechVoices)["critical"]);
    }

    /// <summary>The help names the numbers the rules use, in every language: change a constant and the help is wrong.</summary>
    [Fact]
    public void TheHelp_NamesTheNumbersOfTheRules_InEveryLanguage()
    {
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var body = TestStrings.Load(lang)["L.Help.alerts.sounds.speech.Body"];
            Assert.Contains(((int)SpokenAlerts.MaxAge.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture), body);
            Assert.Contains(SpokenAlerts.SameAgainSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture), body);
        }
    }

    /// <summary>The help says what is true, in every language. Do-not-disturb holds the voice as it holds the alert
    /// sounds, and the help names the switch that lets critical alerts through (it is on in a new settings file, so
    /// "do not disturb mutes it" was untrue for exactly the alerts most players have spoken). Two clients are named
    /// and three are counted: the help shows both sentences as the app builds them in that language.</summary>
    [Fact]
    public void TheHelp_NamesTheCriticalException_AndBothSentencesAsTheyAreSaid_InEveryLanguage()
    {
        const string key = "L.Help.alerts.sounds.speech.Body";
        var english = TestStrings.English()[key];
        Assert.True(new AppSettings().DoNotDisturbCriticalPlays);
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var strings = TestStrings.Load(lang);
            var body = strings[key];
            string Sentence(params string[] clients) => SpokenAlerts.Text(new Utterance("attack", "critical", clients, Noon),
                _ => strings["L.AlertEvt.attack"], (wanted, fallback) => strings.TryGetValue(wanted, out var found) ? found : fallback);
            Assert.True(body.Contains("**" + strings["L.S.alerts.sounds.dndCritical"] + "**", StringComparison.Ordinal), lang + ": the switch is not named");
            Assert.True(body.Contains(Sentence("Alpha", "Bravo"), StringComparison.Ordinal), lang + ": no sentence for two clients");
            Assert.True(body.Contains(Sentence("Alpha", "Bravo", "Charlie"), StringComparison.Ordinal), lang + ": no sentence for three clients");
            Assert.True(Regex.Matches(english, @"\*\*").Count == Regex.Matches(body, @"\*\*").Count, lang + ": bold marks");
            Assert.True(english.Count(c => c == '\n') == body.Count(c => c == '\n'), lang + ": line breaks");
        }
    }

    /// <summary>The help shows the two new sentences as the app says them in that language: "more clients" after a
    /// sentence that counted, and "Still:" before the last word of a chain. Change the wording of the key and the
    /// help is wrong.</summary>
    [Fact]
    public void TheHelp_ShowsTheMoreAndTheStillSentences_AsTheyAreSaid_InEveryLanguage()
    {
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var strings = TestStrings.Load(lang);
            var body = strings["L.Help.alerts.sounds.speech.Body"];
            string Str(string wanted, string fallback) => strings.TryGetValue(wanted, out var found) ? found : fallback;
            string Event(string key) => strings["L.AlertEvt.attack"];
            var five = new[] { "Alpha", "Bravo", "Charlie", "Delta", "Echo" };
            Assert.True(body.Contains(SpokenAlerts.Text(new Utterance("attack", "critical", five, Noon), Event, Str, more: true), StringComparison.Ordinal), lang + ": no sentence with \"more\"");
            Assert.True(body.Contains(SpokenAlerts.Text(new Utterance("attack", "critical", new[] { "Alpha" }, Noon) { Still = true }, Event, Str), StringComparison.Ordinal), lang + ": no sentence with \"Still\"");
            // The way back for a voice that gave up: a heard Try on the Voices card, named as the card's own button.
            Assert.True(body.Contains("**" + strings["L.S.Speech.Try"] + "**", StringComparison.Ordinal), lang + ": the Try that wakes the voice is not named");        }
    }

    /// <summary>What this round added to or changed in the strings is in all nine languages, and the eight
    /// translations are marked as machine drafts.</summary>
    [Theory]
    [InlineData("L.S.Speech.TryFailed")]
    [InlineData("L.Help.alerts.sounds.speech.Body")]
    [InlineData("L.Speech.Many")]
    [InlineData("L.Speech.More")]
    [InlineData("L.Speech.Still")]
    [InlineData("L.Help.alerts.sounds.dnd.Body")]
    [InlineData("L.Dnd.On")]
    public void TheTextsOfSpokenAlerts_AreInEveryLanguage_AndTheTranslationsAreMarkedAsDrafts(string key)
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

    /// <summary>Do-not-disturb holds the voice as it holds the alert sounds, and nothing else. Its own help and the
    /// note of its hotkey say so in every language: both name spoken alerts, and the help names Windows
    /// notifications, which still come, each by the name its section has in that language. The sentences are the
    /// owner's; the names are the app's.</summary>
    [Fact]
    public void WhatDoNotDisturbSaysOfItself_NamesSpokenAlerts_AndTheNotificationsThatStillCome_InEveryLanguage()
    {
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var strings = TestStrings.Load(lang);
            string spoken = strings["L.S.Sec.alerts.sounds.speech"], notifications = strings["L.S.Sec.alerts.hub.windows"];
            string note = strings["L.Dnd.On"], help = strings["L.Help.alerts.sounds.dnd.Body"];
            Assert.True(note.Contains(spoken, StringComparison.OrdinalIgnoreCase), lang + ": the note does not name spoken alerts");
            Assert.True(help.Contains(spoken, StringComparison.OrdinalIgnoreCase), lang + ": the help does not name spoken alerts");
            Assert.True(help.Contains(notifications, StringComparison.OrdinalIgnoreCase), lang + ": the help does not name Windows notifications");
            Assert.True(help.Contains("**" + strings["L.S.alerts.sounds.dndCritical"] + "**", StringComparison.Ordinal), lang + ": the switch is not named");
        }
        // The note's English is also what the code falls back to (DoNotDisturbTests holds that the two are one text).
        Assert.Equal(TestStrings.English()["L.Dnd.On"], DoNotDisturb.Note(true).English);
    }

    /// <summary>RB-m10: one form of address in a language. The Korean help of spoken alerts, of do not disturb and of
    /// Windows notifications (the three bodies this round changed) are each written in the plain polite form
    /// throughout, and have no sentence that ends in the honorific request form.</summary>
    [Theory]
    [InlineData("L.Help.alerts.sounds.speech.Body")]
    [InlineData("L.Help.alerts.sounds.dnd.Body")]
    [InlineData("L.Help.alerts.hub.windows.Body")]
    public void TheKoreanHelpOfSpokenAlerts_KeepsToOneFormOfAddress(string key)
    {
        var body = TestStrings.Load("ko")[key];
        Assert.DoesNotContain("세요", body);
        Assert.Contains("요.", body);
    }

    // ── the cards ────────────────────────────────────────────────────────────

    /// <summary>The three cards behind "Speak alerts" are shown only while it is on, and the volume card shows the
    /// volume that is used: a stored number outside 0 to 100 is held to it, and not rewritten.</summary>
    [Fact]
    public void TheCardsBehindSpeakAlerts_AreHiddenWhileItIsOff_AndTheVolumeShownIsTheOneThatIsUsed()
    {
        var from = SettingsRegistry.Settings.Single(d => d.Id == "alerts.sounds.speakFrom");
        var volume = SettingsRegistry.Settings.Single(d => d.Id == "alerts.sounds.speechVolume");
        var voices = SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == SpeechVoicesEditor.ItemId);
        Assert.Null(SettingsRegistry.Settings.Single(d => d.Id == "alerts.sounds.speak").ShowIf);      // the switch itself is always there
        var s = new AppSettings();
        Assert.Equal((false, false, false), (from.ShowIf!(s), volume.ShowIf!(s), voices.ShowIf!(s)));
        s.SpeakAlerts = true;
        Assert.Equal((true, true, true), (from.ShowIf!(s), volume.ShowIf!(s), voices.ShowIf!(s)));

        foreach (var (stored, shown) in new[] { (-20, 0), (0, 0), (55, 55), (100, 100), (900, 100) })
        {
            s.SpeechVolume = stored;
            Assert.Equal(shown, Convert.ToInt32(volume.Get(s), System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(stored, s.SpeechVolume);                                   // shown, not rewritten
        }
        volume.Set(s, 37.6);
        Assert.Equal(38, s.SpeechVolume);
        Assert.Equal((SettingKind.Slider, 0.0, 100.0), (volume.Kind, volume.Min, volume.Max));
    }

    /// <summary>A "from which severity" card (spoken alerts, Windows notifications and the growing thumbnail each have
    /// one): the three choices, shown only while its way is on, and it shows the choice that is used: a stored number
    /// outside 0 to 2 is held to it, and not rewritten.</summary>
    [Theory]
    [InlineData("alerts.sounds.speakFrom", "SpeakAlertsFrom", "alerts.sounds.speak")]
    [InlineData("alerts.hub.notifyFrom", "WindowsNotificationsFrom", "alerts.hub.notify")]
    [InlineData("alerts.look.enlargeFrom", "EnlargeOnAlertFrom", "alerts.look.enlarge")]
    public void AFromWhichSeverityCard_ShowsTheChoiceThatIsUsed_AndOnlyWhileItsWayIsOn(string id, string property, string switchId)
    {
        var card = SettingsRegistry.Settings.Single(d => d.Id == id);
        var itsSwitch = SettingsRegistry.Settings.Single(d => d.Id == switchId);
        var stored = typeof(AppSettings).GetProperty(property)!;
        Assert.Equal((SettingKind.Choice, "AppSettings." + property), (card.Kind, card.Binds.Single()));
        Assert.Same(AlertsPages.FromOptions, card.Options);
        Assert.Equal(new[] { (0, "L.S.Opt.FromCritical"), (1, "L.S.Opt.FromWarning"), (2, "L.S.Opt.FromInfo") },
            AlertsPages.FromOptions.Select(o => ((int)o.Value, o.LabelKey)));

        var s = new AppSettings();
        Assert.False(card.ShowIf!(s));                                              // every way is off in a new settings file
        itsSwitch.Set(s, true);
        Assert.True(card.ShowIf!(s));
        foreach (var (number, shown) in new[] { (-3, 0), (0, 0), (1, 1), (2, 2), (9, 2) })
        {
            card.Set(s, number);
            Assert.Equal(shown, card.Get(s));
            Assert.Equal(number, stored.GetValue(s));                               // shown, not rewritten
        }
    }

    private static SettingsContext Context(TestSettings t, ISpeaker? speaker) =>
        new(t.Service, t.Applier, new AppServices { Speaker = speaker, OffTheWindowsThread = RunNow }, t.Host);

    /// <summary>Runs the card's ask of Windows at once, on the test's own thread (FY-m2: the app runs it on a thread
    /// of the pool). What it throws comes back as the task's failure, as from a thread of the pool.</summary>
    private static Task RunNow(Action work)
    {
        try
        {
            work();
            return Task.CompletedTask;
        }
        catch (Exception ex) { return Task.FromException(ex); }
    }

    private static IEnumerable<T> Under<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            if (child is T hit) yield return hit;
            foreach (var deeper in Under<T>(child)) yield return deeper;
        }
    }

    /// <summary>FY-m2: the card asks Windows for its voices away from the window's thread (the first ask also loads
    /// Windows' speech, and a Windows that does not answer must not hold the settings window). Until the answer comes
    /// each list offers "Automatic" only and the card says nothing; then the lists fill. A failure shows the card's
    /// line for a Windows without voices and is reported by its type. An answer that comes after a newer ask does
    /// not count.</summary>
    [Fact]
    public void TheVoicesCard_AsksWindowsAwayFromTheWindowsThread_AndOffersAutomaticUntilTheAnswerComes() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SpeakAlerts = true;
        var voice = new Recorder { Installed = new List<SpeechVoice> { David, Hedda }, Default = David };
        var held = new List<(Action Work, TaskCompletionSource Done)>();
        var ctx = new SettingsContext(t.Service, t.Applier, new AppServices
        {
            Speaker = voice,
            OffTheWindowsThread = work =>
            {
                var done = new TaskCompletionSource();
                held.Add((work, done));
                return done.Task;
            },
        }, t.Host);
        var editor = new SpeechVoicesEditor(ctx, () => "de");
        Assert.Single(held);
        Assert.Equal((0, 0), (voice.Listed, voice.DefaultsAsked));                 // nothing was asked on the window's thread
        Assert.Empty(editor.Installed);
        Assert.All(Under<System.Windows.Controls.ComboBox>(editor), list => Assert.Single(list.Items));   // Automatic only
        Assert.False(editor.SaysNoVoiceAtAll);

        held[0].Work();                                                             // Windows answers (in the app on a thread of the pool)
        held[0].Done.SetResult();                                                   // and the answer is looked at here
        Assert.Equal((1, 1), (voice.Listed, voice.DefaultsAsked));
        Assert.Equal(new[] { David, Hedda }, editor.Installed);
        Assert.Equal(Hedda, editor.AutomaticVoice);
        Assert.All(Under<System.Windows.Controls.ComboBox>(editor), list => Assert.Equal(3, list.Items.Count));

        editor.Refresh();                                                           // asked again: an older answer comes late
        editor.Refresh();
        voice.Installed = new List<SpeechVoice>();
        held[2].Work();
        held[2].Done.SetResult();
        Assert.True(editor.SaysNoVoiceAtAll);
        voice.Installed = new List<SpeechVoice> { David, Hedda };
        held[1].Work();
        held[1].Done.SetResult();
        Assert.True(editor.SaysNoVoiceAtAll);                                       // the late one does not count

        var failed = new List<Exception>();
        var broken = new SettingsContext(t.Service, t.Applier, new AppServices
        {
            Speaker = voice,
            OffTheWindowsThread = _ => Task.FromException(new InvalidOperationException("no speech for " + A)),
        }, t.Host);
        var failing = new SpeechVoicesEditor(broken, () => "en", failed.Add);
        Assert.True(failing.SaysNoVoiceAtAll);
        var report = Assert.Single(failed);
        Assert.Contains(nameof(InvalidOperationException), report.Message);
        Assert.DoesNotContain("Fixture", report.ToString());
    });

    /// <summary>P98 (2), read: the app's default for "off the window's thread" is a thread of the pool, and Windows is
    /// asked for its voices (and its default) only from inside it. The tests hand in their own runner, so nothing
    /// else holds this: a card that asked on the window's thread again would pass them all.</summary>
    [Fact]
    public void TheVoicesCard_AsksWindowsOnAThreadOfThePool_ByDefault()
    {
        var code = SourceText.Code("SettingsUi", "Pages", "Alerts", "SpeechVoicesEditor.cs");
        const string runner = "(_ctx.Services.OffTheWindowsThread ?? Task.Run)(";
        Assert.Equal(1, code.Split(runner).Length - 1);
        int run = code.IndexOf(runner, StringComparison.Ordinal);
        Assert.Equal(1, code.Split("speaker.Voices()").Length - 1);
        Assert.Equal(1, code.Split("speaker.DefaultVoice()").Length - 1);
        Assert.True(code.IndexOf("speaker.Voices()", StringComparison.Ordinal) > run, "the question to Windows stands inside the runner");
        Assert.True(code.IndexOf("speaker.DefaultVoice()", StringComparison.Ordinal) > run);
    }

    /// <summary>P98 (5): a refresh builds the card with what is known and then asks Windows. When the answer is what
    /// the card shows already, the second build is skipped: its lists are the ones the player may have open or be
    /// focused in. An answer that differs (the voices, or Windows' default that "Automatic" names) builds it again.</summary>
    [Fact]
    public void TheVoicesCard_KeepsItsLists_WhenWindowsAnswersWithWhatTheCardShowsAlready() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SpeakAlerts = true;
        var voice = new Recorder { Installed = new List<SpeechVoice> { David, Hedda }, Default = David };
        var held = new List<(Action Work, TaskCompletionSource Done)>();
        var ctx = new SettingsContext(t.Service, t.Applier, new AppServices
        {
            Speaker = voice,
            OffTheWindowsThread = work =>
            {
                var done = new TaskCompletionSource();
                held.Add((work, done));
                return done.Task;
            },
        }, t.Host);
        var editor = new SpeechVoicesEditor(ctx, () => "en");   // Windows' default speaks English: "Automatic" names it
        void Answer(int ask)
        {
            held[ask].Work();
            held[ask].Done.SetResult();
        }
        List<System.Windows.Controls.ComboBox> Lists() => Under<System.Windows.Controls.ComboBox>(editor).ToList();
        // What Windows answers with each time is a new object with the same values, as in the app: the card compares values.
        SpeechVoice Fresh(SpeechVoice v) => new(v.Id, v.Name, v.Language);
        Answer(0);                                                                  // the first answer fills the Automatic-only lists
        Assert.All(Lists(), list => Assert.Equal(3, list.Items.Count));

        editor.Refresh();                                                           // built now, with what is known
        var shown = Lists();
        Assert.Equal(3, shown.Count);
        voice.Installed = new List<SpeechVoice> { Fresh(David), Fresh(Hedda) };
        voice.Default = Fresh(David);
        Answer(1);                                                                  // Windows says the same, in new objects
        Assert.All(Lists().Zip(shown), pair => Assert.Same(pair.Second, pair.First));   // the same lists, not new ones
        Assert.Equal(new[] { David, Hedda }, editor.Installed);

        voice.Installed = new List<SpeechVoice> { David, Hedda, Zira };             // a voice was installed
        editor.Refresh();
        shown = Lists();
        Answer(2);
        Assert.All(Lists().Zip(shown), pair => Assert.NotSame(pair.Second, pair.First));
        Assert.All(Lists(), list => Assert.Equal(4, list.Items.Count));
        Assert.Equal(new[] { David, Hedda, Zira }, editor.Installed);

        voice.Default = Zira;                                                       // Windows' default changed: "Automatic" names it
        editor.Refresh();
        shown = Lists();
        Answer(3);
        Assert.All(Lists().Zip(shown), pair => Assert.NotSame(pair.Second, pair.First));
        Assert.Equal(Zira, editor.AutomaticVoice);

        editor.Refresh();                                                           // and nothing changed since
        shown = Lists();
        voice.Installed = new List<SpeechVoice> { Fresh(David), Fresh(Hedda), Fresh(Zira) };
        voice.Default = Fresh(Zira);
        Answer(4);
        Assert.All(Lists().Zip(shown), pair => Assert.Same(pair.Second, pair.First));
    });

    [Fact]
    public void TheVoicesCard_OffersAutomaticAndTheInstalledVoices_AndStoresAChoicePerSeverity() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SpeakAlerts = true;
        var voice = new Recorder { Installed = new List<SpeechVoice> { David, Hedda } };
        var editor = new SpeechVoicesEditor(Context(t, voice), () => "de");
        Assert.Equal(new[] { David, Hedda }, editor.Installed);
        Assert.Equal(Hedda, editor.AutomaticVoice);                    // the voice of MultiPreview's language
        Assert.False(editor.SaysNoVoiceForTheLanguage);
        Assert.Null(editor.Chosen("critical"));

        editor.Choose("warning", David.Id);
        Assert.Equal(David.Id, editor.Chosen("warning"));
        Assert.Null(editor.Chosen("critical"));
        Assert.Equal(David.Id, SpeechVoiceChoice.Read(t.Service.Settings.SpeechVoices)["warning"]);
        Assert.True(t.Timer.Armed);                                    // a change is saved

        editor.Choose("warning", null);                                // back to Automatic
        Assert.Equal("", t.Service.Settings.SpeechVoices);
    });

    /// <summary>The card's lists themselves: one for each severity, "Automatic" and then the voices in Windows' order.
    /// A pick stores that voice, a list shows what is stored, and nothing is stored or saved that has not changed:
    /// not by a pick of what is chosen already, and not by opening the card with a voice Windows no longer has.</summary>
    [Fact]
    public void TheVoicesCardsLists_ShowWhatIsStored_AndStoreWhatIsPicked() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SpeakAlerts = true;
        var voice = new Recorder { Installed = new List<SpeechVoice> { David, Hedda, Zira } };
        var editor = new SpeechVoicesEditor(Context(t, voice), () => "en");
        List<System.Windows.Controls.ComboBox> Lists() => Under<System.Windows.Controls.ComboBox>(editor).ToList();
        // Critical, warning, info: Automatic and the three voices, and nothing chosen.
        Assert.Equal(new[] { (4, 0), (4, 0), (4, 0) }, Lists().Select(list => (list.Items.Count, list.SelectedIndex)));

        Lists()[1].SelectedIndex = 1;                                               // warning: the first voice of the list
        Assert.Equal(David.Id, editor.Chosen("warning"));
        Assert.Null(editor.Chosen("critical"));
        Assert.True(t.Timer.Armed);
        t.Timer.Elapse();                                                           // saved

        Lists()[2].SelectedIndex = 3;                                               // info: the last voice
        Assert.Equal(Zira.Id, editor.Chosen("info"));
        t.Timer.Elapse();
        editor.Refresh();                                                           // the page comes back to the card
        Assert.Equal(new[] { 0, 1, 3 }, Lists().Select(list => list.SelectedIndex));
        Assert.False(t.Timer.Armed);                                                // showing a choice stores nothing

        editor.Choose("warning", David.Id);                                         // what is chosen already
        Assert.False(t.Timer.Armed);
        Lists()[1].SelectedIndex = 0;                                               // back to Automatic
        Assert.Null(editor.Chosen("warning"));
        Assert.True(t.Timer.Armed);
        t.Timer.Elapse();

        // A voice that was chosen and has been removed from Windows since: the list shows Automatic, which is what
        // speaks, and opening the card neither changes the key nor asks for a save.
        t.Service.Settings.SpeechVoices = SpeechVoiceChoice.Set(t.Service.Settings.SpeechVoices, "critical", "voice:gone");
        editor.Refresh();
        Assert.Equal(new[] { 0, 0, 3 }, Lists().Select(list => list.SelectedIndex));
        Assert.Equal("voice:gone", editor.Chosen("critical"));
        Assert.False(t.Timer.Armed);
    });

    [Fact]
    public void TheVoicesCard_SaysSo_WhenWindowsHasNoVoiceForTheLanguage_OrNoneAtAll() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SpeakAlerts = true;
        var english = new SpeechVoicesEditor(Context(t, new Recorder()), () => "ja");
        Assert.Null(english.AutomaticVoice);
        Assert.True(english.SaysNoVoiceForTheLanguage);
        Assert.False(english.SaysNoVoiceAtAll);

        var none = new SpeechVoicesEditor(Context(t, new Recorder { Installed = new List<SpeechVoice>() }), () => "en");
        Assert.True(none.SaysNoVoiceAtAll);

        // A settings window opened without the app has no voice to ask: the card is there and offers Automatic only.
        var alone = new SpeechVoicesEditor(t.Ctx, () => "en");
        Assert.Empty(alone.Installed);
        alone.Try("critical");

        // While "Speak alerts" is off the card is hidden: Windows is asked nothing, and the card says nothing.
        t.Service.Settings.SpeakAlerts = false;
        var windows = new Recorder();
        var hidden = new SpeechVoicesEditor(Context(t, windows), () => "ja");
        Assert.Equal((0, 0), (windows.Listed, windows.DefaultsAsked));
        Assert.Empty(hidden.Installed);
        Assert.False(hidden.SaysNoVoiceForTheLanguage || hidden.SaysNoVoiceAtAll);
        t.Service.Settings.SpeakAlerts = true;
        hidden.Refresh();
        Assert.Equal((1, 1), (windows.Listed, windows.DefaultsAsked));
        Assert.True(hidden.SaysNoVoiceForTheLanguage);
    });

    /// <summary>Every player has spoken alerts off until they switch them on, and the page builds the Voices card
    /// while it is hidden too. Until the switch goes on the settings window does not ask Windows for its voices (in
    /// the app that is a call into Windows' speech on the window's thread). It asks once when the card comes into
    /// view: when the switch goes on, or when the page is opened with it on.</summary>
    [Fact]
    public void WhileSpeakAlertsIsOff_TheSoundsPageDoesNotAskWindowsForItsVoices_AndAsksWhenTheCardIsShown() => Sta.Run(() =>
    {
        using (var t = new TestSettings())
        {
            var voice = new Recorder { Installed = new List<SpeechVoice> { David, Hedda }, Default = David };
            using var h = new ShellHarness(t.Service, ShellHarness.English(), t.Timer, services: new AppServices { Speaker = voice, OffTheWindowsThread = RunNow });
            h.Open(AlertsPages.SoundsId);
            var card = (EditorVM)h.Shell.Vm.Current!.Find(SpeechVoicesEditor.ItemId)!;
            Assert.False(card.IsVisible);
            h.Open(HomePage.Id);
            h.Open(AlertsPages.SoundsId);                                           // another page and back
            Assert.Equal((0, 0), (voice.Listed, voice.DefaultsAsked));

            ((SettingVM)h.Shell.Vm.Current!.Find("alerts.sounds.speak")!).IsOn = true;
            h.Root.UpdateLayout();
            ShellHarness.Pump(50);
            Assert.True(card.IsVisible);
            Assert.Equal((1, 1), (voice.Listed, voice.DefaultsAsked));
            var editor = (SpeechVoicesEditor)card.Element;
            Assert.Equal(new[] { David, Hedda }, editor.Installed);
            Assert.All(Under<System.Windows.Controls.ComboBox>(editor), list => Assert.Equal(3, list.Items.Count));
        }

        using (var t = new TestSettings())
        {
            t.Service.Settings.SpeakAlerts = true;
            var voice = new Recorder { Installed = new List<SpeechVoice> { David, Hedda } };
            using var h = new ShellHarness(t.Service, ShellHarness.English(), t.Timer, services: new AppServices { Speaker = voice, OffTheWindowsThread = RunNow });
            h.Open(AlertsPages.SoundsId);
            Assert.Equal(1, voice.Listed);                                          // once: when it is built, not again when it is shown
            h.Open(HomePage.Id);
            h.Open(AlertsPages.SoundsId);
            Assert.Equal(2, voice.Listed);                                          // and once for each time the page is opened
        }
    });

    /// <summary>"Try" says a fixed sentence with that severity's voice at the voice volume. The sentence holds no
    /// character's name.</summary>
    [Fact]
    public void Try_AsksTheVoice_WithThatSeveritysVoice_AndAFixedSentence() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SpeakAlerts = true;
        t.Service.Settings.SpeechVolume = 70;
        var voice = new Recorder { Installed = new List<SpeechVoice> { David, Zira } };
        var editor = new SpeechVoicesEditor(Context(t, voice), () => "en");
        editor.Choose("info", Zira.Id);
        editor.Try("info");
        editor.Try("critical");
        Assert.Equal(new[] { ("L.S.Speech.Example", Zira.Id, 70), ("L.S.Speech.Example", David.Id, 70) }, voice.Said);

        // Automatic is Windows' own default voice where that speaks the language: the card names it and tries it.
        var withDefault = new Recorder { Installed = new List<SpeechVoice> { David, Zira }, Default = Zira };
        var second = new SpeechVoicesEditor(Context(t, withDefault), () => "en");
        Assert.Equal(Zira, second.AutomaticVoice);
        second.Try("critical");
        Assert.Equal(("L.S.Speech.Example", Zira.Id, 70), Assert.Single(withDefault.Said));
    });

    /// <summary>A voice that goes on until it is told to stop, and remembers each stop it was handed.</summary>
    private static Func<CancellationToken, Task> UntilStopped(List<CancellationToken> stops) => stop =>
    {
        stops.Add(stop);
        var speaking = new TaskCompletionSource();
        stop.Register(() => speaking.TrySetCanceled(stop));
        return speaking.Task;
    };

    /// <summary>Try says one sentence at a time: a new press stops the one before (five presses were five voices at
    /// once), and a try that was stopped is no failure.</summary>
    [Fact]
    public void Try_SaysOneSentenceAtATime_AndANewPressStopsTheOneBefore() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SpeakAlerts = true;
        var stops = new List<CancellationToken>();
        var failed = new List<Exception>();
        var voice = new Recorder { Answer = UntilStopped(stops) };
        var editor = new SpeechVoicesEditor(Context(t, voice), () => "en", failed.Add);
        for (int press = 0; press < 5; press++) editor.Try("critical");
        Assert.Equal(5, voice.Said.Count);
        Assert.Equal(1, voice.Most);                                                // never two at once
        Assert.Equal(new[] { true, true, true, true, false }, stops.Select(stop => stop.IsCancellationRequested));
        Assert.False(editor.SaysTryFailed);
        Assert.Empty(failed);
    });

    /// <summary>Leaving the page stops what is being tried: nothing goes on speaking behind another page.</summary>
    [Fact]
    public void LeavingThePage_StopsTheSentenceThatIsBeingTried() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SpeakAlerts = true;
        var stops = new List<CancellationToken>();
        var voice = new Recorder { Answer = UntilStopped(stops) };
        using var h = new ShellHarness(t.Service, ShellHarness.English(), t.Timer, services: new AppServices { Speaker = voice, OffTheWindowsThread = RunNow });
        h.Open(AlertsPages.SoundsId);
        var editor = (SpeechVoicesEditor)((EditorVM)h.Shell.Vm.Current!.Find(SpeechVoicesEditor.ItemId)!).Element;
        editor.Try("critical");
        Assert.False(Assert.Single(stops).IsCancellationRequested);
        h.Open(HomePage.Id);
        Assert.True(stops[0].IsCancellationRequested);
    });

    /// <summary>A voice that fails when it is tried shows one line on the card, however often it fails, and the next
    /// press takes the line away again. What is reported is the type of what was thrown, never its message. A try
    /// that a later press stopped shows nothing, whatever becomes of it.</summary>
    [Fact]
    public void ATryThatFails_ShowsOneLineOnTheCard_AndIsReportedByItsType() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SpeakAlerts = true;
        var failed = new List<Exception>();
        var voice = new Recorder { Answer = _ => throw new InvalidOperationException("no audio device for Fixture Alpha") };
        var editor = new SpeechVoicesEditor(Context(t, voice), () => "en", failed.Add);
        int Lines() => Under<System.Windows.Controls.TextBlock>(editor)
            .Count(line => line.Text == "L.S.Speech.TryFailed" && line.Visibility == System.Windows.Visibility.Visible);
        Assert.Equal((false, 0), (editor.SaysTryFailed, Lines()));

        editor.Try("critical");
        editor.Try("warning");
        Assert.Equal((true, 1), (editor.SaysTryFailed, Lines()));                   // one line, not one for each failure
        Assert.Equal(2, failed.Count);
        Assert.All(failed, report =>
        {
            Assert.Contains(nameof(InvalidOperationException), report.Message);
            Assert.DoesNotContain("Fixture", report.ToString());
        });

        // A voice that fails later, in its own time (the test finishes it): the line appears then.
        var later = new TaskCompletionSource();
        voice.Answer = _ => later.Task;
        editor.Try("critical");
        Assert.Equal((false, 0), (editor.SaysTryFailed, Lines()));                  // a new press takes the line away
        later.SetException(new TimeoutException("the device of Fixture Alpha did not answer"));
        Assert.Equal((true, 1), (editor.SaysTryFailed, Lines()));
        Assert.Equal(3, failed.Count);
        Assert.DoesNotContain("Fixture", failed[2].ToString());

        // A try that a later press stopped shows nothing when it fails afterwards, and the later one worked.
        var first = new TaskCompletionSource();
        voice.Answer = _ => first.Task;
        editor.Try("critical");
        voice.Answer = null;
        editor.Try("critical");
        first.SetException(new InvalidOperationException("stopped"));
        Assert.Equal((false, 0), (editor.SaysTryFailed, Lines()));
        Assert.Equal(3, failed.Count);
    });

    /// <summary>RB-m3: "Speak alerts" switched off in the middle of a try. The card goes out of view, and the
    /// sentence that was being tried is stopped: nothing goes on speaking for a switch that is off. A try that was
    /// stopped is no failure.</summary>
    [Fact]
    public void SwitchingSpeakAlertsOff_StopsTheSentenceThatIsBeingTried() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SpeakAlerts = true;
        var stops = new List<CancellationToken>();
        var voice = new Recorder { Answer = UntilStopped(stops) };
        using var h = new ShellHarness(t.Service, ShellHarness.English(), t.Timer, services: new AppServices { Speaker = voice, OffTheWindowsThread = RunNow });
        h.Open(AlertsPages.SoundsId);
        var card = (EditorVM)h.Shell.Vm.Current!.Find(SpeechVoicesEditor.ItemId)!;
        var editor = (SpeechVoicesEditor)card.Element;
        editor.Try("critical");
        Assert.True(card.IsVisible);
        Assert.False(Assert.Single(stops).IsCancellationRequested);

        ((SettingVM)h.Shell.Vm.Current!.Find("alerts.sounds.speak")!).IsOn = false;
        h.Root.UpdateLayout();
        ShellHarness.Pump(50);
        Assert.False(card.IsVisible);
        Assert.True(stops[0].IsCancellationRequested);
        Assert.False(editor.SaysTryFailed);
    });

    /// <summary>Lets the window's thread do what was handed to it, and nothing more: no time is waited for.</summary>
    private static void LetTheWindowsThreadCatchUp() =>
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);

    /// <summary>RB-m5: the real voice finishes on a thread of its own, never on the window's. What a try came to is
    /// then handed to the window's thread, and reaches the card when that thread gets to it: the line, and the
    /// report by type.</summary>
    [Fact]
    public void ATryThatFailsOnAnotherThread_ReachesTheCard_OnTheWindowsThread() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SpeakAlerts = true;
        var failed = new List<Exception>();
        var later = new TaskCompletionSource();
        var voice = new Recorder { Answer = _ => later.Task };
        var editor = new SpeechVoicesEditor(Context(t, voice), () => "en", failed.Add);
        editor.Try("critical");
        LetTheWindowsThreadCatchUp();
        Assert.False(editor.SaysTryFailed);

        // The voice fails on a thread of its own. (What follows from it on that thread has run when the thread is over.)
        var voiceThread = new Thread(() => later.SetException(new InvalidOperationException("no audio device for Fixture Alpha")));
        voiceThread.Start();
        voiceThread.Join();
        Assert.Equal((false, 0), (editor.SaysTryFailed, failed.Count));             // nothing of the card is touched on that thread
        LetTheWindowsThreadCatchUp();
        Assert.True(editor.SaysTryFailed);
        var reported = Assert.Single(failed);
        Assert.Contains(nameof(InvalidOperationException), reported.Message);
        Assert.DoesNotContain("Fixture", reported.ToString());
    });

    /// <summary>RB-m6: whatever the voice throws at the card stays in the card. A voice whose SayAsync throws before
    /// it hands back a task (a device that is not there) is a try that failed, not an exception out of the button's
    /// click; and a voice that throws when it is told to stop does not keep the next press from trying. Both are
    /// reported by type.</summary>
    [Fact]
    public void AVoiceThatThrowsBeforeItStarts_OrWhenItIsToldToStop_NeverLeavesTheCardAsAnException() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SpeakAlerts = true;
        var failed = new List<Exception>();
        var voice = new Recorder { Refuses = new InvalidOperationException("no audio device for Fixture Alpha") };
        var editor = new SpeechVoicesEditor(Context(t, voice), () => "en", failed.Add);
        Assert.Null(Record.Exception(() => editor.Try("critical")));
        Assert.True(editor.SaysTryFailed);
        var refused = Assert.Single(failed);
        Assert.Contains(nameof(InvalidOperationException), refused.Message);
        Assert.DoesNotContain("Fixture", refused.ToString());

        failed.Clear();
        voice.Refuses = null;
        voice.Answer = stop =>
        {
            stop.Register(() => throw new FormatException("the device threw for Fixture Alpha when it was told to stop"));
            return new TaskCompletionSource().Task;
        };
        editor.Try("critical");                                                     // being said, by a voice that will throw at its stop
        voice.Answer = null;
        Assert.Null(Record.Exception(() => editor.Try("warning")));                 // the new press tells it to stop
        Assert.Equal(2, voice.Said.Count);                                          // and still tries
        var stopped = Assert.Single(failed);
        Assert.Contains(nameof(FormatException), stopped.Message);
        Assert.DoesNotContain("Fixture", stopped.ToString());
        Assert.False(editor.SaysTryFailed);                                         // a stop that throws is not a try that failed
    });

    // ── the real voice, as far as a test may go ──────────────────────────────

    /// <summary>The real class lists what Windows has without making a sound, and does not touch the device when
    /// there is nothing to say or the volume is nothing. Nothing is spoken here.</summary>
    [Fact]
    public async Task TheVoiceOfWindows_ListsItsVoices_AndSaysNothingAtVolumeNothing()
    {
        var speaker = new WindowsSpeaker();
        var voices = speaker.Voices();                      // an empty list on a PC without voices: not an error
        Assert.All(voices, v => Assert.False(string.IsNullOrEmpty(v.Id)));
        Assert.True(speaker.DefaultVoice() is not { Id: "" });   // Windows' default voice, or null where Windows can't say: not an error either
        await speaker.SayAsync("", "", 100, CancellationToken.None);
        await speaker.SayAsync("   ", "", 100, CancellationToken.None);
        await speaker.SayAsync("Fixture Alpha, Under attack", "", 0, CancellationToken.None);
        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => speaker.SayAsync("Fixture Alpha, Under attack", "", 100, stopped.Token));
    }

    /// <summary>What the voice is given is plain text: the class synthesizes text and knows no markup. Read,
    /// because nothing may be spoken.</summary>
    [Fact]
    public void TheVoiceOfWindows_SynthesizesPlainText_AndKnowsNoMarkup()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "WindowsSpeaker.cs"));
        Assert.Contains("SynthesizeTextToStreamAsync(text)", code);
        Assert.DoesNotContain("Ssml", code);
    }

    /// <summary>Told to stop in the moment between the last look at the stop and the stop being registered with the
    /// player, the registered stop runs at once, before anything plays, and the whole sentence would then be played.
    /// So the stop is looked at once more after it is registered and before the sound starts. Read, because nothing
    /// may be spoken; and read without the lines that are only a comment (RB-m8), so that the look does not count
    /// once it is commented out.</summary>
    [Fact]
    public void TheVoiceOfWindows_LooksAtTheStopOnceMore_BetweenRegisteringItAndPlaying()
    {
        var code = SourceText.Code("Services", "WindowsSpeaker.cs");
        int registered = code.IndexOf("stop.Register(", StringComparison.Ordinal);
        int played = code.IndexOf("player.PlaySync();", StringComparison.Ordinal);
        Assert.True(registered > 0 && played > registered, "the stop is registered before the sound is played");
        int looked = code.IndexOf("stop.ThrowIfCancellationRequested();", registered, StringComparison.Ordinal);
        Assert.True(looked > registered && looked < played, "the stop is looked at again after it is registered and before the sound starts");

        // What "without the lines that are only a comment" is: such a line goes, and a line of code keeps its own comment.
        Assert.Equal("a();  // kept\nb();", SourceText.WithoutCommentLines("a();  // kept\r\n    // b();\n/// c();\nb();"));
    }

    /// <summary>The sentence is built on the pump's thread, and its texts are looked up there. A key that is in no
    /// dictionary would send WPF's lookup on to the system resources, which make a hidden window on whatever thread
    /// asks. So every key the sentence can look up, with the two functions App hands the way, is in the English
    /// strings: for every built-in event, for a rule that is gone, and for one, two and three clients.</summary>
    [Fact]
    public void EveryKeyTheSentenceCanLookUp_IsInTheEnglishStrings()
    {
        var english = TestStrings.English();
        var asked = new HashSet<string>();
        var events = AlertEvents.Listed.Select(e => e.Key).Append("custom:00000000").ToList();
        var before = LocalizationService.DetachedStrings;
        LocalizationService.DetachedStrings = key =>
        {
            asked.Add(key);
            return null;
        };
        try
        {
            foreach (var evt in events)
            {
                for (int clients = 1; clients <= 3; clients++)
                    SpokenAlerts.Text(new Utterance(evt, "critical", new[] { A, B, "Fixture Charlie" }.Take(clients).ToArray(), Noon),
                        EveMultiPreview.Views.AlertHub.EventDisplayName, LocalizationService.Str);
                SpokenAlerts.Text(new Utterance(evt, "critical", new[] { A, B, "Fixture Charlie" }, Noon) { Still = true },
                    EveMultiPreview.Views.AlertHub.EventDisplayName, LocalizationService.Str, more: true);
            }
        }
        finally { LocalizationService.DetachedStrings = before; }
        Assert.Equal(events.Count + 3, asked.Count);        // each event's name, the sentence for several, "more" and "Still"
        Assert.Contains("L.Speech.Many", asked);
        Assert.Contains("L.Speech.More", asked);
        Assert.Contains("L.Speech.Still", asked);
        Assert.All(asked, key => Assert.True(english.ContainsKey(key), key + " is in no dictionary"));
    }

    /// <summary>App makes the voice and its way at startup, hands the way the last word of a chain of repeats, asks
    /// do-not-disturb for it as it asks for the sound, hands it the question "is this alert still wanted" (not for a
    /// muted character, a snoozed event or a client the player has looked at since), and stops it at exit before
    /// anything is disposed, behind the history's write (FY-m1: the player's data first). Read, because App can't run
    /// in a test.</summary>
    [Fact]
    public void App_SpeaksThroughItsWays_HandsOverTheLastWordOfAChain_AndStopsTheVoiceAtExit()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        Assert.Contains("_speaker = new WindowsSpeaker();", app);
        // The whole call: what the settings are, do-not-disturb, an event's name, the strings, the language, the
        // error log, and what the player has dealt with since the alert.
        Assert.Contains(
            "            _spokenWay = new SpokenWay(_speaker, () => _settings.Settings,\n" +
            "                (s, severity) => _doNotDisturb.Silences(s, severity, DateTime.Now),\n" +
            "                AlertHub.EventDisplayName, LocalizationService.Str, () => LocalizationService.CurrentLanguage, LogError,\n" +
            "                stillWanted: alert => !_thumbnailManager.IsCharacterAlertMuted(alert.Character) && !_snoozes.IsSnoozed(alert.Character, alert.EventKey)\n" +
            "                    && AlertWays.StillUnseen(alert, _thumbnailManager.Attention.Has));\n" +
            "            _alertWays.Add(_spokenWay);\n" +
            "            _thumbnailManager.Attention.Looked += _spokenWay.Looked;\n" +
            "            _spokenWay.Follow(_settings.Settings.SpeakAlerts);\n", app);
        // FX-m4: the switch is followed after every settings change, where the notifications' is.
        int live = app.IndexOf("Action applyLiveSettings = () =>", StringComparison.Ordinal);
        Assert.Contains("\n            _spokenWay?.Follow(_settings!.Settings.SpeakAlerts);", app[live..app.IndexOf("\n        };", live, StringComparison.Ordinal)]);
        Assert.Contains("_alertWays.Add(_spokenWay);", app);
        // The hand-off reaches the voice and (IDEAS P82) Discord; the lambda reads the fields when it is called.
        int handOff = app.IndexOf("_escalation.HandOff = ", StringComparison.Ordinal);
        Assert.True(handOff >= 0, "the escalation's hand-off is set");
        var handOffLine = app[handOff..app.IndexOf('\n', handOff)];
        Assert.Contains("_spokenWay?.HandedOff(alert)", handOffLine);
        Assert.Contains("_pushWay?.HandedOff(alert)", handOffLine);
        Assert.Contains("Speaker = _speaker,", app);
        Assert.Contains("VoiceAnswered = () => _spokenWay?.VoiceAnswered(),", app);   // a Try heard on the Voices card ends the run of failures
        int exit = app.IndexOf("protected override void OnExit(", StringComparison.Ordinal);
        int data = app.IndexOf("\n        _alertHistory?.Flush(TimeSpan.FromSeconds(2));\n", exit, StringComparison.Ordinal);
        int stop = app.IndexOf("_spokenWay?.Stop();", exit, StringComparison.Ordinal);
        Assert.True(data > exit && stop > data, "the history is written before the voice is stopped");
        Assert.True(stop < app.IndexOf("_alertHub?.Dispose();", exit, StringComparison.Ordinal), "the voice is stopped before anything is disposed");
    }

    // ── P85: what the voice says, and when it stops asking ──────────────────

    private static string[] Fixtures(int from, int count) => Enumerable.Range(from, count).Select(i => "Fixture " + i).ToArray();

    /// <summary>Raises the alerts as if they came in the same instant, so that the pump gathers them into one
    /// sentence, and waits until it is idle again.</summary>
    private static async Task Together(Rig rig, string evt, params string[] who)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Gate = gate;
        foreach (var one in who) rig.Way.Raised(rig.Notice(one, evt), rig.Settings);
        rig.Gate = null;
        gate.SetResult();
        await rig.Idle();
    }

    /// <summary>Ten clients take a fleet warp: "5 clients: Under attack" twice sounds like a repeat. A sentence that
    /// counts, directly after one that counted for the same event, says "more clients". Not after another event's,
    /// not after a sentence that named its clients, and not when the first was said long before (the second is then
    /// no continuation of it).</summary>
    [Fact]
    public async Task ASentenceThatCounts_DirectlyAfterOneForTheSameEvent_SaysMoreClients()
    {
        var rig = new Rig();
        Task Raise(string evt, params string[] who) => Together(rig, evt, who);
        await Raise("attack", Fixtures(1, 3));
        await Raise("attack", Fixtures(4, 3));
        await Raise("attack", Fixtures(7, 3));
        await Raise("decloak", Fixtures(1, 3));              // another event: its first count sentence
        await Raise("attack", Fixtures(10, 3));              // and the one before this was not for attack
        await Raise("attack", "Fixture 20");                 // a sentence that names its client
        await Raise("attack", Fixtures(21, 3));              // so this one starts afresh
        rig.Now = rig.Now.AddSeconds(11);                    // a count sentence said long ago
        await Raise("attack", Fixtures(30, 3));
        Assert.Equal(new[]
        {
            "3 clients: event attack", "3 more clients: event attack", "3 more clients: event attack",
            "3 clients: event decloak", "3 clients: event attack",
            "Fixture 20, event attack", "3 clients: event attack",
            "3 clients: event attack",
        }, rig.Voice.Said.Select(s => s.Text));
    }

    /// <summary>A sentence that was never said (the voice threw) is no sentence the next one follows.</summary>
    [Fact]
    public async Task ASentenceTheVoiceFailedOn_IsNotOneTheNextFollows()
    {
        var rig = new Rig();
        rig.Voice.Answer = _ => throw new FormatException("no audio device");
        await Together(rig, "attack", Fixtures(1, 3));
        rig.Voice.Answer = null;
        await Together(rig, "attack", Fixtures(4, 3));
        Assert.Equal(new[] { "3 clients: event attack", "3 clients: event attack" }, rig.Voice.Said.Select(s => s.Text));
    }

    /// <summary>The last word of a chain of repeats begins "Still:"; the alert that started the chain, and every
    /// other, does not.</summary>
    [Fact]
    public async Task TheLastWordOfAChain_BeginsWithStill_AndNothingElseDoes()
    {
        var rig = new Rig();
        rig.Way.Raised(rig.Notice(A, "attack"), rig.Settings);
        await rig.Idle();
        rig.Now = Noon.AddSeconds(5);
        rig.Way.HandedOff(new UnseenAlert(Noon, A, "attack", "critical"));
        await rig.Idle();
        rig.Way.Raised(rig.Notice(B, "decloak"), rig.Settings);
        await rig.Idle();
        Assert.Equal(new[] { A + ", event attack", "Still: " + A + ", event attack", B + ", event decloak" }, rig.Voice.Said.Select(s => s.Text));
    }

    /// <summary>"Still" and "more" contradict each other: three clients just counted as "3 clients: X" come back as
    /// the last word of a chain a few seconds later (the chain's word is not held back by the 30-second rule), and
    /// that says "Still: 3 clients: X", not "Still: 3 more clients: X".</summary>
    [Fact]
    public async Task TheLastWordOfAChain_RightAfterACountSentence_SaysNoMore()
    {
        var rig = new Rig();
        await Together(rig, "attack", Fixtures(1, 3));
        rig.Now = rig.Now.AddSeconds(5);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Gate = gate;
        foreach (var one in Fixtures(1, 3)) rig.Way.HandedOff(new UnseenAlert(Noon, one, "attack", "critical"));
        rig.Gate = null;
        gate.SetResult();
        await rig.Idle();
        Assert.Equal(new[] { "3 clients: event attack", "Still: 3 clients: event attack" }, rig.Voice.Said.Select(x => x.Text));
    }

    /// <summary>An audio device that is not there fails every sentence. After three failures in a row the voice is
    /// not asked again: it is reported once with a fixed text that names no character, and what was not said is
    /// taken afresh. Switching "Speak alerts" off and on is the way back, so a voice that has recovered is heard
    /// again; a settings change that leaves the switch on is not.</summary>
    [Fact]
    public async Task AVoiceThatFailedThreeTimesInARow_IsAskedNoMore_UntilSpeakAlertsIsSwitchedOffAndOn()
    {
        var rig = new Rig();
        rig.Voice.Answer = _ => throw new FormatException("no audio device for Fixture Alpha");
        async Task Hit(int i)
        {
            rig.Way.Raised(rig.Notice("Fixture " + i, "attack"), rig.Settings);
            await rig.Idle();
        }
        for (int i = 1; i <= 3; i++) await Hit(i);
        Assert.Equal(3, SpokenWay.MostFailures);
        Assert.Equal((3, 4), (rig.Voice.Said.Count, rig.Failed.Count));                       // three failures and the one line about them
        Assert.Single(rig.Failed, report => report.Message.Contains("in a row", StringComparison.Ordinal));
        Assert.All(rig.Failed, report => Assert.DoesNotContain("Fixture", report.ToString()));

        await Hit(4);
        await Hit(5);
        rig.Way.Follow(true);                                   // a settings change, the switch still on
        await Hit(6);
        Assert.Equal((3, 4, 0), (rig.Voice.Said.Count, rig.Failed.Count, rig.Way.Spoken.Waiting));  // not asked, nothing more reported

        rig.Way.Follow(false);                                  // off, and on again: the voice has been mended meanwhile
        rig.Way.Follow(true);
        rig.Voice.Answer = null;
        await Hit(4);                                           // never said, so taken afresh
        Assert.Equal("Fixture 4, event attack", rig.Voice.Said[^1].Text);
        Assert.Equal((4, 4), (rig.Voice.Said.Count, rig.Failed.Count));
    }

    /// <summary>"In a row": a sentence that is said ends the count, so a voice that fails now and then is asked for
    /// good.</summary>
    [Fact]
    public async Task TheFailuresMustBeInARow_ASentenceThatIsSaidStartsTheCountAnew()
    {
        var rig = new Rig();
        async Task Hit(int i)
        {
            rig.Way.Raised(rig.Notice("Fixture " + i, "attack"), rig.Settings);
            await rig.Idle();
        }
        rig.Voice.Answer = _ => throw new FormatException("no audio device");
        await Hit(1);
        await Hit(2);
        rig.Voice.Answer = null;
        await Hit(3);                                           // said
        rig.Voice.Answer = _ => throw new FormatException("no audio device");
        await Hit(4);
        await Hit(5);
        rig.Voice.Answer = null;
        await Hit(6);
        Assert.Equal(6, rig.Voice.Said.Count);                  // every one was asked
        Assert.DoesNotContain(rig.Failed, report => report.Message.Contains("in a row", StringComparison.Ordinal));
    }

    /// <summary>The count is of the voice's failures. A do-not-disturb that can't be asked at a sentence's turn
    /// costs that sentence (RB-m4) and is not the voice's doing: three of them do not stop the voice.</summary>
    [Fact]
    public async Task OnlyTheVoicesFailuresAreCounted()
    {
        var rig = new Rig();
        int calls = 0;      // asked once as the alert is taken (answers), once at its turn (throws): for the first three alerts
        rig.HeldBy = (_, _) => ++calls <= 6 && calls % 2 == 0 ? throw new KeyNotFoundException("The given key 'Fixture Alpha' was not present.") : false;
        for (int i = 1; i <= 4; i++)
        {
            rig.Way.Raised(rig.Notice("Fixture " + i, "attack"), rig.Settings);
            await rig.Idle();
        }
        Assert.Equal(new[] { "Fixture 4, event attack" }, rig.Voice.Said.Select(s => s.Text));
        Assert.Equal(3, rig.Failed.Count);
        Assert.All(rig.Failed, report => Assert.Contains(nameof(KeyNotFoundException), report.Message));
    }

    /// <summary>A voice that is told to stop (a cancellation it throws that is not MultiPreview closing) is no failure
    /// of the voice: three of them do not stop it. The breaker counts what the voice threw, not what it cancelled.</summary>
    [Fact]
    public async Task ACancellationTheVoiceThrows_IsNoFailureOfTheCount_ThreeOfThemDoNotStopTheVoice()
    {
        var rig = new Rig();
        rig.Voice.Answer = _ => throw new OperationCanceledException();
        async Task Hit(int i)
        {
            rig.Way.Raised(rig.Notice("Fixture " + i, "attack"), rig.Settings);
            await rig.Idle();
        }
        for (int i = 1; i <= SpokenWay.MostFailures; i++) await Hit(i);
        Assert.DoesNotContain(rig.Failed, report => report.Message.Contains("in a row", StringComparison.Ordinal));
        rig.Voice.Answer = null;
        await Hit(4);                                           // the voice is still asked
        Assert.Equal("Fixture 4, event attack", rig.Voice.Said[^1].Text);
        Assert.Equal(4, rig.Voice.Said.Count);
    }

    /// <summary>The voice mended and heard on the Voices card (a Try that did not throw) ends the run of failures: the
    /// alerts are spoken again without "Speak alerts" being switched off and on. Without it a mended device stays
    /// silent for alerts while the card's Try works.</summary>
    [Fact]
    public async Task AVoiceThatFailedThreeTimes_IsAskedAgain_OnceItAnswersATryOnTheVoicesCard()
    {
        var rig = new Rig();
        rig.Voice.Answer = _ => throw new FormatException("no audio device");
        async Task Hit(int i)
        {
            rig.Way.Raised(rig.Notice("Fixture " + i, "attack"), rig.Settings);
            await rig.Idle();
        }
        for (int i = 1; i <= 3; i++) await Hit(i);
        await Hit(4);
        Assert.Equal(3, rig.Voice.Said.Count);                  // given up: not asked
        rig.Voice.Answer = null;                                // the device is back
        await Hit(5);
        Assert.Equal(3, rig.Voice.Said.Count);                  // nothing has told the alerts' voice yet

        rig.Way.VoiceAnswered();                                // the card's Try was heard
        await Hit(6);
        Assert.Equal("Fixture 6, event attack", rig.Voice.Said[^1].Text);
        Assert.Equal(4, rig.Voice.Said.Count);

        // The run is counted anew: two more failures do not give the voice up again.
        rig.Voice.Answer = _ => throw new FormatException("no audio device");
        await Hit(7);
        await Hit(8);
        rig.Voice.Answer = null;
        await Hit(9);
        Assert.Equal(7, rig.Voice.Said.Count);
    }

    /// <summary>The Voices card tells the app when a Try was heard (<see cref="AppServices.VoiceAnswered"/>): once for
    /// each Try that spoke without throwing and was the last one pressed. A Try that threw, or that a later press
    /// stopped, tells nothing.</summary>
    [Fact]
    public void ATryThatIsHeard_TellsTheApp_AndATryThatFailsOrWasStopped_DoesNot() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.SpeakAlerts = true;
        int heard = 0;
        var voice = new Recorder();
        var ctx = new SettingsContext(t.Service, t.Applier,
            new AppServices { Speaker = voice, OffTheWindowsThread = RunNow, VoiceAnswered = () => heard++ }, t.Host);
        var editor = new SpeechVoicesEditor(ctx, () => "en", _ => { });
        editor.Try("critical");
        Assert.Equal(1, heard);

        voice.Answer = _ => throw new InvalidOperationException("no audio device");
        editor.Try("critical");
        Assert.Equal((1, true), (heard, editor.SaysTryFailed));

        var first = new TaskCompletionSource();
        voice.Answer = _ => first.Task;
        editor.Try("critical");
        voice.Answer = _ => throw new InvalidOperationException("no audio device");
        editor.Try("critical");                                 // the later press failed
        first.SetResult();                                      // the earlier one was heard after being replaced
        Assert.Equal(1, heard);

        // A window opened without the app has nobody to tell.
        new SpeechVoicesEditor(Context(t, new Recorder()), () => "en").Try("critical");
        Assert.Equal(1, heard);
    });

    /// <summary>P85: a player who looks for "text to speech", "TTS" or "read aloud" is taken to the help of spoken
    /// alerts. The English help body is part of what search matches, whatever the language is.</summary>
    [Theory]
    [InlineData("text to speech")]
    [InlineData("TTS")]
    [InlineData("read aloud")]
    public void TheSpeechHelp_IsFound_ByTheOtherNamesForSpeech(string query)
    {
        var english = TestStrings.English();
        string Resolve(string key) => english.TryGetValue(key, out var text) ? text : "";
        var index = SearchIndex.Build(SettingsRegistry.Pages, HelpTopics.All, Resolve, Resolve);
        Assert.Contains(SearchIndex.Query(index, query, max: 500),
            e => e.Kind == SearchKind.Help && e.Text == english["L.Help.alerts.sounds.speech.Title"]);
    }
}
