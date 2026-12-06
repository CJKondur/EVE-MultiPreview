using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #15: the command lines a button runs, and the shortcut files that hold them.</summary>
public class CommandLinesTests
{
    private const string Exe = @"C:\Fixture\EVE MultiPreview.exe";

    [Fact]
    public void ALine_IsTheQuotedProgram_TheSwitch_AndTheQuotedName()
    {
        Assert.Equal("\"" + Exe + "\" --focus \"Fixture Alpha\"", CommandLines.Line(Exe, new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha")));
        Assert.Equal("\"" + Exe + "\" --cycle-back \"Mining crew\"", CommandLines.Line(Exe, new RemoteCommand(RemoteVerb.CycleGroupBack, "Mining crew")));
        Assert.Equal("\"" + Exe + "\" --do-not-disturb", CommandLines.Line(Exe, new RemoteCommand(RemoteVerb.DoNotDisturb, "")));
        Assert.Equal("--focus \"Fixture Alpha\"", CommandLines.Arguments(new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha")));
        Assert.Equal("--do-not-disturb", CommandLines.Arguments(new RemoteCommand(RemoteVerb.DoNotDisturb, "")));
        Assert.Null(CommandLines.Arguments(new RemoteCommand(RemoteVerb.Focus, "Fixture \"Alpha\"")));
    }

    /// <summary>IDEAS P127: the four explicit lines are on offer, each reads back as its own command.</summary>
    [Fact]
    public void TheChoices_OfferTheFourExplicitOnOffLines()
    {
        var choices = CommandLines.Choices(Exe, new string[0], new string[0], new string[0]);
        foreach (var (verb, text) in new[]
                 {
                     (RemoteVerb.DoNotDisturbOn, "--do-not-disturb-on"), (RemoteVerb.DoNotDisturbOff, "--do-not-disturb-off"),
                     (RemoteVerb.FocusModeOn, "--focus-mode-on"), (RemoteVerb.FocusModeOff, "--focus-mode-off"),
                 })
        {
            var choice = Assert.Single(choices, c => c.Command.Verb == verb);
            Assert.Equal("\"" + Exe + "\" " + text, choice.Line);
            Assert.Equal(new RemoteCommand(verb, ""), RemoteCommand.FromArgs(new[] { text }));
        }
        Assert.Equal(22, choices.Count);   // the toggles keep theirs: nine of #15 without a name, four of P127, nine of Plan 38
    }

    /// <summary>Plan 38: the nine new nameless verbs are on offer, each as its own line; mute-30 is offered once per running
    /// character, right after that character's one-hour mute, and live-state (pipe-only) never.</summary>
    [Fact]
    public void Choices_IncludeTheNewNamelessVerbs_AndMute30PerRunningCharacter()
    {
        var bare = CommandLines.Choices(Exe, new string[0], new string[0], new string[0]);
        foreach (var (verb, text) in new[]
                 {
                     (RemoteVerb.OpenSettings, "--open-settings"), (RemoteVerb.OpenFleetBoard, "--open-fleet-board"),
                     (RemoteVerb.OpenAlertHistory, "--open-alert-history"), (RemoteVerb.NameBar, "--name-bar"),
                     (RemoteVerb.NameBarOn, "--name-bar-on"), (RemoteVerb.NameBarOff, "--name-bar-off"),
                     (RemoteVerb.MarkAlertsSeen, "--mark-alerts-seen"), (RemoteVerb.MinimizeClients, "--minimize-clients"),
                     (RemoteVerb.RestoreClients, "--restore-clients"),
                 })
        {
            var choice = Assert.Single(bare, c => c.Command.Verb == verb);
            Assert.Equal("\"" + Exe + "\" " + text, choice.Line);
        }
        Assert.DoesNotContain(bare, c => c.Command.Verb is RemoteVerb.Mute30 or RemoteVerb.LiveState);   // mute-30 needs a character

        var choices = CommandLines.Choices(Exe, new[] { "Fixture Alpha", "fixture alpha", "Fixture Bravo" }, new string[0], new string[0]);
        var mutes = choices.Where(c => c.Command.Verb == RemoteVerb.Mute30).ToList();
        Assert.Equal(2, mutes.Count);                                                  // a name once, ignoring case
        Assert.Equal("\"" + Exe + "\" --mute-30 \"Fixture Alpha\"", mutes[0].Line);
        Assert.Equal(new RemoteCommand(RemoteVerb.Mute30, "Fixture Bravo"), mutes[1].Command);
        int mute = choices.ToList().FindIndex(c => c.Command == new RemoteCommand(RemoteVerb.Mute, "Fixture Alpha"));
        Assert.Equal(new RemoteCommand(RemoteVerb.Mute30, "Fixture Alpha"), choices[mute + 1].Command);   // it follows the hour mute
        Assert.DoesNotContain(CommandLines.Choices(Exe, new string[0], new[] { "Mining" }, new[] { "Miners" }), c => c.Command.Verb == RemoteVerb.Mute30);
    }

    /// <summary>IDEAS P129: a running character has a focus line, a mute line and an unmute line; each reads back as its own
    /// command, and a character that is not running has none.</summary>
    [Fact]
    public void TheChoices_OfferAMuteAndAnUnmuteLine_PerRunningCharacter()
    {
        var choices = CommandLines.Choices(Exe, new[] { "Fixture Alpha" }, new[] { "Mining" }, new[] { "Miners" });
        var mute = Assert.Single(choices, c => c.Command.Verb == RemoteVerb.Mute);
        var unmute = Assert.Single(choices, c => c.Command.Verb == RemoteVerb.Unmute);
        Assert.Equal("\"" + Exe + "\" --mute \"Fixture Alpha\"", mute.Line);
        Assert.Equal("\"" + Exe + "\" --unmute \"Fixture Alpha\"", unmute.Line);
        Assert.Equal(new RemoteCommand(RemoteVerb.Mute, "Fixture Alpha"), RemoteCommand.FromArgs(new[] { "--mute", "Fixture Alpha" }));
        Assert.DoesNotContain(CommandLines.Choices(Exe, new string[0], new[] { "Mining" }, new[] { "Miners" }),
            c => c.Command.Verb is RemoteVerb.Mute or RemoteVerb.Unmute);
    }

    /// <summary>IDEAS P126, ruling 5: a query verb has no switch, so it has no line and no button can offer it.</summary>
    [Fact]
    public void AQueryVerb_HasNoLine_AndNoChoiceOffersIt()
    {
        foreach (var verb in new[] { RemoteVerb.ListCharacters, RemoteVerb.ListGroups, RemoteVerb.ListProfiles, RemoteVerb.State })
        {
            Assert.Null(CommandLines.Arguments(new RemoteCommand(verb, "")));
            Assert.Null(CommandLines.Line(Exe, new RemoteCommand(verb, "")));
        }
        Assert.DoesNotContain(CommandLines.Choices(Exe, new[] { "Fixture Alpha" }, new[] { "Mining" }, new[] { "Miners" }),
            c => RemoteCommand.IsQuery(c.Command.Verb));
    }

    /// <summary>Review Focus 1.</summary>
    [Fact]
    public void ANameThatCannotBeQuoted_GivesNoLine()
    {
        foreach (var bad in new[]
                 {
                     "Mining \"alts\"", "Mining\\", "Fixture" + char.ConvertFromUtf32(7), "", "   ", new string('a', RemoteCommand.MaxArgumentLength + 1), "--focus",
                 })
            Assert.Null(CommandLines.Line(Exe, new RemoteCommand(RemoteVerb.Profile, bad)));
        Assert.Null(CommandLines.Line(null, new RemoteCommand(RemoteVerb.DoNotDisturb, "")));
        Assert.Null(CommandLines.Line("", new RemoteCommand(RemoteVerb.DoNotDisturb, "")));
        Assert.Null(CommandLines.Line(Exe + "\"", new RemoteCommand(RemoteVerb.DoNotDisturb, "")));
        Assert.NotNull(CommandLines.Line(Exe, new RemoteCommand(RemoteVerb.Profile, "Mining \\ crew")));   // a backslash inside is fine
    }

    [Fact]
    public void TheChoices_ListEveryCommandOnce_AndEveryLineReadsBackAsItsCommand()
    {
        var choices = CommandLines.Choices(Exe, new[] { "Fixture Alpha", "fixture alpha", "Fixture Bravo" }, new[] { "Default", "Mining" }, new[] { "Miners" });
        Assert.Equal(22 + 2 + 6 + 2 + 2, choices.Count);                             // 22 without a name; 2 characters; their mute, mute-30 and unmute lines; 2 cycle lines; 2 profiles
        Assert.Equal(RemoteVerb.ToggleThumbnails, choices[0].Command.Verb);
        Assert.Equal(choices.Count, choices.Select(c => c.Line).Distinct().Count());
        foreach (var choice in choices)
        {
            Assert.Equal(CommandLines.Line(Exe, choice.Command), choice.Line);
            Assert.Equal(choice.Command, RemoteCommand.FromArgs(Split(choice.Line)));
        }
    }

    [Fact]
    public void TheChoices_LeaveOutANameWithNoLine()
    {
        var choices = CommandLines.Choices(Exe, new[] { "Fixture Alpha" }, new[] { "Mining \"alts\"", "Mining" }, new[] { "Haulers\\" });
        Assert.DoesNotContain(choices, c => c.Command.Argument.Contains('"') || c.Command.Argument.EndsWith('\\'));
        Assert.Contains(choices, c => c.Command == new RemoteCommand(RemoteVerb.Profile, "Mining"));
        Assert.Empty(CommandLines.Choices(null, new[] { "Fixture Alpha" }, new[] { "Mining" }, new[] { "Miners" }));
    }

    // The line as Windows' command-line rules split it (quoted parts, no escapes: no name here holds a quote).
    private static string[] Split(string line)
    {
        var parts = new List<string>();
        var current = new System.Text.StringBuilder();
        bool quoted = false, any = false;
        foreach (var c in line)
        {
            if (c == '"') { quoted = !quoted; any = true; }
            else if (c == ' ' && !quoted) { if (any) parts.Add(current.ToString()); current.Clear(); any = false; }
            else { current.Append(c); any = true; }
        }
        if (any) parts.Add(current.ToString());
        return parts.Skip(1).ToArray();                                               // the program is the first part
    }

    [Fact]
    public void AShortcut_PointsAtTheProgram_WithTheArguments_AndNeverThrows()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "button.lnk");
        Sta.Run(() =>
        {
            Assert.True(ShortcutFile.Create(path, Exe, "--focus \"Fixture Alpha\""));
            var shell = System.Activator.CreateInstance(System.Type.GetTypeFromProgID("WScript.Shell")!)!;
            dynamic link = ((dynamic)shell).CreateShortcut(path);
            Assert.Equal(Exe, (string)link.TargetPath);
            Assert.Equal("--focus \"Fixture Alpha\"", (string)link.Arguments);
            Assert.Equal(@"C:\Fixture", (string)link.WorkingDirectory);
        });
        Assert.False(ShortcutFile.Create(Path.Combine(dir.Path, "no-such-folder", "x.lnk"), Exe, ""));
        Assert.False(ShortcutFile.Create("", Exe, ""));
    }

    [Fact]
    public void TheFileName_NeverHoldsACharacterWindowsRefuses_AndIsShort()
    {
        Assert.Equal("EVE MultiPreview - Bring Fixture Alpha to the front.lnk", ShortcutFile.FileNameFor("Bring Fixture Alpha to the front"));
        Assert.Equal("EVE MultiPreview - abcdefghij.lnk", ShortcutFile.FileNameFor("a:b/c\\d*e?f\"g<h>i|j"));
        Assert.Equal("EVE MultiPreview command.lnk", ShortcutFile.FileNameFor("  "));
        Assert.True(ShortcutFile.FileNameFor(new string('x', 400)).Length <= 120);
        Assert.All(Path.GetInvalidFileNameChars(), c => Assert.DoesNotContain(c, ShortcutFile.FileNameFor("x" + c + "y")));
    }
}
