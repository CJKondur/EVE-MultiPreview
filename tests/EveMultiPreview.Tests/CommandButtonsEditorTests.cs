using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #15: App settings › General › Commands for buttons. The editor takes seams for the clipboard, the
/// shortcut writer and the sender, so no test touches the clipboard, a dialog, a file or the real pipe.</summary>
public class CommandButtonsEditorTests
{
    private const string Exe = @"C:\Fixture\EVE MultiPreview.exe";

    private sealed class Seams
    {
        public readonly List<string> Copied = new();
        public readonly List<(string Path, string Target, string Args)> Saved = new();
        public readonly List<RemoteCommand> Sent = new();
        public RemoteOutcome Outcome = RemoteOutcome.Done;
        public Task<RemoteOutcome>? Gate;
        public bool Elevated;
        public readonly List<(string Folder, IReadOnlyList<ButtonSpec> Specs)> Written = new();
        public readonly List<string> Opened = new();
        /// <summary>What the fake folder writer answers; null = every button written, in the folder it was handed.</summary>
        public Func<string, IReadOnlyList<ButtonSpec>, ButtonFolderResult>? Folder;
        /// <summary>The deferred re-enable of the button: runs at once, or waits in <see cref="Pending"/> while Hold is set (the
        /// real one waits for the input already queued).</summary>
        public bool Hold;
        public readonly List<Action> Pending = new();
        public CommandButtonsEditor Build(TestSettings t) => new(t.Ctx, () => Exe,
            text => { Copied.Add(text); return true; },
            (path, target, args, _) => { Saved.Add((path, target, args)); return true; },
            command => { Sent.Add(command); return Gate ?? Task.FromResult(Outcome); },
            () => Elevated,
            (folder, specs) =>
            {
                Written.Add((folder, specs));
                return Folder?.Invoke(folder, specs) ?? new ButtonFolderResult(folder, specs.Count, 0);
            },
            Opened.Add,
            action => { if (Hold) Pending.Add(action); else action(); });
    }

    /// <summary>The English catalog behind code-built text, so a toast can be compared with its real sentence.</summary>
    private static void WithEnglish(Action body)
    {
        var en = TestStrings.English();
        var before = LocalizationService.DetachedStrings;
        LocalizationService.DetachedStrings = key => en.TryGetValue(key, out var text) ? text : null;
        try { body(); }
        finally { LocalizationService.DetachedStrings = before; }
    }

    [Fact]
    public void TheCard_IsAlwaysShown_AndItsListOnlyWhileCommandsAreOn() => Sta.Run(() =>
    {
        var item = SettingsRegistry.Items.OfType<EditorItem>().Single(i => i.Id == CommandButtonsEditor.ItemId);
        Assert.Null(item.ShowIf);                                              // the card, with its one button, is always there
        using var t = new TestSettings();
        var editor = new Seams().Build(t);
        Assert.False(t.Ctx.S.AcceptCommands);
        Assert.False(editor.ListIsShown);                                      // the pick / copy / save / try list waits for the switch
        t.Ctx.S.AcceptCommands = true;
        editor.Refresh();
        Assert.True(editor.ListIsShown);
        t.Ctx.S.AcceptCommands = false;
        editor.Refresh();
        Assert.False(editor.ListIsShown);
        t.Ctx.S.AcceptCommands = true;
        var noProgram = new CommandButtonsEditor(t.Ctx, () => null, _ => true, (_, _, _, _) => true, _ => Task.FromResult(RemoteOutcome.Done));
        Assert.False(noProgram.ListIsShown);                                   // nothing to list without a program path
    });

    [Fact]
    public void TheCard_WritesNothingToTheSettings_AndHasItsHelp()
    {
        var item = SettingsRegistry.Items.OfType<EditorItem>().Single(i => i.Id == CommandButtonsEditor.ItemId);
        Assert.Empty(item.Binds);
        Assert.Equal("app.general", SettingsRegistry.PageOf(CommandButtonsEditor.ItemId)!.Id);
        var topic = HelpTopics.ForSetting(CommandButtonsEditor.ItemId)!;
        Assert.Equal(("app.general", "buttons"), (topic.PageId, topic.Id));
    }

