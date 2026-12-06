using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #33, the decisions: what Windows is told about an alert, what a click means, and what is written
/// to the registry. No notification is shown and no registry is touched: both are behind seams, and this class
/// tests what is handed to them.</summary>
public class AlertNotificationsTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two";
    private static readonly DateTime Noon = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);

    private static AlertNotice Notice(double seconds, string who, string evt, string severity = "critical", bool inFront = false) =>
        new(Noon.AddSeconds(seconds), who, evt, severity, inFront);

    /// <summary>The texts of a test: enough to see which entry they were made for.</summary>
    private static NotificationTexts Texts(AlertNotifications.Entry e) =>
        new(e.Character, e.EventKey + " x" + e.Count, null, "Switch to " + e.Character, "Snooze");

    private static List<NotifierWork> Drain(AlertNotifications n)
    {
        var work = new List<NotifierWork>();
        while (n.NextWork() is { } next) work.Add(next);
        return work;
    }

    private static string LineOf(NotifierWork work) =>
        XElement.Parse(work.Content!.Xml).Descendants("text").ElementAt(1).Value;

    // ── the rules ────────────────────────────────────────────────────────────

    [Fact]
    public void TheFirstAlertOfACharacterAndEvent_IsShownWithABanner_AndEndsByItself()
    {
        var n = new AlertNotifications();
        Assert.True(n.Raised(Notice(0, A, "attack"), on: true, from: 0, Texts));
        var show = Assert.Single(Drain(n));
        Assert.Equal(NotifierWork.Kind.Show, show.What);
        Assert.True(show.Content!.Banner);
        Assert.Equal(Noon + AlertNotifications.Keep, show.Content.ExpiresUtc);
        Assert.Equal(TimeSpan.FromHours(12), AlertNotifications.Keep);
        Assert.Equal("attack x1", LineOf(show));
        Assert.Equal(1, n.Entries);
    }

    /// <summary>The story of a client under fire, an alert every five seconds: one entry that counts up, and a banner
    /// at the start and again once half a minute has passed since the last banner. Not twelve banners a minute.</summary>
    [Fact]
    public void ANewerAlertOfThatPair_ReplacesItsEntry_AndTheBannerComesAgainOnlyAfterHalfAMinute()
    {
        var n = new AlertNotifications();
        var banners = new List<double>();
        string? tag = null;
        for (int at = 0; at <= 60; at += 5)
        {
            Assert.True(n.Raised(Notice(at, A, "attack"), true, 0, Texts));
            var show = Assert.Single(Drain(n));
            tag ??= show.Content!.Tag;
            Assert.Equal(tag, show.Content!.Tag);                     // the same entry is replaced
            Assert.Equal("attack x" + (at / 5 + 1), LineOf(show));
            if (show.Content.Banner) banners.Add(at);
        }
        Assert.Equal(new[] { 0.0, 30.0, 60.0 }, banners);
        Assert.Equal(1, n.Entries);
        Assert.Equal(TimeSpan.FromSeconds(30), AlertNotifications.BannerQuiet);
    }

    [Fact]
    public void AnotherCharacter_OrAnotherEvent_HasAnEntryOfItsOwn_WithItsOwnBanner()
    {
        var n = new AlertNotifications();
        n.Raised(Notice(0, A, "attack"), true, 0, Texts);
        n.Raised(Notice(1, B, "attack"), true, 0, Texts);
        n.Raised(Notice(2, A, "decloak"), true, 0, Texts);
        n.Raised(Notice(3, A.ToUpperInvariant(), "attack"), true, 0, Texts);      // the same character, whatever its case
        var work = Drain(n);
        // The fourth replaced the first while it still waited: three notifications, and A's attack counts two.
        Assert.Equal(3, work.Count);
        Assert.Equal(3, work.Select(w => w.Content!.Tag).Distinct().Count());
        Assert.Equal(new[] { "attack x2", "attack x1", "decloak x1" }, work.Select(LineOf));
        Assert.Equal(new[] { true, true, true }, work.Select(w => w.Content!.Banner));
        Assert.Equal(3, n.Entries);
    }

    /// <summary>Review Focus: no notification for an alert the player sees anyway, or did not ask for.</summary>
    [Fact]
    public void SwitchedOff_BelowTheChosenSeverity_OrOnTheClientInFront_NothingIsShown()
    {
        var n = new AlertNotifications();
        Assert.False(n.Raised(Notice(0, A, "attack"), on: false, from: 2, Texts));
        Assert.False(n.Raised(Notice(0, A, "fleet_invite", "warning"), on: true, from: 0, Texts));
        Assert.False(n.Raised(Notice(0, A, "attack", inFront: true), on: true, from: 2, Texts));
        Assert.False(n.Raised(Notice(0, "", "attack"), on: true, from: 2, Texts));
        Assert.Equal(0, n.Entries);
        Assert.Empty(Drain(n));
        Assert.True(n.Raised(Notice(0, A, "fleet_invite", "warning"), on: true, from: 1, Texts));
    }

    [Fact]
    public void WhenAClientIsLookedAt_ItsEntriesAreTakenAway_AndALaterAlertStartsAfresh()
    {
        var n = new AlertNotifications();
        n.Raised(Notice(0, A, "attack"), true, 0, Texts);
        n.Raised(Notice(0, A, "decloak"), true, 0, Texts);
        n.Raised(Notice(0, B, "attack"), true, 0, Texts);
        var tags = Drain(n).Select(w => w.Content!.Tag).ToList();

        Assert.True(n.Looked(A.ToLowerInvariant()));
        var removed = Drain(n);
        Assert.All(removed, w => Assert.Equal(NotifierWork.Kind.Remove, w.What));
        Assert.Equal(new[] { tags[0], tags[1] }, removed.Select(w => w.Tag));
        Assert.Equal(1, n.Entries);
        Assert.False(n.Looked(A));                                   // nothing left of it: nothing is asked of Windows
        Assert.False(n.Looked(""));

        Assert.True(n.Raised(Notice(5, A, "attack"), true, 0, Texts));
        var again = Assert.Single(Drain(n));
        Assert.True(again.Content!.Banner);                          // a fresh entry: its banner shows, 5 seconds after the old one
        Assert.Equal("attack x1", LineOf(again));
    }

    /// <summary>Windows keeps twenty entries per program. The twenty-first takes the place of the one that was
    /// updated longest ago, and that one is taken away by MultiPreview, not left to Windows.</summary>
    [Fact]
    public void ATwentyFirstEntry_TakesThePlaceOfTheOneUpdatedLongestAgo()
    {
        var n = new AlertNotifications();
        Assert.Equal(20, AlertNotifications.MaxEntries);
        for (int i = 0; i < 20; i++) n.Raised(Notice(i, "Fixture " + i, "attack"), true, 0, Texts);
        n.Raised(Notice(25, "Fixture 0", "attack"), true, 0, Texts);           // the first is updated: now the second is the oldest
        var first = Drain(n).First(w => XElement.Parse(w.Content!.Xml).Descendants("text").First().Value == "Fixture 1").Content!.Tag;

        n.Raised(Notice(30, "Fixture 20", "attack"), true, 0, Texts);
        var work = Drain(n);
        Assert.Equal(new[] { NotifierWork.Kind.Remove, NotifierWork.Kind.Show }, work.Select(w => w.What));
        Assert.Equal(first, work[0].Tag);
        Assert.Equal(20, n.Entries);
    }

    /// <summary>A device that does not answer: pictures wait, and at most one per entry. A newer picture of an entry
    /// takes the place of the one still waiting, a removal drops the picture that waits for it, and taking everything
    /// away drops everything. (Removals are not held to a number: there is one for each entry that was looked at or
    /// made room, and each is a tag.)</summary>
    [Fact]
    public void WhileWorkWaits_ANewerPictureReplacesTheOlder_ARemovalDropsIt_AndTakingAllAwayDropsEverything()
    {
        var n = new AlertNotifications();
        for (int i = 0; i < 100; i++) n.Raised(Notice(i, A, "attack"), true, 0, Texts);
        Assert.Equal(1, n.WorkWaiting);
        var only = n.NextWork()!;
        Assert.Equal("attack x100", LineOf(only));
        Assert.True(only.Content!.Banner);                           // a banner that waited is not lost to a later update without one

        n.Raised(Notice(200, A, "attack"), true, 0, Texts);
        n.Looked(A);
        var removal = Assert.Single(Drain(n));
        Assert.Equal(NotifierWork.Kind.Remove, removal.What);

        n.Raised(Notice(300, A, "attack"), true, 0, Texts);
        n.Raised(Notice(300, B, "attack"), true, 0, Texts);
        Assert.True(n.Clear());
        Assert.Equal(NotifierWork.Kind.Clear, Assert.Single(Drain(n)).What);
        Assert.Equal(0, n.Entries);
        Assert.False(n.Clear());                                     // nothing is there: Windows is not asked again

        // Only work waits (the entry was looked at, its removal has not reached Windows): everything is taken away
        // all the same, and the removal that waited is dropped for it.
        n.Raised(Notice(400, A, "attack"), true, 0, Texts);
        Drain(n);
        Assert.True(n.Looked(A));
        Assert.Equal((0, 1), (n.Entries, n.WorkWaiting));
        Assert.True(n.Clear());
        Assert.Equal(NotifierWork.Kind.Clear, Assert.Single(Drain(n)).What);
    }

    /// <summary>The PC's clock set back while an entry is there: the next alert of that pair shows its banner.</summary>
    [Fact]
    public void AClockSetBack_ShowsTheBannerAgain()
    {
        var n = new AlertNotifications();
        n.Raised(Notice(0, A, "attack"), true, 0, Texts);
        Assert.True(Assert.Single(Drain(n)).Content!.Banner);        // shown: its banner no longer waits (T4-I3)
        n.Raised(Notice(-3600, A, "attack"), true, 0, Texts);
        Assert.True(Assert.Single(Drain(n)).Content!.Banner);
        n.Raised(Notice(-3599, A, "attack"), true, 0, Texts);        // and from there the half minute counts again
        Assert.False(Assert.Single(Drain(n)).Content!.Banner);

        // The same for a pair whose notification was closed by hand: with the clock set back its banner shows again.
        // Nobody has looked at the client, so it still counts on (RC-m4).
        var closed = new AlertNotifications();
        closed.Raised(Notice(0, A, "attack"), true, 0, Texts);
        closed.Dismissed(Assert.Single(Drain(closed)).Content!.Tag);
        closed.Raised(Notice(-3600, A, "attack"), true, 0, Texts);
        var back = Assert.Single(Drain(closed));
        Assert.Equal(("attack x2", true), (LineOf(back), back.Content!.Banner));
        closed.Raised(Notice(-3599, A, "attack"), true, 0, Texts);   // and from there the half minute counts again
        var next = Assert.Single(Drain(closed));
        Assert.Equal(("attack x3", false), (LineOf(next), next.Content!.Banner));
    }

    // ── above twenty, closed by hand, a text that fails ─────────────────────

    /// <summary>T4-I1: above twenty character-and-event pairs the banner rule keeps working. An entry that had to make
    /// room is remembered with its count and the time of its banner; when its pair comes again within the banner's
    /// quiet time it takes them back: no banner, and it counts on. Twenty-one clients under fire for a minute, an
    /// alert each every five seconds: two banners each (at the start, and half a minute later), not twelve.
    /// RC-m4: and the count is carried across that second banner. It is "the alerts since the player last looked",
    /// with twenty-one pairs as with twenty: twelve alerts each, and nobody looked.</summary>
    [Fact]
    public void AboveTwentyPairs_AnEntryThatMadeRoom_ComesBackWithoutABanner_AndCountsOn()
    {
        var n = new AlertNotifications();
        var banners = new Dictionary<string, List<int>>();
        var last = new Dictionary<string, string>();
        for (int round = 0; round < 12; round++)
            for (int client = 1; client <= 21; client++)
            {
                string who = "Fixture " + client;
                // An eighth of a second apart: a time that a double holds exactly, so "half a minute" is exactly that.
                Assert.True(n.Raised(Notice(round * 5 + client * 0.125, who, "attack"), true, 0, Texts));
                var show = Drain(n).Single(w => w.What == NotifierWork.Kind.Show);
                if (!banners.ContainsKey(who)) banners[who] = new List<int>();
                if (show.Content!.Banner) banners[who].Add(round);
                last[who] = LineOf(show);
            }
        Assert.Equal(21, banners.Count);
        Assert.All(banners.Values, rounds => Assert.Equal(new[] { 0, 6 }, rounds));
        Assert.All(last.Values, line => Assert.Equal("attack x12", line));         // every alert since nobody looked, across the banner
        Assert.Equal(AlertNotifications.MaxEntries, n.Entries);
    }

    /// <summary>What is remembered of an entry that made room goes when its client is looked at (the next alert starts
    /// afresh, with its banner), and when everything is taken away. And it is not kept without end: the oldest go
    /// first, so an entry that made room very many entries ago starts afresh too.</summary>
    [Fact]
    public void WhatIsRememberedOfAnEntryThatMadeRoom_GoesWithALook_WithEverything_AndTheOldestFirst()
    {
        var n = new AlertNotifications();
        for (int i = 1; i <= 23; i++) n.Raised(Notice(0, "Fixture " + i, "attack"), true, 0, Texts);     // 1, 2 and 3 made room
        Drain(n);
        Assert.False(n.Looked("fixture 1"));                         // nothing of it is in Windows: nothing is asked
        n.Raised(Notice(1, "Fixture 1", "attack"), true, 0, Texts);
        n.Raised(Notice(1, "Fixture 2", "attack"), true, 0, Texts);
        var back = Drain(n).Where(w => w.What == NotifierWork.Kind.Show).ToList();
        Assert.Equal(new[] { ("attack x1", true), ("attack x2", false) }, back.Select(w => (LineOf(w), w.Content!.Banner)));

        n.Clear();
        Drain(n);
        n.Raised(Notice(2, "Fixture 3", "attack"), true, 0, Texts);
        Assert.True(Assert.Single(Drain(n)).Content!.Banner);        // forgotten with everything else

        var many = new AlertNotifications();
        for (int i = 1; i <= 1000; i++) many.Raised(Notice(0, "Fixture " + i, "attack"), true, 0, Texts);
        Drain(many);
        many.Raised(Notice(1, "Fixture 1", "attack"), true, 0, Texts);          // made room 979 entries ago: not kept
        many.Raised(Notice(1, "Fixture 980", "attack"), true, 0, Texts);        // the last one that made room
        var late = Drain(many).Where(w => w.What == NotifierWork.Kind.Show).ToList();
        Assert.Equal(new[] { ("attack x1", true), ("attack x2", false) }, late.Select(w => (LineOf(w), w.Content!.Banner)));
    }

    /// <summary>T4-I2: a notification the player closed by hand is gone, and Windows is asked nothing (it took it away
    /// itself). But the pair keeps the time of its banner, so the banner that was just closed does not come back at
    /// the next alert: under fire, with the banner closed at 1.5, 3.5 and 5.5 seconds, there is a banner at 0 and
    /// the next one half a minute later.</summary>
    [Fact]
    public void ANotificationClosedByHand_IsGone_AndItsBannerDoesNotComeBackAtTheNextAlert()
    {
        var n = new AlertNotifications();
        var banners = new List<double>();
        string? tag = null;
        foreach (var at in new[] { 0, 1, 1.5, 2, 3, 3.5, 4, 5, 5.5, 6, 7, 31 })
        {
            if (at != Math.Floor(at))                                // a half second: the player closes what is there
            {
                var closed = n.Dismissed(tag!);
                Assert.Equal((A, "attack"), (closed!.Character, closed.EventKey));
                Assert.Equal((0, false), (n.Entries, n.Holds(tag!)));
                Assert.Empty(Drain(n));
                Assert.Null(n.Dismissed(tag!));                      // once
                continue;
            }
            n.Raised(Notice(at, A, "attack"), true, 0, Texts);
            var show = Assert.Single(Drain(n)).Content!;
            if (show.Banner) banners.Add(at);
            tag = show.Tag;
        }
        Assert.Equal(new[] { 0.0, 31.0 }, banners);
        Assert.Equal(1, n.Entries);
        Assert.True(n.Holds(tag!));
        Assert.Null(n.Dismissed("n999"));
        Assert.Null(n.Dismissed(""));
    }

    /// <summary>Closed by hand, it comes back as another notification that counts on; a picture of it that still
    /// waited is dropped; and a look at the client forgets it, as it forgets an entry.</summary>
    [Fact]
    public void AfterItWasClosedByHand_ThePairCountsOn_UntilItsClientIsLookedAt()
    {
        var n = new AlertNotifications();
        n.Raised(Notice(0, A, "attack"), true, 0, Texts);
        var first = Assert.Single(Drain(n)).Content!.Tag;
        n.Raised(Notice(1, A, "attack"), true, 0, Texts);            // a newer picture waits
        Assert.NotNull(n.Dismissed(first));
        Assert.Equal(0, n.WorkWaiting);

        n.Raised(Notice(2, A, "attack"), true, 0, Texts);
        var second = Assert.Single(Drain(n));
        Assert.NotEqual(first, second.Content!.Tag);
        Assert.Equal(("attack x3", false), (LineOf(second), second.Content.Banner));

        n.Dismissed(second.Content.Tag);
        Assert.False(n.Looked(A));                                   // nothing of it is in Windows: nothing is asked
        n.Raised(Notice(3, A, "attack"), true, 0, Texts);
        var afresh = Assert.Single(Drain(n));
        Assert.Equal(("attack x1", true), (LineOf(afresh), afresh.Content!.Banner));
    }

    /// <summary>RC-m4: an entry is "the alerts of one event for one character since the player last looked". That
    /// holds also for an entry that left without a look (closed by hand, or made to make room) and comes back when
    /// its banner's quiet time is over: the banner shows again, and the count goes on. Only a look at the client (or
    /// taking everything away) starts the count afresh.</summary>
    [Fact]
    public void AnEntryThatLeftWithoutALook_CountsOnWhenItComesBack_AlsoBehindItsNextBanner()
    {
        var n = new AlertNotifications();
        n.Raised(Notice(0, A, "attack"), true, 0, Texts);
        n.Raised(Notice(1, A, "attack"), true, 0, Texts);
        n.Dismissed(Assert.Single(Drain(n)).Content!.Tag);           // closed by hand at "x2", and then quiet for 40 seconds
        n.Raised(Notice(41, A, "attack"), true, 0, Texts);
        var back = Assert.Single(Drain(n));
        Assert.Equal(("attack x3", true), (LineOf(back), back.Content!.Banner));
        n.Raised(Notice(42, A, "attack"), true, 0, Texts);           // the half minute counts from that banner
        var next = Assert.Single(Drain(n));
        Assert.Equal(("attack x4", false), (LineOf(next), next.Content!.Banner));

        // Made to make room by twenty others, and back a minute later.
        for (int i = 1; i <= 20; i++) n.Raised(Notice(50, "Fixture " + i, "decloak"), true, 0, Texts);
        Drain(n);
        Assert.False(n.Holds(next.Content.Tag));
        n.Raised(Notice(110, A, "attack"), true, 0, Texts);
        var again = Drain(n).Single(w => w.What == NotifierWork.Kind.Show);
        Assert.Equal(("attack x5", true), (LineOf(again), again.Content!.Banner));

        // A look at the client: its next alert starts afresh.
        Assert.True(n.Looked(A));
        Drain(n);
        n.Raised(Notice(111, A, "attack"), true, 0, Texts);
        var afresh = Assert.Single(Drain(n));
        Assert.Equal(("attack x1", true), (LineOf(afresh), afresh.Content!.Banner));
    }

    /// <summary>T5-m4: whoever showed a notification can ask whether the ledger still holds it. It does until the
    /// notification is clicked, closed, looked at, made to make room, or taken away with everything.</summary>
    [Fact]
    public void TheLedger_SaysWhetherItStillHoldsATag()
    {
        var n = new AlertNotifications();
        string Shown(string who)
        {
            n.Raised(Notice(0, who, "attack"), true, 0, Texts);
            return Drain(n).Single(w => w.What == NotifierWork.Kind.Show).Content!.Tag;
        }
        var clicked = Shown("Fixture 1");
        var closed = Shown("Fixture 2");
        var looked = Shown("Fixture 3");
        var kept = Shown("Fixture 4");
        Assert.All(new[] { clicked, closed, looked, kept }, tag => Assert.True(n.Holds(tag)));
        n.Clicked(clicked);
        n.Dismissed(closed);
        n.Looked("Fixture 3");
        Assert.Equal(new[] { false, false, false, true }, new[] { clicked, closed, looked, kept }.Select(n.Holds));
        Assert.False(n.Holds("n999"));
        Assert.False(n.Holds(""));

        for (int i = 5; i <= 24; i++) Shown("Fixture " + i);         // twenty more: the fourth made room
        Assert.False(n.Holds(kept));
        var newest = Shown("Fixture 25");
        n.Clear();
        Assert.False(n.Holds(newest));
    }

    /// <summary>T4-m2: the texts are the caller's function, and it may throw (a format string a translator broke).
    /// Then that alert has no notification, and nothing is kept of it: the next alert of the pair is counted and
    /// gets its banner as if the failed one had not come.</summary>
    [Fact]
    public void ATextThatFails_CostsThatAlertItsNotification_AndNothingOfItIsKept()
    {
        var n = new AlertNotifications();
        bool fails = true;
        NotificationTexts Failing(AlertNotifications.Entry e) => fails ? throw new FormatException("a broken text for Fixture Alpha") : Texts(e);

        Assert.Throws<FormatException>(() => n.Raised(Notice(0, A, "attack"), true, 0, Failing));
        Assert.Equal((0, 0), (n.Entries, n.WorkWaiting));
        fails = false;
        n.Raised(Notice(5, A, "attack"), true, 0, Failing);
        var first = Assert.Single(Drain(n));
        Assert.Equal(("attack x1", true), (LineOf(first), first.Content!.Banner));

        fails = true;                                                // half a minute later the banner is due, and the text fails
        Assert.Throws<FormatException>(() => n.Raised(Notice(35, A, "attack"), true, 0, Failing));
        Assert.Equal((1, 0), (n.Entries, n.WorkWaiting));
        fails = false;
        n.Raised(Notice(36, A, "attack"), true, 0, Failing);
        var next = Assert.Single(Drain(n));
        Assert.Equal(("attack x2", true), (LineOf(next), next.Content!.Banner));       // the banner the failed alert did not get

        // And an entry that would have made room for the failed one is still there.
        for (int i = 1; i <= 19; i++) n.Raised(Notice(40, "Fixture " + i, "attack"), true, 0, Failing);
        Drain(n);
        fails = true;
        Assert.Throws<FormatException>(() => n.Raised(Notice(41, "Fixture 20", "attack"), true, 0, Failing));
        Assert.Equal((20, 0), (n.Entries, n.WorkWaiting));
        Assert.True(n.Holds(next.Content.Tag));
    }

    // ── a click ──────────────────────────────────────────────────────────────

    [Fact]
    public void AClick_NamesItsEntryOnce_ByATagMultiPreviewMade()
    {
        var n = new AlertNotifications();
        n.Raised(Notice(0, A, "custom:ab12cd34", "warning"), true, 2, Texts);
        var tag = Assert.Single(Drain(n)).Content!.Tag;
        Assert.Matches("^n[0-9a-z]{1,12}$", tag);

        var entry = n.Clicked(tag);
        Assert.Equal((A, "custom:ab12cd34", "warning"), (entry!.Character, entry.EventKey, entry.Severity));
        Assert.Equal(0, n.Entries);                                  // Windows takes a clicked notification away itself
        Assert.Empty(Drain(n));
        Assert.Null(n.Clicked(tag));                                 // a second click, or a tag of an earlier session
        Assert.Null(n.Clicked("n999"));
        Assert.Null(n.Clicked(""));
    }

    /// <summary>A click names the entry as its newest alert left it (a warning that became critical is critical),
    /// and a newer picture of it that still waited is dropped: Windows has taken the notification away, and showing
    /// the picture would bring back one that no click could reach.</summary>
    [Fact]
    public void AClick_NamesTheEntryAsItsNewestAlertLeftIt_AndDropsAPictureThatStillWaited()
    {
        var n = new AlertNotifications();
        n.Raised(Notice(0, A, "custom:ab12cd34", "warning"), true, 2, Texts);
        var tag = Assert.Single(Drain(n)).Content!.Tag;
        n.Raised(Notice(1, A, "custom:ab12cd34", "critical"), true, 2, Texts);       // its picture waits
        Assert.Equal(1, n.WorkWaiting);
        var entry = n.Clicked(tag);
        Assert.Equal(("critical", 2), (entry!.Severity, entry.Count));
        Assert.Equal(0, n.WorkWaiting);
    }

    /// <summary>An event's key is compared exactly: a custom rule's key differs from another's by its letters, and two
    /// keys that differ only in their case are two events.</summary>
    [Fact]
    public void TwoEventKeysThatDifferOnlyInCase_AreTwoEntries()
    {
        var n = new AlertNotifications();
        n.Raised(Notice(0, A, "custom:AB"), true, 0, Texts);
        n.Raised(Notice(0, A, "custom:ab"), true, 0, Texts);
        Assert.Equal(2, n.Entries);
        Assert.Equal(new[] { "custom:AB x1", "custom:ab x1" }, Drain(n).Select(LineOf));
    }

    [Theory]
    [InlineData("go:n1", "go", "n1")]
    [InlineData("nap:n1z", "nap", "n1z")]
    [InlineData("go:", null, null)]
    [InlineData("go:N1", null, null)]
    [InlineData("go:n1;rm", null, null)]
    [InlineData("stop:n1", null, null)]
    [InlineData("go:Fixture Alpha", null, null)]
    [InlineData("", null, null)]
    [InlineData(null, null, null)]
    [InlineData("GO:n1", null, null)]                           // the words are MultiPreview's own, letter for letter
    [InlineData("Nap:n1", null, null)]
    [InlineData("go:n", null, null)]                            // a tag is "n" and at least one more
    [InlineData("go:n123456789abc", "go", "n123456789abc")]     // and at most twelve more
    [InlineData("go:n123456789abcd", null, null)]
    [InlineData("nap:n1 ", null, null)]
    public void WhatAClickSays_IsAVerbAndATag_AndAnythingElseIsNothing(string? arguments, string? verb, string? tag)
    {
        var read = NotificationXml.Read(arguments);
        if (verb == null) Assert.Null(read);
        else Assert.Equal((verb, tag!), read);
    }

    // ── the XML ──────────────────────────────────────────────────────────────

    /// <summary>The notification as Windows is handed it: a generic toast with two or three lines, two buttons, the
    /// click's words on the notification and on its buttons, and silent.</summary>
    [Fact]
    public void TheNotification_HasItsLinesAndButtons_AndIsSilent()
    {
        var xml = XElement.Parse(NotificationXml.Build(new NotificationTexts(A, "Warp scrambled", "Jita", "Switch to " + A, "Snooze for 15 minutes"), "n7"));
        Assert.Equal("toast", xml.Name.LocalName);
        Assert.Equal("go:n7", xml.Attribute("launch")!.Value);
        Assert.Equal("ToastGeneric", xml.Element("visual")!.Element("binding")!.Attribute("template")!.Value);
        Assert.Equal(new[] { A, "Warp scrambled", "Jita" }, xml.Descendants("text").Select(t => t.Value));
        var actions = xml.Element("actions")!.Elements("action").ToList();
        Assert.Equal(new[] { ("Switch to " + A, "go:n7"), ("Snooze for 15 minutes", "nap:n7") },
            actions.Select(a => (a.Attribute("content")!.Value, a.Attribute("arguments")!.Value)));
        Assert.Equal("true", xml.Element("audio")!.Attribute("silent")!.Value);

        var twoLines = XElement.Parse(NotificationXml.Build(new NotificationTexts(A, "Warp scrambled", " ", "Switch", "Snooze"), "n8"));
        Assert.Equal(2, twoLines.Descendants("text").Count());
    }

    /// <summary>Review Focus: a name is text and nothing else. Whatever a character's, a rule's or a system's name
    /// holds, the XML is well formed, the name stands in it whole (cleaned to one line), and it adds no element and
    /// no attribute.</summary>
    [Theory]
    [InlineData("<b>Fixture</b> & \"Alpha\" 'x'")]
    [InlineData("</text></binding></visual><actions><action content=\"x\" arguments=\"go:n1\" activationType=\"protocol\"/>")]
    [InlineData("Fixture]]> <![CDATA[ &lt; &#x41;")]
    [InlineData("Fixture\u0001\u0008 Alpha\uFFFE\uFFFF")]
    public void ANameInANotification_IsOnlyEverText(string hostile) => IsOnlyText(hostile);

    /// <summary>T4-m7: half of a character that takes two units (a lone surrogate) is not text, and XML can't hold it:
    /// it is dropped, and what is left is only text. The name is put together here, at run time: written into the
    /// source as an escape, the compiler stores two replacement characters in its place, and a test would then
    /// hold an ordinary name.</summary>
    [Fact]
    public void HalfACharacterInAName_IsDropped_AndTheRestIsOnlyText()
    {
        string half = "Fixture " + (char)0xD83D + " Alpha";
        Assert.True(char.IsHighSurrogate(half[8]) && !char.IsLowSurrogate(half[9]));
        IsOnlyText(half);
        var xml = XElement.Parse(NotificationXml.Build(new NotificationTexts(half, "line", (char)0xDD34 + "Jita", half, "nap"), "n1"));
        Assert.Equal(new[] { "Fixture Alpha", "line", "Jita" }, xml.Descendants("text").Select(t => t.Value));
        Assert.Equal("Fixture Alpha", xml.Descendants("action").First().Attribute("content")!.Value);
    }

    /// <summary>A name is shown as one line, as everywhere else a name is shown (PlainText.OneLine): a line break is a
    /// space, and a mark that turns the reading direction round is dropped, so a name can't show a row as something
    /// it isn't. A character that takes two units (an emoji in a rule's name) stays whole.</summary>
    [Fact]
    public void ANameInANotification_IsCleanedToOneLine_AndACharacterOfTwoUnitsStaysWhole()
    {
        string turned = "Fixture " + (char)0x202E + "ahplA" + (char)10 + "Bravo" + (char)9 + "Two";
        string red = "Red " + char.ConvertFromUtf32(0x1F534) + " rule";
        var xml = XElement.Parse(NotificationXml.Build(new NotificationTexts(turned, red, null, turned, red), "n1"));
        Assert.Equal(new[] { "Fixture ahplA Bravo Two", red }, xml.Descendants("text").Select(t => t.Value));
        Assert.Equal(new[] { "Fixture ahplA Bravo Two", red }, xml.Descendants("action").Select(a => a.Attribute("content")!.Value));
        Assert.Equal(11, red.Length);                                // the emoji is two units, and both are there
    }

    /// <summary>T4-m6: whether there is a third line is asked AFTER cleaning: a detail made only of characters that are
    /// not shown gives no empty line. And a character that is taken out leaves no gap: not two spaces where it stood
    /// between two words, and no space at an end.</summary>
    [Fact]
    public void ADetailThatCleansToNothing_GivesNoEmptyLine_AndACharacterTakenOutLeavesNoGap()
    {
        string notShown = new string(new[] { (char)0x200B, (char)0x200D, (char)0xFEFF });      // zero width: dropped by the one-line cleaning
        string none = ((char)0xFFFE).ToString();                                               // what XML can't hold
        foreach (var detail in new[] { notShown, none, none + " " + (char)0xFFFF, " " + notShown + " " })
        {
            var two = XElement.Parse(NotificationXml.Build(new NotificationTexts(A, "line", detail, "go", "nap"), "n1"));
            Assert.Equal(new[] { A, "line" }, two.Descendants("text").Select(t => t.Value));
        }
        var xml = XElement.Parse(NotificationXml.Build(
            new NotificationTexts("Fixture " + none + " Alpha", none + " line " + none, "Ji" + none + "ta", "go " + none, "nap"), "n1"));
        Assert.Equal(new[] { "Fixture Alpha", "line", "Jita" }, xml.Descendants("text").Select(t => t.Value));
        Assert.Equal("go", xml.Descendants("action").First().Attribute("content")!.Value);
    }

    private static void IsOnlyText(string hostile)
    {
        var clean = PlainText.OneLine(hostile, NotificationXml.MaxText);
        var text = NotificationXml.Build(new NotificationTexts(hostile, hostile, hostile, hostile, hostile), "n1");
        var xml = XElement.Parse(text);
        Assert.Equal(new[] { "visual", "actions", "audio" }, xml.Elements().Select(e => e.Name.LocalName));
        Assert.Equal(3, xml.Descendants("text").Count());
        Assert.Equal(2, xml.Descendants("action").Count());
        Assert.All(xml.Descendants("action"), a => Assert.Equal(new[] { "content", "arguments" }, a.Attributes().Select(x => x.Name.LocalName)));
        Assert.Equal(new[] { "go:n1", "nap:n1" }, xml.Descendants("action").Select(a => a.Attribute("arguments")!.Value));
        foreach (var shown in xml.Descendants("text").Select(t => t.Value).Concat(xml.Descendants("action").Select(a => a.Attribute("content")!.Value)))
        {
            Assert.DoesNotContain(shown, c => c < ' ' || c == '\uFFFE' || c == '\uFFFF' || char.IsSurrogate(c) && !char.IsSurrogatePair(shown, shown.IndexOf(c)) && !char.IsLowSurrogate(c));
            // What is left is the cleaned name, less the characters XML can't hold.
            Assert.Equal(new string(clean.Where(c => c >= ' ' && c != '\uFFFE' && c != '\uFFFF' && !char.IsSurrogate(c)).ToArray()),
                new string(shown.Where(c => !char.IsSurrogate(c)).ToArray()));
        }
    }

    [Fact]
    public void AVeryLongName_IsCut()
    {
        var xml = XElement.Parse(NotificationXml.Build(new NotificationTexts(new string('x', 5000), "line", null, "go", "nap"), "n1"));
        Assert.Equal(NotificationXml.MaxText, xml.Descendants("text").First().Value.Length);
    }

    // ── the registry ─────────────────────────────────────────────────────────

    /// <summary>The registry of a test: a dictionary, and a list of everything that was asked of it.</summary>
    private sealed class FakeRegistry : IUserRegistry
    {
        public readonly Dictionary<string, Dictionary<string, string>> Keys = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Asked = new();
        public bool Throws;
        public string? ThrowsAt;        // refuses what starts like this ("write " + key + " IconUri")

        private void Ask(string what)
        {
            Asked.Add(what);
            if (Throws || (ThrowsAt != null && what.StartsWith(ThrowsAt, StringComparison.Ordinal)))
                throw new UnauthorizedAccessException("the registry said no");
        }

        public bool Exists(string key) { Ask("exists " + key); return Keys.ContainsKey(key); }
        public string? Read(string key, string name) { Ask("read " + key + " " + name); return Keys.TryGetValue(key, out var k) && k.TryGetValue(name, out var v) ? v : null; }
        public void Write(string key, string name, string value)
        {
            Ask("write " + key + " " + name);
            if (!Keys.TryGetValue(key, out var k)) Keys[key] = k = new Dictionary<string, string>();
            k[name] = value;
        }
        public void Delete(string key) { Ask("delete " + key); Keys.Remove(key); }
        public void DeleteValue(string key, string name) => throw new NotSupportedException("the notification code never deletes a single value (IDEAS P16)");

        public int Writes => Asked.Count(a => a.StartsWith("write ") || a.StartsWith("delete "));
    }

    private const string Icon = @"%APPDATA%\EVE MultiPreview\notification-icon.png";

    /// <summary>Review Focus 4: a player who never switches Windows notifications on has nothing written, and the
    /// registry is asked once whether an old key is there, not at every settings change.</summary>
    [Fact]
    public void WhileSwitchedOff_NothingIsWritten_AndTheRegistryIsAskedOnce()
    {
        var registry = new FakeRegistry();
        int icons = 0;
        var registration = new NotificationRegistration(registry, () => { icons++; return Icon; });
        for (int i = 0; i < 5; i++) Assert.False(registration.Follow(false));
        Assert.Equal(new[] { "exists " + NotificationRegistration.Key }, registry.Asked);
        Assert.Empty(registry.Keys);
        Assert.Equal(0, icons);                                      // and no icon file is made
        Assert.False(registration.Registered);
    }

    [Fact]
    public void SwitchedOn_OneKeyOfTheCurrentUserIsWritten_Once_AndSwitchedOffItIsRemoved()
    {
        var registry = new FakeRegistry();
        var registration = new NotificationRegistration(registry, () => Icon);
        Assert.Equal(@"Software\Classes\AppUserModelId\EveMultiPreview.Alerts", NotificationRegistration.Key);
        Assert.EndsWith(NotificationRegistration.AppId, NotificationRegistration.Key);

        // The session starts with the feature off, as every player's first does: the key is looked for and is not
        // there. Switched on later, it is written; and what was learnt at the start ("gone") must not outlive that.
        Assert.False(registration.Follow(false));
        Assert.True(registration.Follow(true));
        Assert.True(registration.Registered);
        var key = Assert.Single(registry.Keys);
        Assert.Equal(NotificationRegistration.Key, key.Key);
        Assert.Equal(new Dictionary<string, string> { ["DisplayName"] = "EVE MultiPreview", ["IconUri"] = Icon }, key.Value);
        // T10-M5: the README names the two values. Their names and their number, said by themselves: a third value
        // (a path, an id, anything a later change might add) is red here.
        Assert.Equal(new[] { "DisplayName", "IconUri" }, key.Value.Keys.OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal(2, key.Value.Count);
        Assert.Equal(2, registry.Writes);

        Assert.True(registration.Follow(true));                      // already as it should be: nothing is written again
        Assert.Equal(2, registry.Writes);

        Assert.False(registration.Follow(false));
        Assert.Empty(registry.Keys);
        Assert.Equal("delete " + NotificationRegistration.Key, registry.Asked.Last());     // T10-M5: the whole key, by its one delete
        Assert.Equal(3, registry.Writes);
        Assert.False(registration.Follow(false));                    // and gone is gone: not asked again
        Assert.Equal(3, registry.Writes);
        // Nothing but that one key was ever named.
        Assert.All(registry.Asked, a => Assert.Contains(" " + NotificationRegistration.Key, a));
    }

    /// <summary>A key left by an earlier session whose settings were replaced since (the feature is off now): it is
    /// removed at the first look. And a key with other values is put right.</summary>
    [Fact]
    public void AKeyLeftBehind_IsRemovedWhenTheFeatureIsOff_AndPutRightWhenItIsOn()
    {
        var registry = new FakeRegistry();
        registry.Keys[NotificationRegistration.Key] = new Dictionary<string, string> { ["DisplayName"] = "Something Else", ["IconUri"] = @"X:\old.png" };
        Assert.False(new NotificationRegistration(registry, () => Icon).Follow(false));
        Assert.Empty(registry.Keys);

        registry.Keys[NotificationRegistration.Key] = new Dictionary<string, string> { ["DisplayName"] = "Something Else", ["IconUri"] = @"X:\old.png" };
        Assert.True(new NotificationRegistration(registry, () => Icon).Follow(true));
        Assert.Equal(("EVE MultiPreview", Icon), (registry.Keys[NotificationRegistration.Key]["DisplayName"], registry.Keys[NotificationRegistration.Key]["IconUri"]));
    }

    [Fact]
    public void WithoutAnIcon_OnlyTheNameIsWritten()
    {
        var registry = new FakeRegistry();
        Assert.True(new NotificationRegistration(registry, () => null).Follow(true));
        Assert.Equal(new[] { "DisplayName" }, registry.Keys[NotificationRegistration.Key].Keys);

        var empty = new FakeRegistry();                              // an icon path of nothing is no icon either
        Assert.True(new NotificationRegistration(empty, () => "").Follow(true));
        Assert.Equal(new[] { "DisplayName" }, empty.Keys[NotificationRegistration.Key].Keys);
    }

    /// <summary>T4-m1: a key that was only half written (its name went in, the icon's write was refused) is not left
    /// behind when the feature is switched off again. "The key is known to be gone" ends when the first value is
    /// about to be written, not when the last one was.</summary>
    [Fact]
    public void AKeyThatWasOnlyHalfWritten_IsStillRemovedWhenTheFeatureIsSwitchedOff()
    {
        var registry = new FakeRegistry();
        var registration = new NotificationRegistration(registry, () => Icon);
        Assert.False(registration.Follow(false));                    // the session starts with the feature off: known to be gone
        registry.ThrowsAt = "write " + NotificationRegistration.Key + " IconUri";
        Assert.False(registration.Follow(true));                     // the name is written, the icon is refused
        Assert.Equal(new[] { "DisplayName" }, registry.Keys[NotificationRegistration.Key].Keys);
        registry.ThrowsAt = null;
        Assert.False(registration.Follow(false));
        Assert.Empty(registry.Keys);
    }

    [Fact]
    public void ARegistryThatRefuses_IsReported_AndNothingIsThrown()
    {
        var registry = new FakeRegistry { Throws = true };
        var failed = new List<Exception>();
        var registration = new NotificationRegistration(registry, () => Icon, failed.Add);
        Assert.False(registration.Follow(true));
        Assert.False(registration.Registered);
        // FY-m6: by its type and code, not as the registry's own exception (whose message names the key's path).
        var refused = Assert.Single(failed);
        Assert.IsType<InvalidOperationException>(refused);
        Assert.Contains(nameof(UnauthorizedAccessException), refused.Message);
        Assert.False(registration.Follow(false));
        Assert.Equal(2, failed.Count);

        // A reporter that throws itself changes nothing: Follow runs inside a settings change.
        var loud = new NotificationRegistration(registry, () => Icon, _ => throw new InvalidOperationException("the reporter fails too"));
        Assert.False(loud.Follow(true));
        Assert.False(loud.Follow(false));
    }

    /// <summary>The key was written, and later the registry begins to refuse (a policy): "registered" is no longer
    /// said, so nobody goes on as if Windows knew MultiPreview.</summary>
    [Fact]
    public void ARegistryThatBeginsToRefuse_IsNoLongerCalledRegistered()
    {
        var registry = new FakeRegistry();
        var registration = new NotificationRegistration(registry, () => Icon);
        Assert.True(registration.Follow(true));
        registry.Throws = true;
        Assert.False(registration.Follow(true));
        Assert.False(registration.Registered);
    }

    // ── a mute or a snooze takes a client's notifications away (IDEAS P86) ───

    /// <summary>A snooze of one event takes that one pair away; a mute (no event) takes all of the character's. The
    /// other characters' and the other events' entries stay, and nothing is asked of Windows for them.</summary>
    [Fact]
    public void Forget_TakesAwayOnlyThatCharactersEntry_OfThatEvent_AndAllOfTheCharactersWhenNoEventIsGiven()
    {
        var n = new AlertNotifications();
        n.Raised(Notice(0, A, "attack"), true, 0, Texts);
        n.Raised(Notice(0, A, "decloak"), true, 0, Texts);
        n.Raised(Notice(0, B, "attack"), true, 0, Texts);
        var tags = Drain(n).Select(w => w.Content!.Tag).ToList();      // A attack, A decloak, B attack

        Assert.True(n.Forget(A.ToUpperInvariant(), "attack"));           // the name in another case
        var one = Assert.Single(Drain(n));
        Assert.Equal((NotifierWork.Kind.Remove, tags[0]), (one.What, one.Tag));
        Assert.Equal(2, n.Entries);
        Assert.False(n.Forget(A, "attack"));                             // nothing left of that pair: Windows is asked nothing
        Assert.Empty(Drain(n));

        Assert.True(n.Forget(A));                                        // no event: everything of A's that is left
        var rest = Assert.Single(Drain(n));
        Assert.Equal((NotifierWork.Kind.Remove, tags[1]), (rest.What, rest.Tag));
        Assert.Equal(1, n.Entries);                                      // B's stays
        Assert.False(n.Forget(A));
        Assert.True(n.Raised(Notice(5, B, "attack"), true, 0, Texts));   // and B's entry is still the one that counts on
        Assert.Equal("attack x2", LineOf(Assert.Single(Drain(n))));
    }

    /// <summary>A picture of the pair that still waits for Windows is dropped, not shown and then taken away; what the
    /// ledger remembered of a pair that left earlier is forgotten, so its next alert starts afresh.</summary>
    [Fact]
    public void Forget_DropsAPictureThatStillWaits_AndWhatWasRememberedOfThePair()
    {
        var n = new AlertNotifications();
        n.Raised(Notice(0, A, "attack"), true, 0, Texts);
        n.Raised(Notice(0, B, "attack"), true, 0, Texts);                // neither is handed to Windows yet
        Assert.True(n.Forget(A, "attack"));
        var work = Drain(n);
        Assert.Equal(new[] { NotifierWork.Kind.Show, NotifierWork.Kind.Remove }, work.Select(w => w.What));
        Assert.Equal(B, XElement.Parse(work[0].Content!.Xml).Descendants("text").First().Value);   // B's picture stays
        string bravo = work[0].Content!.Tag;

        // The player closed B's banner by hand: its count is remembered. Forgetting B (a mute) forgets that too.
        n.Dismissed(bravo);
        Assert.False(n.Forget(B));                                       // no entry: Windows is asked nothing
        Assert.Empty(Drain(n));
        Assert.True(n.Raised(Notice(60, B, "attack"), true, 0, Texts));
        Assert.Equal("attack x1", LineOf(Assert.Single(Drain(n))));      // x1, not x2
    }

    [Fact]
    public void Forget_OfNobody_OrOfACharacterWithNothingShown_AsksNothing()
    {
        var n = new AlertNotifications();
        n.Raised(Notice(0, A, "attack"), true, 0, Texts);
        Drain(n);
        Assert.False(n.Forget(""));
        Assert.False(n.Forget(null!));
        Assert.False(n.Forget(B));
        Assert.False(n.Forget(A, "decloak"));
        Assert.False(n.Forget(A, ""));                                   // an empty event is no event of anyone's
        Assert.Empty(Drain(n));
        Assert.Equal(1, n.Entries);
    }

    /// <summary>Critical alerts ask for the long banner; warning and info alerts do not. Pure: Windows may ignore it.</summary>
    [Fact]
    public void ACriticalAlert_AsksForALongBanner_AndNoOtherSeverityDoes()
    {
        var n = new AlertNotifications();
        n.Raised(Notice(0, A, "attack", "critical"), true, 2, Texts);
        n.Raised(Notice(0, B, "fleet_invite", "warning"), true, 2, Texts);
        n.Raised(Notice(0, "Fixture Charlie", "mine_cargo_full", "info"), true, 2, Texts);
        var durations = Drain(n).Select(w => XElement.Parse(w.Content!.Xml).Attribute("duration")?.Value).ToList();
        Assert.Equal(new[] { "long", null, null }, durations);

        // The same entry, counted up by a later alert of another severity, follows that alert's severity.
        n.Raised(Notice(40, A, "attack", "warning"), true, 2, Texts);
        Assert.Null(XElement.Parse(Assert.Single(Drain(n)).Content!.Xml).Attribute("duration"));

        // The XML itself: the attribute is on the toast, and nothing else about it changes.
        var plain = XElement.Parse(NotificationXml.Build(new NotificationTexts("t", "l", null, "go", "nap"), "n1"));
        var critical = XElement.Parse(NotificationXml.Build(new NotificationTexts("t", "l", null, "go", "nap"), "n1", critical: true));
        Assert.Null(plain.Attribute("duration"));
        Assert.Equal("long", critical.Attribute("duration")!.Value);
        Assert.Equal(new[] { "launch", "duration" }, critical.Attributes().Select(a => a.Name.LocalName));
        critical.Attribute("duration")!.Remove();
        Assert.Equal(plain.ToString(), critical.ToString());
    }

    // ── the picture file goes with the key (IDEAS P86) ───────────────────────

    /// <summary>The icon file is taken away together with the key, once for each switching off; switching on again
    /// (which writes the file anew) and off again takes it away again. A registry that refuses is reported and the
    /// picture is asked for again at the next "off".</summary>
    [Fact]
    public void SwitchingOff_TakesTheIconFileAway_OnceUntilTheSwitchIsOnAgain()
    {
        var registry = new FakeRegistry();
        int removed = 0;
        var registration = new NotificationRegistration(registry, () => Icon, removeIcon: () => removed++);
        Assert.True(registration.Follow(true));
        Assert.Equal(0, removed);                                    // on: the picture is made, not removed
        Assert.False(registration.Follow(false));
        Assert.Equal(1, removed);
        for (int i = 0; i < 4; i++) registration.Follow(false);
        Assert.Equal(1, removed);                                    // not at every settings change
        registration.Follow(true);
        registration.Follow(false);
        Assert.Equal(2, removed);

        // A start with the switch off: a picture an older version left is taken away too.
        int leftover = 0;
        new NotificationRegistration(new FakeRegistry(), () => Icon, removeIcon: () => leftover++).Follow(false);
        Assert.Equal(1, leftover);

        // The key cannot be removed: reported, the picture is asked for again at the next "off".
        var refusing = new FakeRegistry();
        var failed = new List<Exception>();
        int tries = 0;
        var stuck = new NotificationRegistration(refusing, () => Icon, failed.Add, () => tries++);
        stuck.Follow(true);
        refusing.Throws = true;
        Assert.False(stuck.Follow(false));
        Assert.Single(failed);
        Assert.Equal(0, tries);
        refusing.Throws = false;
        stuck.Follow(false);
        Assert.Equal(1, tries);
    }

    /// <summary>A picture removal that throws changes nothing about the answer and is reported by its type.</summary>
    [Fact]
    public void AnIconRemovalThatThrows_IsReported_AndTheSwitchStillFollows()
    {
        var registry = new FakeRegistry();
        var failed = new List<Exception>();
        var registration = new NotificationRegistration(registry, () => Icon, failed.Add, () => throw new IOException("Fixture path"));
        registration.Follow(true);
        Assert.False(registration.Follow(false));
        Assert.False(registration.Registered);
        Assert.Empty(registry.Keys);
        Assert.Single(failed);
        Assert.DoesNotContain("Fixture path", failed[0].Message);
    }
}
