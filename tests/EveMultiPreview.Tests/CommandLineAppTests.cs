using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #39 in the app: the switch (off), the second start that forwards, the first start that runs its own
/// command, and the pipe that follows the switch. Nothing here starts MultiPreview or opens the app's pipe.</summary>
public class CommandLineAppTests
{
    private static string Body(string code, string signature)
    {
        int at = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, signature);
        return code[at..code.IndexOf("\n    }", at, StringComparison.Ordinal)];
    }

    [Fact]
    public void TheSwitch_IsOff_HasItsCard_AndAnOlderFileLoadsIt()
    {
        Assert.False(new AppSettings().AcceptCommands);
        var card = SettingsRegistry.Settings.Single(d => d.Id == "app.general.acceptCommands");
        Assert.Equal((SettingKind.Toggle, "AppSettings.AcceptCommands"), (card.Kind, card.Binds.Single()));
        Assert.Equal("app.general", SettingsRegistry.PageOf(card.Id)!.Id);
        var topic = HelpTopics.ForSetting(card.Id)!;
        Assert.Equal(("app.general", "commands"), (topic.PageId, topic.Id));
        NewKeys.OlderFileLoads("AcceptCommands", x => x.AcceptCommands, false, x => x.AcceptCommands = true, true);
    }

    /// <summary>Plan 39 Task 1a (Ruling 24): "Let Stream Deck and other programs ask to connect" is ON in a new file and in a
    /// file without the key, has a card with no ShowIf directly after "Take commands from other programs", and its help.</summary>
    [Fact]
    public void ThePairingSwitch_IsOn_HasItsCardRightAfterTakeCommands_AndAnOlderFileLoadsItOn()
    {
        Assert.True(new AppSettings().AllowPairingRequests);
        var card = SettingsRegistry.Settings.Single(d => d.Id == "app.general.allowPairingRequests");
        Assert.Equal((SettingKind.Toggle, "AppSettings.AllowPairingRequests"), (card.Kind, card.Binds.Single()));
        Assert.Equal("app.general", SettingsRegistry.PageOf(card.Id)!.Id);
        Assert.Null(card.ShowIf);
        var section = SettingsRegistry.Page("app.general")!.Sections.Single(s => s.Id == "app.general.control");
        var ids = section.Items.Select(i => i.Id).ToList();
        Assert.Equal(ids.IndexOf("app.general.acceptCommands") + 1, ids.IndexOf(card.Id));
        var topic = HelpTopics.ForSetting(card.Id)!;
        Assert.Equal(("app.general", "pairing"), (topic.PageId, topic.Id));
        NewKeys.OlderFileLoads("AllowPairingRequests", x => x.AllowPairingRequests, true, x => x.AllowPairingRequests = false, false);
        NewKeys.InNineLanguages("L.S.app.general.allowPairingRequests", "L.S.app.general.allowPairingRequests.Desc",
            "L.Help.app.general.pairing.Title", "L.Help.app.general.pairing.Body");
        Assert.Equal("Let Stream Deck and other programs ask to connect", TestStrings.English()["L.S.app.general.allowPairingRequests"]);
    }

    [Fact]
    public void TheServer_FollowsTheSwitch_AndASecondStartForwards()
    {
        var app = SourceText.Code("App.xaml.cs");
        int start = app.IndexOf("protected override void OnStartup(StartupEventArgs e)", StringComparison.Ordinal);
        int forward = app.IndexOf("RemoteCommandLine.Forward(e.Args, command =>", start, StringComparison.Ordinal);
        int note = app.IndexOf("TellAlreadyRunning();", start, StringComparison.Ordinal);                // IDEAS P121: the old note, now translated
        int home = app.IndexOf("_home = SettingsHome.Resolve(", start, StringComparison.Ordinal);
        Assert.True(forward > start && note > forward && home > note, "the second start forwards before the old note, and reads nothing first");
        var tell = Body(app, "private static void TellAlreadyRunning()");                      // the call above must still show the box
        Assert.Contains("MessageBox.Show(LocalizationService.Str(\"L.Msg.AlreadyRunning\"", tell);
        Assert.Contains("UseWindowsLanguage();", tell);
        Assert.Contains("letTakeTheFront: command.TakesTheFront", app);                 // Plan 38: a client switch and the three window opens
        Assert.DoesNotContain("command.Verb == RemoteVerb.Focus", app);
        // Plan 39 fix round 1 (on purpose): nothing took it, or the gate refused it and hello does not say commands=on
        Assert.Contains("if (RemoteCommandLine.SaysCommandsOff(e.Args, outcome, () =>", app);
        Assert.Contains("CommandPipe.Query(CommandPipe.CurrentName(), new RemoteCommand(RemoteVerb.Hello, \"\"), CommandPipe.ConnectTime)))", app);
        Assert.Contains("    TellCommandsOff();", app[app.IndexOf("RemoteCommandLine.SaysCommandsOff(", StringComparison.Ordinal)..][..400]);
        Assert.Contains("Shutdown((int)outcome);", app);
        // at startup, after every settings change, and (Plan 39, on purpose) after an Allow of the pairing window
        Assert.Equal(3, app.Split("FollowCommandServer();").Length - 1);
        Assert.Contains("FollowCommandServer();", Body(app, "private void PairPromptClosed(ChoiceDialog dialog, bool both)"));
        int live = app.IndexOf("Action applyLiveSettings = () =>", StringComparison.Ordinal);
        Assert.Contains("FollowCommandServer();", app[live..app.IndexOf("};", live, StringComparison.Ordinal)]);
        var follow = Body(app, "private void FollowCommandServer()");
        // Plan 39 Rulings 1 and 24: the pipe listens while programs may ask to connect or commands are on; both switches go through the gate
        Assert.Contains("PipeGate.Listens(_settings.Settings.AllowPairingRequests, _settings.Settings.AcceptCommands)", follow);
        Assert.DoesNotContain("Listens(true", follow);
        Assert.Contains("_commandServer?.Dispose();", follow);
        Assert.Contains("command => RunOnWindowsThread(command)", follow);
        int exit = app.IndexOf("protected override void OnExit(", StringComparison.Ordinal);
        Assert.Contains("_commandServer?.Dispose();", app[exit..]);
    }

    /// <summary>Plan 39 Task 2: the pairing seam. The pipe's thread only posts to the window's thread (same wait and taking back
    /// as a query) and is answered at once: the window opens after the answer. The pairing switch off refuses pair and says
    /// blocked. Allow turns on the second switch only for an unelevated program of an elevated MultiPreview, through the
    /// settings path, saves, THEN has the pipe follow.</summary>
    [Fact]
    public void ThePairingSeam_AnswersAtOnce_AndAllowTurnsOnTheRightSwitches_ThenSavesAndFollows()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("pairing: (command, client) => PairOnWindowsThread(command, client))", Body(app, "private void FollowCommandServer()"));
        var wait = Body(app, "private async Task<QueryReply> PairOnWindowsThread(RemoteCommand command, PipeClient client)");
        Assert.Contains("Dispatcher.InvokeAsync(() => Pair(command, client))", wait);
        Assert.Contains("WaitAsync(CommandServer.ReadTime)", wait);
        Assert.Contains("if (queued.Abort()) return QueryReply.NotReachable;", wait);

        var pair = Body(app, "private QueryReply Pair(RemoteCommand command, PipeClient client)");
        Assert.Contains("bool admitted = PipeGate.Admits(RemoteVerb.Focus, client, access);", pair);
        Assert.Contains("bool asking = _settings.Settings.AllowPairingRequests;", pair);
        Assert.Contains("PairingHello.Lines(admitted, asking ? _pairing.Status(now) : \"blocked\")", pair);
        Assert.True(pair.IndexOf("if (!asking) return QueryReply.Refused;", StringComparison.Ordinal)
                    < pair.IndexOf("_pairing.Request(now)", StringComparison.Ordinal), "the switch is read before the desk is asked");
        Assert.Contains("bool both = access.ServerElevated && !client.Elevated;", pair);
        Assert.Contains("CommandPipe.ImageNameOf(client.ProcessId)", pair);
        Assert.Contains("Dispatcher.BeginInvoke(() => ShowPairPrompt(image, both));", pair);   // posted: shown after this answer
        Assert.DoesNotContain(".Show()", pair);
        Assert.DoesNotContain("ShowDialog", app[app.IndexOf("private void ShowPairPrompt(", StringComparison.Ordinal)..app.IndexOf("private void PairPromptClosed(", StringComparison.Ordinal)]);

        var show = Body(app, "private void ShowPairPrompt(string? image, bool both)");
        Assert.Contains("PairingPrompt.Text(image, both, StreamerMask.IsOn, LocalizationService.Str)", show);
        Assert.Contains("ChoiceDialog.AllowDeny(", show);
        Assert.Contains("dialog.ShowActivated = false;", show);
        Assert.Contains("dialog.Topmost = true;", show);
        Assert.Contains("new DispatcherTimer { Interval = _pairing.Remaining(PairClock()) }", show);   // from the desk's opening, so a late window closes at the deadline
        Assert.DoesNotContain("Interval = PairingDesk.PromptLife", show);
        Assert.Contains("dialog.Show();", show);

        var closed = Body(app, "private void PairPromptClosed(ChoiceDialog dialog, bool both)");
        Assert.Contains("if (!ReferenceEquals(_pairPrompt, dialog)) return;", closed);
        Assert.Contains("bool allowed = dialog.Result == true;", closed);
        Assert.Contains("bool counted = _pairing.Answered(allowed, PairClock());", closed);
        Assert.Contains("if (!allowed || !counted || _isShuttingDown || _settings == null) return;", closed);   // a late Allow turns nothing on
        int first = closed.IndexOf("SettingSwitches.TurnOn(_settings, s, \"app.general.acceptCommands\");", StringComparison.Ordinal);
        int second = closed.IndexOf("if (both) SettingSwitches.TurnOn(_settings, s, \"app.general.acceptCommandsUnelevated\");", StringComparison.Ordinal);
        int save = closed.IndexOf("_settings.Save();", StringComparison.Ordinal);
        int follow = closed.IndexOf("FollowCommandServer();", StringComparison.Ordinal);
        int reload = closed.IndexOf("(_settingsWindow as SettingsUi.SettingsShell)?.Reload();", StringComparison.Ordinal);
        Assert.True(first > 0 && second > first && save > second && follow > save && reload > follow, $"{first} {second} {save} {follow} {reload}");
        Assert.Equal(1, closed.Split("acceptCommandsUnelevated").Length - 1);   // only under the elevated/unelevated condition
    }

    [Fact]
    public void ACommand_WaitsOnTheWindowsThreadNoLongerThanTheSender_AndIsTakenBackIfItNeverStarted()
    {
        var app = SourceText.Code("App.xaml.cs");
        var run = Body(app, "private async Task<RemoteOutcome> RunOnWindowsThread(RemoteCommand command)");
        Assert.Contains("Dispatcher.InvokeAsync(() => RunCommand(command))", run);
        Assert.Contains("WaitAsync(CommandServer.ReadTime)", run);                    // the bound: the sender gives up first, so it is shorter than the sender's
        Assert.Contains("catch (TimeoutException)", run);                              // not an error: nothing is logged for a stall
        Assert.Contains("if (queued.Abort()) return RemoteOutcome.NotReachable;", run);   // a command still queued never runs after the sender was told
        Assert.DoesNotContain("LogError", run);
    }

    [Fact]
    public void AServerThatGaveUp_IsLetGo_SoTheNextSettingsChangeTriesAgain()
    {
        var app = SourceText.Code("App.xaml.cs");
        var follow = Body(app, "private void FollowCommandServer()");
        Assert.Contains("DropFailedCommandServer(made)", follow);
        var drop = Body(app, "private void DropFailedCommandServer(CommandServer? failed)");
        Assert.Contains("failed?.Failed == true", drop);                                // a server that only had one command throw goes on
        Assert.Contains("ReferenceEquals(_commandServer, failed)", drop);              // never a newer server of the same switch
        Assert.Contains("_commandServer = null;", drop);
        Assert.DoesNotContain("FollowCommandServer();", drop);                         // no loop: the next settings change makes the new one
    }

    [Fact]
    public void TheFirstStart_RunsItsOwnCommand_OnceStartupIsDone_WithAppsParts()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("_startupCommand = RemoteCommand.FromArgs(e.Args);", app);
        int defer = app.IndexOf("deferTimer.Tick += (_, _) =>", StringComparison.Ordinal);
        Assert.Contains("if (_startupCommand is RemoteCommand first) { _startupCommand = null; RunCommand(first); }",
            app[defer..app.IndexOf("deferTimer.Start();", defer, StringComparison.Ordinal)]);
        var run = Body(app, "private RemoteOutcome RunCommand(RemoteCommand command)");
        foreach (var part in new[]
                 {
                     "Running = () => thumbnails.GetActiveCharacterNames(),", "Profiles = () => settings.GetProfileNames(),",
                     "Focus = name => thumbnails.ActivateEveWindow(IntPtr.Zero, name),", "SwitchProfile = name => settings.SwitchProfile(name),",
                     "ToggleThumbnails = () => thumbnails.ToggleThumbnailVisibility(),", "ToggleFocusMode = ToggleFocusMode,",
                 })
            Assert.Contains(part, run);
    }

    /// <summary>IDEAS P130 (b): the start-up step asks the decision first (a --focus that discovery has not made a thumbnail for
    /// waits), the existing 500 ms tick asks it again, and both feed the decision the running names and a clock started at the
    /// first ask. The step's own line is the one the older pins read.</summary>
    [Fact]
    public void TheFirstStartsFocus_WaitsForDiscovery_OnTheExistingTick()
    {
        var app = SourceText.Code("App.xaml.cs");
        int defer = app.IndexOf("deferTimer.Tick += (_, _) =>", StringComparison.Ordinal);
        var tick = app[defer..app.IndexOf("deferTimer.Start();", defer, StringComparison.Ordinal)];
        int step = tick.IndexOf("Step(\"Start-up command\",", StringComparison.Ordinal);
        var stepBody = tick[step..];
        Assert.True(stepBody.IndexOf("if (StartupCommandWaits()) return;", StringComparison.Ordinal)
                    < stepBody.IndexOf("RunCommand(first);", StringComparison.Ordinal), "the step asks before it runs");

        int timer = app.IndexOf("hotkeyToggleTimer.Tick += (_, _) =>", StringComparison.Ordinal);
        Assert.Contains("FollowStartupCommand();", app[timer..app.IndexOf("hotkeyToggleTimer.Start();", timer, StringComparison.Ordinal)]);

        var waits = Body(app, "private bool StartupCommandWaits()");
        Assert.Contains("StartupCommandWait.Decide(", waits);
        Assert.Contains("StartupRunningNames()", waits);
        Assert.Contains("_thumbnailManager?.GetActiveCharacterNames()", Body(app, "private IEnumerable<string> StartupRunningNames()"));   // the running names, as the runner reads them
        Assert.Contains("_startupCommandClock ??=", waits);                                      // the clock starts at the first ask
        Assert.Contains("StartupCommandStep.Drop", waits);                                       // given up: nothing is told, nothing is logged
        Assert.DoesNotContain("LogError", waits);
        // the tick hands the held command out through the pure piece (which clears it, so it runs once), and runs what comes back
        var follow = Body(app, "private void FollowStartupCommand()");
        Assert.Contains("StartupCommandWait.Take(ref _startupCommand, StartupRunningNames(),", follow);
        Assert.Contains("RunCommand(first);", follow);
    }

    /// <summary>IDEAS P130 (a), the review's addition: the exchange has two clocks. Both connects (the first try and the elevated
    /// server's second) are cut at ConnectTime by one linked source; the write and the answer keep the caller's whole clock.</summary>
    [Fact]
    public void BothConnects_AreCutAtTheConnectTime_AndTheWriteAndAnswerKeepTheWholeClock()
    {
        var pipe = SourceText.Code("Services/CommandPipe.cs");
        var send = Body(pipe, "private static async Task<QueryReply> RoundTrip(");
        Assert.Contains("CancellationTokenSource.CreateLinkedTokenSource(limit.Token)", send);
        Assert.Contains("connectLimit.CancelAfter(ConnectTime);", send);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(send, @"ConnectAsync\(connectLimit\.Token\)").Count);
        Assert.DoesNotContain("ConnectAsync(limit.Token)", send);
        Assert.Contains("WriteAsync(frame, token)", send);                                       // IDEAS P130: the write's token is the whole clock's, linked so it can be dropped
        Assert.Contains("WriteFrame(connected, frame, writeLimit.Token)", send);
        Assert.Contains("using var writeLimit = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);", send);   // the write's own source, linked to the whole clock and disposed with the scope
        Assert.Contains("ReadAsync(reply, limit.Token)", send);
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages()
    {
        NewKeys.InNineLanguages("L.S.Sec.app.general.control", "L.S.app.general.acceptCommands", "L.S.app.general.acceptCommands.Desc",
            "L.Help.app.general.commands.Title", "L.Help.app.general.commands.Body", "L.Msg.CommandsOff");
        var flags = new[]
        {
            "--focus", "--cycle", "--cycle-back", "--cycle-all", "--cycle-all-back", "--previous-client", "--last-alert",
            "--profile", "--next-profile", "--previous-profile", "--toggle-thumbnails", "--focus-mode", "--do-not-disturb",
            "--do-not-disturb-on", "--do-not-disturb-off", "--focus-mode-on", "--focus-mode-off",
            "--mute", "--unmute",
        };
        var body = TestStrings.English()["L.Help.app.general.commands.Body"];
        foreach (var flag in flags) Assert.Contains(flag, body);
        foreach (var language in new[] { "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var translated = TestStrings.Load(language)["L.Help.app.general.commands.Body"];
            foreach (var flag in flags) Assert.Contains(flag, translated);   // switches stay as they are
        }
    }

    /// <summary>Review Focus 3: the second start lets the running MultiPreview take the front for every verb that brings a
    /// client forward, and RunCommand hands the new verbs the same parts the hotkeys call.</summary>
    [Fact]
    public void ASecondStart_LetsTheFrontGoForEveryClientSwitch_AndRunCommandHasTheNewParts()
    {
        var app = SourceText.Code("App.xaml.cs");
        // the call is split over two lines after "command =>": pin both halves
        Assert.Contains("CommandPipe.Send(CommandPipe.CurrentName(), command, CommandPipe.SendTime,", app);
        Assert.Contains("letTakeTheFront: command.TakesTheFront)", app);
        Assert.DoesNotContain("letTakeTheFront: command.SwitchesAClient", app);         // the old rule would leave --open-settings behind the program in use
        var run = Body(app, "private RemoteOutcome RunCommand(RemoteCommand command)");
        foreach (var part in new[]
                 {
                     "Groups = () => FocusMode.Groups(settings.Settings).Select(g => g.Name),",
                     "CycleAll = forward => thumbnails.CycleAll(forward),",
                     "PreviousClient = () => thumbnails.SwitchToPreviousClient(),",
                     "LastAlert = () => thumbnails.GoToLastAlert(),",
                     "CycleProfile = forward => CycleProfile(forward),",
                     "DoNotDisturb = ToggleDoNotDisturb,",
                     "IsDoNotDisturbOn = () => DoNotDisturbOn,", "IsFocusModeOn = () => _focusModeOn,",   // IDEAS P127: the state the four on/off verbs read
                     // IDEAS P129: the thumbnail manager's one mute method, for the longest timed length the menu offers (0 ends it)
                     "SetAlertMute = (name, mute) => thumbnails.SetCharacterAlertMute(name, mute ? ThumbnailMenu.LongestTimedMuteMinutes : 0),",
                     // Plan 38: the windows through the existing open methods, the name bar through the card's switch, mark-seen through
                     // AlertAttention.SeeAll, mute-30 through the one mute method, minimise and restore through the manager
                     "OpenSettings = () => OpenSettings(false),", "OpenFleetBoard = OpenFleetBoard,", "OpenAlertHistory = OpenAlertHistory,",
                     "IsNameBarOn = () => settings.Settings.NameBarMode,", "SetNameBar = SetNameBarMode,",
                     "int taken = thumbnails.MarkAllAlertsSeen();", "L.Msg.AlertsAllSeen",
                     "MuteFor = thumbnails.SetCharacterAlertMute,",
                     "MinimizeClients = thumbnails.MinimizeAllClients,", "RestoreClients = thumbnails.RestoreAllClients,",
                 })
            Assert.Contains(part, run);
        // Plan 38 final review: "Alerts marked seen" is said only when something was marked (a press with nothing unseen is silent)
        int marked = run.IndexOf("int taken = thumbnails.MarkAllAlertsSeen();", StringComparison.Ordinal);
        int said = run.IndexOf("if (taken > 0) thumbnails.ShowTooltipFeedback(", marked, StringComparison.Ordinal);
        Assert.True(marked >= 0 && said > marked);
        Assert.True(said < run.IndexOf("return taken;", marked, StringComparison.Ordinal));
        // the group's name is a player's text: the cycle's debug log gets a fixed label, never the name
        Assert.Contains("thumbnails.CycleGroup(forward ? \"remote_fwd\" : \"remote_bwd\", group.Members.ToList(), forward);", run);
        Assert.DoesNotContain("CycleGroup(name,", run);
        // IDEAS P129 (cycle note): the group is found among the Groups page's groups, key and colour members alike
        Assert.Contains("var group = FocusMode.Groups(settings.Settings).FirstOrDefault(g => g.Name == name);", run);
        // Plan 38: the name bar's setter is the card's path: the switch, saved, then the bar follows it (no side channel)
        var bar = Body(app, "private void SetNameBarMode(bool on)");
        Assert.Contains("_settings.Settings.NameBarMode = on;", bar);
        Assert.Contains("_settings.Save();", bar);
        Assert.Contains("FollowNameBar();", bar);
        Assert.True(bar.IndexOf("_settings.Save();", StringComparison.Ordinal) < bar.IndexOf("FollowNameBar();", StringComparison.Ordinal));
        Assert.Contains("\"L.NameBar.On\"", bar);
        Assert.Contains("\"L.NameBar.Off\"", bar);
    }

    /// <summary>Plan 39 Rulings 1 and 3 (replaces the pin of Plan 38's rebuild on the second switch): the door always carries the
    /// account's read/write rule (the gate, not the list, keeps an elevated MultiPreview's ordinary programs to hello and pair), and
    /// every call sets the running server's Access from both switches and this process's elevation, without making a new server.</summary>
    [Fact]
    public void TheServer_SetsItsAccessOnEveryCall_AndTheAccountsDoorIsAlwaysOnTheList()
    {
        var app = SourceText.Code("App.xaml.cs");
        var follow = Body(app, "private void FollowCommandServer()");
        Assert.Contains("CommandPipe.Security(user, owner, alsoUser: true)", follow);
        Assert.DoesNotContain("alsoUser: wide", follow);
        Assert.DoesNotContain("_commandServerWide", app);                                        // no rebuild when a switch changes
        Assert.Contains("var access = new PipeAccess(s.AcceptCommands, s.AcceptCommandsUnelevated, CommandPipe.IsElevated());", follow);
        // a running server only gets the new Access; a new one is made with it before it starts
        int running = follow.IndexOf("if (_commandServer != null) { _commandServer.Access = access; return; }", StringComparison.Ordinal);
        int made = follow.IndexOf("made = new CommandServer(", StringComparison.Ordinal);
        Assert.True(running >= 0 && made > running);
        int given = follow.IndexOf("{ Access = access };", made, StringComparison.Ordinal);
        Assert.True(given > made && given < follow.IndexOf("made.Start();", made, StringComparison.Ordinal));
        // not wanted: the pipe goes before Access is even read
        int gone = follow.IndexOf("_commandServer?.Dispose();", StringComparison.Ordinal);
        Assert.True(gone >= 0 && gone < follow.IndexOf("var access =", StringComparison.Ordinal));
        // IDEAS P126: SendAsync and QueryAsync are two ways in to one exchange, which holds the connecting and the trust check
        var pipe = SourceText.Code("Services/CommandPipe.cs");
        Assert.Contains("RoundTrip(pipeName, command, timeout, letTakeTheFront, wantsLines: false, onWritten: onWritten)", Body(pipe, "public static async Task<RemoteOutcome> SendAsync("));
        Assert.Contains("RoundTrip(pipeName, command, timeout, letTakeTheFront: false, wantsLines: true)", Body(pipe, "public static async Task<QueryReply> QueryAsync("));
        var send = Body(pipe, "private static async Task<QueryReply> RoundTrip(");
        Assert.Contains("catch (UnauthorizedAccessException) when (!IsElevated())", send);       // the second try only for a sender that is not elevated
        Assert.Contains("IsThisAccountsElevatedProcess(", send);
        // the order is the point: the process at the other end is checked before anything is written or the front is let go
        int trust = send.IndexOf("IsThisAccountsElevatedProcess(", StringComparison.Ordinal);
        Assert.True(trust < send.IndexOf("return await Exchange(", StringComparison.Ordinal));
        Assert.True(trust < send.IndexOf("LetTakeTheFront(", StringComparison.Ordinal));
        Assert.True(trust < send.IndexOf("WriteAsync(", StringComparison.Ordinal));
    }

    /// <summary>IDEAS P126: the server is given a query part that, like a command, is posted to the window's thread with the same
    /// bounded wait and taken back if it never started; it reads the same state a command reads, through its own small runner, and
    /// RunCommand (whose slices other tests pin) is not touched by it.</summary>
    [Fact]
    public void TheServer_AnswersQueries_OnTheWindowsThread_WithTheStateCommandsRead()
    {
        var app = SourceText.Code("App.xaml.cs");
        var follow = Body(app, "private void FollowCommandServer()");
        Assert.Contains("query: command => QueryOnWindowsThread(command)", follow);
        var queue = Body(app, "private async Task<QueryReply> QueryOnWindowsThread(RemoteCommand command)");
        Assert.Contains("Dispatcher.InvokeAsync(() => RunQuery(command))", queue);
        Assert.Contains("WaitAsync(CommandServer.ReadTime)", queue);
        Assert.Contains("catch (TimeoutException)", queue);
        Assert.Contains("if (queued.Abort()) return new QueryReply(RemoteOutcome.NotReachable, Array.Empty<string>());", queue);   // never ran: nothing took it
        Assert.DoesNotContain("LogError", queue);
        var query = Body(app, "private QueryReply RunQuery(RemoteCommand command)");
        foreach (var part in new[]
                 {
                     "new RemoteQueryRunner", "Running = () => thumbnails.GetActiveCharacterNames(),", "Profiles = () => settings.GetProfileNames(),",
                     "Groups = () => FocusMode.Groups(settings.Settings).Select(g => g.Name),", "IsDoNotDisturbOn = () => DoNotDisturbOn,",
                     "IsFocusModeOn = () => _focusModeOn,", "AreThumbnailsHidden = () => thumbnails.AllThumbnailsHidden,", "LiveState = () => LiveStateLines(settings, thumbnails),", ".Query(command)",
                 })
            Assert.Contains(part, query);
        Assert.Contains("_isShuttingDown || _settings == null || _thumbnailManager == null", query);
        var run = Body(app, "private RemoteOutcome RunCommand(RemoteCommand command)");
        Assert.DoesNotContain("RemoteQueryRunner", run);                   // the runner of commands knows no query
    }

    /// <summary>The English the code falls back on is the catalog's English exactly (it shows when the catalog is not loaded).</summary>
    [Fact]
    public void TheCommandsOffFallback_IsTheCatalogsEnglish()
    {
        var app = SourceText.Code("App.xaml.cs");
        const string head = "private const string CommandsOffEnglish = \"";
        int at = app.IndexOf(head, StringComparison.Ordinal);
        Assert.True(at >= 0);
        int start = at + head.Length;
        var fallback = app[start..app.IndexOf("\";", start, StringComparison.Ordinal)];
        Assert.DoesNotContain("\\", fallback);                                                  // no escapes: the text is what it says
        Assert.Equal(TestStrings.English()["L.Msg.CommandsOff"], fallback);
    }

    [Fact]
    public void TheSecondSwitch_IsOff_HasItsCard_AndAnOlderFileLoadsIt()
    {
        NewKeys.OlderFileLoads("AcceptCommandsUnelevated", x => x.AcceptCommandsUnelevated, false, x => x.AcceptCommandsUnelevated = true, true);
        var item = SettingsRegistry.Settings.Single(d => d.Id == "app.general.acceptCommandsUnelevated");
        Assert.Equal("app.general", SettingsRegistry.PageOf(item.Id)!.Id);
        Assert.True(item.ShowIf!(new AppSettings { AcceptCommands = true }));
        Assert.False(item.ShowIf!(new AppSettings { AcceptCommands = false }));
        var topic = HelpTopics.ForSetting(item.Id)!;
        Assert.Equal(("app.general", "commandsAdmin"), (topic.PageId, topic.Id));
        NewKeys.InNineLanguages("L.S.app.general.acceptCommandsUnelevated", "L.S.app.general.acceptCommandsUnelevated.Desc",
            "L.Help.app.general.commandsAdmin.Title", "L.Help.app.general.commandsAdmin.Body", "L.Msg.CommandsOff");
    }
}
