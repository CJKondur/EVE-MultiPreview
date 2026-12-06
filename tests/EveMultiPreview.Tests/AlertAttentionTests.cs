using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS batch 5, the shared piece: which clients have an alert the player has not looked at yet. One rule,
/// the badge's: an alert is unseen until its client comes to the front, and an alert on the client in front is seen as
/// it arrives.</summary>
public class AlertAttentionTests
{
    private static readonly DateTime Noon = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Clock
    {
        public DateTime Now = Noon;
        public DateTime Read() => Now;
        public void Later(double seconds) => Now = Now.AddSeconds(seconds);
    }

    [Fact]
    public void AnAlertOnAClientThatIsNotInFront_IsUnseen_UntilThatClientComesToTheFront()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        Assert.False(a.Any);
        Assert.True(a.Raised("Fixture Alpha", "attack", "critical", clientInFront: false));
        Assert.True(a.Any);
        Assert.True(a.Has("Fixture Alpha"));
        Assert.False(a.Has("Fixture Bravo Two"));
        Assert.Equal(new UnseenAlert(Noon, "Fixture Alpha", "attack", "critical"), a.Unseen().Single());

        Assert.True(a.Seen("Fixture Alpha"));
        Assert.False(a.Has("Fixture Alpha"));
        Assert.False(a.Any);
        Assert.Empty(a.Unseen());
        Assert.False(a.Seen("Fixture Alpha"));          // nothing left to take off
    }

    /// <summary>The badge's rule (ThumbnailManager.IncrementAlertBadge): the player is looking at that client.</summary>
    [Fact]
    public void AnAlertOnTheClientInFront_IsSeenAsItArrives()
    {
        var a = new AlertAttention(() => Noon);
        Assert.False(a.Raised("Fixture Alpha", "attack", "critical", clientInFront: true));
        Assert.False(a.Any);
        Assert.Empty(a.Unseen());
    }

    /// <summary>Plan 38, mark-alerts-seen: every character's alerts come off, each through Seen so Looked (the Windows
    /// notifications, the badge) fires once per character; the answer is how many characters were taken off.</summary>
    [Fact]
    public void SeeAll_ClearsEveryCharacter_RaisesLookedForEach_AndReturnsCount()
    {
        var a = new AlertAttention(() => Noon);
        var looked = new List<string>();
        int changed = 0;
        a.Looked += looked.Add;
        a.Changed += () => changed++;

        Assert.Equal(0, a.SeeAll());                    // nothing held: nothing taken off, nothing raised
        Assert.Empty(looked);
        Assert.Equal(0, changed);

        a.Raised("Fixture Alpha", "attack", "critical", false);
        a.Raised("Fixture Alpha", "system_change", "info", false);
        a.Raised("Fixture Bravo Two", "attack", "warning", false);
        changed = 0;
        Assert.Equal(2, a.SeeAll());                    // two characters, three alerts
        Assert.Equal(new[] { "Fixture Alpha", "Fixture Bravo Two" }, looked.OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(2, changed);                       // Seen raises Changed per character
        Assert.False(a.Any);
        Assert.Empty(a.Unseen());
        Assert.Equal(0, a.SeeAll());                    // and a second press finds nothing
        Assert.Equal(2, looked.Count);
    }

    /// <summary>SeeAll is Seen per character, not one swipe: a follower of Looked for the first character still finds the
    /// second one's alerts held, and one for the last finds none.</summary>
    [Fact]
    public void SeeAll_TakesCharactersOffThroughSeenOneByOne()
    {
        var a = new AlertAttention(() => Noon);
        a.Raised("Fixture Alpha", "attack", "critical", false);
        a.Raised("Fixture Bravo Two", "attack", "warning", false);
        var anyLeft = new List<bool>();
        a.Looked += _ => anyLeft.Add(a.Any);
        a.SeeAll();
        Assert.Equal(new[] { true, false }, anyLeft);
    }

    [Fact]
    public void Unseen_ListsTheMostSevereFirst_AndTheNewestFirstWithinOneSeverity()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        a.Raised("Fixture Alpha", "system_change", "info", false);
        clock.Later(1);
        a.Raised("Fixture Bravo Two", "attack", "critical", false);
        clock.Later(1);
        a.Raised("Fixture Alpha", "mine_cargo_full", "warning", false);
        clock.Later(1);
        a.Raised("golden delta", "warp_scramble", "critical", false);
        clock.Later(1);
        a.Raised("Fixture Bravo Two", "fleet_invite", "warning", false);

        Assert.Equal(new[]
        {
            "golden delta warp_scramble", "Fixture Bravo Two attack",
            "Fixture Bravo Two fleet_invite", "Fixture Alpha mine_cargo_full",
            "Fixture Alpha system_change",
        }, a.Unseen().Select(u => $"{u.Character} {u.EventKey}"));
    }

    /// <summary>A burst lands within one tick of the clock. The order is still the newest first, and it is the same at
    /// every look: the walk of "Go to the last alert" and the repeats both read it.</summary>
    [Fact]
    public void AlertsOfOneMomentAndOneSeverity_AreListedNewestFirst()
    {
        var a = new AlertAttention(() => Noon);         // the clock stands still
        a.Raised("Fixture Alpha", "first", "critical", false);
        a.Raised("Fixture Bravo Two", "second", "critical", false);
        a.Raised("Fixture Alpha", "third", "critical", false);
        a.Raised("golden delta", "fourth", "warning", false);
        a.Raised("Fixture Alpha", "fifth", "critical", false);
        var expected = new[] { "fifth", "third", "second", "first", "fourth" };
        Assert.Equal(expected, a.Unseen().Select(u => u.EventKey));
        Assert.Equal(expected, a.Unseen().Select(u => u.EventKey));
    }

    [Theory]
    [InlineData("critical", 3)]
    [InlineData("CRITICAL", 3)]
    [InlineData("warning", 2)]
    [InlineData("info", 1)]
    [InlineData("no such severity", 0)]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    public void ASeverity_HasItsRank(string? severity, int rank) => Assert.Equal(rank, AlertAttention.Rank(severity));

    /// <summary>The window title's spelling of a name and the log's may differ in case (AlertDispatcher finds the
    /// character whatever its case too).</summary>
    [Fact]
    public void ACharacter_IsFoundWhateverItsCase()
    {
        var a = new AlertAttention(() => Noon);
        a.Raised("Fixture Alpha", "attack", "critical", false);
        Assert.True(a.Has("FIXTURE alpha"));
        Assert.True(a.Seen("fixture ALPHA"));
        Assert.False(a.Any);
    }

    [Fact]
    public void AClientThatWentAway_NeedsNobody()
    {
        var a = new AlertAttention(() => Noon);
        a.Raised("Fixture Alpha", "attack", "critical", false);
        a.Raised("Fixture Bravo Two", "attack", "critical", false);
        Assert.True(a.Gone("Fixture Alpha"));
        Assert.Equal(new[] { "Fixture Bravo Two" }, a.Unseen().Select(u => u.Character));
        Assert.False(a.Gone("Fixture Alpha"));
    }

    /// <summary>The bound. What it never trips for: a client with fewer unseen alerts than this. What it does when it
    /// trips: among alerts of one severity the oldest are let go, and the client still counts as one that needs the
    /// player, with its newest alerts. Nobody needs to be told: going to that client takes all of them off at once.</summary>
    [Fact]
    public void ACharacter_KeepsItsNewestAlerts_AndStillNeedsThePlayer()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        for (int i = 0; i < AlertAttention.MaxPerCharacter + 5; i++)
        {
            a.Raised("Fixture Alpha", "attack", "critical", false);
            clock.Later(1);
        }
        var unseen = a.Unseen();
        Assert.Equal(AlertAttention.MaxPerCharacter, unseen.Count);
        Assert.Equal(Noon.AddSeconds(AlertAttention.MaxPerCharacter + 4), unseen[0].TimeUtc);     // the newest is kept
        Assert.Equal(Noon.AddSeconds(5), unseen[^1].TimeUtc);                                    // the five oldest are gone
        Assert.True(a.Has("Fixture Alpha"));
    }

    /// <summary>Over the bound it is the least severe alert that goes, the oldest of those, never simply the oldest:
    /// a critical alert is not pushed out by the lesser ones that came after it. "Go to the last alert" ranks the
    /// client by it, and the repeats of a critical alert end when it is gone from here.</summary>
    [Fact]
    public void OverTheBound_TheLeastSevereAlertGoes_TheOldestOfThose()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        a.Raised("Fixture Alpha", "attack", "critical", false);             // at 0 s
        clock.Later(1);
        a.Raised("Fixture Alpha", "system_change", "info", false);          // at 1 s: the oldest of the least severe
        clock.Later(1);
        a.Raised("Fixture Alpha", "mine_cargo_full", "warning", false);     // at 2 s
        for (int i = 3; i <= AlertAttention.MaxPerCharacter; i++)
        {
            clock.Later(1);
            a.Raised("Fixture Alpha", "system_change", "info", false);      // at 3 s … 20 s: one more than fits
        }

        var unseen = a.Unseen();
        Assert.Equal(AlertAttention.MaxPerCharacter, unseen.Count);
        Assert.Equal(("attack", Noon), (unseen[0].EventKey, unseen[0].TimeUtc));                         // the critical one stays
        Assert.Equal(("mine_cargo_full", Noon.AddSeconds(2)), (unseen[1].EventKey, unseen[1].TimeUtc));   // and the warning
        Assert.DoesNotContain(unseen, u => u.TimeUtc == Noon.AddSeconds(1));                              // the oldest info went
        Assert.Equal(Noon.AddSeconds(3), unseen[^1].TimeUtc);
    }

    /// <summary>A storm on one client: the number kept never passes the bound, and what is kept is the most severe,
    /// the newest of those.</summary>
    [Fact]
    public void HoweverManyAlertsArrive_ACharacterKeepsNoMoreThanTheBound_AndTheMostSevereOfThem()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        string[] severities = { "info", "critical", "warning", "no such severity" };
        for (int i = 0; i < 10_000; i++)
        {
            a.Raised("Fixture Alpha", "attack", severities[i % severities.Length], false);
            clock.Later(1);
        }
        var unseen = a.Unseen();
        Assert.Equal(AlertAttention.MaxPerCharacter, unseen.Count);
        Assert.All(unseen, u => Assert.Equal("critical", u.Severity));
        Assert.Equal(Noon.AddSeconds(9_997), unseen[0].TimeUtc);            // the last critical one raised (9,997 = 4 × 2,499 + 1)
        Assert.True(a.Has("Fixture Alpha"));
    }

    /// <summary>With the clock standing still "the oldest" is the one that arrived first.</summary>
    [Fact]
    public void OverTheBound_WithOneTimeOnEveryAlert_TheFirstToArriveGoes()
    {
        var a = new AlertAttention(() => Noon);
        for (int i = 0; i <= AlertAttention.MaxPerCharacter; i++) a.Raised("Fixture Alpha", "event " + i, "warning", false);
        var kept = a.Unseen().Select(u => u.EventKey).ToList();
        Assert.Equal(AlertAttention.MaxPerCharacter, kept.Count);
        Assert.DoesNotContain("event 0", kept);
        Assert.Equal("event " + AlertAttention.MaxPerCharacter, kept[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void AnAlertWithoutACharacter_IsNotKept(string? character)
    {
        var a = new AlertAttention(() => Noon);
        Assert.False(a.Raised(character!, "attack", "critical", false));
        Assert.False(a.Has(character!));
        Assert.False(a.Seen(character!));
        Assert.False(a.Any);
    }

    /// <summary>What Unseen hands out is a copy: a later alert doesn't change a list somebody is walking.</summary>
    [Fact]
    public void Unseen_IsACopy()
    {
        var a = new AlertAttention(() => Noon);
        a.Raised("Fixture Alpha", "attack", "critical", false);
        var before = a.Unseen();
        a.Raised("Fixture Bravo Two", "attack", "critical", false);
        a.Seen("Fixture Alpha");
        Assert.Equal("Fixture Alpha", before.Single().Character);
    }

    /// <summary>The dispatcher hands an alert on as unseen only when it was shown, directly after the border and BEFORE
    /// the badge (P75: the badge asks the unseen list whether the alert is one the player has not looked at, so the
    /// list has to know it first), and before the toast and the sound (both wait for the window's thread). A muted
    /// character's alert and an alert for a character without a client are not handed on.</summary>
    [Fact]
    public void TheDispatcher_HandsOnAnAlertThatWasShown_BeforeTheBadge()
    {
        var calls = new List<string>();
        bool muted = false;
        var targets = new AlertTargets
        {
            ActiveCharacters = () => new[] { "Fixture Alpha" },
            IsMuted = _ => muted,
            Badge = (who, severity, type) => calls.Add($"badge {who} {severity} {type}"),
            Unseen = (who, type, severity) => calls.Add($"unseen {who} {type} {severity}"),
            Toast = (who, type, severity, _) => calls.Add("toast"),
            Sound = (who, type, severity) => calls.Add("sound"),
        };
        var hubOn = new AppSettings { AlertHubEnabled = true };

        Assert.Equal(AlertOutcome.Shown, AlertDispatcher.Dispatch(hubOn, targets, "Fixture Alpha", "attack", "critical"));
        Assert.Equal(new[] { "unseen Fixture Alpha attack critical", "badge Fixture Alpha critical attack", "toast", "sound" }, calls);

        calls.Clear();
        Assert.Equal(AlertOutcome.NoToast, AlertDispatcher.Dispatch(new AppSettings(), targets, "Fixture Alpha", "attack", "critical"));
        Assert.Contains("unseen Fixture Alpha attack critical", calls);     // no toast: still an alert the player was shown

        calls.Clear();
        muted = true;
        Assert.Equal(AlertOutcome.Muted, AlertDispatcher.Dispatch(hubOn, targets, "Fixture Alpha", "attack", "critical"));
        Assert.Equal(AlertOutcome.NoWindow, AlertDispatcher.Dispatch(hubOn, targets, "Fixture Bravo Two", "attack", "critical"));
        Assert.Empty(calls);
    }

    /// <summary>A manager with no client: the character has no window. There is nothing to go to, and nothing would
    /// ever take the entry off again (a client's alerts are cleared when it comes to the front or goes away), so
    /// nothing is kept. (No window is made or shown here.)</summary>
    [Fact]
    public void TheThumbnailManager_KeepsNothingForACharacterWithoutAClient() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        try
        {
            manager.NoteUnseenAlert("Fixture Alpha", "attack", "critical");
            Assert.False(manager.Attention.Any);
            Assert.Empty(manager.Attention.Unseen());
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>Plan 38, mark-alerts-seen: the unseen alerts come off AND every border flash ends, including one with no unseen
    /// alert behind it and one whose event lasts "until switched to" (duration 0), which only a switch would otherwise stop.</summary>
    [Fact]
    public void MarkAllAlertsSeen_ClearsTheUnseenAlerts_AndEveryBorderFlash() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        try
        {
            t.Service.Settings.AlertDurations["attack"] = 0;                       // until the player switches to that client
            manager.Attention.Raised("Fixture Alpha", "attack", "critical", false);
            manager.SetAlertFlash("Fixture Alpha", "critical", "attack");
            manager.SetAlertFlash("Fixture Bravo Two", "critical", "attack");        // flashing, nothing unseen behind it
            Assert.True(manager.TryGetFlash("Fixture Alpha", out _) && manager.TryGetFlash("Fixture Bravo Two", out _));

            Assert.Equal(1, manager.MarkAllAlertsSeen());                            // one character had unseen alerts
            Assert.False(manager.Attention.Any);
            Assert.False(manager.TryGetFlash("Fixture Alpha", out _));
            Assert.False(manager.TryGetFlash("Fixture Bravo Two", out _));
            Assert.Equal(0, manager.MarkAllAlertsSeen());                            // nothing left, and no failure
        }
        finally { t.Service.Dispose(); }
    });

    // ── the manager's half, without a window ─────────────────────────────────

    private static readonly IntPtr AlphaClient = new(0xA11), BravoClient = new(0xB22), Browser = new(0xBEEF);

    private static IntPtr ClientOf(string name) =>
        name == "Fixture Alpha" ? AlphaClient : name == "Fixture Bravo Two" ? BravoClient : IntPtr.Zero;

    /// <summary>"In front", for an unseen alert: the character's client is the window in front. No client is never
    /// in front, also when no window is in front at all (Windows names zero then, and zero is not a client).</summary>
    [Theory]
    [InlineData(0xA11, 0xA11, true)]      // the same window
    [InlineData(0xA11, 0xB22, false)]     // another client, or another program
    [InlineData(0xA11, 0, false)]         // no window in front
    [InlineData(0, 0xB22, false)]         // no client
    [InlineData(0, 0, false)]             // no client, and no window in front
    public void AClientIsInFront_WhenItIsTheWindowInFront(int client, int foreground, bool inFront) =>
        Assert.Equal(inFront, ThumbnailManager.InFront(new IntPtr(client), new IntPtr(foreground)));

    /// <summary>What ThumbnailManager.NoteUnseenAlert does with an alert the dispatcher hands it, by the window that
    /// is in front right then.</summary>
    [Fact]
    public void TheManager_KeepsAnAlertOfAClientThatIsNotInFront_AndNoneOfTheOneInFront_OrOfNoClient()
    {
        var a = new AlertAttention(() => Noon);
        ThumbnailManager.NoteUnseen(a, "Fixture Alpha", "attack", "critical", ClientOf, () => BravoClient);
        var unseen = a.Unseen().Single();
        Assert.Equal(("Fixture Alpha", "attack", "critical"), (unseen.Character, unseen.EventKey, unseen.Severity));

        ThumbnailManager.NoteUnseen(a, "Fixture Bravo Two", "warp_scramble", "critical", ClientOf, () => BravoClient);
        Assert.False(a.Has("Fixture Bravo Two"));               // in front: seen as it arrives
        ThumbnailManager.NoteUnseen(a, "Fixture Bravo Two", "warp_scramble", "critical", ClientOf, () => Browser);
        Assert.True(a.Has("Fixture Bravo Two"));                // the same client behind another program: unseen

        int asked = 0;
        IntPtr Counted(string name) { asked++; return ClientOf(name); }
        ThumbnailManager.NoteUnseen(a, "golden delta", "attack", "critical", Counted, () => IntPtr.Zero);
        ThumbnailManager.NoteUnseen(a, "golden delta", "attack", "critical", Counted, () => Browser);
        Assert.False(a.Has("golden delta"));                    // no client: nothing to go to, nothing kept
        Assert.Equal(2, asked);                                 // and no entry was ever made: one look each, not two
        Assert.Equal(2, a.Unseen().Count);
    }

    /// <summary>The alert comes from the log monitor's thread while the window's thread closes the client. If the
    /// "gone" of that client ran before the entry was made, nothing would take the entry off again: the manager
    /// asks for the client a second time, after the entry, and takes it off itself.</summary>
    [Fact]
    public void AnAlertForAClientThatClosesMeanwhile_IsNotKept()
    {
        var a = new AlertAttention(() => Noon);
        int asked = 0;
        ThumbnailManager.NoteUnseen(a, "Fixture Alpha", "attack", "critical",
            name => asked++ == 0 ? ClientOf(name) : IntPtr.Zero,        // there at the first look, closed at the second
            () => BravoClient);
        Assert.Equal(2, asked);
        Assert.False(a.Any);
        Assert.Empty(a.Unseen());
    }

    /// <summary>A client's title changed. Its character's unseen alerts go only when the character did: logged out,
    /// or another one logged in.</summary>
    [Theory]
    [InlineData("Fixture Alpha", "Fixture Bravo Two", true)]      // another character logged in
    [InlineData("Fixture Alpha", "", true)]                       // back at the character selection
    [InlineData("Fixture Alpha", null, true)]
    [InlineData("Fixture Alpha", "Fixture Alpha", false)]         // the title changed, the character did not
    [InlineData("Fixture Alpha", "FIXTURE alpha", false)]
    [InlineData("", "Fixture Alpha", false)]                      // it had no character: none to lose
    [InlineData(null, "Fixture Alpha", false)]
    public void ACharacterHasLeftItsClient_WhenTheTitleNamesAnotherOne_OrNone(string? before, string? now, bool left) =>
        Assert.Equal(left, ThumbnailManager.CharacterLeft(before, now));

    /// <summary>Where the manager says "seen" and "gone". "Seen" is said where the client REALLY is the window in front
    /// (P75, P78): in the focus sweep, which reads the real foreground, and in Go to the last alert through
    /// SeeClientInFront, which asks first. Never at the ask in ActivateEveWindow: a switch Windows refuses must leave
    /// the badge and the alert as they were. A client that closes, or whose character leaves, says "gone".</summary>
    [Fact]
    public void SeenIsSaid_WhereTheClientReallyIsInFront_AndGone_WhereAClientGoes()
    {
        var manager = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs")).Replace("\r\n", "\n");
        const string sweepLines = "                ClearAlertBadge(charName);\n                Attention.Seen(charName);";
        Assert.Contains(sweepLines, manager);
        // The sweep's loop is keyed on the window Windows names as the one in front.
        int sweep = manager.IndexOf(sweepLines, StringComparison.Ordinal);
        int keyed = manager.LastIndexOf("if (eveHwnd != fgHwnd) continue;", sweep, StringComparison.Ordinal);
        Assert.True(keyed > 0 && sweep - keyed < 300, "the sweep clears the badge and the alerts of the client that is the foreground window");
        Assert.Contains("var fgHwnd = Interop.User32.GetForegroundWindow();", manager);
        // The ask: ActivateEveWindow clears neither the badge nor the unseen alerts.
        int ask = manager.IndexOf("public void ActivateEveWindow(", StringComparison.Ordinal);
        var activation = manager[ask..manager.IndexOf("\n    }\n", ask, StringComparison.Ordinal)];
        Assert.DoesNotContain("ClearAlertBadge(", activation);
        Assert.DoesNotContain("Attention.Seen(", activation);
        Assert.DoesNotContain("SeeClientInFront(", activation);
        // So "Attention.Seen(" is said once in the manager (the sweep); the two places in Go to the last alert are
        // SeeClientInFront's, which asks whether the client really is in front.
        Assert.Equal(1, manager.Split("Attention.Seen(").Length - 1);
        Assert.Equal(1, manager.Split("attention.Seen(").Length - 1);
        Assert.Equal(2, manager.Split("SeeClientInFront(Attention, ").Length - 1);
        // An alert that expires takes its share of its character's badge with it, the whole badge with the last one.
        Assert.Contains("Attention.Expired += TrimAlertBadge;", manager);
        Assert.Equal(2, manager.Split("Attention.Gone(").Length - 1);     // (a third, for a client that closed meanwhile, is in NoteUnseen)
        Assert.Contains("Attention.Gone(thumbWindow.CharacterName);", manager);
        // The title change: only when the character left, and below the line that gives the thumbnail its new name,
        // so that the second look of NoteUnseen finds no client for the old one.
        int renamed = manager.IndexOf("thumbWindow.UpdateCharacterName(window.CharacterName);", StringComparison.Ordinal);
        int gone = manager.IndexOf("if (CharacterLeft(oldChar, window.CharacterName)) Attention.Gone(oldChar);", StringComparison.Ordinal);
        Assert.True(renamed > 0 && gone > renamed, "the title change says gone below the thumbnail's new name");
        // An alert is noted with the manager's own two lookups.
        Assert.Contains("NoteUnseen(Attention, characterName, alertType, severity, GetHwndForCharacter, Interop.User32.GetForegroundWindow);", manager);

        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs"));
        Assert.Equal(1, app.Split("Unseen = (charName, alertType, severity) => _thumbnailManager.NoteUnseenAlert(charName, alertType, severity),").Length - 1);
    }

    /// <summary>The focus sweep is the one look that is certain to come now and then (the escalation tick runs only
    /// with repeats on), so an idle list expires there: DropExpired is called in UpdateActiveBorders, once, below the
    /// line that reads the window in front and above the first badge clear. Mutant "the call deleted".</summary>
    [Fact]
    public void TheFocusSweep_LooksForExpiredAlerts_BeforeItClearsAnyBadge()
    {
        var manager = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs")).Replace("\r\n", "\n");
        int start = manager.IndexOf("    private void UpdateActiveBorders()\n", StringComparison.Ordinal);
        Assert.True(start > 0);
        var body = manager[start..manager.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
        int fg = body.IndexOf("var fgHwnd", StringComparison.Ordinal);
        int drop = body.IndexOf("Attention.DropExpired();", StringComparison.Ordinal);
        int clear = body.IndexOf("ClearAlertBadge(charName);", StringComparison.Ordinal);
        Assert.True(fg >= 0 && drop > fg && clear > drop, "DropExpired stands after the foreground read and before the badge clear");
        Assert.Equal(1, body.Split("Attention.DropExpired();").Length - 1);
    }

    /// <summary>The badge on a thumbnail counts the alerts since the character was looked at. Alerts are dispatched
    /// from two threads (the log reader, and the window's thread for "Left behind"), so the count goes up through
    /// the table's own update and no stored value is ever changed in place: an update that started from a value
    /// another one has replaced meanwhile is made again from the new one, and no count is lost. A value handed out
    /// before stays what it was.</summary>
    [Fact]
    public void TheBadgesCount_GoesUpByOneAnAlert_AndNoStoredValueIsChangedInPlace()
    {
        var badges = new System.Collections.Concurrent.ConcurrentDictionary<string, AlertBadgeInfo>(StringComparer.OrdinalIgnoreCase);
        var first = AlertBadgeInfo.CountOne(badges, "Fixture Alpha", "critical");
        Assert.Equal((1, "critical"), (first.Count, first.TopSeverity));
        Assert.Same(first, badges["Fixture Alpha"]);

        var second = AlertBadgeInfo.CountOne(badges, "fixture ALPHA", "info");          // one character, however the name is written
        Assert.Equal(2, second.Count);
        Assert.Same(second, badges["Fixture Alpha"]);
        Assert.NotSame(first, second);                        // a new value took its place …
        Assert.Equal(1, first.Count);                         // … and the one before it is as it was
        Assert.Equal("critical", second.TopSeverity);         // as it always was: the severity the count began with

        Assert.Equal(1, AlertBadgeInfo.CountOne(badges, "Fixture Bravo Two", "warning").Count);      // each character has a count of its own
        Assert.Equal(3, AlertBadgeInfo.CountOne(badges, "Fixture Alpha", "warning").Count);
        Assert.Equal(2, second.Count);

        // The stored value cannot be changed at all once it is made, and the manager counts through this function.
        foreach (var property in typeof(AlertBadgeInfo).GetProperties())
            Assert.True(property.SetMethod == null || property.SetMethod.ReturnParameter.GetRequiredCustomModifiers()
                .Contains(typeof(System.Runtime.CompilerServices.IsExternalInit)), property.Name + " can be set after the value is made");
        var manager = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs"));
        Assert.Equal(1, manager.Split("AlertBadgeInfo.CountAlert(Attention, _alertBadges, characterName, severity)").Length - 1);   // the manager counts through the one helper ...
        Assert.Equal(1, manager.Split("CountOne(badges, character, severity);").Length - 1);                                         // ... which counts through the table's update
        Assert.DoesNotContain("_alertBadges.AddOrUpdate(", manager);
        Assert.DoesNotContain("_alertBadges[", manager);
    }

    /// <summary>What is painted on a badge is what the table holds when the paint runs, on the window's thread: not
    /// what the alert that asked for the paint had counted. Two alerts from two threads count 1 and 2, and their
    /// paints can run in the other order; painted from what each had counted, the badge would end at 1. The count is
    /// asked of the table here; that the manager's posted action asks it there, and is handed no count, is read from
    /// the source (a posted action needs the app's window thread, which no test has).</summary>
    [Fact]
    public void WhatABadgeShows_IsReadFromTheTable_WhenItIsPainted()
    {
        var badges = new System.Collections.Concurrent.ConcurrentDictionary<string, AlertBadgeInfo>(StringComparer.OrdinalIgnoreCase);
        Assert.Equal(0, AlertBadgeInfo.CountOf(badges, "Fixture Alpha"));               // nothing since it was looked at
        var first = AlertBadgeInfo.CountOne(badges, "Fixture Alpha", "critical");
        var second = AlertBadgeInfo.CountOne(badges, "Fixture Alpha", "warning");
        Assert.Equal((1, 2), (first.Count, second.Count));                              // what each alert counted
        Assert.Equal(2, AlertBadgeInfo.CountOf(badges, "fixture ALPHA"));               // what either paint shows, whichever runs last
        Assert.Equal(0, AlertBadgeInfo.CountOf(badges, "Fixture Bravo Two"));
        Assert.True(badges.TryRemove("Fixture Alpha", out _));                          // the character is looked at
        Assert.Equal(0, AlertBadgeInfo.CountOf(badges, "Fixture Alpha"));
        AlertBadgeInfo.CountOne(badges, "Fixture Alpha", "info");                       // an alert right behind the look:
        Assert.Equal(1, AlertBadgeInfo.CountOf(badges, "Fixture Alpha"));               // the look's own paint shows it too

        var manager = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs"));
        int paint = manager.IndexOf("private void ApplyBadgeToThumbnail(string characterName)", StringComparison.Ordinal);
        Assert.True(paint > 0, "the paint is handed the character, and no count");
        int end = manager.IndexOf("\n    }", paint, StringComparison.Ordinal);
        int posted = manager.IndexOf("Dispatcher.BeginInvoke(", paint, StringComparison.Ordinal);
        int read = manager.IndexOf("AlertBadgeInfo.CountOf(_alertBadges, characterName)", paint, StringComparison.Ordinal);
        Assert.True(posted > paint && read > posted && read < end, "the count is read inside the posted action");
        Assert.Equal(1, manager.Split("AlertBadgeInfo.CountOf(").Length - 1);
        Assert.Equal(3, manager.Split(" ApplyBadgeToThumbnail(characterName);").Length - 1);      // counting up, clearing, and trimming (an alert expired)
        Assert.DoesNotContain("ApplyBadgeToThumbnail(characterName, ", manager);
    }

    // ── IDEAS P20: the wheel's badge asks for one character's summary ──

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Fixture Bravo Two")]
    public void For_IsNull_WhenTheCharacterHasNothingUnseen(string? character)
    {
        var a = new AlertAttention(() => Noon);
        a.Raised("Fixture Alpha", "attack", "critical", false);
        Assert.Null(a.For(character!));
    }

    /// <summary>The count is every unseen alert of the character; the severity is the top-ranked one, whatever order
    /// the alerts came in (a critical alert is not hidden by lesser ones after it, nor an info one shown over it).</summary>
    [Theory]
    [InlineData("critical", "info", "warning", "critical")]
    [InlineData("info", "warning", "critical", "critical")]
    [InlineData("info", "warning", "info", "warning")]
    [InlineData("info", "info", "info", "info")]
    public void For_CountsEveryUnseenAlert_AndNamesTheTopSeverity(string first, string second, string third, string top)
    {
        var a = new AlertAttention(() => Noon);
        a.Raised("Fixture Alpha", "e1", first, false);
        a.Raised("Fixture Alpha", "e2", second, false);
        a.Raised("Fixture Alpha", "e3", third, false);
        a.Raised("Fixture Bravo Two", "e1", "critical", false);        // another character's alert is not counted
        var summary = a.For("Fixture Alpha");
        Assert.NotNull(summary);
        Assert.Equal((3, top), (summary!.Value.Count, summary.Value.Severity));
    }

    /// <summary>Plan 38 addendum: Top is the alert For takes its severity from, so a key's event and its severity cannot disagree:
    /// the highest rank, and of equal rank the one that arrived last (even when the clock reads the same).</summary>
    [Theory]
    [InlineData("critical", "info", "warning")]
    [InlineData("info", "warning", "critical")]
    [InlineData("info", "warning", "info")]
    [InlineData("warning", "warning", "warning")]
    [InlineData("info", "info", "info")]
    public void Top_MatchesFor_ForSeverityAndPicksNewestOfEqualRank(string first, string second, string third)
    {
        var a = new AlertAttention(() => Noon);
        a.Raised("Fixture Alpha", "e1", first, false);
        a.Raised("Fixture Alpha", "e2", second, false);
        a.Raised("Fixture Alpha", "e3", third, false);
        a.Raised("Fixture Bravo Two", "other", "critical", false);        // another character's alert is never the top
        var top = a.Top("Fixture Alpha");
        Assert.NotNull(top);
        Assert.Equal(a.For("Fixture Alpha")!.Value.Severity, top!.Value.Severity);
        var severities = new[] { first, second, third };
        int best = severities.Max(s => AlertAttention.Rank(s));
        int newestOfBest = Array.FindLastIndex(severities, s => AlertAttention.Rank(s) == best);
        Assert.Equal("e" + (newestOfBest + 1), top.Value.EventKey);
        Assert.Equal("critical", a.Top("Fixture Bravo Two")!.Value.Severity);
        Assert.Equal("other", a.Top("fixture bravo TWO")!.Value.EventKey);  // the case of the name does not matter
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Fixture Nobody")]
    public void Top_IsNull_ForNoOneAndForACharacterWithNothingUnseen(string? character)
    {
        var a = new AlertAttention(() => Noon);
        Assert.Null(a.Top(character!));
        a.Raised("Fixture Alpha", "attack", "critical", false);
        Assert.Null(a.Top(character!));
        a.Seen("Fixture Alpha");
        Assert.Null(a.Top("Fixture Alpha"));
    }

    /// <summary>Plan 39 (Task 3): the rows behind the live-state <c>u=</c> lines. One row per character and raw event key, the
    /// severity the highest one that kind holds, so a later info does not turn an earlier critical of the same kind down.</summary>
    [Fact]
    public void Kinds_OneRowPerCharacterAndEvent_HighestSeverity()
    {
        var a = new AlertAttention(() => Noon);
        Assert.Empty(a.Kinds());
        a.Raised("Fixture Alpha", "attack", "warning", false);
        a.Raised("Fixture Alpha", "attack", "critical", false);
        a.Raised("Fixture Alpha", "attack", "info", false);               // newest, lowest: the kind stays critical
        a.Raised("Fixture Alpha", "mine_cargo_full", "info", false);
        a.Raised("Fixture Alpha", "custom:abc123", "warning", false);     // raw key: the collapse to "custom" is LiveState's
        a.Raised("Fixture Bravo", "attack", "warning", false);
        a.Raised("Fixture Bravo", "attack", "warning", true);             // client in front: seen at once, never a row
        var kinds = a.Kinds();
        Assert.Equal(4, kinds.Count);
        Assert.Equal("critical", kinds.Single(k => k.Character == "Fixture Alpha" && k.EventKey == "attack").Severity);
        Assert.Equal("info", kinds.Single(k => k.Character == "Fixture Alpha" && k.EventKey == "mine_cargo_full").Severity);
        Assert.Equal("warning", kinds.Single(k => k.Character == "Fixture Alpha" && k.EventKey == "custom:abc123").Severity);
        Assert.Equal("warning", kinds.Single(k => k.Character == "Fixture Bravo").Severity);
        // the same order at every look: by character, then the most severe kind first, then the key
        Assert.Equal(kinds, a.Kinds());
        Assert.Equal(new[] { "attack", "custom:abc123", "mine_cargo_full", "attack" }, kinds.Select(k => k.EventKey));
    }

    [Fact]
    public void Kinds_EmptyAfterSeen_AndAfterExpiry_AndLeavesOtherCharactersAlone()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        a.Raised("Fixture Alpha", "attack", "critical", false);
        a.Raised("Fixture Bravo", "attack", "warning", false);
        Assert.True(a.Seen("Fixture Alpha"));
        Assert.Equal(new[] { "Fixture Bravo" }, a.Kinds().Select(k => k.Character));
        clock.Now = Noon + AlertAttention.MaxAge;                       // an alert nobody looks at expires: Kinds drops it too
        Assert.Empty(a.Kinds());
        a.Raised("Fixture Alpha", "attack", "critical", false);
        a.SeeAll();
        Assert.Empty(a.Kinds());
    }

    [Fact]
    public void Top_ForgetsAnExpiredAlert_AsForDoes()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        a.Raised("Fixture Alpha", "attack", "critical", false);
        clock.Later(AlertAttention.MaxAge.TotalSeconds + 1);
        Assert.Null(a.For("Fixture Alpha"));
        Assert.Null(a.Top("Fixture Alpha"));
    }

    [Fact]
    public void For_FindsTheCharacterWhateverTheCase_AndForgetsItOnceSeen()
    {
        var a = new AlertAttention(() => Noon);
        a.Raised("Fixture Alpha", "attack", "warning", false);
        Assert.Equal(1, a.For("fixture ALPHA")!.Value.Count);
        a.Seen("Fixture Alpha");
        Assert.Null(a.For("Fixture Alpha"));
        Assert.Null(a.For("fixture ALPHA"));
    }

    /// <summary>A character keeps at most MaxPerCharacter alerts, so the badge never counts more than that, and the
    /// critical one that was kept shows through.</summary>
    [Fact]
    public void For_FollowsTheCap_AndKeepsTheMostSevere()
    {
        var a = new AlertAttention(() => Noon);
        a.Raised("Fixture Alpha", "first", "critical", false);
        for (int i = 0; i < AlertAttention.MaxPerCharacter + 5; i++) a.Raised("Fixture Alpha", "event " + i, "info", false);
        var summary = a.For("Fixture Alpha")!.Value;
        Assert.Equal((AlertAttention.MaxPerCharacter, "critical"), (summary.Count, summary.Severity));
    }

    // ── IDEAS P78 (2): an alert nobody looked at expires ──────────────────────

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    /// <summary>Every way of looking at the unseen list asks the clock first, so whichever the app uses first after
    /// the four hours drops the alert, and says so (Changed) exactly once.</summary>
    [Theory]
    [InlineData("Has")]
    [InlineData("Any")]
    [InlineData("For")]
    [InlineData("Unseen")]
    public void AnUnseenAlert_IsGone_FourHoursAfterItWasRaised_ForEveryWayOfLookingAtIt(string look)
    {
        Assert.Equal(TimeSpan.FromHours(4), AlertAttention.MaxAge);
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        a.Raised("Fixture Alpha", "attack", "critical", false);
        int changed = 0;
        a.Changed += () => changed++;

        bool Looks() => look switch
        {
            "Has" => a.Has("Fixture Alpha"),
            "Any" => a.Any,
            "For" => a.For("Fixture Alpha") != null,
            _ => a.Unseen().Count > 0,
        };

        clock.Now = Noon + AlertAttention.MaxAge - Second;
        Assert.True(Looks());                                   // a second short of the four hours: still unseen
        Assert.Equal(0, changed);                               // and a look that finds everything as it was says nothing

        clock.Now = Noon + AlertAttention.MaxAge;
        Assert.False(Looks());                                  // four hours: gone, for this way of looking …
        Assert.Equal(1, changed);                               // … and the tray was told, once
        Assert.False(a.Has("Fixture Alpha"));                   // … and for every other
        Assert.False(a.Any);
        Assert.Null(a.For("Fixture Alpha"));
        Assert.Empty(a.Unseen());
        Assert.Equal(1, changed);                               // none of those looks changed anything again
    }

    /// <summary>The alerts of a character are timed one by one: the old one goes, the newer one stays, and the
    /// character still needs the player. A character that lost one is named (its badge counts what is left), though it
    /// keeps the other.</summary>
    [Fact]
    public void OnlyTheAlertsThatAreOldEnoughExpire_AndTheCharacterKeepsTheRest()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        a.Raised("Fixture Alpha", "old", "warning", false);
        clock.Later(3600);
        a.Raised("Fixture Alpha", "new", "info", false);
        int changed = 0;
        var expired = new List<string>();
        a.Changed += () => changed++;
        a.Expired += who => expired.Add(who);

        clock.Now = Noon + AlertAttention.MaxAge;               // the first is four hours old, the second three
        Assert.Equal(new[] { "new" }, a.Unseen().Select(u => u.EventKey));
        Assert.Equal((1, "info"), a.For("Fixture Alpha")!.Value);
        Assert.True(a.Has("Fixture Alpha"));
        Assert.Equal(1, changed);                               // the set changed (the tray's top severity may have)
        Assert.Equal(new[] { "Fixture Alpha" }, expired);       // the character is named once, though it still has something unseen
    }

    /// <summary>Expired names each character that lost an alert, the last one or not, once, outside the lock of the
    /// list, and after the tray was told. A follower that throws costs the others nothing.</summary>
    [Fact]
    public void WhenAnAlertOfACharacterExpires_ThatCharacterIsNamed_OnceAndOutsideTheLock()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        a.Raised("Fixture Alpha", "attack", "critical", false);
        a.Raised("Fixture Bravo Two", "attack", "warning", false);
        clock.Later(60);
        a.Raised("Fixture Bravo Two", "again", "warning", false);
        var told = new List<string>();
        bool lockFreeInChanged = false, lockFreeInExpired = false;
        bool Elsewhere()       // another thread asks the list: it can only answer when the lock is free
        {
            var other = new System.Threading.Thread(() => a.Has("Fixture Alpha")) { IsBackground = true };
            other.Start();
            return other.Join(TimeSpan.FromSeconds(5));
        }
        a.Changed += () => { told.Add("changed"); lockFreeInChanged = Elsewhere(); };
        a.Expired += _ => throw new InvalidOperationException("a follower that fails");
        a.Expired += who => { told.Add("expired " + who); lockFreeInExpired = Elsewhere(); };

        clock.Now = Noon + AlertAttention.MaxAge;               // Alpha's only alert and Bravo's first are four hours old
        Assert.False(a.Has("Fixture Alpha"));
        Assert.Equal(new[] { "changed", "expired Fixture Alpha", "expired Fixture Bravo Two" }, told);   // Bravo lost one, and keeps one
        Assert.True(lockFreeInChanged, "Changed was raised under the lock of the list");
        Assert.True(lockFreeInExpired, "Expired was raised under the lock of the list");
        Assert.True(a.Has("Fixture Bravo Two"));                // its second alert is a minute younger
    }

    /// <summary>The next alert of a character whose old ones have all expired starts afresh: the old ones are gone
    /// before it is kept, the badge is told to forget them first, and only this one is unseen.</summary>
    [Fact]
    public void ANewAlert_FindsTheExpiredOnesGone_AndTheirBadgeToldFirst()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        a.Raised("Fixture Alpha", "old", "critical", false);
        var told = new List<string>();
        a.Expired += who => told.Add(who);
        int changed = 0;
        a.Changed += () => changed++;

        clock.Now = Noon + AlertAttention.MaxAge + Second;
        Assert.True(a.Raised("Fixture Alpha", "new", "info", false));
        Assert.Equal(new[] { "Fixture Alpha" }, told);
        Assert.Equal(1, changed);                               // one change for the call, not one for the expiry and one for the new alert
        Assert.Equal(new[] { "new" }, a.Unseen().Select(u => u.EventKey));
        Assert.Equal(clock.Now, a.Unseen().Single().TimeUtc);
    }

    /// <summary>A badge that follows Expired settles on what the character held BEFORE the new alert: the new one is
    /// counted by its own call, which comes after. So Expired is told while the new alert is not yet kept; told after,
    /// the badge would count it twice.</summary>
    [Fact]
    public void ANewAlert_IsNotYetKept_WhenTheExpiredOnesAreTold()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        a.Raised("Fixture Alpha", "old", "critical", false);
        a.Raised("Fixture Bravo Two", "old", "critical", false);
        clock.Later(60);
        a.Raised("Fixture Bravo Two", "newer", "critical", false);
        var heldWhenTold = new List<string>();
        a.Expired += who => heldWhenTold.Add(who + "=" + (a.For(who)?.Count ?? 0));

        clock.Now = Noon + AlertAttention.MaxAge + Second;
        Assert.True(a.Raised("Fixture Alpha", "new", "info", false));
        Assert.Equal(new[] { "Fixture Alpha=0", "Fixture Bravo Two=1" }, heldWhenTold);    // Alpha had nothing left, Bravo one
        Assert.Equal((1, "info"), a.For("Fixture Alpha")!.Value);                         // and then the new one is kept
    }

    [Fact]
    public void LooksThatFindNothingToExpire_SayNothing()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        int changed = 0, expired = 0;
        a.Changed += () => changed++;
        a.Expired += _ => expired++;
        Assert.False(a.Any);                                    // nothing held at all
        Assert.Empty(a.Unseen());
        a.Raised("Fixture Alpha", "attack", "critical", false);
        Assert.Equal(1, changed);                               // (the alert itself)
        for (int i = 0; i < 5; i++) { clock.Later(3600); Assert.Equal(i < 3, a.Has("Fixture Alpha")); }
        Assert.Equal(2, changed);                               // the alert, and its expiry at the fourth hour
        Assert.Equal(1, expired);
        Assert.False(a.Seen("Fixture Alpha"));                  // and an expired alert is not there to be seen
    }

    /// <summary>The alerts of a client that came to the front are seen, not expired: no follower is told twice.</summary>
    [Fact]
    public void AnAlertThatWasSeen_DoesNotExpireLater()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        a.Raised("Fixture Alpha", "attack", "critical", false);
        int changed = 0, expired = 0;
        a.Seen("Fixture Alpha");
        a.Changed += () => changed++;
        a.Expired += _ => expired++;
        clock.Now = Noon + AlertAttention.MaxAge + Second;
        Assert.False(a.Has("Fixture Alpha"));
        Assert.Equal((0, 0), (changed, expired));
    }

    /// <summary>The PC's clock is set back (a time sync, the end of daylight saving time, the player's own hand):
    /// an alert dated "ahead of now" is not kept for ever, and not dropped as if it were old either. It is as old
    /// as it was at the last look, and four hours from then it expires.</summary>
    [Fact]
    public void AClockSetBack_NeitherHidesAnAlertNorKeepsItForEver()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        a.Raised("Fixture Alpha", "attack", "critical", false);
        var back = Noon.AddHours(-10);

        clock.Now = back;
        Assert.True(a.Has("Fixture Alpha"));                    // not hidden by a negative age
        clock.Now = back + AlertAttention.MaxAge - Second;
        Assert.True(a.Has("Fixture Alpha"));
        clock.Now = back + AlertAttention.MaxAge;
        Assert.False(a.Has("Fixture Alpha"));                   // and four hours after the look it went, not at Noon + four hours
    }

    /// <summary>An alert that expired does not come back when the clock is set back to before it was raised.</summary>
    [Fact]
    public void AnExpiredAlert_IsNotBroughtBack_ByAClockSetBack()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        a.Raised("Fixture Alpha", "attack", "critical", false);
        clock.Now = Noon + AlertAttention.MaxAge;
        Assert.False(a.Has("Fixture Alpha"));
        clock.Now = Noon.AddHours(-3);
        Assert.False(a.Has("Fixture Alpha"));
        Assert.Empty(a.Unseen());
        clock.Now = Noon;
        Assert.False(a.Any);
    }

    /// <summary>A new alert after the clock was set back must not keep an older one alive: the old one is timed from
    /// where the clock stands when the new one is raised, so both go four hours later.</summary>
    [Fact]
    public void ANewAlertAfterAClockSetBack_DoesNotKeepTheOlderOneAlive()
    {
        var clock = new Clock();
        var a = new AlertAttention(clock.Read);
        a.Raised("Fixture Alpha", "old", "critical", false);
        var back = Noon.AddHours(-10);
        clock.Now = back;
        a.Raised("Fixture Bravo Two", "new", "critical", false);
        clock.Now = back + AlertAttention.MaxAge - Second;
        Assert.True(a.Has("Fixture Alpha"));
        Assert.True(a.Has("Fixture Bravo Two"));
        clock.Now = back + AlertAttention.MaxAge;
        Assert.False(a.Has("Fixture Alpha"));                   // not kept until Noon + four hours
        Assert.False(a.Has("Fixture Bravo Two"));
    }

    // ── IDEAS P75: the badge follows the unseen list, and clears with it ──────

    private static int BadgeCount(ThumbnailManager manager, string who)
    {
        var badges = (System.Collections.Concurrent.ConcurrentDictionary<string, AlertBadgeInfo>)typeof(ThumbnailManager)
            .GetField("_alertBadges", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(manager)!;
        return AlertBadgeInfo.CountOf(badges, who);
    }

    /// <summary>The badge asks the one list of unseen alerts, after the dispatcher told it: it counts an alert the
    /// player has not looked at, and none that was seen as it arrived (the unseen list took it as seen) or none that
    /// nobody told it (no client). It reads no foreground window of its own.</summary>
    [Fact]
    public void TheBadgeCounts_AnAlertTheUnseenListHolds_AndNoOther() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        try
        {
            manager.IncrementAlertBadge("Fixture Alpha", "critical", "attack");
            Assert.Equal(0, BadgeCount(manager, "Fixture Alpha"));               // nothing unseen for it: no badge

            manager.Attention.Raised("Fixture Alpha", "attack", "critical", clientInFront: false);
            manager.IncrementAlertBadge("Fixture Alpha", "critical", "attack");
            manager.Attention.Raised("Fixture Alpha", "system_change", "info", clientInFront: false);     // the badge counts what the list holds: one alert, one count
            manager.IncrementAlertBadge("Fixture Alpha", "info", "system_change");
            Assert.Equal(2, BadgeCount(manager, "Fixture Alpha"));

            manager.Attention.Raised("Fixture Bravo Two", "attack", "critical", clientInFront: true);   // seen as it arrived
            manager.IncrementAlertBadge("Fixture Bravo Two", "critical", "attack");
            Assert.Equal(0, BadgeCount(manager, "Fixture Bravo Two"));

            var source = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs")).Replace("\r\n", "\n");
            int start = source.IndexOf("public void IncrementAlertBadge(", StringComparison.Ordinal);
            var body = source[start..source.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
            Assert.DoesNotContain("GetForegroundWindow", body);
            Assert.Contains("AlertBadgeInfo.CountAlert(Attention, _alertBadges, characterName, severity) is not { } shown", body);
            int helper = source.IndexOf("public static int? CountAlert(", StringComparison.Ordinal);
            var counting = source[helper..source.IndexOf("\n    }\n", helper, StringComparison.Ordinal)];
            Assert.DoesNotContain("GetForegroundWindow", counting);
            int asked = counting.IndexOf("if (!attention.Has(character)) return null;", StringComparison.Ordinal);
            int counted = counting.IndexOf("CountOne(badges, character, severity);", StringComparison.Ordinal);
            Assert.True(asked >= 0 && counted >= 0, "both lines are there");
            Assert.True(asked < counted, "the list is asked before the count goes up");
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>An alert that expired takes the badge of its character with it: the manager is told through
    /// AlertAttention.Expired. (The manager's alert clock is handed in, as the other clocks of the manager are.)</summary>
    [Fact]
    public void WhenTheLastUnseenAlertOfACharacterExpires_ItsBadgeGoes() => Sta.Run(() =>
    {
        var clock = new Clock();
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service, clock.Read);
        try
        {
            manager.Attention.Raised("Fixture Alpha", "attack", "critical", false);
            manager.IncrementAlertBadge("Fixture Alpha", "critical", "attack");
            clock.Later(3600);
            manager.Attention.Raised("Fixture Bravo Two", "attack", "critical", false);
            manager.IncrementAlertBadge("Fixture Bravo Two", "critical", "attack");
            clock.Now = Noon + AlertAttention.MaxAge;                          // Alpha's alert is four hours old, Bravo's three
            Assert.Equal(1, BadgeCount(manager, "Fixture Alpha"));            // nobody has looked yet
            Assert.False(manager.Attention.Has("Fixture Alpha"));             // the look that drops it …
            Assert.Equal(0, BadgeCount(manager, "Fixture Alpha"));            // … clears the badge
            Assert.Equal(1, BadgeCount(manager, "Fixture Bravo Two"));
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>Some alerts of a character expire and it keeps others: its badge counts what is left, no more. A badge
    /// the character never had is not made (the badge may be off for the event), and the last alert takes the badge.</summary>
    [Fact]
    public void WhenSomeUnseenAlertsOfACharacterExpire_ItsBadgeCountsWhatIsLeft() => Sta.Run(() =>
    {
        var clock = new Clock();
        using var t = new TestSettings();
        t.Service.Settings.BadgeOnThumbnailAlertTypes["decloak"] = false;      // this event has no badge
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service, clock.Read);
        try
        {
            foreach (var step in new[] { 0, 3600, 3600 })
            {
                clock.Later(step);
                manager.Attention.Raised("Fixture Alpha", "attack", "critical", false);
                manager.IncrementAlertBadge("Fixture Alpha", "critical", "attack");
                manager.Attention.Raised("Fixture Bravo Two", "decloak", "info", false);
                manager.IncrementAlertBadge("Fixture Bravo Two", "info", "decloak");
            }
            Assert.Equal(3, BadgeCount(manager, "Fixture Alpha"));
            Assert.Equal(0, BadgeCount(manager, "Fixture Bravo Two"));          // unseen, but never badged

            clock.Now = Noon + AlertAttention.MaxAge;                           // the first of each is four hours old
            Assert.True(manager.Attention.Has("Fixture Alpha"));
            Assert.Equal(2, BadgeCount(manager, "Fixture Alpha"));              // the badge dropped by the one that went
            Assert.Equal(0, BadgeCount(manager, "Fixture Bravo Two"));          // and a badge that was never there stays away

            clock.Now = Noon + AlertAttention.MaxAge + TimeSpan.FromHours(1);
            Assert.True(manager.Attention.Has("Fixture Alpha"));
            Assert.Equal(1, BadgeCount(manager, "Fixture Alpha"));
            clock.Now = Noon + AlertAttention.MaxAge + TimeSpan.FromHours(2);
            Assert.False(manager.Attention.Has("Fixture Alpha"));
            Assert.Equal(0, BadgeCount(manager, "Fixture Alpha"));              // the last one takes the badge
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>An alert that arrives when the character's old ones expire is counted once: the old ones leave the badge
    /// first, then the new one is counted. (Told after the new alert was kept, the badge would hold it twice.)</summary>
    [Fact]
    public void AnAlertThatArrivesAsTheOldOnesExpire_IsCountedOnce_ByTheBadge() => Sta.Run(() =>
    {
        var clock = new Clock();
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service, clock.Read);
        try
        {
            manager.Attention.Raised("Fixture Alpha", "old", "critical", false);
            manager.IncrementAlertBadge("Fixture Alpha", "critical", "old");
            clock.Now = Noon + AlertAttention.MaxAge + Second;
            Assert.True(manager.Attention.Raised("Fixture Alpha", "new", "critical", false));
            manager.IncrementAlertBadge("Fixture Alpha", "critical", "new");
            Assert.Equal(1, BadgeCount(manager, "Fixture Alpha"));
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>The badge's setter: a count above the cap is replaced by a new value that keeps the severity; a count at or
    /// below it, and a character with no badge, are left alone. A value handed out before stays as it was.</summary>
    [Fact]
    public void TheBadgesCount_CanBeLowered_ButNeverRaised_AndNeverMade()
    {
        var badges = new System.Collections.Concurrent.ConcurrentDictionary<string, AlertBadgeInfo>(StringComparer.OrdinalIgnoreCase);
        AlertBadgeInfo.CountOne(badges, "Fixture Alpha", "critical");
        AlertBadgeInfo.CountOne(badges, "Fixture Alpha", "info");
        var three = AlertBadgeInfo.CountOne(badges, "Fixture Alpha", "info");
        Assert.Equal(3, three.Count);

        Assert.True(AlertBadgeInfo.CapAt(badges, "fixture ALPHA", 2));
        Assert.Equal((2, "critical"), (badges["Fixture Alpha"].Count, badges["Fixture Alpha"].TopSeverity));
        Assert.Equal(3, three.Count);                                          // the value handed out before is as it was
        Assert.False(AlertBadgeInfo.CapAt(badges, "Fixture Alpha", 2));         // already there
        Assert.False(AlertBadgeInfo.CapAt(badges, "Fixture Alpha", 9));         // never raised
        Assert.Equal(2, AlertBadgeInfo.CountOf(badges, "Fixture Alpha"));
        Assert.False(AlertBadgeInfo.CapAt(badges, "Fixture Nobody", 1));        // no badge: none is made
        Assert.False(badges.ContainsKey("Fixture Nobody"));
    }

    // ── Plan 24 final review: the badge never counts more than the list holds ──

    /// <summary>A character holds at most 20 unseen alerts. A lesser alert that arrives at 20 is let go at once; it is no
    /// alert for the badge either, which would otherwise stand at 21 over a list of 20 (F-2). Mutant "no cap after the count".</summary>
    [Fact]
    public void AnAlertTheFullListLetGoAtOnce_IsNoAlertForTheBadge() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        try
        {
            for (int i = 0; i < AlertAttention.MaxPerCharacter; i++)
            {
                manager.Attention.Raised("Fixture Alpha", "attack", "critical", false);
                manager.IncrementAlertBadge("Fixture Alpha", "critical", "attack");
            }
            Assert.Equal(AlertAttention.MaxPerCharacter, BadgeCount(manager, "Fixture Alpha"));
            manager.Attention.Raised("Fixture Alpha", "decloak", "info", false);                  // the list lets this one go
            manager.IncrementAlertBadge("Fixture Alpha", "info", "decloak");
            Assert.Equal(AlertAttention.MaxPerCharacter, manager.Attention.For("Fixture Alpha")!.Value.Count);
            Assert.Equal(AlertAttention.MaxPerCharacter, BadgeCount(manager, "Fixture Alpha"));   // not 21
        }
        finally { t.Service.Dispose(); }
    });

    /// <summary>The helper behind it, without a window: the count it leaves, and nothing for a character with nothing unseen.</summary>
    [Fact]
    public void CountingAnAlert_LeavesAtMostWhatTheListHolds_AndNothingWhereTheListHoldsNothing()
    {
        var badges = new System.Collections.Concurrent.ConcurrentDictionary<string, AlertBadgeInfo>(StringComparer.OrdinalIgnoreCase);
        var a = new AlertAttention(() => Noon);
        Assert.Null(AlertBadgeInfo.CountAlert(a, badges, "Fixture Alpha", "critical"));      // nothing unseen: not counted
        Assert.Empty(badges);

        for (int i = 1; i <= AlertAttention.MaxPerCharacter; i++)
        {
            a.Raised("Fixture Alpha", "attack", "critical", false);
            Assert.Equal(i, AlertBadgeInfo.CountAlert(a, badges, "Fixture Alpha", "critical"));
        }
        a.Raised("Fixture Alpha", "decloak", "info", false);                                  // let go at once
        Assert.Equal(AlertAttention.MaxPerCharacter, AlertBadgeInfo.CountAlert(a, badges, "Fixture Alpha", "info"));
        Assert.Equal(AlertAttention.MaxPerCharacter, AlertBadgeInfo.CountOf(badges, "Fixture Alpha"));
    }

    /// <summary>The race (F-3): the log reader asks the list (something unseen), the window's thread then looks at the
    /// client (the sweep clears the badge and takes the alerts off), and only then does the reader count. The count must
    /// not stay on a thumbnail whose list is empty. The look between the two is handed in. Mutant "no second look".</summary>
    [Fact]
    public void WhenTheClientIsLookedAtBetweenTheAskAndTheCount_NoBadgeIsLeft()
    {
        var badges = new System.Collections.Concurrent.ConcurrentDictionary<string, AlertBadgeInfo>(StringComparer.OrdinalIgnoreCase);
        var a = new AlertAttention(() => Noon);
        a.Raised("Fixture Alpha", "attack", "critical", false);

        var left = AlertBadgeInfo.CountAlert(a, badges, "Fixture Alpha", "critical", afterTheFirstLook: () =>
        {
            badges.TryRemove("Fixture Alpha", out _);       // the sweep's ClearAlertBadge ...
            a.Seen("Fixture Alpha");                        // ... and its Attention.Seen
        });
        Assert.Equal(0, left);
        Assert.Equal(0, AlertBadgeInfo.CountOf(badges, "Fixture Alpha"));
        Assert.False(a.Has("Fixture Alpha"));

        // Without that look in between the same alert is counted as ever.
        a.Raised("Fixture Alpha", "attack", "critical", false);
        Assert.Equal(1, AlertBadgeInfo.CountAlert(a, badges, "Fixture Alpha", "critical", afterTheFirstLook: () => { }));
    }

    /// <summary>A character that logged out, or whose client closed (Attention.Gone), takes its badge with it: whoever
    /// logs in on that window next starts from nothing, not from the old count (F-6). Mutant "no clear on Looked".</summary>
    [Fact]
    public void WhenACharacterGoes_ItsBadgeGoesWithIt_AndTheNextOneStartsFromNothing() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        try
        {
            for (int i = 0; i < 3; i++)
            {
                manager.Attention.Raised("Fixture Alpha", "attack", "critical", false);
                manager.IncrementAlertBadge("Fixture Alpha", "critical", "attack");
            }
            manager.Attention.Raised("Fixture Bravo Two", "attack", "critical", false);
            manager.IncrementAlertBadge("Fixture Bravo Two", "critical", "attack");
            Assert.Equal(3, BadgeCount(manager, "Fixture Alpha"));

            Assert.True(manager.Attention.Gone("Fixture Alpha"));
            Assert.Equal(0, BadgeCount(manager, "Fixture Alpha"));
            Assert.Equal(1, BadgeCount(manager, "Fixture Bravo Two"));                  // another character's badge stays

            manager.Attention.Raised("Fixture Alpha", "attack", "critical", false);    // logs back in, and is attacked
            manager.IncrementAlertBadge("Fixture Alpha", "critical", "attack");
            Assert.Equal(1, BadgeCount(manager, "Fixture Alpha"));                      // not 4

            var source = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs")).Replace("\r\n", "\n");
            Assert.Contains("Attention.Looked += ClearAlertBadge;", source);
            // The thumbnail of a window whose character left is blanked at the title change, below the line that says gone
            // (the repaint Gone posts finds no thumbnail by the old name).
            int gone = source.IndexOf("if (CharacterLeft(oldChar, window.CharacterName)) Attention.Gone(oldChar);", StringComparison.Ordinal);
            int blank = source.IndexOf("if (CharacterLeft(oldChar, window.CharacterName)) thumbWindow.SetAlertBadge(0, \"#FF0000\");", StringComparison.Ordinal);
            Assert.True(gone > 0 && blank > gone, "the title change blanks the badge of the window after the character is gone");
        }
        finally { t.Service.Dispose(); }
    });
}
