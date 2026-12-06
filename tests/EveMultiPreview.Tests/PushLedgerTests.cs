using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #2: what reaches Discord and when. Merged, paced, bounded, and quiet after Discord says the webhook
/// is gone. The clock is handed in.</summary>
public class PushLedgerTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two", C = "Fixture Charlie";
    private static readonly DateTime T0 = new(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);
    private static DateTime At(double s) => T0.AddTicks((long)Math.Round(s * TimeSpan.TicksPerSecond));
    private static AlertNotice N(double s, string who = A, string evt = "attack", string severity = "critical") =>
        new(At(s), who, evt, severity, false);

    private static PushBatch Take(PushLedger ledger, double s)
    {
        var batch = ledger.Next(At(s), out var wait);
        Assert.True(batch != null, "nothing to send at " + s + " s; wait " + wait);
        return batch!;
    }

    [Fact]
    public void TheFirstAlert_GoesAtOnce_AndTheSameAgainWithinAMinute_DoesNot()
    {
        var ledger = new PushLedger();
        Assert.True(ledger.Raised(N(0)));
        var batch = Take(ledger, 0);
        Assert.Equal(A, Assert.Single(batch.Lines).Character);
        ledger.Sent(batch, At(0));
        Assert.False(ledger.Raised(N(30)));
        Assert.Null(ledger.Next(At(30), out var wait));
        Assert.Equal(TimeSpan.Zero, wait);
        Assert.True(ledger.Raised(N(30, B)));            // another character
        Assert.True(ledger.Raised(N(61)));               // a minute later
    }

    [Fact]
    public void Raised_Insist_SkipsOnlyTheSameAgainRule()
    {
        var ledger = new PushLedger();
        Assert.True(ledger.Raised(N(0)));
        ledger.Sent(Take(ledger, 0), At(0));
        Assert.False(ledger.Raised(N(30)));
        Assert.True(ledger.Raised(N(30), insist: true));                                  // the same line 30 s later

        var full = new PushLedger();
        for (int i = 0; i < PushLedger.MaxWaiting; i++) full.Raised(N(i * 0.01, "Fixture " + i));
        Assert.False(full.Raised(N(1, "Fixture New"), insist: true));                     // a full queue still refuses
        Assert.Equal(PushLedger.MaxWaiting, full.Waiting);

        var gone = new PushLedger();
        gone.Raised(N(0));
        gone.Failed(Take(gone, 0), new PushResult(PushOutcome.Gone, 404), At(0));
        Assert.False(gone.Raised(N(100, B), insist: true));                               // a gone webhook still refuses
        Assert.False(gone.Raised(N(100), insist: true));
    }

    [Fact]
    public void WhatWaits_IsOneMessage_MostSevereFirst_WithRepeatsCounted()
    {
        var ledger = new PushLedger();
        ledger.Raised(N(0, C, "system_change", "info"));
        ledger.Raised(N(0.1, B, "mine_cargo_full", "warning"));
        ledger.Raised(N(0.2, A));
        ledger.Raised(N(0.3, A));
        var lines = Take(ledger, 0.5).Lines;
        Assert.Equal(new[] { (A, 2), (B, 1), (C, 1) }, lines.Select(l => (l.Character, l.Count)));
        Assert.Equal(At(0.2), lines[0].RaisedUtc);
    }

    [Fact]
    public void Messages_AreTwoSecondsApart_AndAtMostTwentyAMinute()
    {
        var ledger = new PushLedger();
        ledger.Raised(N(0));
        ledger.Sent(Take(ledger, 0), At(0));
        ledger.Raised(N(0.5, B));
        Assert.Null(ledger.Next(At(1), out var wait));
        Assert.Equal(TimeSpan.FromSeconds(1), wait);
        ledger.Sent(Take(ledger, 2), At(2));
        for (int i = 2; i < PushLedger.PerWindow; i++)
        {
            ledger.Raised(N(2 * i, "Fixture " + i));
            ledger.Sent(Take(ledger, 2 * i), At(2 * i));
        }
        ledger.Raised(N(40, "Fixture Late"));
        Assert.Null(ledger.Next(At(40), out wait));       // twenty in the last minute: until the first is a minute old
        Assert.Equal(TimeSpan.FromSeconds(20), wait);
        Assert.NotNull(ledger.Next(At(60), out _));
    }

    [Fact]
    public void AtMostTwentyWait_TheLeastSevereGoes_AndNothingOlderThanFiveMinutesIsSent()
    {
        var ledger = new PushLedger();
        ledger.Raised(N(0, "Fixture Info", "system_change", "info"));
        for (int i = 1; i < PushLedger.MaxWaiting; i++) ledger.Raised(N(i * 0.01, "Fixture " + i));
        Assert.Equal(PushLedger.MaxWaiting, ledger.Waiting);
        Assert.True(ledger.Raised(N(1, "Fixture New")));                                  // the info line makes room
        Assert.DoesNotContain(Take(ledger, 1).Lines, l => l.Severity == "info");

        var old = new PushLedger();
        old.Raised(N(0));
        Assert.Null(old.Next(At(5 * 60 + 0.001), out var wait));
        Assert.Equal(TimeSpan.Zero, wait);
        Assert.Equal(0, old.Waiting);
    }

    [Fact]
    public void DiscordSaysSlowDown_TheLinesWait_AsLongAsItSays_AtMostAMinute()
    {
        var ledger = new PushLedger();
        ledger.Raised(N(0));
        var batch = Take(ledger, 0);
        ledger.Failed(batch, new PushResult(PushOutcome.RateLimited, 429, TimeSpan.FromSeconds(7)), At(0));
        Assert.Null(ledger.Next(At(6), out var wait));
        Assert.Equal(TimeSpan.FromSeconds(1), wait);
        Assert.Equal(A, Assert.Single(Take(ledger, 7).Lines).Character);

        var long_ = new PushLedger();
        long_.Raised(N(0));
        long_.Failed(Take(long_, 0), new PushResult(PushOutcome.RateLimited, 429, TimeSpan.FromHours(1)), At(0));
        Assert.NotNull(long_.Next(At(60), out _));
    }

    [Fact]
    public void DiscordOutOfReach_TheLinesWait_LongerEachTime_UntilOneGetsThrough()
    {
        var ledger = new PushLedger();
        ledger.Raised(N(0));
        double t = 0;
        foreach (var seconds in new[] { 5, 15, 30, 60, 60 })
        {
            var batch = Take(ledger, t);
            ledger.Failed(batch, new PushResult(PushOutcome.Unreachable), At(t));
            Assert.Null(ledger.Next(At(t + seconds - 0.001), out _));
            t += seconds;
        }
        var through = Take(ledger, t);
        ledger.Sent(through, At(t));
        ledger.Raised(N(t + 3, B));
        Assert.NotNull(ledger.Next(At(t + 3), out _));                                    // the back-off is over
    }

    [Fact]
    public void TheWebhookIsGone_NothingMoreIsSent_UntilANewLinkIsSaved()
    {
        var ledger = new PushLedger();
        ledger.Raised(N(0));
        ledger.Raised(N(0, B));
        ledger.Failed(Take(ledger, 0), new PushResult(PushOutcome.Gone, 404), At(0));
        Assert.True(ledger.Gone);
        Assert.Equal(0, ledger.Waiting);
        Assert.False(ledger.Raised(N(1, C)));
        Assert.Null(ledger.Next(At(1), out _));
        ledger.Reset();
        Assert.False(ledger.Gone);
        Assert.True(ledger.Raised(N(2, C)));
    }

    [Fact]
    public void Refused_DropsThatMessage_AndGoesOn_AndAMessageHoldsAtMostTenLines()
    {
        var ledger = new PushLedger();
        for (int i = 0; i < 12; i++) ledger.Raised(N(i * 0.01, "Fixture " + i));
        var first = Take(ledger, 1);
        Assert.Equal(PushLedger.MaxLines, first.Lines.Count);
        ledger.Failed(first, new PushResult(PushOutcome.Refused, 400), At(1));
        Assert.Equal(2, Take(ledger, 3).Lines.Count);
    }

    [Fact]
    public void ARepeatThatCameWhileItsLineWasOnItsWay_IsNotSentAgain()
    {
        var ledger = new PushLedger();
        ledger.Raised(N(0));
        var batch = Take(ledger, 0);
        Assert.True(ledger.Raised(N(0.5)));                 // arrives while the message is sent
        ledger.Sent(batch, At(1));
        Assert.Null(ledger.Next(At(3), out var wait));
        Assert.Equal(TimeSpan.Zero, wait);
    }

    [Fact]
    public void TheClockSetBack_HoldsNothingBack()
    {
        var ledger = new PushLedger();
        ledger.Raised(N(100));
        ledger.Sent(Take(ledger, 100), At(100));
        Assert.True(ledger.Raised(N(10)));                  // "last sent" lies ahead of now: counts as past
        Assert.NotNull(ledger.Next(At(10), out _));
    }

    [Fact]
    public void ALastSentOnlyJustAhead_IsStillPaced_ButNeverMutesAnAlert()
    {
        var ledger = new PushLedger();
        ledger.Raised(N(100));
        ledger.Sent(Take(ledger, 100), At(100));
        Assert.True(ledger.Raised(N(99)));                  // one second ahead: a new alert all the same
        Assert.Null(ledger.Next(At(99), out var wait));     // but a small jitter keeps the gap
        Assert.Equal(TimeSpan.FromSeconds(3), wait);
        Assert.NotNull(ledger.Next(At(102), out _));
    }
}
