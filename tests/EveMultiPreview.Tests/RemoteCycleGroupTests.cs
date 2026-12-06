using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P129 (cycle note): <c>--cycle</c> and <c>--cycle-back</c> step through the groups as the Groups page has them
/// (MergedGroups), not only the groups that have keys: a group with a colour and no key is cycled too, and a group with
/// both goes key members first, then the colour-only ones. App's RunCommand finds the group with <c>FocusMode.Groups</c>
/// (pinned as source in CommandLineAppTests); this test runs the same lookup over real settings.</summary>
public class RemoteCycleGroupTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    /// <summary>The runner as App builds it for the cycle: the group names and, for the group asked for, its members.</summary>
    private RemoteCommandRunner Runner(List<(string Group, string[] Members, bool Forward)> handed) => new()
    {
        Running = () => Array.Empty<string>(),
        Profiles = () => Array.Empty<string>(),
        Focus = _ => { },
        SwitchProfile = _ => { },
        ToggleThumbnails = () => { },
        ToggleFocusMode = () => { },
        Groups = () => FocusMode.Groups(S).Select(g => g.Name),
        CycleGroup = (name, forward) =>
        {
            var group = FocusMode.Groups(S).FirstOrDefault(g => g.Name == name);
            if (group.Members != null) handed.Add((name, group.Members.ToArray(), forward));
        },
        CycleAll = _ => { },
        PreviousClient = () => { },
        LastAlert = () => { },
        CycleProfile = _ => { },
        DoNotDisturb = () => { },
        IsDoNotDisturbOn = () => false,
        IsFocusModeOn = () => false,
        SetAlertMute = (_, _) => { },
    };

    [Fact]
    public void Cycle_StepsThroughKeyGroupsColourOnlyGroupsAndMembersOfBoth()
    {
        // a colour-only group, a group with both halves (the colour half lists one more member), and a key-only group
        S.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Scouts", Color = "#FF0000", Members = new List<string> { "Fixture Scout 1", "Fixture Scout 2" } });
        S.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Fleet", Color = "#FFFFFF", Members = new List<string> { "Fixture Cee", "Fixture Bee" } });
        S.HotkeyGroups["Fleet"] = new HotkeyGroup { ForwardsHotkey = "F1", Characters = new List<string> { "Fixture Bee" } };
        S.HotkeyGroups["Miners"] = new HotkeyGroup { ForwardsHotkey = "F2", Characters = new List<string> { "Fixture Miner 1" } };

        var handed = new List<(string Group, string[] Members, bool Forward)>();
        var run = Runner(handed);
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.CycleGroup, "Scouts")));          // colour only: no key at all
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.CycleGroupBack, "scouts")));      // and ignoring case
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.CycleGroup, "Fleet")));
        Assert.Equal(RemoteOutcome.Done, run.Run(new RemoteCommand(RemoteVerb.CycleGroup, "Miners")));          // key only: no colour
        Assert.Equal(RemoteOutcome.NotFound, run.Run(new RemoteCommand(RemoteVerb.CycleGroup, "Nobody")));

        Assert.Equal(new[]
        {
            "forward Scouts: Fixture Scout 1, Fixture Scout 2",
            "back Scouts: Fixture Scout 1, Fixture Scout 2",         // the group's real name is handed on
            "forward Fleet: Fixture Bee, Fixture Cee",               // the key member first, then the colour-only one
            "forward Miners: Fixture Miner 1",
        }, handed.Select(h => (h.Forward ? "forward " : "back ") + h.Group + ": " + string.Join(", ", h.Members)).ToArray());
    }
}
