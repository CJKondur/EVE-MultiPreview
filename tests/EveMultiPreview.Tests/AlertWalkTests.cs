using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #17: where "Go to the last alert" goes. Unseen alerts first, the most severe first; then back
/// through this session's alerts, one client a press.</summary>
public class AlertWalkTests
{
    private const string Alpha = "Fixture Alpha", Bravo = "Fixture Bravo Two", Delta = "golden delta";
    private static readonly DateTime Noon = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);
    private static readonly IReadOnlyList<AlertHistoryEntry> NoHistory = new List<AlertHistoryEntry>();

    private static AlertHistoryEntry Entry(double minutesAgo, string who, AlertOutcome outcome = AlertOutcome.Shown, string type = "attack") =>
        AlertHistory.Entry(Noon.AddMinutes(-minutesAgo), who, type, "critical", "Jita", outcome);

    private static AlertHistoryEntry SecondsAgo(double seconds, string who, AlertOutcome outcome = AlertOutcome.Shown, string type = "attack") =>
        Entry(seconds / 60, who, outcome, type);

    private static Func<string, bool> Running(params string[] names) =>
        name => names.Contains(name, StringComparer.OrdinalIgnoreCase);

    private static readonly UnseenAlert[] NothingUnseen = new UnseenAlert[0];

    /// <summary>The whole key as the app wires it: the list of unseen alerts is asked afresh at each press, and going
    /// to a client marks its alerts seen. The warning is the newest alert of the three and still comes last: the
    /// order is by severity first.</summary>
    [Fact]
    public void TheMostSevereUnseenAlert_First_ThenTheNext_AndSoOn()
    {
        var now = Noon;
        var attention = new AlertAttention(() => now);
        attention.Raised(Bravo, "attack", "critical", false);
        now = now.AddSeconds(1);
        attention.Raised(Delta, "warp_scramble", "critical", false);
        now = now.AddSeconds(1);
        attention.Raised(Alpha, "mine_cargo_full", "warning", false);
        var walk = new AlertWalk();
        var running = Running(Alpha, Bravo, Delta);
        var went = new List<string>();
        string? inFront = null;
        for (int press = 0; press < 3; press++)
        {
            var step = walk.Next(attention.Unseen(), () => NoHistory, running, inFront, now);
            Assert.Equal(AlertWalk.Kind.Unseen, step.Kind);
            Assert.True(step.Goes);
            attention.Seen(step.Character);
            inFront = step.Character;
            went.Add(step.Character);
        }
        Assert.Equal(new[] { Delta, Bravo, Alpha }, went);      // the newest critical, the older critical, then the warning
        Assert.False(attention.Any);
        var nothing = walk.Next(attention.Unseen(), () => NoHistory, running, inFront, now);
        Assert.Equal((AlertWalk.Kind.Nothing, false, ""), (nothing.Kind, nothing.Goes, nothing.Character));
    }

    /// <summary>Review Focus 1: never into a client that is gone or closing. "Running" is asked for every candidate.</summary>
    [Fact]
    public void AnAlertWhoseClientIsGone_IsPassedOver()
    {
        var unseen = new[]
        {
            new UnseenAlert(Noon, Delta, "attack", "critical"),
            new UnseenAlert(Noon, Alpha, "fleet_invite", "warning"),
        };
        var walk = new AlertWalk();
        Assert.Equal(Alpha, walk.Next(unseen, () => NoHistory, Running(Alpha), null, Noon).Character);

        var history = new[] { Entry(1, Delta), Entry(2, Bravo), Entry(3, Alpha) };
        var step = walk.Next(new UnseenAlert[0], () => history, Running(Alpha), null, Noon);
        Assert.Equal((AlertWalk.Kind.Earlier, Alpha), (step.Kind, step.Character));
        Assert.Equal(AlertWalk.Kind.Nothing, new AlertWalk().Next(new UnseenAlert[0], () => history, Running(), null, Noon).Kind);
    }

    [Fact]
    public void WithNothingUnseen_ItWalksBackThroughEarlierAlerts_OneClientAPress()
    {
        // Newest first, as AlertHistory.Recent gives them.
        var history = new[] { Entry(1, Alpha), Entry(2, Alpha), Entry(3, Bravo), Entry(4, Bravo), Entry(5, Alpha), Entry(6, Delta) };
        var running = Running(Alpha, Bravo, Delta);
        var walk = new AlertWalk();
        var none = new UnseenAlert[0];

        var first = walk.Next(none, () => history, running, null, Noon);
        Assert.Equal((AlertWalk.Kind.Earlier, Alpha), (first.Kind, first.Character));
        var second = walk.Next(none, () => history, running, Alpha, Noon.AddSeconds(2));
        Assert.Equal(Bravo, second.Character);                 // Alpha's second alert is passed over: the player is there
        var third = walk.Next(none, () => history, running, Bravo, Noon.AddSeconds(4));
        Assert.Equal(Alpha, third.Character);                  // an older alert of Alpha's
        var fourth = walk.Next(none, () => history, running, Alpha, Noon.AddSeconds(6));
        Assert.Equal(Delta, fourth.Character);
        var end = walk.Next(none, () => history, running, Delta, Noon.AddSeconds(8));
        Assert.Equal((AlertWalk.Kind.NoEarlier, false), (end.Kind, end.Goes));
        var again = walk.Next(none, () => history, running, Delta, Noon.AddSeconds(10));
        Assert.Equal(Alpha, again.Character);                  // after the end, the next press starts at the newest
    }

    [Fact]
    public void TheClientInFront_IsNeverWhereItGoes()
    {
        var history = new[] { Entry(1, Alpha), Entry(2, Alpha) };
        var step = new AlertWalk().Next(new UnseenAlert[0], () => history, Running(Alpha, Bravo), "FIXTURE alpha", Noon);
        Assert.Equal(AlertWalk.Kind.Nothing, step.Kind);
    }

    /// <summary>The place in the list is kept for half a minute. The clock is handed in.</summary>
    [Theory]
    [InlineData(30, Bravo)]      // still walking: on to the next client
    [InlineData(31, Alpha)]      // a new start, from another client: the newest alert again
    public void AfterAPause_TheWalkStartsAtTheNewestAgain(int secondsLater, string expected)
    {
        var history = new[] { Entry(1, Alpha), Entry(2, Bravo), Entry(3, Delta) };
        var running = Running(Alpha, Bravo, Delta);
        var walk = new AlertWalk();
        Assert.Equal(Alpha, walk.Next(new UnseenAlert[0], () => history, running, null, Noon).Character);
        // The player went somewhere else in between (Delta's client is in front now).
        var step = walk.Next(new UnseenAlert[0], () => history, running, Delta, Noon.AddSeconds(secondsLater));
        Assert.Equal(expected, step.Character);
        Assert.Equal(TimeSpan.FromSeconds(30), AlertWalk.Pause);
    }

    /// <summary>A muted character's alert is in the history (as "Muted"), and the player chose not to be told.</summary>
    [Fact]
    public void AnAlertOfAMutedCharacter_IsPassedOver()
    {
        var history = new[] { Entry(1, Alpha, AlertOutcome.Muted), Entry(2, Bravo, AlertOutcome.NoToast), Entry(3, Delta, AlertOutcome.NoWindow) };
        var walk = new AlertWalk();
        var running = Running(Alpha, Bravo, Delta);
        Assert.Equal(Bravo, walk.Next(new UnseenAlert[0], () => history, running, null, Noon).Character);
        // "No client window" was then; the client runs now.
        Assert.Equal(Delta, walk.Next(new UnseenAlert[0], () => history, running, Bravo, Noon).Character);
    }

    /// <summary>A new alert between two presses moves every entry down the list. The walk finds its place again.</summary>
    [Fact]
    public void ANewAlertBetweenTwoPresses_DoesNotMoveTheWalk()
    {
        var older = new[] { Entry(1, Alpha), Entry(2, Bravo), Entry(3, Delta) };
        var running = Running(Alpha, Bravo, Delta);
        var walk = new AlertWalk();
        Assert.Equal(Alpha, walk.Next(new UnseenAlert[0], () => older, running, null, Noon).Character);
        var newer = new[] { Entry(0, Delta, type: "decloak") }.Concat(older).ToArray();     // seen as it arrived: Delta was in front
        Assert.Equal(Bravo, walk.Next(new UnseenAlert[0], () => newer, running, Alpha, Noon.AddSeconds(5)).Character);
    }

    /// <summary>AlertHistory.Recent copies up to 2,000 entries: it is asked for only when nothing is unseen.</summary>
    [Fact]
    public void TheHistory_IsOnlyAskedFor_WhenNothingIsUnseen()
    {
        int asked = 0;
        Func<IReadOnlyList<AlertHistoryEntry>> history = () => { asked++; return NoHistory; };
        var walk = new AlertWalk();
        walk.Next(new[] { new UnseenAlert(Noon, Alpha, "attack", "critical") }, history, Running(Alpha), null, Noon);
        Assert.Equal(0, asked);
        walk.Next(new UnseenAlert[0], history, Running(Alpha), null, Noon);
        Assert.Equal(1, asked);
    }

    // ── the alert on the client in front ─────────────────────────────────────

    /// <summary>An alert on the client in front is seen as it arrives, so it is never "unseen". A press right after
    /// it must not take the player off the client that was just tackled to some older alert elsewhere: that client
    /// IS where the last alert is. The key stays, says so, and keeps the place, so the next press walks on.</summary>
    [Fact]
    public void WhenTheLastAlertIsOnTheClientInFront_MomentsAgo_TheKeyStays_AndTheNextPressWalksOn()
    {
        var history = new[] { SecondsAgo(5, Alpha, type: "warp_scramble"), Entry(20, Bravo), Entry(21, Alpha), Entry(30, Delta) };
        var running = Running(Alpha, Bravo, Delta);
        var walk = new AlertWalk();

        var here = walk.Next(NothingUnseen, () => history, running, "FIXTURE alpha", Noon);
        Assert.Equal((AlertWalk.Kind.Here, false, Alpha), (here.Kind, here.Goes, here.Character));
        var next = walk.Next(NothingUnseen, () => history, running, Alpha, Noon.AddSeconds(2));
        Assert.Equal((AlertWalk.Kind.Earlier, Bravo), (next.Kind, next.Character));      // pressed again: the client before
        var older = walk.Next(NothingUnseen, () => history, running, Bravo, Noon.AddSeconds(4));
        Assert.Equal(Alpha, older.Character);                                           // an older alert of Alpha's
        Assert.Equal(Delta, walk.Next(NothingUnseen, () => history, running, Alpha, Noon.AddSeconds(6)).Character);
    }

    /// <summary>Only moments ago: an alert as old as the pause (half a minute) or older is history, and the key goes
    /// on to another client as it always did. The clock is handed in. An entry dated after "now" (the PC's clock
    /// was set back) is not taken for a moment ago.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(29, true)]
    [InlineData(30, false)]
    [InlineData(1200, false)]
    [InlineData(-5, false)]
    public void TheKeyStays_OnlyForAnAlertYoungerThanThePause(double secondsOld, bool stays)
    {
        var history = new[] { SecondsAgo(secondsOld, Alpha), Entry(20, Bravo) };
        var step = new AlertWalk().Next(NothingUnseen, () => history, Running(Alpha, Bravo), Alpha, Noon);
        Assert.Equal(stays ? (AlertWalk.Kind.Here, Alpha) : (AlertWalk.Kind.Earlier, Bravo), (step.Kind, step.Character));
    }

    /// <summary>With no other client in the history the key said "No alert to go to" seconds after an alert. It
    /// says where the alert is; pressed again, that there is none before it.</summary>
    [Fact]
    public void WithOnlyTheClientInFrontInTheHistory_TheKeySaysWhereTheAlertIs()
    {
        var history = new[] { SecondsAgo(3, Alpha), SecondsAgo(9, Alpha) };
        var walk = new AlertWalk();
        Assert.Equal(AlertWalk.Kind.Here, walk.Next(NothingUnseen, () => history, Running(Alpha), Alpha, Noon).Kind);
        Assert.Equal(AlertWalk.Kind.NoEarlier, walk.Next(NothingUnseen, () => history, Running(Alpha), Alpha, Noon.AddSeconds(1)).Kind);
        // The walk reached its end: the next press is a new start, and the alert is still moments old.
        Assert.Equal(AlertWalk.Kind.Here, walk.Next(NothingUnseen, () => history, Running(Alpha), Alpha, Noon.AddSeconds(2)).Kind);
    }

    /// <summary>"The newest alert": the newest one the key could go to. An alert that was muted or snoozed, or whose
    /// client has closed, is not it, whoever it belongs to; a newer alert on another client is, and the key goes there.</summary>
    [Fact]
    public void TheKeyStays_OnlyWhenTheNewestAlertItCouldGoTo_IsOnTheClientInFront()
    {
        var running = Running(Alpha, Bravo);
        var passedOver = new[]
        {
            SecondsAgo(1, Delta), SecondsAgo(2, Bravo, AlertOutcome.Muted), SecondsAgo(3, Alpha, AlertOutcome.Snoozed),
            SecondsAgo(4, Alpha), Entry(20, Bravo),
        };
        var step = new AlertWalk().Next(NothingUnseen, () => passedOver, running, Alpha, Noon);
        Assert.Equal((AlertWalk.Kind.Here, Alpha), (step.Kind, step.Character));       // Delta is closed; the two others were not shown

        var elsewhere = new[] { SecondsAgo(1, Bravo), SecondsAgo(4, Alpha) };
        step = new AlertWalk().Next(NothingUnseen, () => elsewhere, running, Alpha, Noon);
        Assert.Equal((AlertWalk.Kind.Earlier, Bravo), (step.Kind, step.Character));    // the last alert is on Bravo

        var silenced = new[] { SecondsAgo(2, Alpha, AlertOutcome.Muted), SecondsAgo(3, Alpha, AlertOutcome.Snoozed) };
        Assert.Equal(AlertWalk.Kind.Nothing, new AlertWalk().Next(NothingUnseen, () => silenced, running, Alpha, Noon).Kind);

        // The client in front is closing: nothing is said to be on it.
        var closing = new[] { SecondsAgo(2, Delta), Entry(20, Bravo) };
        step = new AlertWalk().Next(NothingUnseen, () => closing, running, Delta, Noon);
        Assert.Equal((AlertWalk.Kind.Earlier, Bravo), (step.Kind, step.Character));
    }

    /// <summary>The key stays only on a new start and with nothing unseen: an alert not looked at on another client
    /// comes first, and a walk that is under way goes on (unless a new alert came in on the client in front since
    /// the last press: the tests below).</summary>
    [Fact]
    public void TheKeyDoesNotStay_WhileSomethingIsUnseen_OrInTheMiddleOfAWalk()
    {
        var history = new[] { SecondsAgo(5, Alpha), Entry(20, Bravo), Entry(21, Delta) };
        var running = Running(Alpha, Bravo, Delta);
        var unseen = new[] { new UnseenAlert(Noon.AddMinutes(-10), Delta, "fleet_invite", "info") };
        var step = new AlertWalk().Next(unseen, () => history, running, Alpha, Noon);
        Assert.Equal((AlertWalk.Kind.Unseen, Delta), (step.Kind, step.Character));

        // A walk under way: the first press, on Alpha, named Bravo (the newest alert), and Windows refused the switch.
        // The next press is still on Alpha, whose alert is moments old: the walk goes on past it, to its end.
        var underWay = new[] { SecondsAgo(2, Bravo), SecondsAgo(5, Alpha) };
        var walk = new AlertWalk();
        step = walk.Next(NothingUnseen, () => underWay, running, Alpha, Noon);
        Assert.Equal((AlertWalk.Kind.Earlier, Bravo), (step.Kind, step.Character));
        Assert.Equal(AlertWalk.Kind.NoEarlier, walk.Next(NothingUnseen, () => underWay, running, Alpha, Noon.AddSeconds(1)).Kind);
    }

    /// <summary>The ruling on a NEW alert on the client in front. After "The last alert is on this client", an alert
    /// that came in on that client since the press makes it the client that needs the player once more: the key
    /// stays and says so again, it does not walk away from a fresh alert. With no new alert the next press walks
    /// on to the next older client, as ever. The clock is handed in.</summary>
    [Fact]
    public void AfterTheKeyStayed_ANewAlertOnTheClientInFront_KeepsItThereAgain()
    {
        var running = Running(Alpha, Bravo, Delta);
        var older = new[] { SecondsAgo(5, Alpha, type: "warp_scramble"), Entry(20, Bravo), Entry(21, Alpha), Entry(30, Delta) };
        var walk = new AlertWalk();
        Assert.Equal(AlertWalk.Kind.Here, walk.Next(NothingUnseen, () => older, running, Alpha, Noon).Kind);

        // Three seconds after that press Alpha is attacked: seen as it arrives, so it is in the history and not unseen.
        var attacked = new[] { SecondsAgo(-3, Alpha) }.Concat(older).ToArray();
        var step = walk.Next(NothingUnseen, () => attacked, running, "FIXTURE alpha", Noon.AddSeconds(5));
        Assert.Equal((AlertWalk.Kind.Here, false, Alpha), (step.Kind, step.Goes, step.Character));
        // Nothing new since: pressed again, the walk goes on to the client before, and from there as ever.
        step = walk.Next(NothingUnseen, () => attacked, running, Alpha, Noon.AddSeconds(7));
        Assert.Equal((AlertWalk.Kind.Earlier, Bravo), (step.Kind, step.Character));
        Assert.Equal(Alpha, walk.Next(NothingUnseen, () => attacked, running, Bravo, Noon.AddSeconds(9)).Character);
        Assert.Equal(Delta, walk.Next(NothingUnseen, () => attacked, running, Alpha, Noon.AddSeconds(11)).Character);

        // The same presses with no new alert: the second one walks on, as it always did.
        var calm = new AlertWalk();
        Assert.Equal(AlertWalk.Kind.Here, calm.Next(NothingUnseen, () => older, running, Alpha, Noon).Kind);
        step = calm.Next(NothingUnseen, () => older, running, Alpha, Noon.AddSeconds(5));
        Assert.Equal((AlertWalk.Kind.Earlier, Bravo), (step.Kind, step.Character));
    }

    /// <summary>The same in the middle of a walk: the key took the player to a client, and that client is alerted
    /// again before the next press. The key stays there and says so; pressed once more, the walk goes on.</summary>
    [Fact]
    public void InTheMiddleOfAWalk_ANewAlertOnTheClientInFront_KeepsTheKeyThere()
    {
        var running = Running(Alpha, Bravo, Delta);
        var history = new[] { Entry(1, Bravo), Entry(2, Alpha), Entry(3, Delta) };
        var walk = new AlertWalk();
        var step = walk.Next(NothingUnseen, () => history, running, Delta, Noon);
        Assert.Equal((AlertWalk.Kind.Earlier, Bravo), (step.Kind, step.Character));     // the key goes to Bravo

        var attacked = new[] { SecondsAgo(-4, Bravo, type: "warp_scramble") }.Concat(history).ToArray();
        step = walk.Next(NothingUnseen, () => attacked, running, Bravo, Noon.AddSeconds(6));
        Assert.Equal((AlertWalk.Kind.Here, false, Bravo), (step.Kind, step.Goes, step.Character));
        step = walk.Next(NothingUnseen, () => attacked, running, Bravo, Noon.AddSeconds(8));
        Assert.Equal((AlertWalk.Kind.Earlier, Alpha), (step.Kind, step.Character));     // and on, past Bravo's older alert
    }

    /// <summary>What does not keep the key there in a walk: an alert the player chose not to be told (muted or
    /// snoozed when it came in), a newer alert on another client (that one is the last alert), an alert that is not
    /// newer than the last press, and one on a client that is closing. Each time the walk goes on to Bravo.</summary>
    [Theory]
    [InlineData("muted")]
    [InlineData("snoozed")]
    [InlineData("elsewhere")]
    [InlineData("at the press")]
    [InlineData("before the press")]
    [InlineData("closing")]
    public void InAWalk_OnlyANewAlertTheKeyCouldGoTo_OnTheClientInFront_KeepsItThere(string what)
    {
        var older = new[] { SecondsAgo(5, Alpha), Entry(20, Bravo), Entry(30, Delta) };
        var walk = new AlertWalk();
        Assert.Equal(AlertWalk.Kind.Here, walk.Next(NothingUnseen, () => older, Running(Alpha, Bravo, Delta), Alpha, Noon).Kind);

        var newer = what switch
        {
            "muted" => new[] { SecondsAgo(-3, Alpha, AlertOutcome.Muted) },
            "snoozed" => new[] { SecondsAgo(-3, Alpha, AlertOutcome.Snoozed) },
            // Delta was alerted last, and the player has looked at it since: the last alert is not on the client in front.
            "elsewhere" => new[] { SecondsAgo(-4, Delta), SecondsAgo(-3, Alpha) },
            "at the press" => new[] { SecondsAgo(0, Alpha) },
            "before the press" => new[] { SecondsAgo(2, Alpha) },
            _ => new[] { SecondsAgo(-3, Alpha) },
        };
        var running = what == "closing" ? Running(Bravo, Delta) : Running(Alpha, Bravo, Delta);
        var step = walk.Next(NothingUnseen, () => newer.Concat(older).ToArray(), running, Alpha, Noon.AddSeconds(5));
        Assert.Equal((AlertWalk.Kind.Earlier, Bravo), (step.Kind, step.Character));
    }

    /// <summary>The whole key as the app wires it (ThumbnailManager.GoToLastAlert): an alert of the client
    /// MultiPreview counts as active that is still unseen is looked at before the walk is asked, but only when that
    /// client really is the window in front (it arrived while a switch was in flight). Then the key says the alert
    /// is here. While the tray menu is open, during a drag, and for a moment after a switch Windows refused, the
    /// active client is not in front: its alert is unseen and badged, and the key must not swallow it. It stays
    /// unseen, the walk names that client, and the key goes there. The two windows are handed in.</summary>
    [Theory]
    [InlineData(7, true)]        // the active client is the window in front
    [InlineData(9, false)]       // another window is: the tray menu, a window being dragged, a browser
    [InlineData(0, false)]       // no window in front at all
    public void AnUnseenAlertOfTheActiveClient_IsLookedAt_OnlyWhenThatClientReallyIsInFront(int foreground, bool reallyInFront)
    {
        var active = new IntPtr(7);
        var attention = new AlertAttention(() => Noon.AddSeconds(-3));
        attention.Raised(Alpha, "warp_scramble", "critical", clientInFront: false);
        var history = new[] { SecondsAgo(3, Alpha, type: "warp_scramble"), Entry(20, Bravo) };

        ThumbnailManager.SeeClientInFront(attention, Alpha, active, new IntPtr(foreground));
        Assert.Equal(!reallyInFront, attention.Has(Alpha));
        var inFront = ThumbnailManager.CharacterInFront(Alpha, active, new IntPtr(foreground));
        var step = new AlertWalk().Next(attention.Unseen(), () => history, Running(Alpha, Bravo), inFront, Noon);
        Assert.Equal(reallyInFront ? (AlertWalk.Kind.Here, Alpha) : (AlertWalk.Kind.Unseen, Alpha), (step.Kind, step.Character));
        Assert.Equal(!reallyInFront, step.Goes);                                // not in front: the key goes to it
    }

    /// <summary>P78 (4): "The last alert is on this client" is said only when that client really is the window in
    /// front, as SeeClientInFront asks it. With nothing unseen and the newest alert moments old on the client
    /// MultiPreview counts as active, the walk is told who is in front; a tray menu, a drag, a refused switch or a
    /// browser in front means nobody is, and the key goes to that client instead of saying it is already there.</summary>
    [Theory]
    [InlineData(7, true)]        // the active client is the window in front
    [InlineData(9, false)]       // another window is: the tray menu, a window being dragged, a browser
    [InlineData(0, false)]       // no window in front at all
    public void TheLastAlertIsOnThisClient_OnlyWhenThatClientReallyIsTheWindowInFront(int foreground, bool reallyInFront)
    {
        var active = new IntPtr(7);
        var history = new[] { SecondsAgo(3, Alpha), Entry(20, Bravo) };
        var inFront = ThumbnailManager.CharacterInFront(Alpha, active, new IntPtr(foreground));
        Assert.Equal(reallyInFront ? Alpha : null, inFront);
        var step = new AlertWalk().Next(NothingUnseen, () => history, Running(Alpha, Bravo), inFront, Noon);
        Assert.Equal(reallyInFront ? (AlertWalk.Kind.Here, Alpha) : (AlertWalk.Kind.Earlier, Alpha), (step.Kind, step.Character));
        Assert.Equal(!reallyInFront, step.Goes);
    }

    [Fact]
    public void NoCharacterAndNoClient_AreNeverInFront()
    {
        Assert.Null(ThumbnailManager.CharacterInFront(null, new IntPtr(7), new IntPtr(7)));         // a client without a character
        Assert.Null(ThumbnailManager.CharacterInFront(Alpha, IntPtr.Zero, IntPtr.Zero));            // no client, and no window in front
    }

    /// <summary>The active client has no character yet (a client at the login screen), or there is no client at all:
    /// nothing is looked at, and nothing throws.</summary>
    [Fact]
    public void WithNoCharacterInTheActiveClient_NothingIsLookedAt()
    {
        var attention = new AlertAttention(() => Noon);
        attention.Raised(Alpha, "attack", "critical", clientInFront: false);
        ThumbnailManager.SeeClientInFront(attention, null, new IntPtr(7), new IntPtr(7));
        ThumbnailManager.SeeClientInFront(attention, Alpha, IntPtr.Zero, IntPtr.Zero);
        Assert.True(attention.Has(Alpha));
    }

    // ── a walk that does not go as planned ───────────────────────────────────

    /// <summary>The switch was refused, the client hangs, or the player left again: the client the walk named last
    /// is not in front at the next press. Its further alerts are passed over all the same, so a press never names
    /// the same client again and again.</summary>
    [Fact]
    public void AClientTheWalkJustNamed_IsNotNamedAgainAtTheNextPress_WhenItDidNotComeToTheFront()
    {
        var history = new[] { Entry(1, Alpha), Entry(2, Alpha), Entry(3, Alpha), Entry(4, Bravo), Entry(5, Alpha) };
        var running = Running(Alpha, Bravo);
        var walk = new AlertWalk();
        Assert.Equal(Alpha, walk.Next(NothingUnseen, () => history, running, null, Noon).Character);
        var second = walk.Next(NothingUnseen, () => history, running, null, Noon.AddSeconds(1));     // nothing came to the front
        Assert.Equal(Bravo, second.Character);
        var third = walk.Next(NothingUnseen, () => history, running, null, Noon.AddSeconds(2));
        Assert.Equal(Alpha, third.Character);                                   // an older alert of Alpha's, behind Bravo's
        Assert.Equal(AlertWalk.Kind.NoEarlier, walk.Next(NothingUnseen, () => history, running, null, Noon.AddSeconds(3)).Kind);
    }

    /// <summary>"Half a minute after the last press" can't be told once the PC's clock was set back: a new start,
    /// not a place kept until the clock has caught up.</summary>
    [Fact]
    public void AClockSetBack_DoesNotKeepThePlace()
    {
        var history = new[] { Entry(1, Alpha), Entry(2, Bravo), Entry(3, Delta) };
        var running = Running(Alpha, Bravo, Delta);
        var walk = new AlertWalk();
        Assert.Equal(Alpha, walk.Next(NothingUnseen, () => history, running, null, Noon).Character);
        var step = walk.Next(NothingUnseen, () => history, running, Delta, Noon.AddHours(-1));
        Assert.Equal(Alpha, step.Character);                                    // the newest again
        step = walk.Next(NothingUnseen, () => history, running, Alpha, Noon.AddHours(-1).AddSeconds(5));
        Assert.Equal(Bravo, step.Character);                                    // and from there the walk goes on
    }

    /// <summary>The half minute is counted from the last press, not from the first one of a walk.</summary>
    [Fact]
    public void ThePause_IsCountedFromTheLastPress()
    {
        var history = new[] { Entry(1, Alpha), Entry(2, Bravo), Entry(3, Delta) };
        var running = Running(Alpha, Bravo, Delta);
        var walk = new AlertWalk();
        Assert.Equal(Alpha, walk.Next(NothingUnseen, () => history, running, null, Noon).Character);
        Assert.Equal(Bravo, walk.Next(NothingUnseen, () => history, running, Alpha, Noon.AddSeconds(25)).Character);
        Assert.Equal(Delta, walk.Next(NothingUnseen, () => history, running, Bravo, Noon.AddSeconds(50)).Character);
    }

    /// <summary>Going to an alert that was not looked at ends a walk back: the next press with nothing unseen starts
    /// at the newest alert again, however soon it comes.</summary>
    [Fact]
    public void GoingToAnUnseenAlert_EndsTheWalkBack()
    {
        var history = new[] { Entry(1, Alpha), Entry(2, Bravo), Entry(3, Delta) };
        var running = Running(Alpha, Bravo, Delta);
        var walk = new AlertWalk();
        Assert.Equal(Alpha, walk.Next(NothingUnseen, () => history, running, null, Noon).Character);
        var unseen = new[] { new UnseenAlert(Noon.AddSeconds(3), Delta, "attack", "critical") };
        var step = walk.Next(unseen, () => history, running, Alpha, Noon.AddSeconds(5));
        Assert.Equal((AlertWalk.Kind.Unseen, Delta), (step.Kind, step.Character));
        step = walk.Next(NothingUnseen, () => history, running, Delta, Noon.AddSeconds(7));
        Assert.Equal((AlertWalk.Kind.Earlier, Alpha), (step.Kind, step.Character));     // not Bravo, where the walk had been
    }

    /// <summary>The walk finds its place by the entry itself: the history hands out the entries it holds, the same
    /// ones at every call, while the list around them changes. Held here with the real history, in a temp folder.</summary>
    [Fact]
    public void TheWalk_FindsItsPlaceInWhatTheHistoryHandsOutAtEachPress()
    {
        using var dir = new TempDir();
        using var history = new AlertHistory(dir.File("History"), new ErrorLog(() => dir.File("error_log.txt")), () => Noon, _ => true);
        history.Record(Entry(3, Delta));
        history.Record(Entry(2, Bravo));
        history.Record(Entry(1, Alpha));
        var running = Running(Alpha, Bravo, Delta);
        var walk = new AlertWalk();
        Assert.Equal(Alpha, walk.Next(NothingUnseen, history.Recent, running, null, Noon).Character);
        history.Record(Entry(0, Delta, type: "decloak"));                       // seen as it arrived: Delta was in front
        Assert.Equal(Bravo, walk.Next(NothingUnseen, history.Recent, running, Alpha, Noon.AddSeconds(5)).Character);
    }

    // ── the key ──────────────────────────────────────────────────────────────

    [Fact]
    public void TheKey_IsUnbound_HasACard_AndAnOlderFileLoadsItUnbound()
    {
        Assert.Equal("", new AppSettings().GoToLastAlertHotkey);
        var card = SettingsRegistry.Settings.Single(s => s.Id == "clients.hotkeys.lastAlert");
        Assert.Equal((SettingKind.Hotkey, "AppSettings.GoToLastAlertHotkey"), (card.Kind, card.Binds.Single()));
        var topic = HelpTopics.ForSetting(card.Id);
        Assert.Equal((ClientsPages.HotkeysId, "lastAlert"), (topic!.PageId, topic.Id));

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()), "\\s*\"GoToLastAlertHotkey\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("GoToLastAlertHotkey", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.Equal("", first.Settings.GoToLastAlertHotkey);
        first.Settings.GoToLastAlertHotkey = "+F9";
        first.Save();
        var second = new SettingsService(path);
        second.Load();
        Assert.Equal("+F9", second.Settings.GoToLastAlertHotkey);
    }

    [Fact]
    public void TheKey_IsRegisteredWithTheOthers_AndIsNotCarriedIntoTheClientItSwitchesTo() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var hotkeys = new HotkeyService();
        try
        {
            var s = t.Service.Settings;
            s.GoToLastAlertHotkey = "^MButton";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });
            Assert.Equal(new[] { "MBUTTON" }, hotkeys.HookedMouseButtons);
            s.GoToLastAlertHotkey = "F10";
            hotkeys.RegisterFromSettings(s, t.Service.CurrentProfile, manager, () => { });
            Assert.Empty(hotkeys.HookedMouseButtons);
            Assert.Contains(0x79, EveMultiPreview.Interop.User32.CycleKeysToIgnore);      // F10
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>The lines that join the pieces: read, because a real switch needs a real client and App can't run in
    /// a test. The window in front is read ONCE and handed to every question (P75: one answer). The alert of a client
    /// that is already the window in front is marked seen BEFORE the switch, because ActivateEveWindow returns early
    /// for it and no focus change will follow; the alert of any other client is not marked at all (P78 (1)): the
    /// focus sweep marks it when the client really comes to the front, and a switch Windows refuses leaves it
    /// unseen. And it is marked only on the way to a switch: behind the return of the branch that goes nowhere.</summary>
    [Fact]
    public void TheManager_AsksTheWalk_MarksTheAlertSeen_ThenSwitches()
    {
        var manager = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs")).Replace("\r\n", "\n");
        int start = manager.IndexOf("public void GoToLastAlert()", StringComparison.Ordinal);
        Assert.True(start > 0);
        var body = manager[start..manager.IndexOf("\n    }", start, StringComparison.Ordinal)];
        // The client in front is the one the manager counts as active, and the walk is told which it is.
        int active = body.IndexOf("var active = ActiveClient();", StringComparison.Ordinal);
        int read = body.IndexOf("var foreground = Interop.User32.GetForegroundWindow();", StringComparison.Ordinal);
        int character = body.IndexOf("string? activeChar = _thumbnails.TryGetValue(active, out var front) ? front.CharacterName : null;", StringComparison.Ordinal);
        // What is still unseen on that client is looked at before the walk is asked, but only when it really is the
        // window in front: the same client and the window Windows names are handed to the one place that decides
        // (AnUnseenAlertOfTheActiveClient_IsLookedAt_OnlyWhenThatClientReallyIsInFront), and nothing else marks it.
        int frontSeen = body.IndexOf("SeeClientInFront(Attention, activeChar, active, foreground);", StringComparison.Ordinal);
        // The walk is told that client's character only when it really is in front (TheLastAlertIsOnThisClient_...).
        int inFrontLine = body.IndexOf("string? inFront = CharacterInFront(activeChar, active, foreground);", StringComparison.Ordinal);
        int asked = body.IndexOf("_alertWalk.Next(Attention.Unseen(),", StringComparison.Ordinal);
        int alive = body.IndexOf("name => ClientAlive(GetHwndForCharacter(name)), inFront, DateTime.UtcNow);", StringComparison.Ordinal);
        Assert.True(active > 0 && read > active && character > read && frontSeen > character && inFrontLine > frontSeen
            && asked > inFrontLine && alive > asked,
            "the active client; the window in front, read once; its character; its own alerts seen if it is in front; who is in front; ask, with the alive test");
        Assert.Equal(1, body.Split("ActiveClient()").Length - 1);
        Assert.Equal(1, body.Split("GetForegroundWindow()").Length - 1);       // one answer to "who is in front"
        Assert.Equal(0, body.Split("Attention.Seen(").Length - 1);             // seen is said through SeeClientInFront only
        Assert.Contains("if (character != null && InFront(client, foreground)) attention.Seen(character);", manager);
        Assert.Contains("public static string? CharacterInFront(string? character, IntPtr client, IntPtr foreground) =>\n        character != null && InFront(client, foreground) ? character : null;", manager);
        int stays = body.IndexOf("if (!step.Goes)", StringComparison.Ordinal);
        int returns = body.IndexOf("return;", StringComparison.Ordinal);
        int seen = body.IndexOf("SeeClientInFront(Attention, step.Character, GetHwndForCharacter(step.Character), foreground);", StringComparison.Ordinal);
        int switched = body.IndexOf("ActivateEveWindow(IntPtr.Zero, step.Character);", StringComparison.Ordinal);
        Assert.True(stays > alive && returns > stays && seen > returns && switched > seen,
            "the branch that goes nowhere and its return; mark seen if already in front; switch");
        Assert.Equal(1, body.Split("return;").Length - 1);
        Assert.Equal(2, body.Split("SeeClientInFront(Attention, ").Length - 1);
        // What it says when it stays where it is, with the catalog's English.
        var en = TestStrings.English();
        foreach (var (kind, key) in new[] { ("Here", "L.Switch.LastAlertHere"), ("NoEarlier", "L.Switch.NoEarlierAlert") })
            Assert.Contains($"AlertWalk.Kind.{kind} => LocalizationService.Str(\"{key}\", \"{en[key]}\"),", body);
        Assert.Contains($"_ => LocalizationService.Str(\"L.Switch.NoAlert\", \"{en["L.Switch.NoAlert"]}\"),", body);

        var hotkeys = File.ReadAllText(RepoPaths.File("Services", "HotkeyService.cs")).Replace("\r\n", "\n");
        Assert.Contains("StoreAhkHotkey(settings.GoToLastAlertHotkey, () =>\n        {\n            if (_suspended) return;\n            thumbnailManager.GoToLastAlert();\n        });", hotkeys);
        Assert.Contains("RegisterCycleKeyIgnore(settings.GoToLastAlertHotkey);", hotkeys);

        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs"));
        Assert.Equal(1, app.Split("_thumbnailManager.RecentAlerts = () => _alertHistory.Recent();").Length - 1);
    }

    /// <summary>What the help of the key says, in every language, held by the names it shares with the window and
    /// not by its sentences: the walk back reads the alert history, so the help names the switch that keeps one.
    /// And the English says that an alert snoozed when it came in is passed over, as a muted one is.
    /// Staying on the client in front reads the alert history too (with it off the key says "No alert to go to"):
    /// the point about the walk back and the point about staying, the second and third of the list, both name the
    /// switch.</summary>
    [Fact]
    public void TheHelp_NamesTheSwitchTheWalkBackNeeds_AndTheSnooze()
    {
        var en = TestStrings.English();
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var catalog = lang == "en" ? en : TestStrings.Load(lang);
            var body = catalog["L.Help.clients.hotkeys.lastAlert.Body"];
            var named = "**" + catalog["L.S.alerts.hub.keepHistory"] + "**";
            Assert.True(body.Contains(named), lang);
            var points = body.Split("\n- ");
            Assert.True(points.Length == 10, $"{lang}: an opening and nine points, not {points.Length}");   // Plan 24 added four after the first five
            Assert.True(points[2].Contains(named), lang + ": the walk back");
            Assert.True(points[3].Contains(named), lang + ": staying on the client in front");
            foreach (var other in new[] { 0, 1, 4, 5, 6, 7, 8, 9 }) Assert.False(points[other].Contains(named), $"{lang}: point {other}");
        }
        Assert.Contains("snoozed", en["L.Help.clients.hotkeys.lastAlert.Body"]);
    }
}
