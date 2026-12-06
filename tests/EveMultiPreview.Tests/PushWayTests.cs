using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #2: the fourth way an alert reaches the player. A fake sender, a handed-in clock whose waits move it,
/// and no network.</summary>
public class PushWayTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two";
    private const string Stored = "dpapi1:fake";

    private sealed class FakeSender : IPushSender
    {
        public Func<PushResult> Answer { get; set; } = () => new PushResult(PushOutcome.Sent, 204);
        public List<string> Sent { get; } = new();
        /// <summary>The mention each message was handed, in the order of <see cref="Sent"/>.</summary>
        public List<PushMention> Mentions { get; } = new();
        /// <summary>Runs while a message is on its way (a test raises more alerts from it).</summary>
        public Action? OnSend { get; set; }
        public Task<PushResult> SendAsync(Uri webhook, string content, CancellationToken cancel, PushMention mention = PushMention.None)
        {
            Sent.Add(content);
            Mentions.Add(mention);
            OnSend?.Invoke();
            return Task.FromResult(Answer());
        }
    }

    private sealed class Rig
    {
        public DateTime Now = new(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);
        public TimeSpan? Idle = TimeSpan.FromMinutes(10);
        public bool Silenced;
        public readonly FakeSender Sender = new();
        public readonly List<Exception> Failed = new();
        public readonly PushWay Way;

        public Rig()
        {
            DiscordWebhook.TryParse(DiscordWebhookTests.Link, out var link);
            Way = new PushWay(Sender, stored => stored == Stored ? link : null, (_, _) => Silenced, () => Idle,
                key => key == "attack" ? "Under attack" : key, (_, english) => english,
                () => Now, (d, _) => { Now += d; return Task.CompletedTask; }, Failed.Add);
        }

        public AppSettings On(int from = 0, bool away = true, int mention = 0) =>
            new() { PushAlerts = true, PushAlertsFrom = from, PushOnlyWhenAway = away, PushDiscordWebhook = Stored, PushMention = mention };

        public void Raise(AppSettings s, string who = A, string evt = "attack", string severity = "critical")
        {
            if (Way.IsOn(s)) Way.Raised(new AlertNotice(Now, who, evt, severity, false), s);
            Way.Pump.Idle.GetAwaiter().GetResult();
        }

        public void HandOff(string who = A, string severity = "critical")
        {
            Way.HandedOff(new UnseenAlert(Now, who, "attack", severity));
            Way.Pump.Idle.GetAwaiter().GetResult();
        }
    }

    [Fact]
    public void SwitchedOff_OrNoLink_OrBelowTheSeverity_NothingIsSent()
    {
        var rig = new Rig();
        Assert.False(rig.Way.IsOn(new AppSettings()));
        Assert.False(rig.Way.IsOn(new AppSettings { PushAlerts = true }));                         // no link
        Assert.False(rig.Way.IsOn(new AppSettings { PushDiscordWebhook = Stored }));               // switched off
        rig.Raise(rig.On(), severity: "warning");
        rig.Raise(new AppSettings { PushAlerts = true, PushDiscordWebhook = "dpapi1:another-pc" });  // a link this PC can't read
        Assert.Empty(rig.Sender.Sent);
        rig.Raise(rig.On(from: 1), severity: "warning");
        Assert.Single(rig.Sender.Sent);
    }

    [Fact]
    public void WhileThePlayerIsAtThePC_NothingIsSent_UnlessOnlyWhileAwayIsOff()
    {
        var rig = new Rig { Idle = TimeSpan.FromSeconds(30) };
        rig.Raise(rig.On());
        Assert.Empty(rig.Sender.Sent);
        rig.Raise(rig.On(away: false));
        Assert.Single(rig.Sender.Sent);
        rig.Idle = null;                                                                          // Windows won't say: counts as away
        rig.Raise(rig.On(), who: B);
        Assert.Equal(2, rig.Sender.Sent.Count);
    }

    [Fact]
    public void DoNotDisturb_HoldsIt_AsItHoldsTheSound()
    {
        var rig = new Rig { Silenced = true };
        rig.Raise(rig.On());
        Assert.Empty(rig.Sender.Sent);
    }

    [Fact]
    public void HandedOff_PushesTheLine_EvenWithinSameAgain()
    {
        var rig = new Rig();
        var s = rig.On();
        rig.Raise(s);
        Assert.Single(rig.Sender.Sent);
        rig.Now += TimeSpan.FromSeconds(30);
        rig.Raise(s);                                                                              // a plain repeat 30 s later is held back ...
        Assert.Single(rig.Sender.Sent);
        rig.HandOff();                                                                             // ... the hand-off is not
        Assert.Equal(2, rig.Sender.Sent.Count);
        Assert.Contains("Fixture Alpha", rig.Sender.Sent[1]);
    }

    [Fact]
    public void HandedOff_StillObeysTheGates()
    {
        var rig = new Rig();
        rig.Way.Follow(new AppSettings { PushAlerts = false, PushDiscordWebhook = Stored });        // switched off
        rig.HandOff();
        rig.Way.Follow(new AppSettings { PushAlerts = true });                                      // no link
        rig.HandOff();
        rig.Way.Follow(new AppSettings { PushAlerts = true, PushDiscordWebhook = "dpapi1:another-pc" });   // a link this PC can't read
        rig.HandOff();
        rig.Way.Follow(rig.On());
        rig.Silenced = true;                                                                       // do-not-disturb
        rig.HandOff();
        rig.Silenced = false;
        rig.Idle = TimeSpan.FromSeconds(30);                                                       // the player is at the PC
        rig.HandOff();
        rig.Idle = TimeSpan.FromMinutes(10);
        rig.Way.Follow(rig.On(from: 0));
        rig.HandOff(severity: "warning");                                                          // below "Push alerts from"
        Assert.Empty(rig.Sender.Sent);
        Assert.Equal(0, rig.Way.Ledger.Waiting);

        rig.HandOff();                                                                             // every gate open: it goes
        Assert.Single(rig.Sender.Sent);
    }

    [Fact]
    public void HandedOff_BeforeAnySettings_DoesNothing()
    {
        var rig = new Rig();
        rig.HandOff();
        Assert.Empty(rig.Sender.Sent);
        Assert.Equal(0, rig.Way.Ledger.Waiting);
    }

    [Fact]
    public void AnAlert_ReachesDiscord_AsOneMessage_WithTheCharacterAndTheEvent()
    {
        var rig = new Rig();
        rig.Raise(rig.On());
        var message = Assert.Single(rig.Sender.Sent);
        Assert.Contains("Fixture Alpha", message);
        Assert.Contains("Under attack", message);
        Assert.Equal(PushOutcome.Sent, rig.Way.Status!.Outcome);
    }

    [Fact]
    public void ADeletedWebhook_StopsTheSending_SaysSoOnce_AndANewLinkStartsAgain()
    {
        var rig = new Rig();
        rig.Sender.Answer = () => new PushResult(PushOutcome.Gone, 404);
        var s = rig.On();
        rig.Way.Follow(s);
        rig.Raise(s);
        rig.Raise(s, who: B);
        Assert.Single(rig.Sender.Sent);
        Assert.Equal((PushOutcome.Gone, 404), (rig.Way.Status!.Outcome, rig.Way.Status.Status));
        Assert.Single(rig.Failed);

        rig.Sender.Answer = () => new PushResult(PushOutcome.Sent, 204);
        rig.Way.Follow(new AppSettings { PushAlerts = true, PushDiscordWebhook = "dpapi1:other" });   // another link was saved
        rig.Way.Follow(s);
        rig.Raise(s);
        Assert.Equal(2, rig.Sender.Sent.Count);
    }

    [Fact]
    public void DiscordOutOfReach_TheAlertWaits_AndGoesWhenDiscordIsBack()
    {
        var rig = new Rig();
        int calls = 0;
        rig.Sender.Answer = () => ++calls < 3 ? new PushResult(PushOutcome.Unreachable) : new PushResult(PushOutcome.Sent, 204);
        rig.Raise(rig.On());
        Assert.Equal(3, rig.Sender.Sent.Count);                                                    // 5 s and 15 s later, by the clock it was handed
        Assert.Equal(PushOutcome.Sent, rig.Way.Status!.Outcome);
        Assert.Single(rig.Failed);                                                                 // said once, not at every try
    }

    [Fact]
    public void ASenderThatThrows_CostsThatMessage_NeverTheAlert()
    {
        var rig = new Rig();
        rig.Sender.Answer = () => throw new InvalidOperationException("boom " + DiscordWebhookTests.Link);
        rig.Raise(rig.On());                                                                        // returns; nothing escapes
        Assert.NotEmpty(rig.Failed);
    }

    [Fact]
    public void NothingThatIsReported_HoldsTheLinkOrAName()
    {
        var rig = new Rig();
        foreach (var answer in new[] { new PushResult(PushOutcome.Gone, 404), new PushResult(PushOutcome.Refused, 400), new PushResult(PushOutcome.Unreachable) })
        {
            rig.Sender.Answer = () => answer;
            rig.Way.Follow(new AppSettings());
            rig.Way.Follow(rig.On());
            rig.Raise(rig.On());
        }
        rig.Sender.Answer = () => throw new InvalidOperationException(DiscordWebhookTests.Link + " " + A);
        rig.Way.Follow(new AppSettings());
        rig.Way.Follow(rig.On());
        rig.Raise(rig.On(), who: B);
        foreach (var text in rig.Failed.Select(e => e.ToString()).Append(rig.Way.Status!.ToString()))
        {
            Assert.DoesNotContain(DiscordWebhookTests.Token, text);
            Assert.DoesNotContain(DiscordWebhookTests.Id, text);
            Assert.DoesNotContain("Fixture", text);
        }
    }

    [Fact]
    public async Task TheTest_SendsOneMessage_AndSaysWhatDiscordAnswered()
    {
        var rig = new Rig();
        Assert.Equal(PushOutcome.Sent, (await rig.Way.TestAsync(rig.On())).Outcome);
        Assert.Contains("Test message", Assert.Single(rig.Sender.Sent));
        Assert.Equal(PushOutcome.Refused, (await rig.Way.TestAsync(new AppSettings())).Outcome);
        Assert.Single(rig.Sender.Sent);
    }

    [Theory]
    [InlineData(1, PushMention.Here, "@here ")]
    [InlineData(2, PushMention.Everyone, "@everyone ")]
    public void PushWay_AddsTheMention_OnlyWhenTheBatchHasACriticalLine(int setting, PushMention expected, string token)
    {
        // A critical alert alone.
        var rig = new Rig();
        rig.Raise(rig.On(from: 1, mention: setting));
        Assert.Equal(new[] { expected }, rig.Sender.Mentions);
        Assert.StartsWith(token, Assert.Single(rig.Sender.Sent));

        // A warning alone: quiet.
        rig = new Rig();
        rig.Raise(rig.On(from: 1, mention: setting), severity: "warning");
        Assert.Equal(new[] { PushMention.None }, rig.Sender.Mentions);
        Assert.DoesNotContain("@", Assert.Single(rig.Sender.Sent));

        // Info alone: quiet.
        rig = new Rig();
        rig.Raise(rig.On(from: 2, mention: setting), severity: "info");
        Assert.Equal(new[] { PushMention.None }, rig.Sender.Mentions);

        // A warning raised first and a critical line after it: the one message holds both (the ledger lists the critical
        // line first, whichever came first), and it mentions.
        rig = new Rig();
        var s = rig.On(from: 1, mention: setting);
        rig.Sender.OnSend = () =>
        {
            rig.Sender.OnSend = null;                                                               // only while the first message is on its way
            rig.Way.Raised(new AlertNotice(rig.Now, B, "attack", "warning", false), s);
            rig.Way.Raised(new AlertNotice(rig.Now, "Fixture Charlie", "attack", "critical", false), s);
        };
        rig.Raise(s, severity: "warning");                                                          // the first message: warning alone
        Assert.Equal(2, rig.Sender.Sent.Count);
        Assert.Equal(PushMention.None, rig.Sender.Mentions[0]);
        Assert.Contains("Fixture Bravo Two", rig.Sender.Sent[1]);
        Assert.Contains("Fixture Charlie", rig.Sender.Sent[1]);
        Assert.Equal(expected, rig.Sender.Mentions[1]);
        Assert.StartsWith(token, rig.Sender.Sent[1]);

        // A warning-only batch of two lines: quiet.
        rig = new Rig();
        s = rig.On(from: 1, mention: setting);
        rig.Sender.OnSend = () =>
        {
            rig.Sender.OnSend = null;
            rig.Way.Raised(new AlertNotice(rig.Now, B, "attack", "warning", false), s);
            rig.Way.Raised(new AlertNotice(rig.Now, "Fixture Charlie", "attack", "warning", false), s);
        };
        rig.Raise(s, severity: "warning");
        Assert.Equal(new[] { PushMention.None, PushMention.None }, rig.Sender.Mentions);
        Assert.All(rig.Sender.Sent, text => Assert.DoesNotContain("@", text));
    }

    [Fact]
    public void PushWay_NeverMentions_WhenTheSettingIsZero_OrOutOfRange()
    {
        foreach (var setting in new[] { 0, -1, 3, 7 })
        {
            var rig = new Rig();
            rig.Raise(rig.On(mention: setting));
            Assert.Equal(new[] { PushMention.None }, rig.Sender.Mentions);
            Assert.DoesNotContain("@", Assert.Single(rig.Sender.Sent));
        }
    }

    [Fact]
    public void HandedOff_MentionsToo_ForTheCriticalLine()
    {
        var rig = new Rig();
        var s = rig.On(mention: 1);
        rig.Way.Follow(s);
        rig.HandOff();
        Assert.Equal(new[] { PushMention.Here }, rig.Sender.Mentions);
        Assert.StartsWith("@here ", Assert.Single(rig.Sender.Sent));
    }

    /// <summary>Text from the game can never ping: with the option off the escape holds it, with the option on the
    /// only unescaped mention is the token our code put at the front.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void NamesFromTheLog_CannotFormAMention_WhateverTheOption(int setting)
    {
        var names = new[] { "@everyone", "@here", "<@123>", "<@&456>", "<@!123>", "x@everyone", "@\u200Beveryone" };
        foreach (var name in names)
        {
            var rig = new Rig();
            rig.Raise(rig.On(mention: setting), who: name);
            var text = Assert.Single(rig.Sender.Sent);
            var bare = System.Text.RegularExpressions.Regex.Matches(text, @"(?<!\\)@(?!\u200B)").Count;
            Assert.Equal(setting == 0 ? 0 : 1, bare);
            if (setting != 0) Assert.StartsWith(setting == 1 ? "@here " : "@everyone ", text);
            // No user or role mention survives either way.
            Assert.DoesNotContain("<@", text);
        }
    }

    [Fact]
    public async Task TheTestMessage_NeverMentions()
    {
        var rig = new Rig();
        Assert.Equal(PushOutcome.Sent, (await rig.Way.TestAsync(rig.On(mention: 2))).Outcome);
        Assert.Equal(new[] { PushMention.None }, rig.Sender.Mentions);
        Assert.DoesNotContain("@", Assert.Single(rig.Sender.Sent));
    }

    /// <summary>Final review: an unprotect that yields nothing once (a transient DPAPI failure) is not remembered for the
    /// session; the next drain reads the link again.</summary>
    [Fact]
    public async Task ALinkThatCouldNotBeReadOnce_IsReadAgainByALaterDrain()
    {
        DiscordWebhook.TryParse(DiscordWebhookTests.Link, out var link);
        int reads = 0;
        var now = new DateTime(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);
        var sender = new FakeSender();
        var way = new PushWay(sender, stored => ++reads == 1 ? null : link, (_, _) => false, () => null, key => key, (_, english) => english,
            () => now, (d, _) => { now += d; return Task.CompletedTask; });
        var s = new AppSettings { PushAlerts = true, PushDiscordWebhook = Stored };
        way.Follow(s);
        way.Raised(new AlertNotice(now, A, "attack", "critical", false), s);
        await way.Pump.Idle;
        Assert.Empty(sender.Sent);                       // the first read failed: nothing could go
        way.Raised(new AlertNotice(now, B, "attack", "critical", false), s);
        await way.Pump.Idle;
        Assert.Single(sender.Sent);                      // the second drain read the link again
        Assert.Contains("Fixture Bravo Two", sender.Sent[0]);
    }

    [Fact]
    public void Stopped_NothingMoreIsSent()
    {
        var rig = new Rig();
        rig.Way.Stop();
        rig.Way.Stop();
        rig.Raise(rig.On());
        Assert.Empty(rig.Sender.Sent);
    }

    /// <summary>A way whose every "dpapi1:" text is a link, and whose sender saves <paramref name="newLink"/> while the
    /// first message is on its way, then answers it with <paramref name="lateAnswer"/>; later messages are sent.</summary>
    private static (PushWay Way, FakeSender Sender, AppSettings New, Func<DateTime> Now) SavedWhileSending(PushResult lateAnswer)
    {
        DiscordWebhook.TryParse(DiscordWebhookTests.Link, out var link);
        var now = new DateTime(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);
        var sender = new FakeSender();
        PushWay? way = null;
        var newer = new AppSettings { PushAlerts = true, PushDiscordWebhook = "dpapi1:new" };
        int calls = 0;
        sender.Answer = () =>
        {
            if (++calls > 1) return new PushResult(PushOutcome.Sent, 204);
            way!.Follow(newer);                     // the player saves another link while the old one is answering
            return lateAnswer;
        };
        way = new PushWay(sender, stored => stored != null && stored.StartsWith("dpapi1:", StringComparison.Ordinal) ? link : null,
            (_, _) => false, () => null, key => key, (_, english) => english,
            () => now, (d, _) => { now += d; return Task.CompletedTask; });
        return (way, sender, newer, () => now);
    }

    private static void Settle(PushWay way) => way.Pump.Idle.GetAwaiter().GetResult();

    [Fact]
    public void ALateGoneOfTheOldLink_DoesNotSilenceANewlySavedOne()
    {
        var (way, sender, newer, now) = SavedWhileSending(new PushResult(PushOutcome.Gone, 404));
        var old = new AppSettings { PushAlerts = true, PushDiscordWebhook = "dpapi1:old" };
        way.Follow(old);
        way.Raised(new AlertNotice(now(), A, "attack", "critical", false), old);
        Settle(way);
        Assert.False(way.Ledger.Gone);
        way.Raised(new AlertNotice(now(), B, "attack", "critical", false), newer);
        Settle(way);
        Assert.Equal(2, sender.Sent.Count);
        Assert.Contains("Fixture Bravo Two", sender.Sent[1]);
    }

    [Fact]
    public void ALateOutOfReachOfTheOldLink_PutsNothingBackForTheNewOne()
    {
        var (way, sender, _, now) = SavedWhileSending(new PushResult(PushOutcome.Unreachable));
        var old = new AppSettings { PushAlerts = true, PushDiscordWebhook = "dpapi1:old" };
        way.Follow(old);
        way.Raised(new AlertNotice(now(), A, "attack", "critical", false), old);
        Settle(way);
        Assert.Equal(0, way.Ledger.Waiting);
        Assert.Single(sender.Sent);                 // not sent again to the new link
    }

    [Fact]
    public void Idle_IsTheTimeSinceTheLastInput_AcrossTheTickCountersWrap()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(1500), PushWay.Idle(11_500, 10_000));
        Assert.Equal(TimeSpan.FromMilliseconds(2001), PushWay.Idle(int.MinValue + 1000, int.MaxValue - 1000));
        Assert.Equal(TimeSpan.Zero, PushWay.Idle(10_000, 10_500));
        Assert.Null(PushWay.Idle(10_000, null));
    }
}
