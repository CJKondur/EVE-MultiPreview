using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #40: the cycle keys can be held to the active client's solar system, to clients with an alert not
/// looked at yet, and away from muted clients. Off by default; and a filter never leaves a key with nowhere to go.</summary>
public class CycleFilterTests
{
    /// <summary>A client in a test: its name, its solar system (null: not known), whether it has an unseen alert and
    /// whether its alerts are muted.</summary>
    private sealed record Client(string Name, string? System = "Jita", bool Alerting = false, bool Muted = false);

    private static readonly CycleFilterOptions None = default;

    [Fact]
    public void SharedCharacterKey_CanReachExcludedAlts_WithoutChangingGroupCycling()
    {
        var members = new[] { "Main", "Alt" };
        var online = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "main" };
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "MAIN", "alt" };
        IEnumerable<string> Targets(bool shared) =>
            CycleFilter.ForKey(members.Where(online.Contains), excluded.Contains, shared);

        Assert.Equal(new[] { "Main" }, Targets(true));  // #131: one account, only one of its alts running
        Assert.Empty(Targets(false));
        online.Add("Alt");
        Assert.Equal(members, Targets(true));
        excluded.Remove("Alt");
        Assert.Equal(new[] { "Alt" }, Targets(false));
        Assert.Equal(members, Targets(true));
        online.Clear();
        Assert.Empty(Targets(true));
    }

    [Fact]
    public void BothApps_OnlySharedCharacterKeysBypassCycleExclusion()
    {
        var hotkeys = SourceText.Code("Services", "HotkeyService.cs");
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        var linux = SourceText.Code("Linux", "Program.cs");
        Assert.Contains("capturedMembers, forward: true, sharedCharacterKey: true)", hotkeys);
        Assert.Contains("Cycle(members, true, sharedCharacterKey: true)", linux);
        Assert.Equal(1, hotkeys.Split("sharedCharacterKey: true").Length - 1);
        Assert.Equal(1, linux.Split("sharedCharacterKey: true").Length - 1);
        Assert.Contains("bool sharedCharacterKey = false", manager);
        Assert.Contains("bool sharedCharacterKey = false", linux);
        Assert.Contains("_excludedFromCycle.ContainsKey, sharedCharacterKey,", manager);
        Assert.Contains("_excludedFromCycle.Contains(t.Client.Character), sharedCharacterKey, t => t.Client.Window == _lastActive)", linux);
        Assert.Contains("h => _excludedFromCycle.ContainsKey(NameOf(h)), sharedCharacterKey: false, h => h == fgHwnd)", manager);
    }

    /// <summary>#136: from an excluded client in front, the keys go on from its place in the order instead of jumping
    /// to the first client; alone, it leaves the key nowhere to go.</summary>
    [Theory]
    [InlineData("C2", true, "C3")]
    [InlineData("C2", false, "C1")]
    [InlineData("C5", true, "C6")]
    [InlineData("C8", true, "C1")]
    [InlineData("C1", false, "C8")]
    public void ExcludedClientInFront_CyclesOnFromItsPlace(string active, bool forward, string expected)
    {
        var order = Enumerable.Range(1, 8).Select(i => $"C{i}").ToList();
        var excluded = new HashSet<string> { active, "C4" };
        var list = CycleFilter.ForKey(order, excluded.Contains, false, n => n == active);
        Assert.DoesNotContain("C4", list);
        Assert.Equal(expected, list[CycleStep.Next(list.IndexOf(active), list.Count, forward)]);

        Assert.Empty(CycleFilter.ForKey(new[] { active }, excluded.Contains, false, n => n == active));
        Assert.Equal(new[] { active }, CycleFilter.ForKey(new[] { active }, excluded.Contains, true, n => n == active));
        Assert.Equal(new[] { "C3" }, CycleFilter.ForKey(new[] { "C3" }, excluded.Contains, false, n => n == "C3"));
    }

    /// <summary>The filter as ThumbnailManager.FilterCycle applies it. Returns the names left and the result.</summary>
    private static (string[] Names, CycleFilter.Result Result) Run(CycleFilterOptions options, Client active, params Client[] others)
    {
        var list = new List<Client> { active };
        list.AddRange(others);
        var result = CycleFilter.Apply(list, options, c => ReferenceEquals(c, active),
            c => CycleFilter.Passes(options, active.System, c.System, c.Alerting, c.Muted));
        return (list.Select(c => c.Name).ToArray(), result);
    }

    [Fact]
    public void WithNoFilterOn_NothingIsAsked_AndTheListIsUntouched()
    {
        Assert.False(None.Any);
        Assert.False(CycleFilterOptions.From(new AppSettings()).Any);       // a new install, and every older file
        var list = new List<string> { "a", "b" };
        int asked = 0;
        var result = CycleFilter.Apply(list, None, _ => { asked++; return false; }, _ => { asked++; return false; });
        Assert.Equal(CycleFilter.Result.Off, result);
        Assert.Equal(0, asked);
        Assert.Equal(new[] { "a", "b" }, list);
    }

    [Fact]
    public void SameSystem_KeepsTheClientsInTheActiveClientsSystem_InTheirOrder()
    {
        var (names, result) = Run(new CycleFilterOptions(SameSystem: true, false, false),
            new Client("Main", "Perimeter"),
            new Client("Scout", "Jita"), new Client("Logi", "Perimeter"), new Client("Hauler", "Jita"), new Client("Booster", "PERIMETER"));
        Assert.Equal(CycleFilter.Result.Narrowed, result);
        Assert.Equal(new[] { "Main", "Logi", "Booster" }, names);
    }

    /// <summary>A missing log must never hide a client: a system that isn't known is never "another system".</summary>
    [Theory]
    [InlineData("Jita", "Jita", true)]
    [InlineData("Jita", "jita", true)]
    [InlineData("Jita", "Perimeter", false)]
    [InlineData("Jita", null, true)]
    [InlineData("Jita", "", true)]
    [InlineData(null, "Perimeter", true)]
    [InlineData("", "Perimeter", true)]
    public void SameSystem_NeverHidesAClientWhoseSystemIsNotKnown(string? activeSystem, string? system, bool passes) =>
        Assert.Equal(passes, CycleFilter.Passes(new CycleFilterOptions(true, false, false), activeSystem, system, alerting: false, muted: false));

    [Fact]
    public void OnlyAlerting_GoesToTheClientsWithAnAlertNotLookedAt()
    {
        // The active client has none: the player is looking at it. It keeps its place in the list all the same, so
        // that "next" and "previous" count from where the player is.
        var (names, result) = Run(new CycleFilterOptions(false, OnlyAlerting: true, false),
            new Client("Main"), new Client("Scout", Alerting: true), new Client("Logi"), new Client("Hauler", Alerting: true));
        Assert.Equal(CycleFilter.Result.Narrowed, result);
        Assert.Equal(new[] { "Main", "Scout", "Hauler" }, names);
    }

    [Fact]
    public void SkipMuted_PassesOverMutedClients()
    {
        var (names, result) = Run(new CycleFilterOptions(false, false, SkipMuted: true),
            new Client("Main"), new Client("Scout", Muted: true), new Client("Logi"));
        Assert.Equal(CycleFilter.Result.Narrowed, result);
        Assert.Equal(new[] { "Main", "Logi" }, names);
    }

    [Fact]
    public void WithMoreThanOneFilterOn_AClientMustPassAllOfThem()
    {
        var all = new CycleFilterOptions(true, true, true);
        Assert.True(all.Any);
        var (names, _) = Run(all, new Client("Main", "Jita"),
            new Client("Here and alerting", "Jita", Alerting: true),
            new Client("Elsewhere and alerting", "Amarr", Alerting: true),
            new Client("Here, alerting, muted", "Jita", Alerting: true, Muted: true),
            new Client("Here and quiet", "Jita"));
        Assert.Equal(new[] { "Main", "Here and alerting" }, names);      // and the active client, which stays where it is
    }

    /// <summary>Review Focus 2: a cycle key is never dead. For every combination of the three switches and every
    /// arrangement of three other clients, either some client other than the active one is left in the list, or the
    /// list is whole and the result says so.</summary>
    [Fact]
    public void WhateverIsSwitchedOn_TheKeyAlwaysHasSomewhereToGo()
    {
        var flags = new[] { false, true };
        var kinds = new (string? System, bool Alerting, bool Muted)[]
        {
            ("Jita", false, false), ("Jita", true, false), ("Jita", false, true), ("Amarr", true, false), ("Amarr", false, true), (null, false, false),
        };
        int checkedCases = 0, fellBack = 0;
        foreach (var same in flags) foreach (var alerting in flags) foreach (var skipMuted in flags)
        foreach (var a in kinds) foreach (var b in kinds) foreach (var c in kinds)
        {
            var options = new CycleFilterOptions(same, alerting, skipMuted);
            var active = new Client("Main", "Jita");
            var (names, result) = Run(options, active, new Client("A", a.System, a.Alerting, a.Muted),
                new Client("B", b.System, b.Alerting, b.Muted), new Client("C", c.System, c.Alerting, c.Muted));
            checkedCases++;
            if (result == CycleFilter.Result.Narrowed)
                Assert.Contains(names, n => n != "Main");
            else
            {
                Assert.Equal(new[] { "Main", "A", "B", "C" }, names);
                if (result == CycleFilter.Result.FellBack) fellBack++;
            }
        }
        Assert.Equal(8 * 6 * 6 * 6, checkedCases);
        Assert.True(fellBack > 0, "some arrangement must have fallen back, or this test proves nothing");
    }

    /// <summary>The active client alone in its system, or the only one that passes: that is "no other client".</summary>
    [Fact]
    public void WhenOnlyTheActiveClientPasses_TheListIsLeftWhole()
    {
        var (names, result) = Run(new CycleFilterOptions(true, false, false),
            new Client("Main", "Perimeter"), new Client("Scout", "Jita"), new Client("Logi", "Jita"));
        Assert.Equal(CycleFilter.Result.FellBack, result);
        Assert.Equal(new[] { "Main", "Scout", "Logi" }, names);

        var (quiet, none) = Run(new CycleFilterOptions(false, true, false), new Client("Main"), new Client("Scout"));
        Assert.Equal(CycleFilter.Result.FellBack, none);
        Assert.Equal(new[] { "Main", "Scout" }, quiet);
    }

    /// <summary>The note is said at the first press that falls back, and not again until a press found a match (or
    /// the filters were off) in between.</summary>
    [Fact]
    public void TheNote_IsSaidOnce_UntilAPressFindsAMatchAgain()
    {
        bool said = false;
        Assert.True(CycleFilter.SayFellBack(CycleFilter.Result.FellBack, ref said));
        Assert.False(CycleFilter.SayFellBack(CycleFilter.Result.FellBack, ref said));
        Assert.False(CycleFilter.SayFellBack(CycleFilter.Result.FellBack, ref said));
        Assert.False(CycleFilter.SayFellBack(CycleFilter.Result.Narrowed, ref said));
        Assert.True(CycleFilter.SayFellBack(CycleFilter.Result.FellBack, ref said));
        Assert.False(CycleFilter.SayFellBack(CycleFilter.Result.Off, ref said));
        Assert.True(CycleFilter.SayFellBack(CycleFilter.Result.FellBack, ref said));
    }

    // ── a key pressed again and again ────────────────────────────────────────

    /// <summary>The cycle keys without a window: the clients in the keys' order, the one in front, and around the
    /// filter step the same arithmetic ThumbnailManager.CycleAll and CycleGroup do. What a client is judged by is
    /// handed to CycleFilter.Press as the manager hands it: by name. Going to a client looks at its alerts. The
    /// switches can be changed between two presses, as in the settings window; with all of them off the filter step
    /// is not run at all, as in the manager (ThumbnailManager.CycleFiltersOn).</summary>
    private sealed class Pack
    {
        private readonly List<string> _order;
        private readonly CycleFilter.Walk<string> _walk = new(StringComparer.OrdinalIgnoreCase);
        private CycleFilterOptions _pressedUnder;
        public CycleFilterOptions Options;
        public readonly HashSet<string> Alerting = new(), Muted = new();
        public readonly Dictionary<string, string> Systems = new();
        public string? Active;
        public int Notes;

        public Pack(CycleFilterOptions options, string? active, params string[] order)
        {
            Options = options;
            Active = active;
            _order = order.ToList();
        }

        public string Press(bool forward = true)
        {
            var list = new List<string>(_order);
            if (CycleFilter.Changed(ref _pressedUnder, Options)) _walk.Forget();
            if (Options.Any && CycleFilter.Press(list, Options, isActive: name => name == Active, activeName: Active, nameOf: name => name,
                    systemOf: name => Systems.TryGetValue(name, out var system) ? system : null,
                    alerting: Alerting.Contains, muted: Muted.Contains, walk: _walk))
                Notes++;
            int at = Active == null ? -1 : list.IndexOf(Active);
            Active = list[forward ? (at + 1) % list.Count : (at - 1 + list.Count) % list.Count];
            Alerting.Remove(Active);
            return Active;
        }

        public string Run(int presses, bool forward = true) =>
            string.Join(",", Enumerable.Range(0, presses).Select(_ => Press(forward)));
    }

    private static readonly CycleFilterOptions SkipMuted = new(false, false, SkipMuted: true),
        OnlyAlerting = new(false, OnlyAlerting: true, false), SameSystem = new(SameSystem: true, false, false);

    private static Pack OneUnmuted(string active = "X")
    {
        var pack = new Pack(SkipMuted, active, "X", "B", "C", "D");
        pack.Muted.UnionWith(new[] { "B", "C", "D" });
        return pack;
    }

    /// <summary>Review Focus 2, the case that stranded two clients: exactly ONE client passes. A press on it falls
    /// back to all clients; from the next client it would be "another client that passes", and the key would go
    /// straight back, for ever (B, X, B, X …, the note at every second press). The key walks through all clients in
    /// their order instead, and says so once.</summary>
    [Fact]
    public void WithOneClientThatPasses_TheKeyWalksThroughAllClientsInTheirOrder_AndSaysSoOnce()
    {
        var forward = OneUnmuted();
        Assert.Equal("B,C,D,X,B,C,D,X", forward.Run(8));
        Assert.Equal(1, forward.Notes);

        var backward = OneUnmuted();
        Assert.Equal("D,C,B,X,D,C,B,X", backward.Run(8, forward: false));
        Assert.Equal(1, backward.Notes);

        // The two keys are mirror images in the middle of such a walk too, and from a client that does not pass.
        var both = OneUnmuted();
        Assert.Equal("B,C", both.Run(2));
        Assert.Equal("B,X,D", both.Run(3, forward: false));
        Assert.Equal("X,B", both.Run(2));
        Assert.Equal(1, both.Notes);
        var fromTheMiddle = OneUnmuted(active: "C");
        Assert.Equal("X,B,C,D,X", fromTheMiddle.Run(5));        // first to the one that passes, then through all
        Assert.Equal(1, fromTheMiddle.Notes);
    }

    /// <summary>The walk through all clients ends at the press that finds another client that passes: the list is
    /// narrow again from there, and the note may be said again when it next has to be.</summary>
    [Fact]
    public void AWalkThroughAllClients_EndsWhenAnotherClientPasses()
    {
        var pack = OneUnmuted();
        Assert.Equal("B,C", pack.Run(2));
        pack.Muted.Remove("D");                                  // the player gave D its alerts back
        Assert.Equal("D,X,D,X", pack.Run(4));                    // X and D pass; from C the next of them is D
        Assert.Equal(1, pack.Notes);
        pack.Muted.Add("D");
        Assert.Equal("B,C,D,X", pack.Run(4));                    // one client passes again: through all, and it says so again
        Assert.Equal(2, pack.Notes);
    }

    /// <summary>"Only clients with an alert": the client a walk through all clients started from is gone to as soon
    /// as an alert is raised on it. (An alert of the active client's own is not what the key looks for: the player
    /// is counted as being there. So the active client never is "the one client that passes" under this switch,
    /// and nothing of it is remembered.)</summary>
    [Fact]
    public void AnAlertOnTheClientAWalkStartedFrom_IsStillGoneTo()
    {
        var pack = new Pack(OnlyAlerting, "X", "X", "B", "C", "D");
        Assert.Equal("B,C", pack.Run(2));                        // nobody has an alert: through all
        Assert.Equal(1, pack.Notes);
        pack.Alerting.Add("X");
        Assert.Equal("X", pack.Press());                         // from C: the one client with an alert
        Assert.Equal("B", pack.Press());                         // looked at: nobody has one again
        Assert.Equal(2, pack.Notes);
    }

    /// <summary>"Only clients with an alert", and the client MultiPreview counts as active has an alert of its own
    /// that was not looked at (it is not really in front: the tray menu is open, a window is being dragged, or
    /// Windows refused the switch). That alert must not make it "the one client that passes": the key would start
    /// a walk through all clients from it and visit the clients without an alert first.</summary>
    [Fact]
    public void TheActiveClientsOwnAlert_DoesNotMakeItTheOneClientThatPasses()
    {
        // X has an alert throughout (raised again whenever it was looked at), B is counted active with one of its own.
        var pack = new Pack(OnlyAlerting, "B", "X", "B", "C", "D");
        pack.Alerting.Add("B");
        string Press()
        {
            pack.Alerting.Add("X");
            var went = pack.Press();
            pack.Alerting.Add("X");                              // still not looked at: X is only counted as active
            return went;
        }
        Assert.Equal("X", Press());                              // the key goes to X first
        Assert.Equal("B", Press());                              // B's own alert was never looked at: it is gone to
        Assert.Equal("X", Press());
        Assert.Equal("B", Press());                              // nobody but X, where the player is counted to be, has one: through all …
        Assert.Equal("X", Press());                              // … and from B straight to X again: never to C or D, which have none
        Assert.Equal(1, pack.Notes);

        // The active client alone has an alert: through all clients, and the first press from another client goes back to it.
        var alone = new Pack(OnlyAlerting, "B", "X", "B", "C", "D");
        alone.Alerting.Add("B");
        Assert.Equal("C", alone.Press());
        Assert.Equal(1, alone.Notes);
        Assert.Equal("B", alone.Press());                        // not on to D and X first
    }

    /// <summary>What is remembered of a walk belongs to the switches it started under. The player turns another
    /// switch on in the middle of it: a client with an alert is gone to, also the one the walk started from.</summary>
    [Fact]
    public void WhatAWalkRemembers_IsDroppedWhenTheSwitchesChange()
    {
        var walk = new CycleFilter.Walk<string>(StringComparer.OrdinalIgnoreCase);
        var muted = new HashSet<string> { "B", "C" };
        var alerting = new HashSet<string>();
        string Press(CycleFilterOptions options, string active)
        {
            var list = new List<string> { "X", "B", "C" };
            CycleFilter.Press(list, options, name => name == active, active, name => name, _ => null, alerting.Contains, muted.Contains, walk);
            return string.Join(",", list);
        }
        Assert.Equal("X,B,C", Press(SkipMuted, "X"));            // only X passes: all, and the walk starts from X
        Assert.Equal("X,B,C", Press(SkipMuted, "B"));            // in the middle of it
        alerting.Add("X");
        Assert.Equal("X,B", Press(OnlyAlerting, "B"));           // other switches: X has an alert, and it is gone to
    }

    /// <summary>When the switches change, what the keys remember starts afresh. With every filter off the filter
    /// step is not run at all, so nothing in it could notice: after off and on the note was never said again, and a
    /// walk through all clients was taken up where it had been. Now the note is said again the next time a key has
    /// to go through all clients, and the walk is a new one.</summary>
    [Fact]
    public void AfterTheFiltersWereOffAndOnAgain_TheNoteIsSaidAgain_AndTheWalkIsANewOne()
    {
        var pack = OneUnmuted();
        Assert.Equal("B,C", pack.Run(2));                        // only X passes: through all, said once
        Assert.Equal(1, pack.Notes);
        pack.Options = None;                                     // every filter off: plain cycling, nothing to say
        Assert.Equal("D,X", pack.Run(2));
        Assert.Equal(1, pack.Notes);
        pack.Options = SkipMuted;                                // on again
        Assert.Equal("B", pack.Press());
        Assert.Equal(2, pack.Notes);                             // the player is told again why the key goes where it goes

        // Off in the middle of a walk through all clients, and on again: the walk that began at X is forgotten, so
        // from C the key goes to X, the one client that passes, and only from there through all, with its note.
        var walking = OneUnmuted();
        Assert.Equal("B", walking.Press());
        walking.Options = None;
        Assert.Equal("C", walking.Press());
        walking.Options = SkipMuted;
        Assert.Equal("X,B", walking.Run(2));
        Assert.Equal(2, walking.Notes);
    }

    /// <summary>The same when one switch is exchanged for another: the note that was said belonged to the old
    /// switches. Under the new ones the key says again that it is going through all clients.</summary>
    [Fact]
    public void WhenOneSwitchIsExchangedForAnother_TheNoteIsSaidAgain()
    {
        var pack = OneUnmuted();
        Assert.Equal("B", pack.Press());
        Assert.Equal(1, pack.Notes);
        pack.Options = OnlyAlerting;                             // nobody has an alert: through all clients again
        Assert.Equal("C", pack.Press());
        Assert.Equal(2, pack.Notes);
        Assert.Equal("D", pack.Press());                         // the same switches: said once
        Assert.Equal(2, pack.Notes);
    }

    /// <summary>The one question the manager asks at every press of a cycle key: are the switches as the last press
    /// found them? All off is a state like any other, and at the start they count as off.</summary>
    [Fact]
    public void TheSwitchesHaveChanged_WhenTheyAreNotAsTheLastPressFoundThem()
    {
        CycleFilterOptions last = default;
        Assert.False(CycleFilter.Changed(ref last, None));                           // off at the start, and off: nothing to forget
        Assert.True(CycleFilter.Changed(ref last, SkipMuted));
        Assert.Equal(SkipMuted, last);
        Assert.False(CycleFilter.Changed(ref last, SkipMuted));
        Assert.True(CycleFilter.Changed(ref last, new CycleFilterOptions(false, true, true)));     // one switch more
        Assert.True(CycleFilter.Changed(ref last, None));                            // all off is a change too
        Assert.Equal(None, last);
        Assert.False(CycleFilter.Changed(ref last, None));
    }

    /// <summary>What a walk forgets: where it started, and that the note was said. A walk that remembers nothing
    /// forgets nothing, and nothing throws.</summary>
    [Fact]
    public void AWalkThatIsForgotten_RemembersNeitherItsStartNorTheNote()
    {
        var walk = new CycleFilter.Walk<string>(StringComparer.OrdinalIgnoreCase);
        walk.Forget();
        var muted = new HashSet<string> { "B", "C" };
        (string Left, bool Said) Press(string active)
        {
            var list = new List<string> { "X", "B", "C" };
            bool said = CycleFilter.Press(list, SkipMuted, name => name == active, active, name => name, _ => null, _ => false, muted.Contains, walk);
            return (string.Join(",", list), said);
        }
        Assert.Equal(("X,B,C", true), Press("X"));               // only X passes: all, said, and the walk starts from X
        Assert.Equal(("X,B,C", false), Press("X"));              // said once
        walk.Forget();
        Assert.Equal(("X,B,C", true), Press("X"));               // forgotten: said again
        Assert.Equal(("X,B,C", false), Press("B"));              // in the middle of the walk that began at X
        walk.Forget();
        Assert.Equal(("X,B", false), Press("B"));                // no walk any more: X is the client that passes, and it is gone to
    }

    /// <summary>"Cycle only within this solar system" is as it was: the system is the active client's, so from the
    /// next client the list is that client's system.</summary>
    [Fact]
    public void SameSystem_FollowsTheClientInFront()
    {
        var pack = new Pack(SameSystem, "X", "X", "B", "C", "D");
        pack.Systems["X"] = "Perimeter";
        foreach (var name in new[] { "B", "C", "D" }) pack.Systems[name] = "Jita";
        Assert.Equal("B,C,D,B,C", pack.Run(5));                  // X is alone in its system: all; then B's system
        Assert.Equal(1, pack.Notes);
    }

    /// <summary>The active client keeps its place in the list whether it passes or not, so "next" is the next client
    /// that passes behind it and "previous" the one before it: mirror images. (Without its place, "next" was the
    /// first client of the order that passes, and "previous" the last but one.)</summary>
    [Fact]
    public void FromAClientThatDoesNotPass_NextAndPrevious_AreCountedFromWhereThePlayerIs()
    {
        Pack Muted()
        {
            var pack = new Pack(SkipMuted, "C", "A", "B", "C", "D", "E");
            pack.Muted.Add("C");
            return pack;
        }
        Assert.Equal("D", Muted().Press());
        Assert.Equal("B", Muted().Press(forward: false));

        Pack Alerts()
        {
            var pack = new Pack(OnlyAlerting, "C", "A", "B", "C", "D", "E");
            pack.Alerting.UnionWith(new[] { "A", "D", "E" });
            return pack;
        }
        var next = Alerts();
        Assert.Equal("D,E,A", next.Run(3));
        Assert.Equal("A,E,D", Alerts().Run(3, forward: false));
        Assert.Equal(0, next.Notes);                             // a match at every press: nothing to say
    }

    /// <summary>A key with nowhere to go but the client in front (one client running, or one member of a group
    /// online) had nothing filtered: it says nothing, and it does not touch what the other keys remember.</summary>
    [Fact]
    public void AKeyWithOneClient_SaysNothing_AndLeavesTheNoteAsItWas()
    {
        var walk = new CycleFilter.Walk<string>(StringComparer.OrdinalIgnoreCase);
        bool Press(params string[] clients)
        {
            var list = clients.ToList();
            bool say = CycleFilter.Press(list, SkipMuted, name => name == "X", "X", name => name, _ => null, _ => false, name => name != "X", walk);
            Assert.Equal(clients, list);
            return say;
        }
        Assert.False(Press("X"));                 // one client: nothing was filtered
        Assert.True(Press("X", "B"));             // B is muted: all clients, and the key says so
        Assert.False(Press("X"));                 // the one-client key again: silent …
        Assert.False(Press("X", "B"));            // … and the note is not said a second time because of it
    }

    // ── what a client is judged by, as the manager hands it over ─────────────

    /// <summary>The filter step with every answer handed in by name, as ThumbnailManager.FilterCycle hands them: the
    /// solar system of the active client and of each candidate, the alert not looked at, the mute. Each answer is
    /// asked of its own function: a mix-up of two of them fails here.</summary>
    [Fact]
    public void Press_JudgesEachClientByItsSystem_ItsAlert_AndItsMute()
    {
        var systems = new Dictionary<string, string> { ["Main"] = "Perimeter", ["Scout"] = "Jita", ["Logi"] = "Perimeter", ["Hauler"] = "Jita" };
        var alerting = new HashSet<string> { "Scout", "Hauler" };
        var muted = new HashSet<string> { "Hauler", "Logi" };
        string[] Left(CycleFilterOptions options, string? active = "Main", params string[] candidates)
        {
            var list = candidates.Length > 0 ? candidates.ToList() : new List<string> { "Main", "Scout", "Logi", "Hauler" };
            CycleFilter.Press(list, options, name => name == active, active, name => name,
                name => systems.TryGetValue(name, out var system) ? system : null, alerting.Contains, muted.Contains,
                new CycleFilter.Walk<string>());
            return list.ToArray();
        }
        Assert.Equal(new[] { "Main", "Logi" }, Left(SameSystem));
        Assert.Equal(new[] { "Main", "Scout", "Hauler" }, Left(OnlyAlerting));     // muted or not: it has an alert
        Assert.Equal(new[] { "Main", "Scout" }, Left(SkipMuted));                   // an alert or not: it is muted
        Assert.Equal(new[] { "Main", "Scout" }, Left(new CycleFilterOptions(false, true, true)));
        // The active client's system is asked for by its name, also when the key's list does not hold it (a group's
        // key pressed in a client outside the group).
        Assert.Equal(new[] { "Logi" }, Left(SameSystem, "Main", "Scout", "Logi", "Hauler"));
        // A client in front whose system is not known, or no client in front at all (another program): there is no
        // system to compare with, and nobody is hidden.
        Assert.Equal(new[] { "Scout", "Logi", "Hauler" }, Left(SameSystem, "Fixture Bravo Two", "Scout", "Logi", "Hauler"));
        Assert.Equal(new[] { "Main", "Scout", "Logi", "Hauler" }, Left(SameSystem, active: null));
    }

    /// <summary>The cycle through all running clients goes by window, not by name: two clients at the character
    /// selection have the same (empty) name and are still two clients.</summary>
    [Fact]
    public void Press_TellsClientsApartByWhatTheListHolds_NotByTheirNames()
    {
        var names = new Dictionary<int, string> { [1] = "", [2] = "", [3] = "Scout", [4] = "Hauler" };     // 1 and 2: no character yet
        var walk = new CycleFilter.Walk<IntPtr>();
        int[] Press(int active, params int[] clients)
        {
            var list = clients.Select(c => new IntPtr(c)).ToList();
            CycleFilter.Press(list, SkipMuted, hwnd => hwnd == new IntPtr(active), names[active], hwnd => names[hwnd.ToInt32()],
                _ => null, _ => false, name => name is "Scout" or "Hauler", walk);
            return list.Select(hwnd => hwnd.ToInt32()).ToArray();
        }
        Assert.Equal(new[] { 1, 3, 4 }, Press(1, 1, 3, 4));         // only client 1 passes: all, and the walk starts from it
        // A second client opens at the character selection. From the muted Scout it is "another client that passes",
        // though it has the name of the one the walk started from: the list is narrow again.
        Assert.Equal(new[] { 1, 2, 3 }, Press(3, 1, 2, 3, 4));
    }

    // ── the three settings ───────────────────────────────────────────────────

    [Fact]
    public void TheThreeSwitches_AreOff_HaveCards_AndAnOlderFileLoadsThemOff()
    {
        var s = new AppSettings();
        Assert.False(s.CycleOnlySameSystem || s.CycleOnlyAlerting || s.CycleSkipMuted);
        foreach (var (id, bind) in new[]
                 {
                     ("clients.hotkeys.cycleSameSystem", "AppSettings.CycleOnlySameSystem"),
                     ("clients.hotkeys.cycleAlerting", "AppSettings.CycleOnlyAlerting"),
                     ("clients.hotkeys.cycleSkipMuted", "AppSettings.CycleSkipMuted"),
                 })
        {
            var card = SettingsRegistry.Settings.Single(d => d.Id == id);
            Assert.Equal((SettingKind.Toggle, bind, ApplyScope.Save), (card.Kind, card.Binds.Single(), card.Apply));
            Assert.Equal(ClientsPages.HotkeysId, SettingsRegistry.PageOf(id)!.Id);
            Assert.Equal("cycleFilters", HelpTopics.ForSetting(id)!.Id);
        }

        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var older = Regex.Replace(SettingsService.Canonical(new AppSettings()), "\\s*\"Cycle(?:OnlySameSystem|OnlyAlerting|SkipMuted)\": [^\\r\\n]*,", "");
        Assert.DoesNotContain("CycleOnly", older);
        Assert.DoesNotContain("CycleSkipMuted", older);
        File.WriteAllText(path, older);
        var first = new SettingsService(path);
        first.Load();
        Assert.False(CycleFilterOptions.From(first.Settings).Any);
        // One switch at a time, and two different ones: a key of the file wired to another switch's setting, or two
        // switches swapped where the options are read, shows in one of the two.
        first.Settings.CycleOnlyAlerting = true;
        first.Save();
        var second = new SettingsService(path);
        second.Load();
        Assert.Equal(new CycleFilterOptions(SameSystem: false, OnlyAlerting: true, SkipMuted: false), CycleFilterOptions.From(second.Settings));
        Assert.Equal((false, true, false), (second.Settings.CycleOnlySameSystem, second.Settings.CycleOnlyAlerting, second.Settings.CycleSkipMuted));
        second.Settings.CycleOnlyAlerting = false;
        second.Settings.CycleSkipMuted = true;
        second.Save();
        var third = new SettingsService(path);
        third.Load();
        Assert.Equal(new CycleFilterOptions(SameSystem: false, OnlyAlerting: false, SkipMuted: true), CycleFilterOptions.From(third.Settings));
        Assert.Equal((false, false, true), (third.Settings.CycleOnlySameSystem, third.Settings.CycleOnlyAlerting, third.Settings.CycleSkipMuted));
    }

    /// <summary>Where the manager filters: one line in each cycle function, where the next client is chosen, behind
    /// a test that costs a player with no filter three reads and one comparison. Read, because a real cycle switches a
    /// real client.</summary>
    [Fact]
    public void TheManager_FiltersInOnePlaceInEachCycleFunction_BehindOneCheapTest()
    {
        var manager = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs")).Replace("\r\n", "\n");
        Assert.Equal(1, manager.Split("if (CycleFiltersOn) FilterCycle(onlineMembers, activeChar);").Length - 1);
        Assert.Equal(1, manager.Split("if (CycleFiltersOn) FilterCycle(hwnds, fgHwnd);").Length - 1);
        Assert.Equal(2, manager.Split("if (CycleFiltersOn)").Length - 1);
        // The test itself: the three switches are read once, into a struct (nothing is allocated), and its answer is
        // whether any is on. On the way it looks whether they are as the last press found them, all off included;
        // when they are not, both walks are forgotten (AfterTheFiltersWereOffAndOnAgain_TheNoteIsSaidAgain_AndTheWalkIsANewOne).
        int on = manager.IndexOf("    private bool CycleFiltersOn\n", StringComparison.Ordinal);
        Assert.True(on > 0);
        var test = manager[on..manager.IndexOf("\n    }", on, StringComparison.Ordinal)];
        int read = test.IndexOf("var now = CycleFilterOptions.From(_settings.Settings);", StringComparison.Ordinal);
        int changed = test.IndexOf("if (CycleFilter.Changed(ref _cycleSwitches, now))", StringComparison.Ordinal);
        int groups = test.IndexOf("_groupCycleWalk.Forget();", StringComparison.Ordinal);
        int everyone = test.IndexOf("_allCycleWalk.Forget();", StringComparison.Ordinal);
        int answer = test.IndexOf("return now.Any;", StringComparison.Ordinal);
        Assert.True(read > 0 && changed > read && groups > changed && everyone > changed && answer > groups && answer > everyone,
            "read; changed?; forget both walks; answer");
        Assert.DoesNotContain("new ", test);
        Assert.Equal(1, test.Split("return ").Length - 1);
        Assert.Contains("    private CycleFilterOptions _cycleSwitches;\n", manager);
        Assert.Equal(2, manager.Split("_cycleSwitches").Length - 1);                 // its field and that one look: nothing else sets it

        int group = manager.IndexOf("public void CycleGroup(", StringComparison.Ordinal);
        int all = manager.IndexOf("public void CycleAll(", StringComparison.Ordinal);
        var groupBody = manager[group..all];
        // In CycleGroup the filter comes after the active client is known and before its place in the list is looked up.
        Assert.True(groupBody.IndexOf("activeChar = activeThumbnail.CharacterName;", StringComparison.Ordinal)
                    < groupBody.IndexOf("if (CycleFiltersOn)", StringComparison.Ordinal));
        Assert.True(groupBody.IndexOf("if (CycleFiltersOn)", StringComparison.Ordinal)
                    < groupBody.IndexOf("if (activeChar != null)", StringComparison.Ordinal));
        var allBody = manager[all..manager.IndexOf("public void UpdateCharacterLabel(", all, StringComparison.Ordinal)];
        Assert.True(allBody.IndexOf("if (CycleFiltersOn)", StringComparison.Ordinal)
                    < allBody.IndexOf("int currentIdx = hwnds.IndexOf(fgHwnd);", StringComparison.Ordinal));
    }

    /// <summary>What is left in the manager, read: both filter steps hand CycleFilter.Press the manager's own three
    /// lookups, each under its name, and what the keys remember; and the note is posted, so the switch a press
    /// makes never waits for the note's window to be built.</summary>
    [Fact]
    public void TheManager_HandsOverItsOwnThreeLookups_AndPostsTheNote()
    {
        var manager = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs")).Replace("\r\n", "\n");
        Assert.Equal(1, manager.Split("systemOf: GetCharacterSystem, alerting: Attention.Has, muted: IsCharacterAlertMuted, walk: _groupCycleWalk))").Length - 1);
        Assert.Equal(1, manager.Split("systemOf: GetCharacterSystem, alerting: Attention.Has, muted: IsCharacterAlertMuted, walk: _allCycleWalk))").Length - 1);
        Assert.Contains("isActive: name => !string.IsNullOrEmpty(activeChar) && string.Equals(name, activeChar, StringComparison.OrdinalIgnoreCase),\n                activeName: activeChar, nameOf: name => name,", manager);
        Assert.Contains("isActive: hwnd => hwnd == active, activeName: NameOf(active), nameOf: NameOf,", manager);
        Assert.Equal(2, manager.Split("if (CycleFilter.Press(").Length - 1);
        Assert.Equal(3, manager.Split("SayCycleFellBack()").Length - 1);                 // the two calls and the method
        // What the keys remember is kept from one press to the next: two fields, each made once. (A walk made anew
        // at every access remembers nothing, and with one client that passes the keys bounce between two clients again.)
        Assert.Contains("\n    private readonly CycleFilter.Walk<string> _groupCycleWalk = new(StringComparer.OrdinalIgnoreCase);\n", manager);
        Assert.Contains("\n    private readonly CycleFilter.Walk<IntPtr> _allCycleWalk = new();\n", manager);
        Assert.Equal(1, manager.Split("CycleFilter.Walk<string>").Length - 1);
        Assert.Equal(1, manager.Split("CycleFilter.Walk<IntPtr>").Length - 1);

        int note = manager.IndexOf("private void SayCycleFellBack()", StringComparison.Ordinal);
        Assert.True(note > 0);
        var body = manager[note..manager.IndexOf(";\n\n", note, StringComparison.Ordinal)];
        int posted = body.IndexOf("Application.Current?.Dispatcher.BeginInvoke(", StringComparison.Ordinal);
        int said = body.IndexOf("ShowTooltipFeedback(", StringComparison.Ordinal);
        Assert.True(posted > 0 && said > posted, "the note is shown from a posted action");
        var en = TestStrings.English();
        Assert.Contains($"LocalizationService.Str(\"L.Switch.CycleFilterEmpty\", \"{en["L.Switch.CycleFilterEmpty"]}\")", body);
    }

    /// <summary>The three cards say what happens when no other client matches, each with the same closing sentence,
    /// in every language. (Until now only the help said it.) Held by that shape, not by the words; of the English
    /// only that it names all clients.</summary>
    [Fact]
    public void TheThreeCards_SayWhatHappensWhenNoOtherClientMatches()
    {
        var keys = new[] { "L.S.clients.hotkeys.cycleSameSystem.Desc", "L.S.clients.hotkeys.cycleAlerting.Desc", "L.S.clients.hotkeys.cycleSkipMuted.Desc" };
        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var catalog = lang == "en" ? TestStrings.English() : TestStrings.Load(lang);
            var texts = keys.Select(key => catalog[key]).ToArray();
            int shared = 0;
            while (shared < texts.Min(t => t.Length) && texts.All(t => t[^(shared + 1)] == texts[0][^(shared + 1)])) shared++;
            Assert.True(shared >= 12, $"{lang}: the three cards end alike for {shared} characters only");
            Assert.All(texts, text => Assert.True(text.Length > shared + 12, lang + ": a card says nothing of its own"));
        }
        Assert.All(keys, key => Assert.Contains("all clients", TestStrings.English()[key]));
    }

    // ── IDEAS P79 (4): the step of a cycle key ──────────────────────

    /// <summary>The forward key and the backward key mirror each other, also from a client the key's list leaves out
    /// (index -1): forward goes to the first, backward to the last. Backward used to count back from -1 and reach the
    /// last but one. Mutant "backward from outside is count - 2".</summary>
    [Theory]
    // inside: next / previous, with the wrap at both ends
    [InlineData(1, 4, true, 2)]
    [InlineData(3, 4, true, 0)]
    [InlineData(1, 4, false, 0)]
    [InlineData(0, 4, false, 3)]
    // outside the list
    [InlineData(-1, 4, true, 0)]
    [InlineData(-1, 4, false, 3)]
    [InlineData(-1, 2, false, 1)]            // the old step gave 0 here: the first, not the last
    // one client: it is both the first and the last, in or out
    [InlineData(0, 1, true, 0)]
    [InlineData(0, 1, false, 0)]
    [InlineData(-1, 1, true, 0)]
    [InlineData(-1, 1, false, 0)]
    // nothing to go to
    [InlineData(-1, 0, true, -1)]
    [InlineData(-1, 0, false, -1)]
    public void TheStep_GoesToTheNextClient_AndFromOutsideTheListToItsFirstOrItsLast(int current, int count, bool forward, int expected) =>
        Assert.Equal(expected, CycleStep.Next(current, count, forward));

    /// <summary>With every place a press can start from, the forward and the backward key undo each other where the
    /// player is in the list, and from outside they land on the two ends.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    public void TheTwoKeys_MirrorEachOther_AtEveryPlace(int count)
    {
        for (int at = 0; at < count; at++)
        {
            Assert.Equal(at, CycleStep.Next(CycleStep.Next(at, count, forward: true), count, forward: false));
            Assert.Equal(at, CycleStep.Next(CycleStep.Next(at, count, forward: false), count, forward: true));
        }
        Assert.Equal(0, CycleStep.Next(-1, count, forward: true));
        Assert.Equal(count - 1, CycleStep.Next(-1, count, forward: false));
    }

    /// <summary>The step as a cycle press uses it, after the filter: the active client is in the list or not. With no
    /// filter on the list is whole; with one on, the client the player is in (outside the key's list altogether)
    /// is not in the narrowed list either, and the backward key goes to the last client that passes.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FromAClientOutsideTheKeysList_FilteredOrNot_TheBackwardKeyGoesToTheLastClientOfTheList(bool filtered)
    {
        var list = new List<Client> { new("A", "Jita"), new("B", "Amarr"), new("C", "Jita"), new("D", "Amarr") };
        var outside = new Client("Outsider", "Jita");                     // not a member of the key's group
        if (filtered)
        {
            var options = new CycleFilterOptions(SameSystem: true, false, false);
            var result = CycleFilter.Press(list, options, c => ReferenceEquals(c, outside), activeName: outside.Name, c => c.Name,
                name => name == "Outsider" ? "Jita" : new[] { "A", "C" }.Contains(name) ? "Jita" : "Amarr",
                _ => false, _ => false, new CycleFilter.Walk<Client>());
            Assert.False(result);
            Assert.Equal(new[] { "A", "C" }, list.Select(c => c.Name));
        }
        int current = list.FindIndex(c => ReferenceEquals(c, outside));
        Assert.Equal(-1, current);
        Assert.Equal(list[^1], list[CycleStep.Next(current, list.Count, forward: false)]);
        Assert.Equal(list[0], list[CycleStep.Next(current, list.Count, forward: true)]);
    }

    /// <summary>Where the manager takes the step: both cycle functions ask the one helper, and no line of either counts
    /// back from the place by hand any more. Mutant "CycleAll keeps its own formula".</summary>
    [Fact]
    public void TheManager_TakesTheStepFromTheHelper_InBothCycleFunctions()
    {
        var manager = File.ReadAllText(RepoPaths.File("Services", "ThumbnailManager.cs")).Replace("\r\n", "\n");
        Assert.Contains("int nextIdx = CycleStep.Next(currentIdx, onlineMembers.Count, forward);", manager);
        Assert.Contains("int nextIdx = CycleStep.Next(currentIdx, hwnds.Count, forward);", manager);
        Assert.Equal(2, manager.Split("CycleStep.Next(").Length - 1);
        Assert.DoesNotContain("(currentIdx - 1 +", manager);
        Assert.DoesNotContain("(currentIdx + 1) %", manager);
        // The wrap sound is still said only for a press that started in the list (it did not move for a press from outside).
        Assert.Contains("wrapped = currentIdx >= 0 && currentIdx < onlineMembers.Count - 1", manager);
        Assert.Contains(": currentIdx >= 0 && currentIdx < hwnds.Count - 1", manager);
    }
}
