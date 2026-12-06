using System.Collections.Generic;
using System.Linq;
using System.Text;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #39: the allow-list, the message on the pipe, and what a command does with App's parts handed in.
/// Nothing here opens a pipe or switches anything.</summary>
public class RemoteCommandTests
{
    private static RemoteCommand? Args(params string[] args) => RemoteCommand.FromArgs(args);

    /// <summary>Review Focus 1.</summary>
    [Fact]
    public void FromArgs_TakesExactlyOneAllowedCommand()
    {
        Assert.Equal(new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha"), Args("--focus", "Fixture Alpha"));
        Assert.Equal(new RemoteCommand(RemoteVerb.Profile, "Mining"), Args("--PROFILE", " Mining "));
        Assert.Equal(new RemoteCommand(RemoteVerb.ToggleThumbnails, ""), Args("--toggle-thumbnails"));
        Assert.Equal(new RemoteCommand(RemoteVerb.FocusMode, ""), Args("--focus-mode"));
        foreach (var refused in new[]
                 {
                     System.Array.Empty<string>(), new[] { "--focus" }, new[] { "--focus", "a", "b" }, new[] { "--toggle-thumbnails", "x" },
                     new[] { "--quit" }, new[] { "focus", "x" }, new[] { "/focus", "x" }, new[] { "--focus", "--profile" },
                     new[] { "--focus", new string('a', RemoteCommand.MaxArgumentLength + 1) }, new[] { "--focus", "   " },
                     new[] { "--focus", "Fixture" + char.ConvertFromUtf32(7) }, new[] { "--focus", "Fixture" + char.ConvertFromUtf32(0x202E) + "Alpha" },
                     new[] { "--focus", "Fixture" + char.ConvertFromUtf32(0x2028) + "Alpha" }, new[] { "--focus", "Fixture" + (char)0xD800 },
                 })
            Assert.Null(RemoteCommand.FromArgs(refused));
        Assert.NotNull(Args("--focus", new string('a', RemoteCommand.MaxArgumentLength)));
    }

    [Fact]
    public void TheMessage_RoundTrips_AndAnythingElseIsRefused()
    {
        foreach (var command in new[]
                 {
                     new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha"), new RemoteCommand(RemoteVerb.Profile, "Mining"),
                     new RemoteCommand(RemoteVerb.ToggleThumbnails, ""), new RemoteCommand(RemoteVerb.FocusMode, ""),
                     new RemoteCommand(RemoteVerb.Profile, new string('é', RemoteCommand.MaxArgumentLength)),
                 })
        {
            var message = command.ToMessage();
            Assert.InRange(message.Length, 1, RemoteCommand.MaxMessageBytes);
            Assert.Equal(command, RemoteCommand.FromMessage(message));
        }
        Assert.Equal("focus\nFixture Alpha", Encoding.UTF8.GetString(new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha").ToMessage()));
        foreach (var bad in new[] { "", "focus", "quit\nx", "focus\n", "Focus\nFixture Alpha", "focus\n Fixture Alpha", "toggle-thumbnails\nnow", "focus\n--profile" })
            Assert.Null(RemoteCommand.FromMessage(Encoding.UTF8.GetBytes(bad)));
        Assert.Null(RemoteCommand.FromMessage(new byte[] { 0x66, 0x0A, 0xFF, 0xFE }));                    // not UTF-8
        Assert.Null(RemoteCommand.FromMessage(Encoding.UTF8.GetBytes("focus\n" + new string('a', 250))));  // longer than a message (and than a name)
        // No command Clean lets through reaches the 255-byte cap: 64 characters of three bytes are the most, 200 bytes in
        // all. The cap that bites is Send's, which never cuts a longer one short (CommandPipeTests.ACommandOffTheList_IsNeverSent).
        var longest = new RemoteCommand(RemoteVerb.Profile, string.Concat(Enumerable.Repeat(char.ConvertFromUtf32(0x20AC), RemoteCommand.MaxArgumentLength)));
        Assert.Equal(200, longest.ToMessage().Length);
        Assert.Equal(longest, RemoteCommand.FromMessage(longest.ToMessage()));
        Assert.Empty(new RemoteCommand((RemoteVerb)99, "Fixture Alpha").ToMessage());   // no such verb: an empty message, which nobody takes
    }

    private sealed class Parts
    {
        public readonly List<string> Calls = new();
        public string[] RunningNames = { "Fixture Alpha", "Fixture Bravo" };
        public string[] ProfileNames = { "Default", "Mining" };
        public string[] GroupNames = { "Miners", "Haulers" };
        /// <summary>What the toggles flip (P127); the fake toggles behave like App's: a press flips the state.</summary>
        public bool DndOn, FocusOn;
        /// <summary>False: a focus-mode press with no group to show stays off, as App's does (P124).</summary>
        public bool FocusHasGroup = true;
        /// <summary>Plan 38: whether the name bar is on (the fake setter moves it).</summary>
        public bool BarOn;
        /// <summary>The runner with only the seams that were required before Plan 38 (the new ones are null), or with every one of them.</summary>
        public RemoteCommandRunner Runner(bool withNewSeams = false) => new()
        {
            OpenSettings = withNewSeams ? () => Calls.Add("settings") : null,
            OpenFleetBoard = withNewSeams ? () => Calls.Add("fleet board") : null,
            OpenAlertHistory = withNewSeams ? () => Calls.Add("alert history") : null,
            IsNameBarOn = withNewSeams ? () => BarOn : null,
            SetNameBar = withNewSeams ? on => { BarOn = on; Calls.Add("bar " + (on ? "on" : "off")); } : null,
            MarkAlertsSeen = withNewSeams ? () => { Calls.Add("seen"); return 3; } : null,
            MuteFor = withNewSeams ? (name, minutes) => Calls.Add("mute " + name + " " + minutes) : null,
            MinimizeClients = withNewSeams ? () => Calls.Add("minimize") : null,
            RestoreClients = withNewSeams ? () => Calls.Add("restore") : null,
            Running = () => RunningNames,
            Profiles = () => ProfileNames,
            Focus = name => Calls.Add("focus " + name),
            SwitchProfile = name => Calls.Add("profile " + name),
            ToggleThumbnails = () => Calls.Add("thumbnails"),
            ToggleFocusMode = () => { if (FocusOn || FocusHasGroup) FocusOn = !FocusOn; Calls.Add("focus mode"); },
            Groups = () => GroupNames,
            CycleGroup = (name, forward) => Calls.Add((forward ? "cycle " : "cycle-back ") + name),
            CycleAll = forward => Calls.Add(forward ? "all" : "all-back"),
            PreviousClient = () => Calls.Add("previous"),
            LastAlert = () => Calls.Add("last alert"),
            CycleProfile = forward => Calls.Add(forward ? "next profile" : "previous profile"),
            DoNotDisturb = () => { DndOn = !DndOn; Calls.Add("dnd"); },
            IsDoNotDisturbOn = () => DndOn,
            IsFocusModeOn = () => FocusOn,
            SetAlertMute = (name, mute) => Calls.Add((mute ? "mute " : "unmute ") + name),
        };
    }

    [Fact]
    public void TheRunner_DoesOnlyWhatExists_ByTheNameItHas()
    {
        var parts = new Parts();
        var run = parts.Runner();
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.Focus, "fixture alpha")));
        Assert.Equal(RemoteOutcome.NotFound, run.Run(new RemoteCommand(RemoteVerb.Focus, "Fixture Nobody")));
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.Profile, "mining")));        // the one that matches ignoring case
        Assert.Equal(RemoteOutcome.NotFound, run.Run(new RemoteCommand(RemoteVerb.Profile, "PvP")));
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.ToggleThumbnails, "")));
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.FocusMode, "")));
        Assert.Equal(new[] { "focus Fixture Alpha", "profile Mining", "thumbnails", "focus mode" }, parts.Calls);

        parts.ProfileNames = new[] { "Mining", "MINING" };
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.Profile, "MINING")));         // exact first
        Assert.Equal(RemoteOutcome.NotFound, run.Run(new RemoteCommand(RemoteVerb.Profile, "mining")));    // two loose matches: neither
    }

    [Fact]
    public void TheNewVerbs_AreOnTheList_ExactlyOneSwitchEach()
    {
        Assert.Equal(new RemoteCommand(RemoteVerb.CycleGroup, "Mining crew"), Args("--cycle", "Mining crew"));
        Assert.Equal(new RemoteCommand(RemoteVerb.CycleGroupBack, "Mining crew"), Args("--CYCLE-BACK", " Mining crew "));
        foreach (var (text, verb) in new[]
                 {
                     ("--cycle-all", RemoteVerb.CycleAll), ("--cycle-all-back", RemoteVerb.CycleAllBack),
                     ("--previous-client", RemoteVerb.PreviousClient), ("--last-alert", RemoteVerb.LastAlert),
                     ("--next-profile", RemoteVerb.NextProfile), ("--previous-profile", RemoteVerb.PreviousProfile),
                     ("--do-not-disturb", RemoteVerb.DoNotDisturb),
                     ("--do-not-disturb-on", RemoteVerb.DoNotDisturbOn), ("--do-not-disturb-off", RemoteVerb.DoNotDisturbOff),
                     ("--focus-mode-on", RemoteVerb.FocusModeOn), ("--focus-mode-off", RemoteVerb.FocusModeOff),
                 })
        {
            Assert.Equal(new RemoteCommand(verb, ""), Args(text));
            Assert.Null(Args(text, "x"));
        }
        Assert.Null(Args("--cycle"));                      // takes a name
        Assert.Null(Args("--cycle", "a", "b"));
        Assert.Null(Args("--cycle", "--cycle-back"));
        Assert.Null(Args("--cycle-al"));                   // a prefix is no switch
        Assert.Null(Args("--do-not-disturb", "on"));       // no on/off argument: the explicit forms are their own switches (P127)
        Assert.Null(Args("--do-not-disturb-on", "now"));
        Assert.Null(Args("--focus-mode-off", "Miners"));
        Assert.Null(Args("--focus-mode-o"));               // a prefix is no switch
    }

    [Fact]
    public void EveryVerb_HasOneSwitchAndOneWord_AndRoundTripsOnThePipe()
    {
        // the queries (P126) and live-state (Plan 38) are pipe-only: no switch, so they get the pipe round trip only
        var verbs = System.Enum.GetValues<RemoteVerb>().Where(v => !RemoteCommand.IsQuery(v) && RemoteCommand.SwitchOf(v).Length > 0).ToArray();
        foreach (var verb in verbs)
        {
            bool named = RemoteCommand.TakesName(verb);
            var command = new RemoteCommand(verb, named ? "Fixture Alpha" : "");
            var message = command.ToMessage();
            Assert.NotEmpty(message);
            Assert.Equal(command, RemoteCommand.FromMessage(message));
            Assert.Equal(command, RemoteCommand.FromArgs(named ? new[] { RemoteCommand.SwitchOf(verb), "Fixture Alpha" } : new[] { RemoteCommand.SwitchOf(verb) }));
            Assert.StartsWith("--", RemoteCommand.SwitchOf(verb));
            Assert.Equal(RemoteCommand.SwitchOf(verb), "--" + RemoteCommand.WordOf(verb));
        }
        Assert.Equal(verbs.Length, verbs.Select(RemoteCommand.SwitchOf).Distinct(System.StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(29, verbs.Length);   // 19 before Plan 38, then nine nameless verbs and mute-30
        // every other verb is a query (live-state the fifth; Plan 39 adds hello, list-commands, list-alert-types) or pair (Plan 39)
        Assert.Equal(verbs.Length + Queries.Length + 1, System.Enum.GetValues<RemoteVerb>().Length);
        Assert.Equal("", RemoteCommand.SwitchOf((RemoteVerb)99));
        Assert.Equal("", RemoteCommand.WordOf((RemoteVerb)99));
    }

    /// <summary>Review Focus 3.</summary>
    [Fact]
    public void SwitchesAClient_IsExactlyTheVerbsThatBringAClientForward()
    {
        var forward = new[]
        {
            RemoteVerb.Focus, RemoteVerb.CycleGroup, RemoteVerb.CycleGroupBack, RemoteVerb.CycleAll, RemoteVerb.CycleAllBack,
            RemoteVerb.PreviousClient, RemoteVerb.LastAlert,
        };
        foreach (var verb in System.Enum.GetValues<RemoteVerb>())
            Assert.Equal(forward.Contains(verb), new RemoteCommand(verb, "").SwitchesAClient);
    }

    /// <summary>Review Focus 2.</summary>
    [Fact]
    public void TheRunner_CyclesOnlyAGroupThatExists()
    {
        var parts = new Parts();
        var run = parts.Runner();
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.CycleGroup, "miners")));          // the one that matches ignoring case
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.CycleGroupBack, "Haulers")));
        Assert.Equal(RemoteOutcome.NotFound, run.Run(new RemoteCommand(RemoteVerb.CycleGroup, "Nobody")));
        parts.GroupNames = new[] { "Miners", "MINERS" };
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.CycleGroup, "MINERS")));          // exact first
        Assert.Equal(RemoteOutcome.NotFound, run.Run(new RemoteCommand(RemoteVerb.CycleGroup, "miners")));      // two loose matches: neither
        Assert.Equal(new[] { "cycle Miners", "cycle-back Haulers", "cycle MINERS" }, parts.Calls);              // the group's real name is handed on
    }

    [Fact]
    public void TheOtherNewVerbs_DoWhatTheirHotkeysDo()
    {
        var parts = new Parts();
        var run = parts.Runner();
        foreach (var verb in new[]
                 {
                     RemoteVerb.CycleAll, RemoteVerb.CycleAllBack, RemoteVerb.PreviousClient, RemoteVerb.LastAlert,
                     RemoteVerb.NextProfile, RemoteVerb.PreviousProfile, RemoteVerb.DoNotDisturb,
                 })
            Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(verb, "")));
        Assert.Equal(new[] { "all", "all-back", "previous", "last alert", "next profile", "previous profile", "dnd" }, parts.Calls);
        Assert.Equal(RemoteOutcome.Refused, run.Run(new RemoteCommand((RemoteVerb)99, "")));
    }

    /// <summary>IDEAS P127: each explicit verb has its own switch and pipe word, spelt out so a wrong table row fails.</summary>
    [Fact]
    public void TheExplicitVerbs_HaveTheirOwnSwitchAndWord_AndRoundTripOnThePipe()
    {
        foreach (var (verb, word) in new[]
                 {
                     (RemoteVerb.DoNotDisturbOn, "do-not-disturb-on"), (RemoteVerb.DoNotDisturbOff, "do-not-disturb-off"),
                     (RemoteVerb.FocusModeOn, "focus-mode-on"), (RemoteVerb.FocusModeOff, "focus-mode-off"),
                 })
        {
            var command = new RemoteCommand(verb, "");
            Assert.Equal("--" + word, RemoteCommand.SwitchOf(verb));
            Assert.Equal(word, RemoteCommand.WordOf(verb));
            Assert.False(RemoteCommand.TakesName(verb));
            Assert.False(command.SwitchesAClient);
            Assert.Equal(word + "\n", Encoding.UTF8.GetString(command.ToMessage()));
            Assert.Equal(command, RemoteCommand.FromMessage(Encoding.UTF8.GetBytes(word + "\n")));
            Assert.Null(RemoteCommand.FromMessage(Encoding.UTF8.GetBytes(word + "\nnow")));     // takes no name
            Assert.Null(RemoteCommand.FromMessage(Encoding.UTF8.GetBytes(word.ToUpperInvariant() + "\n")));   // pipe words are exact
            Assert.Equal(command, Args("--" + word.ToUpperInvariant()));                            // a switch is any case
        }
        // the old toggles keep their words: a word that is a prefix of another is no match
        Assert.Equal(new RemoteCommand(RemoteVerb.DoNotDisturb, ""), RemoteCommand.FromMessage(Encoding.UTF8.GetBytes("do-not-disturb\n")));
        Assert.Equal(new RemoteCommand(RemoteVerb.FocusMode, ""), RemoteCommand.FromMessage(Encoding.UTF8.GetBytes("focus-mode\n")));
    }

    /// <summary>IDEAS P127, Review Focus 2: "on" twice leaves it on and does not toggle back; "off" when off does nothing;
    /// every one answers Done. The tray, the hotkey and the quiet hours move the state the runner reads, not a copy.</summary>
    [Fact]
    public void DoNotDisturbOnAndOff_AreIdempotent_AndAnswerDoneEitherWay()
    {
        var parts = new Parts();
        var run = parts.Runner();
        var on = new RemoteCommand(RemoteVerb.DoNotDisturbOn, "");
        var off = new RemoteCommand(RemoteVerb.DoNotDisturbOff, "");
        Assert.Equal(RemoteOutcome.Done, run.Run(off));        // off when off: nothing
        Assert.Empty(parts.Calls);
        Assert.Equal(RemoteOutcome.Done, run.Run(on));
        Assert.True(parts.DndOn);
        Assert.Equal(RemoteOutcome.Done, run.Run(on));         // on twice: still on, not flipped back
        Assert.True(parts.DndOn);
        Assert.Equal(new[] { "dnd" }, parts.Calls);
        Assert.Equal(RemoteOutcome.Done, run.Run(off));
        Assert.False(parts.DndOn);
        Assert.Equal(RemoteOutcome.Done, run.Run(off));
        Assert.Equal(new[] { "dnd", "dnd" }, parts.Calls);
        parts.DndOn = true;                                    // the quiet hours began without a press: "on" does nothing
        Assert.Equal(RemoteOutcome.Done, run.Run(on));
        Assert.Equal(2, parts.Calls.Count);
    }

    [Fact]
    public void FocusModeOnAndOff_AreIdempotent_AndAnOnWithNoGroup_StaysOffAndAnswersDone()
    {
        var parts = new Parts();
        var run = parts.Runner();
        var on = new RemoteCommand(RemoteVerb.FocusModeOn, "");
        var off = new RemoteCommand(RemoteVerb.FocusModeOff, "");
        Assert.Equal(RemoteOutcome.Done, run.Run(off));
        Assert.Empty(parts.Calls);
        Assert.Equal(RemoteOutcome.Done, run.Run(on));
        Assert.Equal(RemoteOutcome.Done, run.Run(on));
        Assert.True(parts.FocusOn);
        Assert.Equal(new[] { "focus mode" }, parts.Calls);
        Assert.Equal(RemoteOutcome.Done, run.Run(off));
        Assert.Equal(RemoteOutcome.Done, run.Run(off));
        Assert.False(parts.FocusOn);
        Assert.Equal(new[] { "focus mode", "focus mode" }, parts.Calls);

        parts.FocusHasGroup = false;                           // the press says why it stays off (P124), and the answer is still Done
        Assert.Equal(RemoteOutcome.Done, run.Run(on));
        Assert.False(parts.FocusOn);
        Assert.Equal(3, parts.Calls.Count);
        Assert.Equal(RemoteOutcome.Done, run.Run(off));        // still off: nothing more
        Assert.Equal(3, parts.Calls.Count);
    }

    /// <summary>IDEAS P129: --mute and --unmute take one name each, with their own switch and pipe word.</summary>
    [Fact]
    public void MuteAndUnmute_TakeOneName_AndHaveTheirOwnSwitchAndWord()
    {
        foreach (var (verb, word) in new[] { (RemoteVerb.Mute, "mute"), (RemoteVerb.Unmute, "unmute") })
        {
            var command = new RemoteCommand(verb, "Fixture Alpha");
            Assert.Equal("--" + word, RemoteCommand.SwitchOf(verb));
            Assert.Equal(word, RemoteCommand.WordOf(verb));
            Assert.True(RemoteCommand.TakesName(verb));
            Assert.False(command.SwitchesAClient);                                                       // an alert mute brings no client forward
            Assert.Equal(command, Args("--" + word.ToUpperInvariant(), " Fixture Alpha "));
            Assert.Null(Args("--" + word));                                                              // takes a name
            Assert.Null(Args("--" + word, "Fixture Alpha", "Fixture Bravo"));
            Assert.Null(Args("--" + word, "--" + word));
            Assert.Equal(word + "\nFixture Alpha", Encoding.UTF8.GetString(command.ToMessage()));
            Assert.Equal(command, RemoteCommand.FromMessage(command.ToMessage()));
            Assert.Null(RemoteCommand.FromMessage(Encoding.UTF8.GetBytes(word + "\n")));                // no name: refused
            Assert.Null(RemoteCommand.FromMessage(Encoding.UTF8.GetBytes(word.ToUpperInvariant() + "\nFixture Alpha")));   // pipe words are exact
        }
        Assert.Null(Args("--mut", "Fixture Alpha"));                                                     // a prefix is no switch
    }

    /// <summary>IDEAS P129, Review Focus 3: the character is found among the running ones ignoring case and handed on under
    /// its own name; one that is not running is NotFound and nothing is muted.</summary>
    [Fact]
    public void MuteAndUnmute_ActOnARunningCharacterOnly_AndAnUnknownOneIsNotFound()
    {
        var parts = new Parts();
        var run = parts.Runner();
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.Mute, "fixture alpha")));      // ignoring case
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.Unmute, "FIXTURE BRAVO")));
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.Mute, "Fixture Bravo")));      // exact
        Assert.Equal(new[] { "mute Fixture Alpha", "unmute Fixture Bravo", "mute Fixture Bravo" }, parts.Calls);   // the real name goes on

        parts.Calls.Clear();
        Assert.Equal(RemoteOutcome.NotFound, run.Run(new RemoteCommand(RemoteVerb.Mute, "Fixture Nobody")));
        Assert.Equal(RemoteOutcome.NotFound, run.Run(new RemoteCommand(RemoteVerb.Unmute, "Fixture Nobody")));
        Assert.Equal(RemoteOutcome.NotFound, run.Run(new RemoteCommand(RemoteVerb.Mute, "Mining")));        // a profile or group name is no character
        Assert.Empty(parts.Calls);
        parts.RunningNames = System.Array.Empty<string>();
        Assert.Equal(RemoteOutcome.NotFound, run.Run(new RemoteCommand(RemoteVerb.Mute, "Fixture Alpha")));
        Assert.Empty(parts.Calls);
    }

    [Fact]
    public void TheToggles_StillFlipWhateverTheState()
    {
        var parts = new Parts();
        var run = parts.Runner();
        run.Run(new RemoteCommand(RemoteVerb.DoNotDisturb, ""));
        run.Run(new RemoteCommand(RemoteVerb.DoNotDisturb, ""));
        run.Run(new RemoteCommand(RemoteVerb.FocusMode, ""));
        run.Run(new RemoteCommand(RemoteVerb.FocusMode, ""));
        Assert.Equal(new[] { "dnd", "dnd", "focus mode", "focus mode" }, parts.Calls);
    }

    // ── IDEAS #15, Plan 38: ten more verbs for buttons ──────────────────────────────────────

    private static readonly (RemoteVerb Verb, string Word)[] Plan38Nameless =
    {
        (RemoteVerb.OpenSettings, "open-settings"), (RemoteVerb.OpenFleetBoard, "open-fleet-board"),
        (RemoteVerb.OpenAlertHistory, "open-alert-history"), (RemoteVerb.NameBar, "name-bar"),
        (RemoteVerb.NameBarOn, "name-bar-on"), (RemoteVerb.NameBarOff, "name-bar-off"),
        (RemoteVerb.MarkAlertsSeen, "mark-alerts-seen"), (RemoteVerb.MinimizeClients, "minimize-clients"),
        (RemoteVerb.RestoreClients, "restore-clients"),
    };

    [Fact]
    public void NewVerbs_RoundTripThroughArgsAndMessage()
    {
        foreach (var (verb, word) in Plan38Nameless)
        {
            var command = new RemoteCommand(verb, "");
            Assert.Equal("--" + word, RemoteCommand.SwitchOf(verb));
            Assert.Equal(word, RemoteCommand.WordOf(verb));
            Assert.False(RemoteCommand.TakesName(verb));
            Assert.False(RemoteCommand.IsQuery(verb));
            Assert.Equal(command, Args("--" + word.ToUpperInvariant()));                                 // a switch is any case
            Assert.Null(Args("--" + word, "x"));                                                         // takes no name
            Assert.Equal(command, RemoteCommand.FromMessage(command.ToMessage()));
            Assert.Equal(word + "\n", Encoding.UTF8.GetString(command.ToMessage()));
            Assert.Null(RemoteCommand.FromMessage(Encoding.UTF8.GetBytes(word + "\nnow")));              // takes no name
            Assert.Null(RemoteCommand.FromMessage(Encoding.UTF8.GetBytes(word.ToUpperInvariant() + "\n")));   // pipe words are exact
        }
        var mute30 = new RemoteCommand(RemoteVerb.Mute30, "Fixture Alpha");
        Assert.True(RemoteCommand.TakesName(RemoteVerb.Mute30));
        Assert.Equal("--mute-30", RemoteCommand.SwitchOf(RemoteVerb.Mute30));
        Assert.Equal("mute-30", RemoteCommand.WordOf(RemoteVerb.Mute30));
        Assert.Equal(mute30, Args("--MUTE-30", " Fixture Alpha "));
        Assert.Null(Args("--mute-30"));                                                                  // takes a name
        Assert.Null(Args("--mute-30", "Fixture Alpha", "Fixture Bravo"));
        Assert.Equal(mute30, RemoteCommand.FromMessage(mute30.ToMessage()));
        Assert.Null(RemoteCommand.FromMessage(Encoding.UTF8.GetBytes("mute-30\n")));                     // no name: refused
        Assert.Equal(new RemoteCommand(RemoteVerb.Mute, "Fixture Alpha"), Args("--mute", "Fixture Alpha"));   // the one-hour mute is untouched
        Assert.Null(Args("--mute-3", "Fixture Alpha"));                                                  // a prefix is no switch

        // live-state is pipe-only: a word on the list, no switch, no name
        var live = new RemoteCommand(RemoteVerb.LiveState, "");
        Assert.Equal("", RemoteCommand.SwitchOf(RemoteVerb.LiveState));
        Assert.Equal("live-state", RemoteCommand.WordOf(RemoteVerb.LiveState));
        Assert.False(RemoteCommand.TakesName(RemoteVerb.LiveState));
        Assert.Null(Args("live-state"));
        Assert.Null(Args("--live-state"));
        Assert.Equal(live, RemoteCommand.FromMessage(Encoding.UTF8.GetBytes("live-state\n")));
        Assert.Equal(live, RemoteCommand.FromMessage(live.ToMessage()));
        Assert.Null(RemoteCommand.FromMessage(Encoding.UTF8.GetBytes("live-state\nnow")));
        Assert.Null(RemoteCommand.FromMessage(Encoding.UTF8.GetBytes("LIVE-STATE\n")));
    }

    [Fact]
    public void NewVerbs_RunTheirSeamOnce()
    {
        var parts = new Parts();
        var run = parts.Runner(withNewSeams: true);
        foreach (var (verb, call) in new[]
                 {
                     (RemoteVerb.OpenSettings, "settings"), (RemoteVerb.OpenFleetBoard, "fleet board"), (RemoteVerb.OpenAlertHistory, "alert history"),
                     (RemoteVerb.MarkAlertsSeen, "seen"), (RemoteVerb.MinimizeClients, "minimize"), (RemoteVerb.RestoreClients, "restore"),
                 })
        {
            parts.Calls.Clear();
            Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(verb, "")));
            Assert.Equal(new[] { call }, parts.Calls);
        }

        // the toggle flips whatever the state is
        parts.Calls.Clear();
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.NameBar, "")));
        Assert.True(parts.BarOn);
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.NameBar, "")));
        Assert.False(parts.BarOn);
        Assert.Equal(new[] { "bar on", "bar off" }, parts.Calls);

        // the explicit forms touch the bar only when the state differs, and answer Done either way
        parts.Calls.Clear();
        parts.BarOn = true;
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.NameBarOn, "")));       // already on: nothing
        Assert.Empty(parts.Calls);
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.NameBarOff, "")));
        Assert.False(parts.BarOn);
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.NameBarOff, "")));      // already off: nothing more
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.NameBarOn, "")));
        Assert.True(parts.BarOn);
        Assert.Equal(new[] { "bar off", "bar on" }, parts.Calls);
    }

    [Fact]
    public void Mute30_UnknownCharacter_IsNotFound_AndKnownOneMutes30Minutes()
    {
        var parts = new Parts();
        var run = parts.Runner(withNewSeams: true);
        Assert.Equal(RemoteOutcome.NotFound, run.Run(new RemoteCommand(RemoteVerb.Mute30, "Fixture Nobody")));
        Assert.Equal(RemoteOutcome.NotFound, run.Run(new RemoteCommand(RemoteVerb.Mute30, "Mining")));   // a profile is no character
        Assert.Empty(parts.Calls);
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.Mute30, "fixture alpha")));   // ignoring case, handed on under its own name
        Assert.Equal(new[] { "mute Fixture Alpha 30" }, parts.Calls);
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.Mute, "Fixture Bravo")));     // the one-hour mute still goes the old way
        Assert.Equal("mute Fixture Bravo", parts.Calls[^1]);
    }

    [Fact]
    public void NewVerbs_WithNoSeam_AreRefused()
    {
        var parts = new Parts();
        var bare = parts.Runner();                                      // only the seams required before Plan 38
        var verbs = Plan38Nameless.Select(p => new RemoteCommand(p.Verb, ""))
            .Append(new RemoteCommand(RemoteVerb.Mute30, "Fixture Alpha")).Append(new RemoteCommand(RemoteVerb.LiveState, ""));
        foreach (var command in verbs) Assert.Equal(RemoteOutcome.Refused, bare.Run(command));
        Assert.Empty(parts.Calls);

        // a toggle needs both its seams: the setter alone does not do it
        var half = new RemoteCommandRunner
        {
            Running = () => parts.RunningNames, Profiles = () => parts.ProfileNames, Focus = _ => { }, SwitchProfile = _ => { },
            ToggleThumbnails = () => { }, ToggleFocusMode = () => { }, Groups = () => parts.GroupNames, CycleGroup = (_, _) => { },
            CycleAll = _ => { }, PreviousClient = () => { }, LastAlert = () => { }, CycleProfile = _ => { }, DoNotDisturb = () => { },
            IsDoNotDisturbOn = () => false, IsFocusModeOn = () => false, SetAlertMute = (_, _) => { },
            SetNameBar = on => parts.Calls.Add("bar " + on),
        };
        foreach (var verb in new[] { RemoteVerb.NameBar, RemoteVerb.NameBarOn, RemoteVerb.NameBarOff })
            Assert.Equal(RemoteOutcome.Refused, half.Run(new RemoteCommand(verb, "")));
        Assert.Empty(parts.Calls);
    }

    [Fact]
    public void TakesTheFront_IsSwitchesPlusOpenVerbs()
    {
        var open = new[] { RemoteVerb.OpenSettings, RemoteVerb.OpenFleetBoard, RemoteVerb.OpenAlertHistory };
        foreach (var verb in System.Enum.GetValues<RemoteVerb>())
        {
            var command = new RemoteCommand(verb, "");
            Assert.Equal(command.SwitchesAClient || open.Contains(verb), command.TakesTheFront);
        }
        Assert.True(new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha").TakesTheFront);           // a switch still takes it
        Assert.True(new RemoteCommand(RemoteVerb.OpenSettings, "").TakesTheFront);
        Assert.False(new RemoteCommand(RemoteVerb.OpenSettings, "").SwitchesAClient);               // the open verbs are not client switches
        Assert.False(new RemoteCommand(RemoteVerb.MinimizeClients, "").TakesTheFront);
        Assert.False(new RemoteCommand(RemoteVerb.RestoreClients, "").TakesTheFront);
        Assert.False(new RemoteCommand(RemoteVerb.NameBar, "").TakesTheFront);
        Assert.False(new RemoteCommand(RemoteVerb.Mute30, "Fixture Alpha").TakesTheFront);
    }

    private static readonly string[] None = Array.Empty<string>();

    /// <summary>IDEAS P130 (b): a first start's --focus names a character whose thumbnail the first discovery pass may not have
    /// made yet. It is asked again on every tick (injected here: the running names per tick, 500 ms apart) for ten seconds, and
    /// then dropped without a word. The running names are matched ignoring case, inside the decision (a typed "Fixture Alpha"
    /// finds the thumbnail "fixture alpha": the runner does the same). Any other first-start command runs at once, as before.</summary>
    [Fact]
    public void AFirstStartsFocus_WaitsForTheCharacter_AtMostTenSeconds_ThenIsDroppedSilently()
    {
        var focus = new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha");
        var tick = TimeSpan.FromMilliseconds(500);

        // discovery makes the thumbnail on the fifth tick, under another case: the first four wait, the fifth runs
        var arrives = new[] { None, None, None, None, new[] { "fixture alpha" } };
        var steps = arrives.Select((running, i) => StartupCommandWait.Decide(focus, running, tick * i)).ToList();
        Assert.Equal(new[] { StartupCommandStep.Wait, StartupCommandStep.Wait, StartupCommandStep.Wait, StartupCommandStep.Wait, StartupCommandStep.Run }, steps);

        // another character, or a name that only contains the typed one, is not the character
        Assert.Equal(StartupCommandStep.Wait, StartupCommandWait.Decide(focus, new[] { "Fixture Beta", "Fixture Alpha Two" }, TimeSpan.Zero));

        // it never arrives: waiting up to the last tick before ten seconds, dropped at ten
        Assert.Equal(StartupCommandStep.Wait, StartupCommandWait.Decide(focus, None, StartupCommandWait.Limit - tick));
        Assert.Equal(StartupCommandStep.Drop, StartupCommandWait.Decide(focus, None, StartupCommandWait.Limit));
        Assert.Equal(StartupCommandStep.Drop, StartupCommandWait.Decide(focus, None, StartupCommandWait.Limit + tick));
        Assert.Equal(TimeSpan.FromSeconds(10), StartupCommandWait.Limit);
        // a character that is there on the last tick still runs
        Assert.Equal(StartupCommandStep.Run, StartupCommandWait.Decide(focus, new[] { "Fixture Alpha" }, StartupCommandWait.Limit));

        // nothing else waits: a profile, a toggle, a group cycle run on the first look whatever is running
        foreach (var other in new[]
                 {
                     new RemoteCommand(RemoteVerb.Profile, "Mining"), new RemoteCommand(RemoteVerb.ToggleThumbnails, ""),
                     new RemoteCommand(RemoteVerb.CycleGroup, "Fleet"), new RemoteCommand(RemoteVerb.FocusMode, ""),
                 })
            Assert.Equal(StartupCommandStep.Run, StartupCommandWait.Decide(other, None, TimeSpan.Zero));
    }

    /// <summary>IDEAS P130 (b), the review's addition: --mute and --unmute name a character as --focus does, and a first start
    /// meets the same gap (the thumbnail does not exist yet, so the runner would answer NotFound and nobody would be told).</summary>
    [Fact]
    public void AFirstStartsMuteAndUnmute_WaitForTheCharacter_AsFocusDoes()
    {
        var tick = TimeSpan.FromMilliseconds(500);
        foreach (var verb in new[] { RemoteVerb.Mute, RemoteVerb.Unmute })
        {
            var command = new RemoteCommand(verb, "Fixture Alpha");
            Assert.Equal(StartupCommandStep.Wait, StartupCommandWait.Decide(command, None, TimeSpan.Zero));
            Assert.Equal(StartupCommandStep.Wait, StartupCommandWait.Decide(command, None, StartupCommandWait.Limit - tick));
            Assert.Equal(StartupCommandStep.Run, StartupCommandWait.Decide(command, new[] { "fixture alpha" }, tick));
            Assert.Equal(StartupCommandStep.Drop, StartupCommandWait.Decide(command, None, StartupCommandWait.Limit));
        }
    }

    /// <summary>IDEAS P130 (b), the review's addition: the held start-up command is handed out once. The start-up step looks first,
    /// then the 500 ms tick looks again and again (and goes on looking after the command has gone): a command that ran is gone, one
    /// that was dropped does not come back when its character shows up later.</summary>
    [Fact]
    public void TheStartupCommand_RunsExactlyOnce_AcrossTheStepAndTheTicks()
    {
        var tick = TimeSpan.FromMilliseconds(500);
        var focus = new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha");
        var there = new[] { "fixture alpha" };

        // the character arrives on the third look; every later look finds nothing to run
        RemoteCommand? held = focus;
        var ran = new List<RemoteCommand>();
        void Look(IEnumerable<string> running, int tickNumber)
        {
            if (StartupCommandWait.Take(ref held, running, tick * tickNumber) is { } command) ran.Add(command);
        }
        Look(None, 0);
        Look(None, 1);
        Assert.Empty(ran);
        Assert.Equal(focus, held);                       // still held while it waits
        for (int i = 2; i < 60; i++) Look(there, i);
        Assert.Equal(focus, Assert.Single(ran));
        Assert.Null(held);

        // a command that needs no wait runs at the step's look and not again on the ticks
        held = new RemoteCommand(RemoteVerb.Profile, "Mining");
        ran.Clear();
        for (int i = 0; i < 20; i++) Look(None, i);
        Assert.Equal(new RemoteCommand(RemoteVerb.Profile, "Mining"), Assert.Single(ran));

        // dropped at the limit: the character showing up afterwards does not bring it back
        held = focus;
        ran.Clear();
        Look(None, (int)(StartupCommandWait.Limit / tick));
        Assert.Null(held);
        Look(there, (int)(StartupCommandWait.Limit / tick) + 1);
        Assert.Empty(ran);

        // nothing held: nothing to hand out
        Assert.Null(StartupCommandWait.Take(ref held, there, TimeSpan.Zero));
    }

    [Fact]
    public void ASecondStart_ForwardsItsCommand_OrRefusesIt_WithoutAsking()
    {
        var sent = new List<RemoteCommand>();
        RemoteOutcome Send(RemoteCommand c) { sent.Add(c); return RemoteOutcome.NotFound; }
        Assert.Null(RemoteCommandLine.Forward(System.Array.Empty<string>(), Send));                       // no command: the old note
        Assert.Equal(RemoteOutcome.Refused, RemoteCommandLine.Forward(new[] { "--quit" }, Send));
        Assert.Empty(sent);
        Assert.Equal(RemoteOutcome.NotFound, RemoteCommandLine.Forward(new[] { "--focus", "Fixture Alpha" }, Send));
        Assert.Equal(new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha"), sent.Single());
        Assert.Equal((0, 1, 2, 3), ((int)RemoteOutcome.Done, (int)RemoteOutcome.Refused, (int)RemoteOutcome.NotFound, (int)RemoteOutcome.NotReachable));
    }

    /// <summary>Plan 39 fix round 1: a second start says commands are off when nothing took the command (hello not asked), or when
    /// a valid command was Refused and hello does not answer Done with commands=on. Done, NotFound and a command line that is no
    /// command never ask hello and never say it.</summary>
    [Fact]
    public void SaysCommandsOff_NotReachable_OrRefusedWithoutCommandsOnInHello()
    {
        int asked = 0;
        Func<QueryReply> Hello(QueryReply reply) => () => { asked++; return reply; };
        var focus = new[] { "--focus", "Fixture Alpha" };
        var on = new QueryReply(RemoteOutcome.Done, PairingHello.Lines(true, "ready"));
        var off = new QueryReply(RemoteOutcome.Done, PairingHello.Lines(false, "ready"));

        Assert.True(RemoteCommandLine.SaysCommandsOff(focus, RemoteOutcome.NotReachable, Hello(on)));
        Assert.Equal(0, asked);                                                                              // no pipe: nobody to ask
        foreach (var outcome in new[] { RemoteOutcome.Done, RemoteOutcome.NotFound })
            Assert.False(RemoteCommandLine.SaysCommandsOff(focus, outcome, Hello(off)));
        Assert.False(RemoteCommandLine.SaysCommandsOff(new[] { "--nope" }, RemoteOutcome.Refused, Hello(off)));   // a typo, not the gate
        Assert.Equal(0, asked);

        Assert.False(RemoteCommandLine.SaysCommandsOff(focus, RemoteOutcome.Refused, Hello(on)));            // commands on: refused for another reason
        Assert.True(RemoteCommandLine.SaysCommandsOff(focus, RemoteOutcome.Refused, Hello(off)));            // the gate refused it
        Assert.True(RemoteCommandLine.SaysCommandsOff(focus, RemoteOutcome.Refused, Hello(QueryReply.Refused)));       // no seam / older MultiPreview
        Assert.True(RemoteCommandLine.SaysCommandsOff(focus, RemoteOutcome.Refused, Hello(QueryReply.NotReachable)));  // unanswered
        Assert.True(RemoteCommandLine.SaysCommandsOff(focus, RemoteOutcome.Refused,
            Hello(new QueryReply(RemoteOutcome.NotFound, new[] { "commands=on" }))));                          // only a Done counts
        Assert.Equal(5, asked);
    }

    // ── IDEAS P126: query verbs ─────────────────────────────────────────────────────────────

    private static readonly (RemoteVerb Verb, string Word)[] Queries =
    {
        (RemoteVerb.ListCharacters, "list-characters"), (RemoteVerb.ListGroups, "list-groups"),
        (RemoteVerb.ListProfiles, "list-profiles"), (RemoteVerb.State, "state"), (RemoteVerb.LiveState, "live-state"),
        // Plan 39 Ruling 20: hello and the two lists are queries too; pair is not (its reply is one byte)
        (RemoteVerb.Hello, "hello"), (RemoteVerb.ListCommands, "list-commands"), (RemoteVerb.ListAlertTypes, "list-alert-types"),
    };

    /// <summary>Plan 39 Ruling 20: the four words are appended, pipe-only (no switch, no name), round-trip on the pipe exactly,
    /// never come from a command line, and only pair is not a query. Neither runner ever runs hello or pair: the server hands
    /// them to the pairing seam.</summary>
    [Fact]
    public void ThePairingAndListWords_ArePipeOnly_RoundTrip_AndOnlyPairIsNotAQuery()
    {
        var words = new[]
        {
            (RemoteVerb.Hello, "hello", true), (RemoteVerb.Pair, "pair", false),
            (RemoteVerb.ListCommands, "list-commands", true), (RemoteVerb.ListAlertTypes, "list-alert-types", true),
        };
        var all = System.Enum.GetValues<RemoteVerb>();
        Assert.Equal(words.Select(w => w.Item1).ToArray(), all[^4..]);                     // appended: no older verb changes its value
        foreach (var (verb, word, query) in words)
        {
            var command = new RemoteCommand(verb, "");
            Assert.Equal(query, RemoteCommand.IsQuery(verb));
            Assert.Equal("", RemoteCommand.SwitchOf(verb));
            Assert.Equal(word, RemoteCommand.WordOf(verb));
            Assert.False(RemoteCommand.TakesName(verb));
            Assert.False(command.TakesTheFront);
            Assert.Equal(word + "\n", Encoding.UTF8.GetString(command.ToMessage()));
            Assert.Equal(command, RemoteCommand.FromMessage(command.ToMessage()));
            Assert.Null(RemoteCommand.FromMessage(Encoding.UTF8.GetBytes(word + "\nFixture Alpha")));
            Assert.Null(Args("--" + word));
            Assert.Null(Args(word));
        }
        foreach (var args in all.Select(RemoteCommand.SwitchOf).Where(s => s.Length > 0)
                     .SelectMany(s => new[] { new[] { s }, new[] { s, "Fixture Alpha" } }))
            Assert.DoesNotContain(RemoteCommand.FromArgs(args)?.Verb, words.Select(w => (RemoteVerb?)w.Item1));

        var parts = new Parts();
        var run = parts.Runner(withNewSeams: true);
        foreach (var (verb, _, _) in words) Assert.Equal(RemoteOutcome.Refused, run.Run(new RemoteCommand(verb, "")));
        Assert.Empty(parts.Calls);
        var queries = new QueryParts();
        foreach (var verb in new[] { RemoteVerb.Hello, RemoteVerb.Pair })
            Assert.Equal(RemoteOutcome.Refused, queries.Runner().Query(new RemoteCommand(verb, "")).Outcome);
        Assert.Equal(0, queries.Reads);
    }

    /// <summary>Ruling 5: a query verb is on the pipe's list only. No switch (so a second start cannot send it and the buttons
    /// never list it), no name, and an empty argument matches no switch.</summary>
    [Fact]
    public void TheQueryVerbs_ArePipeOnly_NoSwitchNoName_AndTheirWordsAreExact()
    {
        foreach (var (verb, word) in Queries)
        {
            var command = new RemoteCommand(verb, "");
            Assert.True(RemoteCommand.IsQuery(verb));
            Assert.Equal("", RemoteCommand.SwitchOf(verb));
            Assert.Equal(word, RemoteCommand.WordOf(verb));
            Assert.False(RemoteCommand.TakesName(verb));
            Assert.False(command.SwitchesAClient);
            Assert.Equal(word + "\n", Encoding.UTF8.GetString(command.ToMessage()));
            Assert.Equal(command, RemoteCommand.FromMessage(Encoding.UTF8.GetBytes(word + "\n")));
            Assert.Null(RemoteCommand.FromMessage(Encoding.UTF8.GetBytes(word + "\nnow")));                    // takes no name
            Assert.Null(RemoteCommand.FromMessage(Encoding.UTF8.GetBytes(word.ToUpperInvariant() + "\n")));   // pipe words are exact
            Assert.Null(Args("--" + word));                                                                    // no command-line form at all
            Assert.Null(Args(word));
            Assert.Null(Args("--" + word, "x"));
        }
        Assert.Null(Args(""));                       // a verb with no switch must not match an empty argument
        Assert.Null(Args("", "Fixture Alpha"));
        Assert.Equal(Queries.Length, System.Enum.GetValues<RemoteVerb>().Count(RemoteCommand.IsQuery));
        Assert.False(RemoteCommand.IsQuery((RemoteVerb)99));
        Assert.False(RemoteCommand.IsQuery(RemoteVerb.Focus));
        Assert.False(RemoteCommand.IsQuery(RemoteVerb.DoNotDisturb));
    }

    /// <summary>Ruling 5: a query verb handed to the runner of commands is refused and nothing is touched.</summary>
    [Fact]
    public void TheCommandRunner_RefusesAQueryVerb_AndTouchesNothing()
    {
        var parts = new Parts();
        var run = parts.Runner();
        foreach (var (verb, _) in Queries) Assert.Equal(RemoteOutcome.Refused, run.Run(new RemoteCommand(verb, "")));
        Assert.Empty(parts.Calls);
        Assert.False(parts.DndOn);
        Assert.False(parts.FocusOn);
    }

    private sealed class QueryParts
    {
        public int Reads;
        public string[] RunningNames = { "Fixture Alpha", "Fixture Bravo" };
        public string[] ProfileNames = { "Default", "Mining" };
        public string[] GroupNames = { "Miners", "Haulers" };
        public bool DndOn, FocusOn, ThumbnailsHidden;
        public RemoteQueryRunner Runner() => new()
        {
            Running = () => { Reads++; return RunningNames; },
            Profiles = () => { Reads++; return ProfileNames; },
            Groups = () => { Reads++; return GroupNames; },
            IsDoNotDisturbOn = () => { Reads++; return DndOn; },
            IsFocusModeOn = () => { Reads++; return FocusOn; },
            AreThumbnailsHidden = () => { Reads++; return ThumbnailsHidden; },
        };
    }

    [Fact]
    public void TheListQueries_AnswerWhatExists_InTheOrderGiven()
    {
        var parts = new QueryParts();
        var run = parts.Runner();
        var characters = run.Query(new RemoteCommand(RemoteVerb.ListCharacters, ""));
        Assert.Equal(RemoteOutcome.Done, characters.Outcome);
        Assert.Equal(new[] { "Fixture Alpha", "Fixture Bravo" }, characters.Lines);
        Assert.Equal(new[] { "Miners", "Haulers" }, run.Query(new RemoteCommand(RemoteVerb.ListGroups, "")).Lines);
        Assert.Equal(new[] { "Default", "Mining" }, run.Query(new RemoteCommand(RemoteVerb.ListProfiles, "")).Lines);
        parts.RunningNames = System.Array.Empty<string>();
        var none = run.Query(new RemoteCommand(RemoteVerb.ListCharacters, ""));
        Assert.Equal(RemoteOutcome.Done, none.Outcome);                                            // nobody running is an answer, not a failure
        Assert.Empty(none.Lines);
    }

    /// <summary>Ruling 5: the state is three lines of protocol words, English literals, one fact each; each follows its own part.</summary>
    [Fact]
    public void TheStateQuery_SaysThreeThings_InProtocolWords_EachFromItsOwnPart()
    {
        var parts = new QueryParts();
        var run = parts.Runner();
        var state = new RemoteCommand(RemoteVerb.State, "");
        Assert.Equal(new[] { "do-not-disturb=off", "focus-mode=off", "thumbnails=shown" }, run.Query(state).Lines);
        parts.DndOn = true;
        Assert.Equal(new[] { "do-not-disturb=on", "focus-mode=off", "thumbnails=shown" }, run.Query(state).Lines);
        parts.DndOn = false;
        parts.FocusOn = true;
        Assert.Equal(new[] { "do-not-disturb=off", "focus-mode=on", "thumbnails=shown" }, run.Query(state).Lines);
        parts.FocusOn = false;
        parts.ThumbnailsHidden = true;
        Assert.Equal(new[] { "do-not-disturb=off", "focus-mode=off", "thumbnails=hidden" }, run.Query(state).Lines);
        Assert.Equal(RemoteOutcome.Done, run.Query(state).Outcome);
    }

    [Fact]
    public void TheQueryRunner_RefusesAnythingThatIsNotAQuery_AndReadsNothing()
    {
        var parts = new QueryParts();
        var run = parts.Runner();
        foreach (var verb in System.Enum.GetValues<RemoteVerb>().Where(v => !RemoteCommand.IsQuery(v)).Append((RemoteVerb)99))
        {
            var reply = run.Query(new RemoteCommand(verb, RemoteCommand.TakesName(verb) ? "Fixture Alpha" : ""));
            Assert.Equal(RemoteOutcome.Refused, reply.Outcome);
            Assert.Empty(reply.Lines);
        }
        Assert.Equal(0, parts.Reads);
    }

    /// <summary>Ruling 5, framing out: two bytes of length, big-endian, then UTF-8 text, a line break after every line.</summary>
    [Fact]
    public void ThePayload_IsALengthInTwoBytesBigEndian_ThenUtf8Lines()
    {
        var frame = QueryPayload.Frame(new[] { "Fixture Alpha", "Fixture Bravo" });
        var text = Encoding.UTF8.GetBytes("Fixture Alpha\nFixture Bravo\n");
        Assert.Equal(28, text.Length);
        Assert.Equal(new byte[] { 0, 28 }.Concat(text).ToArray(), frame);
        Assert.Equal(new byte[] { 0, 0 }, QueryPayload.Frame(System.Array.Empty<string>()));       // nothing to say: a length of zero, still a payload
        var wide = QueryPayload.Frame(Enumerable.Range(0, 7).Select(i => "Fixture " + new string('é', 30) + i));
        int length = wide.Length - 2;
        Assert.True(length > 255);                                                                 // the high byte counts
        Assert.Equal(new byte[] { (byte)(length >> 8), (byte)(length & 0xFF) }, wide[..2]);
    }

    /// <summary>Ruling 5, framing in: the text read back is the lines that went out, and bad UTF-8 is no payload.</summary>
    [Fact]
    public void ThePayload_ReadsBackWhatWentOut_AndRefusesBadText()
    {
        var names = new[] { "Fixture Alpha", "Fixture é€ Bravo", "Fixture 𝒞harlie" };
        Assert.Equal(names, QueryPayload.Parse(QueryPayload.Frame(names).AsSpan(2)));
        Assert.Empty(QueryPayload.Parse(System.ReadOnlySpan<byte>.Empty)!);
        Assert.Null(QueryPayload.Parse(new byte[] { 0x46, 0xFF, 0xFE, 0x0A }));                    // not UTF-8
    }

    /// <summary>Ruling 5, the cap: 4,096 bytes of text at most, cut at a whole line, the lines before it kept in order. A 62-byte
    /// name with its line break is 63 bytes: 65 fit (4,095), and a cut mid-line would show as a 66th, broken, line.</summary>
    [Fact]
    public void ThePayload_IsCutAtAWholeLine_WithinTheCap()
    {
        Assert.Equal(4096, QueryPayload.MaxBytes);
        var names = Enumerable.Range(0, 100).Select(i => ("N" + i.ToString("D3")).PadRight(62, 'x')).ToList();
        var frame = QueryPayload.Frame(names);
        Assert.Equal(65 * 63, frame.Length - 2);
        Assert.Equal(new byte[] { (byte)(65 * 63 >> 8), (byte)(65 * 63 & 0xFF) }, frame[..2]);
        Assert.Equal(names.Take(65), QueryPayload.Parse(frame.AsSpan(2)));

        // lines that fill the cap exactly stay (64 x 64 bytes = 4,096); the next one goes
        var exact = Enumerable.Range(0, 64).Select(i => ("M" + i.ToString("D2")).PadRight(63, 'x')).ToList();
        Assert.Equal(4096, QueryPayload.Frame(exact).Length - 2);
        var over = QueryPayload.Frame(exact.Append("one more"));
        Assert.Equal(4096, over.Length - 2);
        Assert.Equal(exact, QueryPayload.Parse(over.AsSpan(2)));

        // three-byte characters: never a character cut in two (the strict reader would refuse it)
        var euro = Enumerable.Range(0, 60).Select(i => ("E" + i.ToString("D2")).PadRight(62, '€')).ToList();
        var euroFrame = QueryPayload.Frame(euro);
        Assert.InRange(euroFrame.Length - 2, 1, 4096);
        var back = QueryPayload.Parse(euroFrame.AsSpan(2))!;
        Assert.True(back.Count is > 0 and < 60);
        Assert.Equal(euro.Take(back.Count), back);
    }

    /// <summary>A missing name (null) is left out, never written as a bare line break: it would read back as nothing, and a
    /// frame must carry only lines a command could.</summary>
    [Fact]
    public void ThePayload_LeavesOutAMissingName_NotABareLineBreak()
    {
        var frame = QueryPayload.Frame(new[] { "Fixture Alpha", null!, "Fixture Bravo" });
        Assert.Equal(Encoding.UTF8.GetBytes("Fixture Alpha\nFixture Bravo\n").Length, frame.Length - 2);
        Assert.Equal(new[] { "Fixture Alpha", "Fixture Bravo" }, QueryPayload.Parse(frame.AsSpan(2)));
        Assert.Equal(new byte[] { 0, 0 }, QueryPayload.Frame(new string[] { null! }));           // nothing else: an empty payload, not a bare line break
    }

    /// <summary>Ruling 5: a name that Clean would refuse is left out of the payload (a command could not carry it either); the
    /// others keep their order.</summary>
    [Fact]
    public void ThePayload_LeavesOutANameCleanWouldRefuse()
    {
        var longest = new string('a', RemoteCommand.MaxArgumentLength);
        var lines = new[]
        {
            "Fixture Alpha", "Fixture" + char.ConvertFromUtf32(7) + "Bad", new string('a', RemoteCommand.MaxArgumentLength + 1), "--flag", " padded",
            "Fixture" + (char)0xD800, "Two\nLines", "", "Fixture Bravo", longest,
        };
        Assert.Equal(new[] { "Fixture Alpha", "Fixture Bravo", longest }, QueryPayload.Parse(QueryPayload.Frame(lines).AsSpan(2)));
    }

    // ── Plan 39 (Task 3): list-commands ──

    private static IEnumerable<RemoteVerb> AllVerbs => System.Enum.GetValues<RemoteVerb>();

    /// <summary>The argument a command needs is the one the allow-list says it takes, no more: a verb is never offered with a name
    /// it does not take, and never without the one it does.</summary>
    [Fact]
    public void ArgumentKind_MatchesTakesName()
    {
        foreach (var verb in AllVerbs)
            Assert.Equal(RemoteCommand.TakesName(verb), RemoteCommand.ArgumentKind(verb) != ArgumentKind.None);
        Assert.Equal(ArgumentKind.Character, RemoteCommand.ArgumentKind(RemoteVerb.Focus));
        Assert.Equal(ArgumentKind.Character, RemoteCommand.ArgumentKind(RemoteVerb.Mute));
        Assert.Equal(ArgumentKind.Character, RemoteCommand.ArgumentKind(RemoteVerb.Unmute));
        Assert.Equal(ArgumentKind.Character, RemoteCommand.ArgumentKind(RemoteVerb.Mute30));
        Assert.Equal(ArgumentKind.Group, RemoteCommand.ArgumentKind(RemoteVerb.CycleGroup));
        Assert.Equal(ArgumentKind.Group, RemoteCommand.ArgumentKind(RemoteVerb.CycleGroupBack));
        Assert.Equal(ArgumentKind.Profile, RemoteCommand.ArgumentKind(RemoteVerb.Profile));
        Assert.Equal(ArgumentKind.None, RemoteCommand.ArgumentKind(RemoteVerb.Hello));
        Assert.Equal(ArgumentKind.None, RemoteCommand.ArgumentKind((RemoteVerb)99));
    }

    [Fact]
    public void CommandLines_EverySwitchVerbOnce_NoQueries_PlaceholderReplaced()
    {
        var lines = RemoteCommand.CommandLines(v => v == RemoteVerb.Focus ? "Bring {0} to the front" : "Do " + RemoteCommand.WordOf(v));
        var withSwitch = AllVerbs.Where(v => RemoteCommand.SwitchOf(v) != "").ToList();
        Assert.Equal(withSwitch.Count, lines.Count);
        Assert.Equal(withSwitch.Select(v => RemoteCommand.WordOf(v) + "|"), lines.Select(l => l[..(l.IndexOf('|') + 1)]));   // once each, in the allow-list's order
        Assert.Equal("focus|c|Bring … to the front", lines[0]);                                                    // {0} is replaced, not left for the plugin
        Assert.Contains("cycle|g|Do cycle", lines);
        Assert.Contains("cycle-back|g|Do cycle-back", lines);
        Assert.Contains("profile|p|Do profile", lines);
        Assert.Contains("mute-30|c|Do mute-30", lines);
        Assert.Contains("toggle-thumbnails|n|Do toggle-thumbnails", lines);
        Assert.DoesNotContain(lines, l => l.Contains("{0}"));
        // the pipe-only words are no commands, whatever the label function would say
        foreach (var word in new[] { "hello", "pair", "list-characters", "list-groups", "list-profiles", "state", "live-state", "list-commands", "list-alert-types" })
            Assert.DoesNotContain(lines, l => l.StartsWith(word + "|"));
        Assert.All(lines, l => Assert.True(RemoteCommand.IsCommandLine(l), l));
    }

    [Fact]
    public void CommandLines_LeavesOutALabelTheGuardRefuses_NeverCutsIt()
    {
        var bad = new Dictionary<RemoteVerb, string>
        {
            [RemoteVerb.Focus] = "Bring|front", [RemoteVerb.Mute] = "", [RemoteVerb.Unmute] = "two\nlines", [RemoteVerb.CycleAll] = " padded ",
            [RemoteVerb.Profile] = new string('x', RemoteCommand.MaxLabelLength + 1), [RemoteVerb.NameBar] = "Bell\u0007",
        };
        var lines = RemoteCommand.CommandLines(v => bad.TryGetValue(v, out var text) ? text : "Do " + RemoteCommand.WordOf(v));
        Assert.Equal(AllVerbs.Count(v => RemoteCommand.SwitchOf(v) != "") - bad.Count, lines.Count);
        foreach (var verb in bad.Keys) Assert.DoesNotContain(lines, l => l.StartsWith(RemoteCommand.WordOf(verb) + "|"));
        Assert.All(lines, l => Assert.True(RemoteCommand.IsCommandLine(l), l));
    }

    [Fact]
    public void IsCommandLine_OnlyAllowListedWordsWithTheirOwnKind()
    {
        Assert.True(RemoteCommand.IsCommandLine("focus|c|Bring … to the front"));
        Assert.True(RemoteCommand.IsCommandLine("cycle|g|Cycle …"));
        Assert.True(RemoteCommand.IsCommandLine("profile|p|Switch to …"));
        Assert.True(RemoteCommand.IsCommandLine("mute-30|c|Mute … for 30 minutes"));
        Assert.True(RemoteCommand.IsCommandLine("do-not-disturb|n|Toggle do not disturb"));

        Assert.False(RemoteCommand.IsCommandLine(null));
        Assert.False(RemoteCommand.IsCommandLine(""));
        foreach (var word in new[] { "hello", "pair", "list-characters", "list-groups", "list-profiles", "state", "live-state", "list-commands", "list-alert-types" })
            Assert.False(RemoteCommand.IsCommandLine(word + "|n|Label"), word);                 // a word with no switch is not a command
        Assert.False(RemoteCommand.IsCommandLine("quit|n|Quit"));                               // not on the list
        Assert.False(RemoteCommand.IsCommandLine("Focus|c|Bring"));
        Assert.False(RemoteCommand.IsCommandLine("focus|n|Bring"));                             // the wrong kind for the word
        Assert.False(RemoteCommand.IsCommandLine("do-not-disturb|c|Toggle"));
        Assert.False(RemoteCommand.IsCommandLine("focus|x|Bring"));                             // not a kind letter
        Assert.False(RemoteCommand.IsCommandLine("focus|cc|Bring"));
        Assert.False(RemoteCommand.IsCommandLine("focus|c|"));                                  // no label
        Assert.False(RemoteCommand.IsCommandLine("focus|c"));
        Assert.False(RemoteCommand.IsCommandLine("focus|c|Bring|front"));                       // four fields
        Assert.False(RemoteCommand.IsCommandLine("focus|c|Bring\nfront"));
        Assert.False(RemoteCommand.IsCommandLine("focus|c|Bring\u0000front"));
        Assert.False(RemoteCommand.IsCommandLine("focus|c|Bring\u200Efront"));
        Assert.False(RemoteCommand.IsCommandLine("focus|c|Bring \uD800"));
        Assert.False(RemoteCommand.IsCommandLine("focus|c| Bring"));
        Assert.False(RemoteCommand.IsCommandLine("focus|c|" + new string('x', RemoteCommand.MaxLabelLength + 1)));
        Assert.True(RemoteCommand.IsCommandLine("focus|c|" + new string('x', RemoteCommand.MaxLabelLength)));
        var wide = new string('中', RemoteCommand.MaxLabelLength);                          // inside the character cap, over the 200-byte line cap
        Assert.False(RemoteCommand.IsCommandLine("toggle-thumbnails|n|" + wide));
    }

    /// <summary>The real catalogs, all nine languages: every switch verb keeps its line (no label the guard refuses) and the whole
    /// reply fits the payload cap, so the plugin never gets half a list.</summary>
    [Fact]
    public void CommandLines_NineLanguageCatalogs_KeepEveryVerb_InsideThePayloadCap()
    {
        int wanted = AllVerbs.Count(v => RemoteCommand.SwitchOf(v) != "");
        foreach (var language in new[] { "en", "de", "fr", "es", "it", "ru", "zh", "ja", "ko" })
        {
            var strings = TestStrings.Load(language);
            var lines = RemoteCommand.CommandLines(v => strings["L.Cmd." + RemoteCommand.WordOf(v)]);
            Assert.True(wanted == lines.Count, language + " dropped " + (wanted - lines.Count) + " label(s): " +
                string.Join(", ", AllVerbs.Where(v => RemoteCommand.SwitchOf(v) != "" && !lines.Any(l => l.StartsWith(RemoteCommand.WordOf(v) + "|"))).Select(RemoteCommand.WordOf)));
            var frame = QueryPayload.Frame(lines, RemoteCommand.IsCommandLine);
            Assert.Equal(lines.Sum(l => Encoding.UTF8.GetByteCount(l) + 1), (frame[0] << 8) | frame[1]);
            Assert.True(frame.Length - 2 <= QueryPayload.MaxBytes, language + " " + (frame.Length - 2));
        }
    }

    [Fact]
    public void TheQueryRunner_AnswersTheTwoLists_FromItsParts_OrRefuses()
    {
        static RemoteQueryRunner Runner(Func<IReadOnlyList<string>>? commands, Func<IReadOnlyList<string>>? alertTypes) => new()
        {
            Running = () => System.Array.Empty<string>(), Profiles = () => System.Array.Empty<string>(), Groups = () => System.Array.Empty<string>(),
            IsDoNotDisturbOn = () => false, IsFocusModeOn = () => false, AreThumbnailsHidden = () => false,
            Commands = commands, AlertTypes = alertTypes,
        };
        var bare = Runner(null, null);
        Assert.Equal(RemoteOutcome.Refused, bare.Query(new RemoteCommand(RemoteVerb.ListCommands, "")).Outcome);
        Assert.Equal(RemoteOutcome.Refused, bare.Query(new RemoteCommand(RemoteVerb.ListAlertTypes, "")).Outcome);
        var runner = Runner(() => new[] { "focus|c|Bring" }, () => new[] { "attack|Under attack" });
        Assert.Equal(new[] { "focus|c|Bring" }, runner.Query(new RemoteCommand(RemoteVerb.ListCommands, "")).Lines);
        Assert.Equal(new[] { "attack|Under attack" }, runner.Query(new RemoteCommand(RemoteVerb.ListAlertTypes, "")).Lines);
        Assert.Equal(RemoteOutcome.Done, runner.Query(new RemoteCommand(RemoteVerb.ListAlertTypes, "")).Outcome);
    }
}