    [Fact]
    public void TheChoices_AreTheFixedCommandsAndOnePerCharacterGroupAndProfile_AndEachHasItsLine() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Ctx.S.Profiles["Mining"] = new Profile();
        var editor = new Seams().Build(t);
        Assert.NotEmpty(editor.Choices);
        Assert.Contains(editor.Choices, c => c.Command.Verb == RemoteVerb.DoNotDisturb);
        foreach (var verb in new[] { RemoteVerb.DoNotDisturbOn, RemoteVerb.DoNotDisturbOff, RemoteVerb.FocusModeOn, RemoteVerb.FocusModeOff })
            Assert.Contains(editor.Choices, c => c.Command.Verb == verb);   // IDEAS P127
        Assert.Contains(editor.Choices, c => c.Command == new RemoteCommand(RemoteVerb.Profile, "Mining"));
        Assert.All(editor.Choices, c => Assert.Equal(CommandLines.Line(Exe, c.Command), c.Line));
        Assert.Equal("", editor.Line);                                        // nothing chosen: no line, and the buttons do nothing
        editor.Select(0);
        Assert.Equal(editor.Choices[0].Line, editor.Line);
    });

    [Fact]
    public void WithoutAProgramPath_ThereAreNoChoices_AndTheButtonsDoNothing() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var seams = new Seams();
        var editor = new CommandButtonsEditor(t.Ctx, () => null, text => { seams.Copied.Add(text); return true; },
            (p, a, b, _) => { seams.Saved.Add((p, a, b)); return true; }, c => { seams.Sent.Add(c); return Task.FromResult(RemoteOutcome.Done); });
        Assert.Empty(editor.Choices);
        editor.Select(0);
        editor.Copy();
        editor.SaveShortcut();
        Assert.True(editor.TryIt().IsCompletedSuccessfully);                  // nothing chosen: it returns at once
        Assert.Empty(seams.Copied);
        Assert.Empty(seams.Saved);
        Assert.Empty(seams.Sent);
        Assert.Empty(t.Host.Toasts);
    });

    [Fact]
    public void Refresh_KeepsTheChosenCommand_WhileItIsStillThere() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var editor = new Seams().Build(t);
        t.Ctx.S.Profiles["Mining"] = new Profile();
        editor.Refresh();
        int i = editor.Choices.ToList().FindIndex(c => c.Command == new RemoteCommand(RemoteVerb.Profile, "Mining"));
        Assert.True(i >= 0);
        editor.Select(i);
        t.Ctx.S.Profiles["PvP"] = new Profile();
        editor.Refresh();
        Assert.Equal(new RemoteCommand(RemoteVerb.Profile, "Mining"), editor.Selected!.Command);
        t.Ctx.S.Profiles.Remove("Mining");
        editor.Refresh();
        Assert.Null(editor.Selected);
        Assert.Equal("", editor.Line);
    });

    [Fact]
    public void Copy_SaveShortcut_AndTryIt_UseTheChosenCommand() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var seams = new Seams();
        var editor = seams.Build(t);
        editor.Copy();                                                         // nothing chosen yet
        Assert.Empty(seams.Copied);
        int i = editor.Choices.ToList().FindIndex(c => c.Command.Verb == RemoteVerb.LastAlert);
        editor.Select(i);
        editor.Copy();
        Assert.Equal(new[] { editor.Choices[i].Line }, seams.Copied);
        Assert.Equal(SettingsContext.Str("L.S.Cmd.Copied"), t.Host.Toasts.Last());
        t.Host.SaveFileAnswer = Path.Combine(t.Dir.Path, "x.lnk");
        editor.SaveShortcut();
        Assert.Equal((t.Host.SaveFileAnswer, Exe, "--last-alert"), seams.Saved.Single());
        Assert.Equal(SettingsContext.Str("L.S.Cmd.Saved"), t.Host.Toasts.Last());
        t.Host.SaveFileAnswer = null;                                          // the player cancelled
        editor.SaveShortcut();
        Assert.Single(seams.Saved);
    });

    [Fact]
    public void ACopyThatFails_AndAShortcutThatCannotBeSaved_SaySo() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var editor = new CommandButtonsEditor(t.Ctx, () => Exe, _ => false, (_, _, _, _) => false, _ => Task.FromResult(RemoteOutcome.Done));
        editor.Select(0);
        editor.Copy();
        Assert.Equal(SettingsContext.Str("L.S.Cmd.CopyFailed"), t.Host.Toasts.Last());
        t.Host.SaveFileAnswer = Path.Combine(t.Dir.Path, "x.lnk");
        editor.SaveShortcut();
        Assert.Equal(SettingsContext.Str("L.S.Cmd.SaveFailed"), t.Host.Toasts.Last());
    });

    /// <summary>Review Focus 4.</summary>
    [Fact]
    public void TryIt_NeverBlocksTheWindowsThread_AndSaysWhatCameOfIt()
    {
        Sta.Run(() =>
        {
            using var t = new TestSettings();
            var gate = new TaskCompletionSource<RemoteOutcome>();
            var seams = new Seams { Gate = gate.Task };
            var editor = seams.Build(t);
            editor.Select(0);
            var pending = editor.TryIt();
            Assert.False(pending.IsCompleted);                                     // it returned while the command is still out
            gate.SetResult(RemoteOutcome.NotFound);
            Assert.True(pending.IsCompletedSuccessfully);                          // the answer carried it on (no window thread to post to here)
            Assert.Equal(editor.Choices[0].Command, seams.Sent.Single());
            Assert.Equal(SettingsContext.Str(CommandButtonsEditor.ResultKey(RemoteOutcome.NotFound, closedToOrdinary: false)), t.Host.Toasts.Last());
        });
        var source = SourceText.Code("SettingsUi", "Pages", "CommandButtonsEditor.cs");
        Assert.Contains("await _send(", source);
        Assert.DoesNotContain(".GetAwaiter().GetResult()", source);
        Assert.DoesNotContain("CommandPipe.Send(", source);                        // only SendAsync: Send blocks the window's own thread
        Assert.DoesNotContain(".Wait(", source);
    }

    [Fact]
    public void ASenderThatThrows_IsNoAnswer() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var editor = new CommandButtonsEditor(t.Ctx, () => Exe, _ => true, (_, _, _, _) => true, _ => throw new IOException("fixture"), () => false);
        editor.Select(0);
        Assert.True(editor.TryIt().IsCompletedSuccessfully);                   // the throw was caught on the spot
        Assert.Equal(SettingsContext.Str(CommandButtonsEditor.ResultKey(RemoteOutcome.NotReachable, closedToOrdinary: false)), t.Host.Toasts.Last());
    });

    [Fact]
    public void EveryOutcome_HasItsSentence_AndTheClosedPipeHintOnlyForDoneAndNoAnswer()
    {
        var keys = new[] { RemoteOutcome.Done, RemoteOutcome.Refused, RemoteOutcome.NotFound, RemoteOutcome.NotReachable }
            .Select(o => CommandButtonsEditor.ResultKey(o, closedToOrdinary: false)).ToList();
        Assert.Equal(4, keys.Distinct().Count());
        // a pipe closed to ordinary programs: the editor's own send passes, a button's program may not, so Done and no answer say so
        Assert.NotEqual(CommandButtonsEditor.ResultKey(RemoteOutcome.Done, false), CommandButtonsEditor.ResultKey(RemoteOutcome.Done, true));
        Assert.NotEqual(CommandButtonsEditor.ResultKey(RemoteOutcome.NotReachable, false), CommandButtonsEditor.ResultKey(RemoteOutcome.NotReachable, true));
        Assert.NotEqual(CommandButtonsEditor.ResultKey(RemoteOutcome.Done, true), CommandButtonsEditor.ResultKey(RemoteOutcome.NotReachable, true));
        foreach (var o in new[] { RemoteOutcome.Refused, RemoteOutcome.NotFound })
            Assert.Equal(CommandButtonsEditor.ResultKey(o, false), CommandButtonsEditor.ResultKey(o, true));
    }

    /// <summary>The elevated MultiPreview's own pipe lets the editor's send in, so "Done" alone would be false comfort for a
    /// Stream Deck that is not elevated: the sentence changes exactly while the pipe is closed to ordinary programs.</summary>
    [Fact]
    public void TryIt_SaysDoneElevated_OnlyWhileTheElevatedPipeIsClosedToOrdinaryPrograms() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var seams = new Seams { Elevated = true };
        var editor = seams.Build(t);
        editor.Select(0);
        t.Ctx.S.AcceptCommandsUnelevated = false;
        editor.TryIt();
        Assert.Equal(SettingsContext.Str("L.S.Cmd.Result.DoneElevated"), t.Host.Toasts.Last());
        t.Ctx.S.AcceptCommandsUnelevated = true;                               // the second switch is on: the door is open to them
        editor.TryIt();
        Assert.Equal(SettingsContext.Str("L.S.Cmd.Result.Done"), t.Host.Toasts.Last());
        seams.Elevated = false;                                                // not elevated: nothing is closed
        t.Ctx.S.AcceptCommandsUnelevated = false;
        editor.TryIt();
        Assert.Equal(SettingsContext.Str("L.S.Cmd.Result.Done"), t.Host.Toasts.Last());
        seams.Elevated = true;
        seams.Outcome = RemoteOutcome.NotReachable;
        editor.TryIt();
        Assert.Equal(SettingsContext.Str("L.S.Cmd.Result.NotReachableElevated"), t.Host.Toasts.Last());
    });

    [Fact]
    public void TheLabel_PutsTheNameInTheEnglishSentence_AndANameIsNeverAFormat()
    {
        var en = TestStrings.English();
        var before = LocalizationService.DetachedStrings;
        LocalizationService.DetachedStrings = key => en.TryGetValue(key, out var text) ? text : null;
        try
        {
            Assert.Contains("Fixture {x}", CommandButtonsEditor.LabelOf(new RemoteCommand(RemoteVerb.Focus, "Fixture {x}")));
            Assert.Contains("Mining", CommandButtonsEditor.LabelOf(new RemoteCommand(RemoteVerb.Profile, "Mining")));
            Assert.Contains("Fixture {x}", CommandButtonsEditor.LabelOf(new RemoteCommand(RemoteVerb.Mute, "Fixture {x}")));     // IDEAS P129
            Assert.Contains("Fixture {x}", CommandButtonsEditor.LabelOf(new RemoteCommand(RemoteVerb.Unmute, "Fixture {x}")));
            Assert.False(string.IsNullOrWhiteSpace(CommandButtonsEditor.LabelOf(new RemoteCommand(RemoteVerb.DoNotDisturb, ""))));
        }
        finally { LocalizationService.DetachedStrings = before; }
    }

    // ---- Plan 38 Task 6: "Make Stream Deck buttons" and the one plain question -------------------------------------------

    [Fact]
    public void MakeButtons_CommandsOff_AsksOnce_YesTurnsOnAndWrites() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var seams = new Seams();
        var editor = seams.Build(t);
        Assert.False(t.Ctx.S.AcceptCommands);
        editor.MakeButtons();
        Assert.Equal(new[] { SettingsContext.Str("L.S.Cmd.Consent.Title") }, t.Host.Confirms);
        Assert.Equal(SettingsContext.Str("L.S.Cmd.Consent.Body"), t.Host.ConfirmBodies.Single());   // not elevated: the plain body
        Assert.True(t.Ctx.S.AcceptCommands);
        Assert.False(t.Ctx.S.AcceptCommandsUnelevated);                        // only an elevated MultiPreview needs the second switch
        Assert.Single(seams.Written);
        Assert.True(t.Timer.Armed);                                            // saved and followed through the normal settings path
        t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, t.Calls);
        Assert.True(t.Host.Reloads > 0);                                       // the switch below the card shows its new state
        Assert.True(editor.ListIsShown);
        editor.MakeButtons();                                                  // the second click: commands are on, nothing to ask
        Assert.Single(t.Host.Confirms);
        Assert.Equal(2, seams.Written.Count);
    });

    [Fact]
    public void MakeButtons_Declined_ChangesNothing_AndWritesNoFolder() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Host.ConfirmAnswer = false;
        var seams = new Seams { Elevated = true };
        var editor = seams.Build(t);
        editor.MakeButtons();
        Assert.Single(t.Host.Confirms);
        Assert.False(t.Ctx.S.AcceptCommands);
        Assert.False(t.Ctx.S.AcceptCommandsUnelevated);
        Assert.Empty(seams.Written);
        Assert.Empty(seams.Opened);
        Assert.False(t.Timer.Armed);                                           // not even a save
        Assert.Empty(t.Calls);
        Assert.Equal(new[] { SettingsContext.Str("L.S.Cmd.Consent.Kept") }, t.Host.Toasts);
        Assert.False(editor.ListIsShown);
    });

    [Fact]
    public void MakeButtons_AlreadyOn_DoesNotAsk() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Ctx.S.AcceptCommands = true;
        var seams = new Seams();
        var editor = seams.Build(t);
        editor.MakeButtons();
        Assert.Empty(t.Host.Confirms);
        Assert.Single(seams.Written);
        Assert.False(t.Timer.Armed);                                           // nothing to change, nothing to save
        // Elevated with both switches on is just as settled.
        t.Ctx.S.AcceptCommandsUnelevated = true;
        seams.Elevated = true;
        editor.MakeButtons();
        Assert.Empty(t.Host.Confirms);
        Assert.Equal(2, seams.Written.Count);
    });

    [Fact]
    public void MakeButtons_Elevated_AsksWithTheElevatedBody_AndTurnsOnBoth() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var seams = new Seams { Elevated = true };
        var editor = seams.Build(t);
        editor.MakeButtons();
        Assert.Equal(SettingsContext.Str("L.S.Cmd.Consent.BodyElevated"), t.Host.ConfirmBodies.Single());
        Assert.NotEqual(SettingsContext.Str("L.S.Cmd.Consent.Body"), t.Host.ConfirmBodies.Single());
        Assert.True(t.Ctx.S.AcceptCommands);
        Assert.True(t.Ctx.S.AcceptCommandsUnelevated);
        Assert.Single(seams.Written);
        // The first switch was already on, only the second is missing: still the question (it widens who may send).
        using var t2 = new TestSettings();
        t2.Ctx.S.AcceptCommands = true;
        var seams2 = new Seams { Elevated = true };
        seams2.Build(t2).MakeButtons();
        Assert.Single(t2.Host.Confirms);
        Assert.True(t2.Ctx.S.AcceptCommandsUnelevated);
    });

    [Fact]
    public void MakeButtons_ConfirmIsCalledWithCancelAsTheSafeAnswer() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        new Seams().Build(t).MakeButtons();
        Assert.Equal(new[] { SafeAnswer.Cancel }, t.Host.ConfirmSafe);         // Enter on a question that has just opened writes nothing
        var source = SourceText.Code("SettingsUi", "Pages", "CommandButtonsEditor.cs");
        Assert.Contains("SafeAnswer.Cancel", source);
    });

    [Fact]
    public void MakeButtons_OpensTheFolderItWrote_AndToastsTheCount() => Sta.Run(() => WithEnglish(() =>
    {
        using var t = new TestSettings();
        t.Ctx.S.AcceptCommands = true;
        var seams = new Seams { Folder = (_, _) => new ButtonFolderResult(@"C:\Fixture\Out", 7, 0) };
        seams.Build(t).MakeButtons();
        Assert.Equal(StreamDeckButtons.FolderIn(t.Service.ConfigDirectory), seams.Written.Single().Folder);
        Assert.Equal(new[] { @"C:\Fixture\Out" }, seams.Opened);               // the folder the writer reports, as one argument
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Cmd.Made"), 7), t.Host.Toasts.Last());
        Assert.Contains("7", t.Host.Toasts.Last());
    }));

    /// <summary>Plan 38 final review: the folder's shortcut files are named with real character names, so while streamer mode is on
    /// Explorer is not opened on it (the stream would show them); a toast says where the buttons are instead. Streamer mode off
    /// is the test above: it opens.</summary>
    [Fact]
    public void MakeButtons_StreamerModeOn_WritesTheFolder_ButDoesNotOpenIt_AndSaysSo() => Sta.Run(() => WithEnglish(() =>
    {
        using var t = new TestSettings();
        t.Ctx.S.AcceptCommands = true;
        StreamerMask.Follow(() => true);
        try
        {
            var seams = new Seams { Folder = (_, _) => new ButtonFolderResult(@"C:\Fixture\Out", 7, 0) };
            seams.Build(t).MakeButtons();
            Assert.Single(seams.Written);                                      // the buttons are still made
            Assert.Empty(seams.Opened);                                        // but Explorer is not shown on the real names
            Assert.Equal(SettingsContext.Str("L.S.Cmd.MadeNotOpened"), t.Host.Toasts.Last());
            Assert.NotEqual(string.Format(SettingsContext.Str("L.S.Cmd.Made"), 7), t.Host.Toasts.Last());
            Assert.DoesNotContain("Fixture", t.Host.Toasts.Last());            // and the sentence carries no path or name
        }
        finally { StreamerMask.Reset(); }
        // The same click with streamer mode off opens the folder (the sibling test checks the count toast).
        var normal = new Seams();
        normal.Build(t).MakeButtons();
        Assert.Single(normal.Opened);
    }));

    /// <summary>Streamer mode and a part failure: the failures are still said (the folder is still not opened).</summary>
    [Fact]
    public void MakeButtons_StreamerModeOn_PartFailure_StillSaysHowManyFailed() => Sta.Run(() => WithEnglish(() =>
    {
        using var t = new TestSettings();
        t.Ctx.S.AcceptCommands = true;
        StreamerMask.Follow(() => true);
        try
        {
            var seams = new Seams { Folder = (folder, _) => new ButtonFolderResult(folder, 5, 2) };
            seams.Build(t).MakeButtons();
            Assert.Empty(seams.Opened);
            Assert.Equal(string.Format(SettingsContext.Str("L.S.Cmd.MadePartly"), 5, 2), t.Host.Toasts.Last());
        }
        finally { StreamerMask.Reset(); }
    }));

    [Fact]
    public void MakeButtons_PartFailure_SaysHowManyFailed() => Sta.Run(() => WithEnglish(() =>
    {
        using var t = new TestSettings();
        t.Ctx.S.AcceptCommands = true;
        var seams = new Seams { Folder = (folder, _) => new ButtonFolderResult(folder, 5, 2) };
        seams.Build(t).MakeButtons();
        var toast = t.Host.Toasts.Last();
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Cmd.MadePartly"), 5, 2), toast);
        Assert.NotEqual(string.Format(SettingsContext.Str("L.S.Cmd.Made"), 5), toast);
        Assert.Contains("5", toast);
        Assert.Contains("2", toast);
        Assert.Single(seams.Opened);                                           // what was written is still worth a look
    }));

    [Fact]
    public void MakeButtons_WithoutAProgramPath_SaysSoAndDoesNothing() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var written = new List<string>();
        var editor = new CommandButtonsEditor(t.Ctx, () => null, _ => true, (_, _, _, _) => true, _ => Task.FromResult(RemoteOutcome.Done),
            () => false, (folder, specs) => { written.Add(folder); return new ButtonFolderResult(folder, 0, 0); }, written.Add);
        editor.MakeButtons();
        Assert.Equal(new[] { SettingsContext.Str("L.S.Cmd.NoProgram") }, t.Host.Toasts);
        Assert.Empty(t.Host.Confirms);                                         // no question about a folder that cannot be made
        Assert.Empty(written);
        Assert.False(t.Ctx.S.AcceptCommands);
    });

    /// <summary>The buttons' labels are the command's verb and its REAL argument, so a file name stands for one command whatever
    /// the order, the profile or streamer mode (a streamer-masked or numbered label could give two commands one name, or one
    /// command different names, and rebind a Stream Deck key).</summary>
    [Fact]
    public void MakeButtons_LabelsAreTheVerbAndTheRealName_SameInAnyStreamerMode() => Sta.Run(() => WithEnglish(() =>
    {
        using var t = new TestSettings();
        t.Ctx.S.AcceptCommands = true;
        t.Ctx.S.Profiles["Mining"] = new Profile();
        t.Ctx.S.Profiles["Fixture PvP"] = new Profile();
        t.Ctx.S.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Fixture Group", Color = "#112233" });
        List<ButtonSpec> Plan(bool streamer)
        {
            StreamerMask.Follow(() => streamer);
            try
            {
                var seams = new Seams();
                seams.Build(t).MakeButtons();
                return seams.Written.Last().Specs.ToList();
            }
            finally { StreamerMask.Reset(); }
        }
        var normal = Plan(false);
        var streaming = Plan(true);
        Assert.Equal(normal.Select(s => (s.Command, s.Label)), streaming.Select(s => (s.Command, s.Label)));
        Assert.All(normal, s => Assert.Equal(CommandButtonsEditor.LabelOf(s.Command), s.Label));
        Assert.Equal(normal.Count, normal.Select(s => s.Label).Distinct(StringComparer.OrdinalIgnoreCase).Count());   // injective on the command
        Assert.Contains(normal, s => s.Command == new RemoteCommand(RemoteVerb.Profile, "Mining") && s.Label.Contains("Mining"));
        Assert.Contains(normal, s => s.Command == new RemoteCommand(RemoteVerb.Profile, "Fixture PvP") && s.Label.Contains("Fixture PvP"));
        Assert.Contains(normal, s => s.Command == new RemoteCommand(RemoteVerb.CycleGroup, "Fixture Group") && s.IconColour == "#112233");
        Assert.Contains(normal, s => s.Command.Verb == RemoteVerb.DoNotDisturb);
        Assert.Contains(normal, s => s.Command.Verb == RemoteVerb.MinimizeClients);
    }));

    /// <summary>A click that arrives while the press is being handled (re-entered from inside the folder write) is ignored, the
    /// button is off meanwhile, and it is back on afterwards, also when the writer throws.</summary>
    [Fact]
    public void MakeButtons_AClickWhileItRuns_IsIgnored_AndTheButtonIsOffMeanwhile() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Ctx.S.AcceptCommands = true;
        var seams = new Seams();
        CommandButtonsEditor? editor = null;
        var enabledWhileWriting = new List<bool>();
        seams.Folder = (folder, specs) =>
        {
            enabledWhileWriting.Add(editor!.MakeButtonEnabled);
            editor.MakeButtons();                                              // the queued second click arrives while the first runs
            return new ButtonFolderResult(folder, specs.Count, 0);
        };
        editor = seams.Build(t);
        Assert.True(editor.MakeButtonEnabled);
        editor.MakeButtons();
        Assert.Single(seams.Written);
        Assert.Single(seams.Opened);
        Assert.Equal(new[] { false }, enabledWhileWriting);
        Assert.True(editor.MakeButtonEnabled);                                 // back on afterwards
        editor.MakeButtons();                                                  // a later, separate click works again
        Assert.Equal(2, seams.Written.Count);
        // A writer that throws must not leave the button off for good.
        seams.Folder = (_, _) => throw new IOException("fixture");
        Assert.Throws<IOException>(editor.MakeButtons);
        Assert.True(editor.MakeButtonEnabled);
        seams.Folder = null;
        editor.MakeButtons();
        Assert.Equal(4, seams.Written.Count);                                  // the failed attempt was recorded too, then this one
    });

    /// <summary>Fix round 2: WPF hands the second click of a double-click to the button only after the first click's handler has
    /// returned. The button therefore stays off until the input already queued has been handled (the real seam is the dispatcher
    /// at Background priority): a click delivered between the return and that point writes nothing and opens nothing.</summary>
    [Fact]
    public void MakeButtons_AClickQueuedBehindIt_ArrivingAfterItReturned_IsIgnored_UntilTheDeferredReEnable() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Ctx.S.AcceptCommands = true;
        var seams = new Seams { Hold = true };
        var editor = seams.Build(t);
        editor.MakeButtons();                                                  // the first click: handled and returned
        Assert.Single(seams.Written);
        Assert.False(editor.MakeButtonEnabled);                                // still off: the re-enable waits behind queued input
        Assert.Single(seams.Pending);
        editor.MakeButtons();                                                  // the queued second click is delivered now
        Assert.Single(seams.Written);
        Assert.Single(seams.Opened);
        Assert.Single(seams.Pending);                                          // an ignored click defers nothing
        seams.Pending[0]();                                                    // the queued input is done: the deferred re-enable runs
        seams.Pending.Clear();
        Assert.True(editor.MakeButtonEnabled);
        editor.MakeButtons();                                                  // a real second press, later, works
        Assert.Equal(2, seams.Written.Count);
        // The real seam is the dispatcher below input priority.
        var source = SourceText.Code("SettingsUi", "Pages", "CommandButtonsEditor.cs");
        Assert.Contains("DispatcherPriority.Background", source);
    });

    /// <summary>Fix round 2: the switches were saved before the write; a writer that throws must still reload the cards.</summary>
    [Fact]
    public void MakeButtons_AWriterThatThrows_StillReloadsTheCards_WhenTheQuestionWasAsked() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var seams = new Seams { Folder = (_, _) => throw new IOException("fixture") };
        var editor = seams.Build(t);
        Assert.Throws<IOException>(editor.MakeButtons);
        Assert.True(t.Ctx.S.AcceptCommands);                                   // the answer was yes and is kept
        Assert.Equal(1, t.Host.Reloads);                                       // so the page does not stay stale
        Assert.Empty(seams.Opened);
        Assert.True(editor.MakeButtonEnabled);
        // No question asked, no reload.
        var again = new Seams { Folder = (_, _) => throw new IOException("fixture") };
        Assert.Throws<IOException>(() => again.Build(t).MakeButtons());
        Assert.Equal(1, t.Host.Reloads);
    });

    private sealed class ThrowingTimer : EveMultiPreview.Services.IDebounceTimer
    {
        public void Restart(Action onElapsed) => throw new InvalidOperationException("fixture");
        public void Stop() { }
    }

    /// <summary>Plan 38 final review: the reload covers the switches too, not only the write: a failure right after a switch was
    /// turned on (here the save request) still reloads the cards, so the page does not show the switch as off.</summary>
    [Fact]
    public void MakeButtons_AFailureWhileTurningTheSwitchesOn_StillReloadsTheCards() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var applier = new SettingsApplier(() => { }, () => { }, () => { }, () => { }, new ThrowingTimer());
        var ctx = new SettingsContext(t.Service, applier, new AppServices(), t.Host);
        var seams = new Seams();
        var editor = new CommandButtonsEditor(ctx, () => Exe, _ => true, (_, _, _, _) => true, _ => Task.FromResult(RemoteOutcome.Done), () => false,
            (folder, specs) => { seams.Written.Add((folder, specs)); return new ButtonFolderResult(folder, specs.Count, 0); }, seams.Opened.Add);
        Assert.Throws<InvalidOperationException>(editor.MakeButtons);
        Assert.True(t.Ctx.S.AcceptCommands);                                   // the switch had already been turned on
        Assert.Equal(1, t.Host.Reloads);
        Assert.Empty(seams.Written);                                           // and nothing was written after the failure
        // A declined question changed nothing and reloads nothing.
        using var declined = new TestSettings();
        declined.Host.ConfirmAnswer = false;
        new Seams().Build(declined).MakeButtons();
        Assert.Equal(0, declined.Host.Reloads);
    });

    /// <summary>Fix round 1: the two switches the question turns on are listed in Recently changed, each with its Undo, the
    /// way a click on their own cards would have been; a declined question lists nothing.</summary>
    [Fact]
    public void MakeButtons_RecordsTheSwitchesItTurnsOn_InRecentChanges_WithUndo() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var seams = new Seams { Elevated = true };
        seams.Build(t).MakeButtons();
        var items = t.Service.Changes.Items;
        Assert.Equal(new[] { "app.general.acceptCommandsUnelevated", "app.general.acceptCommands" }, items.Select(c => c.Id));   // newest first
        Assert.All(items, c => { Assert.Equal(false, c.OldValue); Assert.Equal(true, c.NewValue); });
        Assert.True(t.Service.Changes.Undo(items[0], t.Ctx));
        Assert.False(t.Ctx.S.AcceptCommandsUnelevated);
        Assert.True(t.Ctx.S.AcceptCommands);
        Assert.True(t.Service.Changes.Undo(items[0], t.Ctx));
        Assert.False(t.Ctx.S.AcceptCommands);
        Assert.Empty(t.Service.Changes.Items);

        using var declined = new TestSettings();
        declined.Host.ConfirmAnswer = false;
        new Seams().Build(declined).MakeButtons();
        Assert.Empty(declined.Service.Changes.Items);

        using var already = new TestSettings();
        already.Ctx.S.AcceptCommands = true;
        new Seams().Build(already).MakeButtons();
        Assert.Empty(already.Service.Changes.Items);                           // nothing was turned on, nothing to list
    });

    /// <summary>Fix round 1: the shell is told to re-read its cards only after the folder is written and opened.</summary>
    [Fact]
    public void MakeButtons_ReloadsTheCardsLast_AfterTheFolderIsOpened() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        int reloadsWhenOpened = -1;
        var editor = new CommandButtonsEditor(t.Ctx, () => Exe, _ => true, (_, _, _, _) => true, _ => Task.FromResult(RemoteOutcome.Done), () => false,
            (folder, specs) => new ButtonFolderResult(folder, specs.Count, 0), _ => reloadsWhenOpened = t.Host.Reloads);
        editor.MakeButtons();
        Assert.Equal(0, reloadsWhenOpened);                                    // Explorer was opened before the cards were reloaded
        Assert.Equal(1, t.Host.Reloads);
        Assert.Equal(SettingsContext.Str("L.S.Cmd.Made"), t.Host.Toasts.Last());   // and the toast was not replaced by the reload
    });

    /// <summary>A command's sentence is its identity in a list, a palette and a file name: no two L.Cmd.* keys of one catalog
    /// may say the same thing, in any of the nine languages.</summary>
    [Fact]
    public void NoTwoCommandSentences_ShareTheirText_InAnyLanguage()
    {
        foreach (var lang in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(lang);
            var shared = strings.Where(kv => kv.Key.StartsWith("L.Cmd.", StringComparison.Ordinal))
                .GroupBy(kv => kv.Value.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
                .Select(g => string.Join(" = ", g.Select(kv => kv.Key))).ToList();
            Assert.True(shared.Count == 0, lang + ": " + string.Join(" | ", shared));
        }
    }

    [Fact]
    public void TheHelp_SaysWhatAChangeOfLanguageDoesToTheFileNames()
    {
        var en = TestStrings.Load("en")["L.Help.app.general.buttons.Body"];
        Assert.Contains("language", en, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("old ones keep working", en);
    }

    [Fact]
    public void TheMakeButtonsWords_AreInNineLanguages_AndMadeCarriesItsCounts()
    {
        NewKeys.InNineLanguages("L.S.Cmd.MakeButtons", "L.S.Cmd.MakeButtons.Desc", "L.S.Cmd.Consent.Title", "L.S.Cmd.Consent.Body",
            "L.S.Cmd.Consent.BodyElevated", "L.S.Cmd.Consent.Kept", "L.S.Cmd.Made", "L.S.Cmd.MadePartly", "L.S.Cmd.MadeNotOpened");
        foreach (var lang in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(lang);
            Assert.Contains("{0}", strings["L.S.Cmd.Made"]);
            Assert.DoesNotContain("{1}", strings["L.S.Cmd.Made"]);
            Assert.Contains("{0}", strings["L.S.Cmd.MadePartly"]);
            Assert.Contains("{1}", strings["L.S.Cmd.MadePartly"]);
            Assert.NotEqual(strings["L.S.Cmd.Consent.Body"], strings["L.S.Cmd.Consent.BodyElevated"]);
            Assert.StartsWith(strings["L.S.Cmd.Consent.Body"], strings["L.S.Cmd.Consent.BodyElevated"]);   // the same plus the administrator sentence
        }
    }

    [Fact]
    public void TheHelp_AnswersTheFiveThings_InEveryLanguage()
    {
        foreach (var lang in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(lang);
            var body = strings["L.Help.app.general.buttons.Body"];
            // the plugin: installed with the card's own button (one exe, 2026-11-01), named as the button reads, access key left out
            var install = strings["L.S.Cmd.Plugin.Install"].Replace("（_P）", "").Replace("(_P)", "").Replace("_", "");
            Assert.Contains(install, body);
            Assert.Contains("Stream Deck buttons", body);                      // the folder
            Assert.Contains("Touch Portal", body);                             // the older list is still described
        }
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages()
    {
        // a button label per verb a button can run; the query verbs (P126) and live-state (Plan 38) are pipe-only protocol words
        // with no switch: no button, no label
        var words = System.Enum.GetValues<RemoteVerb>().Where(v => RemoteCommand.SwitchOf(v).Length > 0).Select(v => "L.Cmd." + RemoteCommand.WordOf(v));
        NewKeys.InNineLanguages(words.Concat(new[]
        {
            "L.S.app.general.buttons", "L.S.app.general.buttons.Desc", "L.S.Cmd.Pick", "L.S.Cmd.Copy", "L.S.Cmd.Shortcut", "L.S.Cmd.TryIt",
            "L.S.Cmd.Copied", "L.S.Cmd.CopyFailed", "L.S.Cmd.Saved", "L.S.Cmd.SaveFailed", "L.S.Cmd.NoProgram",
            "L.S.Cmd.Result.Done", "L.S.Cmd.Result.Refused", "L.S.Cmd.Result.NotFound", "L.S.Cmd.Result.NotReachable",
            "L.S.Cmd.Result.NotReachableElevated", "L.S.Cmd.Result.DoneElevated", "L.Help.app.general.buttons.Title", "L.Help.app.general.buttons.Body",
        }).ToArray());
        foreach (var verb in System.Enum.GetValues<RemoteVerb>().Where(RemoteCommand.TakesName))
            foreach (var lang in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
                Assert.Contains("{0}", TestStrings.Load(lang)["L.Cmd." + RemoteCommand.WordOf(verb)]);   // a command that takes a name shows it
    }
}
