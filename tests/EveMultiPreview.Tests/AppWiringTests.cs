using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>App.xaml.cs can't run in a test (it starts every service and shows windows), so the few lines that wire this
/// batch's runtime changes are checked in its source.</summary>
public class AppWiringTests
{
    private static string AppCode => File.ReadAllText(RepoPaths.File("App.xaml.cs"));

    /// <summary>What App does after every settings change (both settings windows raise SettingsApplied).</summary>
    private static string LiveApply()
    {
        var code = AppCode;
        int start = code.IndexOf("Action applyLiveSettings = () =>", StringComparison.Ordinal);
        int end = start < 0 ? -1 : code.IndexOf("\n        };", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start, "applyLiveSettings not found in App.xaml.cs");
        return code[start..end];
    }

    /// <summary>IDEAS P37: one rule for the hub's pause, and the tray no longer tells the hub separately.</summary>
    [Fact]
    public void Hub_FollowsThePause_OnEveryPath()
    {
        var code = AppCode;
        Assert.Contains("_alertHub.FollowPauseOf(_hotkeyService);", code);
        Assert.DoesNotContain("SetHubSuspended", code);
        Assert.NotEmpty(LiveApply());
    }

    /// <summary>IDEAS P30 and P31: log reading and stats logging are passed on after every settings change.</summary>
    [Fact]
    public void LogAndStatsSettings_ApplyLive()
    {
        var live = LiveApply();
        Assert.Contains("_logMonitor.Reconfigure(", live);
        Assert.Contains("_statTracker.SetCsvLogging(", live);
    }

    /// <summary>IDEAS P28: the per-severity quiet times reach the log monitor at startup and after every change.</summary>
    [Fact]
    public void SeverityQuietTimes_ReachTheLogMonitor()
    {
        const string call = "_logMonitor.SetSeverityCooldowns(LogMonitorService.SeverityWaits(_settings.Settings));";
        Assert.Contains(call, LiveApply());
        Assert.Equal(2, AppCode.Split(call).Length - 1);   // once at startup, once on Applied
    }

    /// <summary>IDEAS P32: the NPC switch reaches the stats tracker at startup and after every change.</summary>
    [Fact]
    public void NpcSwitch_ReachesTheStatsTracker()
    {
        const string call = "_statTracker.CountNpcDamage = !_settings.Settings.StatsExcludeNpcDamage;";
        Assert.Contains(call, LiveApply());
        Assert.Equal(2, AppCode.Split(call).Length - 1);
    }

    /// <summary>IDEAS #57 and #55: the settings folder is decided before anything writes a file, and only by the instance
    /// that holds the single-instance lock; the run marker begins after it and ends on a clean exit or sign-out.</summary>
    [Fact]
    public void TheSettingsFolder_IsDecidedFirst_ByTheInstanceThatRuns()
    {
        var code = AppCode;
        int Pos(string text)
        {
            int at = code.IndexOf(text, StringComparison.Ordinal);
            Assert.True(at > 0, "not found in App.xaml.cs: " + text);
            return at;
        }
        var order = new[]
        {
            Pos("if (!createdNew)"),
            Pos("_home = SettingsHome.Resolve(AppPaths.ExeDir, AppPaths.AppDataDir);"),
            Pos("AppPaths.Use(_home.ConfigDir);"),
            Pos("new System.Diagnostics.TextWriterTraceListener(Path.Combine(AppPaths.LogsDir, \"debug_log.txt\"))"),
            Pos("_previousRunStart = _runMarker.Begin(DateTime.Now);"),
            Pos("CheckJsonMigration(AppPaths.ExeDir, AppPaths.SettingsPath);"),
            Pos("_settings = new SettingsService(AppPaths.SettingsPath);"),
        };
        Assert.Equal(order.OrderBy(i => i), order);
        Assert.Contains("_runMarker?.End();", code[Pos("protected override void OnExit")..]);
        Assert.Contains("SessionEnding += (_, _) => _runMarker?.End();", code);
        Assert.DoesNotContain("\"error_log.txt\"", code);            // the error log is ErrorLog's, in the settings folder
        Assert.DoesNotContain("new SettingsService()", code);
    }

    /// <summary>IDEAS #49: App hands the settings-open sequence to StartupSettings.Open (tested for real in
    /// StartupSettingsTests) and gates the setup wizard on StartupSettings.NeedsSetupWizard.</summary>
    [Fact]
    public void TheSettingsOpenSequence_RunsInStartupSettings_AndGatesTheWizard()
    {
        var code = AppCode;
        Assert.Contains("StartupSettings.Open(_settings, _home, AppPaths.ExeDir, CopyBesideExe(), AskAtStartup, LocalizationService.Str,", code);
        Assert.Contains("if (StartupSettings.NeedsSetupWizard(_settings))", code);
        Assert.DoesNotContain("_settings.Load()", code);                  // the only load is inside StartupSettings.Open
    }

    /// <summary>Spec §10 (Task 1 carry): the startup questions are windows, so the hook StartupSettings.Open runs before each
    /// of them (and after each load) also shows the look the settings hold; Open's order is pinned in StartupSettingsTests.
    /// The look comes first (fix round G): ApplySavedLook never throws, SetLanguage can, and a throw would skip what follows.</summary>
    [Fact]
    public void TheStartupHook_ShowsTheSavedLook_BeforeTheQuestions()
    {
        var code = AppCode.Replace("\r\n", "\n");
        Assert.Contains("() => { ApplySavedLook(); Services.LocalizationService.SetLanguage(_settings.Settings.Language); }, MovedNoteText);", code);
    }

    /// <summary>Task 1 carry (fix round G): a change made in the settings window (an import, the setup wizard's pick) is
    /// shown at once, because the live-settings handler shows the saved look too.</summary>
    [Fact]
    public void TheLiveSettingsHandler_ShowsTheSavedLook()
    {
        var code = AppCode.Replace("\r\n", "\n");
        int start = code.IndexOf("Action applyLiveSettings = () =>", StringComparison.Ordinal);
        Assert.True(start > 0, "App no longer has its applyLiveSettings handler");
        var handler = code[start..code.IndexOf("\n        };", start, StringComparison.Ordinal)];
        Assert.Contains("ApplySavedLook();", handler);
    }

    /// <summary>Fix wave A3, A6 and B4: what SettingsHome decided is reported once (a fallback to the exe folder as an
    /// error); the EVE-X-Preview import makes a settings file, so it waits while the missing-file prompt is due; and
    /// when the import fails that is an error the player can see, not a debug line.</summary>
    [Fact]
    public void TheMissingFilePrompt_ComesBeforeTheEveXImport_AndFailuresAreErrors()
    {
        var code = AppCode.Replace("\r\n", "\n");
        Assert.Contains("SettingsHome.Report(_home, ErrorLog.Shared, DateTime.Now);", code);
        Assert.DoesNotContain("_home.Notes", code);
        Assert.Contains("if (!StartupSettings.MissingWithCopies(AppPaths.SettingsPath, CopyBesideExe()))\n            CheckJsonMigration(AppPaths.ExeDir, AppPaths.SettingsPath);", code);
        int start = code.IndexOf("private static void CheckJsonMigration(", StringComparison.Ordinal);
        var import = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        Assert.Contains("LogError(ex);", import);
        Assert.DoesNotContain("Migration failed", import);
    }

    /// <summary>Fix wave B1 and B3: the error that ends the process is always written, and a Logs folder that is a link
    /// gets no trace file and is counted as an error once.</summary>
    [Fact]
    public void TheCrashIsAlwaysWritten_AndALinkedLogsFolderGetsNoTraceFile()
    {
        var code = AppCode.Replace("\r\n", "\n");
        Assert.Contains("ErrorLog.Shared.RecordCrash(ex, DateTime.Now);", code);
        Assert.DoesNotContain("\"Crash\"", code);
        int guard = code.IndexOf("if (AppPaths.LogsWritable)\n        {", StringComparison.Ordinal);
        int listener = code.IndexOf("new System.Diagnostics.TextWriterTraceListener(", StringComparison.Ordinal);
        Assert.True(guard > 0 && listener > guard && listener < code.IndexOf("\n        }", guard, StringComparison.Ordinal),
            "the trace listener must be added inside the LogsWritable guard");
        Assert.Single(Regex.Matches(code, "if \\(!AppPaths\\.LogsWritable\\)\\s+LogError\\("));
    }

    /// <summary>IDEAS #55: the quiet window races are counted too, and the tray tooltip follows the count.</summary>
    [Fact]
    public void QuietErrors_AreCounted_AndTheTooltipFollows()
    {
        var code = AppCode;
        int handler = code.IndexOf("private void OnDispatcherUnhandledException", StringComparison.Ordinal);
        var body = code[handler..code.IndexOf("private void OnAppDomainUnhandledException", handler, StringComparison.Ordinal)];
        Assert.Contains("ErrorLog.Shared.Record(e.Exception, \"UI (window race)\", DateTime.Now);", body);
        Assert.Contains("ErrorLog.Shared.Changed += QueueTrayText;", code);
        Assert.Equal(3, code.Split("TrayMenu.TooltipText(").Length - 1);      // at creation, on pause, after a new error
        Assert.DoesNotContain("\"⏸ EVE MultiPreview (SUSPENDED)\"", code);
        // IDEAS P121: nor does the tray menu hold it any more but as the fallback of its catalog lookup.
        var tray = System.Text.RegularExpressions.Regex.Replace(SourceText.Code("Views", "TrayMenu.cs"),
            @"LocalizationService\.Str\(""[^""]+"",\s*""[^""]*""\)", "STR");
        Assert.DoesNotContain("(SUSPENDED)", tray);
        Assert.Contains("\"⏸ EVE MultiPreview (\" + LocalizationService.Str(\"L.Tray.TipSuspended\", \"SUSPENDED\") + \")\"", SourceText.Code("Views", "TrayMenu.cs"));
    }

    /// <summary>Review carry-over: the unreadable file is in AppData and the older original still sits beside the exe. The
    /// restore prompt offers that original (App passes CopyBesideExe()), and taking it keeps the unreadable file.</summary>
    [Fact]
    public void AnUnreadableAppDataFile_OffersTheOriginalBesideTheExe()
    {
        Assert.Contains("CopyBesideExe(), AskAtStartup,", AppCode);
        using var exe = new TempDir();
        using var appData = new TempDir();
        var original = exe.File(AppPaths.SettingsFileName);
        File.WriteAllText(original, SettingsService.Canonical(new AppSettings { ShowSessionTimer = true }));
        File.SetLastWriteTime(original, new DateTime(2026, 9, 1));
        var inAppData = appData.File(AppPaths.SettingsFileName);
        File.WriteAllText(inAppData, "{ \"global_Settings\": ");
        var originalBytes = File.ReadAllBytes(original);

        var home = SettingsHome.Resolve(exe.Path, appData.Path);
        var svc = new SettingsService(Path.Combine(home.ConfigDir, AppPaths.SettingsFileName));
        svc.Load();
        Assert.Equal(appData.Path, home.ConfigDir);
        Assert.False(svc.LoadedSuccessfully);
        IReadOnlyList<string>? buttons = null;

        // The same value CopyBesideExe() gives when the settings folder is not the exe folder.
        var restored = SettingsRestore.Offer(svc, Path.Combine(exe.Path, AppPaths.SettingsFileName),
            (_, _, choices) => { buttons = choices; return 0; }, (_, english) => english, new DateTime(2026, 10, 9, 14, 2, 0));

        Assert.Equal(2, buttons!.Count);                                              // the original, and "Start with defaults"
        Assert.Contains("the settings file beside MultiPreview.exe", buttons[0]);
        Assert.True(restored);
        Assert.True(svc.Settings.ShowSessionTimer);
        Assert.Equal(originalBytes, File.ReadAllBytes(original));                       // the original is only read
        Assert.True(File.Exists(Path.Combine(appData.Path, "Backups", "EVE MultiPreview_unreadable_2026-10-09_14-02-00.json")));
    }

    /// <summary>Review carry-over: a portable install (portable.txt beside the exe) moves, copies and writes no note, and
    /// App doesn't ask the newer-file question for it, even when Resolve sees a newer AppData file.</summary>
    [Fact]
    public void APortableInstall_MovesCopiesAndAsksNothing()
    {
        using var exe = new TempDir();
        using var appData = new TempDir();
        File.WriteAllText(exe.File(AppPaths.PortableMarkerName), "");
        File.WriteAllText(exe.File(AppPaths.SettingsFileName), SettingsService.Canonical(new AppSettings()));
        File.SetLastWriteTime(exe.File(AppPaths.SettingsFileName), new DateTime(2026, 9, 1));
        File.WriteAllText(appData.File(AppPaths.SettingsFileName), SettingsService.Canonical(new AppSettings { ShowSessionTimer = true }));

        var home = SettingsHome.Resolve(exe.Path, appData.Path);

        Assert.True(home.Portable);
        Assert.Equal(exe.Path, home.ConfigDir);
        Assert.False(home.Moved);
        Assert.False(home.NoteNeeded);
        Assert.NotNull(home.OtherCopy);                                                // Resolve still reports it: App must not ask
        Assert.False(File.Exists(Path.Combine(exe.Path, AppPaths.MovedNoteName)));
        Assert.Equal(new[] { AppPaths.SettingsFileName }, Directory.GetFiles(appData.Path).Select(Path.GetFileName));   // nothing copied in or out
        Assert.False(StartupSettings.AsksAboutOtherCopy(home, exe.Path));              // the rule App's call goes through
    }

    /// <summary>IDEAS #1: what happens to an alert is decided in AlertDispatcher (tested for real in
    /// AlertDispatcherTests). App's handler only hands the alert over, and names each of the eight calls once.</summary>
    [Fact]
    public void TheAlertHandler_HandsTheAlertToTheDispatcher()
    {
        var code = AppCode.Replace("\r\n", "\n");
        int start = code.IndexOf("_logMonitor.AlertTriggered += (charName, alertType, severity) =>", StringComparison.Ordinal);
        Assert.True(start > 0, "the AlertTriggered handler was not found in App.xaml.cs");
        var handler = code[start..code.IndexOf("\n            };", start, StringComparison.Ordinal)];
        Assert.Contains("AlertDispatcher.Dispatch(_settings.Settings, alertTargets, charName, alertType, severity, raised, out bool soundHeld)", handler);
        foreach (var inline in new[] { "SetAlertFlash", "IncrementAlertBadge", "IsCharacterAlertMuted", "ShowToast", "PlayAlertSound", "GetActiveCharacterNames" })
            Assert.DoesNotContain(inline, handler);
        foreach (var wired in new[]
        {
            // IDEAS #22: a crashed client's character counts while its "Client closed unexpectedly" is raised (ruling 5)
            "ActiveCharacters = () => ClientExits.WithClosing(_thumbnailManager.GetActiveCharacterNames(), _closingCharacter),",
            "IsMuted = charName => _thumbnailManager.IsCharacterAlertMuted(charName),",
            "Flash = (charName, severity, alertType) => _thumbnailManager.SetAlertFlash(charName, severity, alertType),",
            "Badge = (charName, severity, alertType) => _thumbnailManager.IncrementAlertBadge(charName, severity, alertType),",
            "WindowOf = charName => _thumbnailManager.GetHwndForCharacter(charName),",
            "ForegroundWindow = () => EveMultiPreview.Interop.User32.GetForegroundWindow(),",
            "Toast = (charName, alertType, severity, soundHeld) => _alertHub.ShowToast(charName, alertType, severity, soundHeld),",
            "Sound = PlayAlertSound,",
        })
            Assert.Equal(1, code.Split(wired).Length - 1);
    }

    /// <summary>IDEAS #1: App makes the history in the settings folder, deletes old days once at startup, records every
    /// alert with what the dispatcher made of it, follows the two settings after every change, and closes the history
    /// (which writes what is waiting) after the log monitor has stopped raising alerts.</summary>
    [Fact]
    public void TheAlertHistory_IsMadeFedFollowedAndClosed()
    {
        var code = AppCode.Replace("\r\n", "\n");
        Assert.Contains("_alertHistory = new AlertHistory(AppPaths.HistoryDir, ErrorLog.Shared)", code);
        Assert.Equal(1, code.Split("_alertHistory.DeleteOldDays();").Length - 1);
        Assert.Equal(1, code.Split("DeleteOldDays").Length - 1);                // the one call, and no other way to it
        Assert.DoesNotContain("DeleteOldDays", LiveApply());                    // a half-typed keep time must never delete

        int start = code.IndexOf("_logMonitor.AlertTriggered += (charName, alertType, severity) =>", StringComparison.Ordinal);
        var handler = code[start..code.IndexOf("\n            };", start, StringComparison.Ordinal)];
        int dispatched = handler.IndexOf("var outcome = AlertDispatcher.Dispatch(", StringComparison.Ordinal);
        int recorded = handler.IndexOf("_alertHistory.Record(AlertHistory.Entry(raised, charName, alertType, severity,", StringComparison.Ordinal);
        Assert.True(dispatched > 0 && recorded > dispatched, "the alert is recorded after it was dispatched, with its outcome");
        // M-2: the entry's time is the alert's own, taken before the dispatch (whose toast and sound are posted to the window's thread and show or play later);
        // and while the history is off no entry is made: that is asked after the dispatch, before the entry is built.
        int timed = handler.IndexOf("var raised = DateTime.UtcNow;", StringComparison.Ordinal);
        int asked = handler.IndexOf("if (!_alertHistory.Enabled) return;", StringComparison.Ordinal);
        Assert.True(timed > 0 && timed < dispatched, "the alert's time is taken before it is dispatched");
        Assert.True(asked > dispatched && asked < recorded, "whether the history is on is asked before an entry is made");
        Assert.Equal(1, handler.Split("DateTime.UtcNow").Length - 1);       // one clock read for an alert: that one
        Assert.Contains("_logMonitor.GetCharacterSystem(charName), outcome", handler);

        var live = LiveApply();
        Assert.Contains("_alertHistory.KeepDays = _settings.Settings.AlertHistoryDays;", live);

        var exit = code[code.IndexOf("protected override void OnExit", StringComparison.Ordinal)..];
        int monitorClosed = exit.IndexOf("_logMonitor?.Dispose();", StringComparison.Ordinal);
        int historyClosed = exit.IndexOf("_alertHistory?.Dispose();", StringComparison.Ordinal);
        Assert.True(monitorClosed > 0 && historyClosed > monitorClosed, "the history closes after the log monitor");
    }

    /// <summary>Fix round A (T2-2): a session whose settings could not be read runs on default values and saves nothing.
    /// Its keep time is not the player's, so it deletes no old day (a player who chose 365 days would lose 335 of
    /// them), and it records nothing. Both at startup and after every settings change.</summary>
    [Fact]
    public void ASessionWhoseSettingsDidNotLoad_DeletesNoOldDay_AndRecordsNothing()
    {
        var code = AppCode.Replace("\r\n", "\n");
        Assert.Contains("if (_settings.LoadedSuccessfully) _alertHistory.DeleteOldDays();", code);
        const string on = "Enabled = _settings.LoadedSuccessfully && _settings.Settings.AlertHistoryEnabled";
        Assert.Equal(2, code.Split(on).Length - 1);                             // at startup, and after every change
        Assert.Contains("_alertHistory." + on + ";", LiveApply());
        Assert.DoesNotContain("Enabled = _settings.Settings.AlertHistoryEnabled", code);    // never switched on without the check
    }

    /// <summary>Fix round A (T2-9): Windows signing out or shutting down asks the app (SessionEnding), and WPF then only
    /// queues its shutdown: OnExit, which closes the history, may not get to run before the process is ended. So what
    /// is waiting is written when Windows asks, for two seconds at most.</summary>
    [Fact]
    public void TheHistory_IsWrittenWhenWindowsSignsOutOrShutsDown()
    {
        var code = AppCode.Replace("\r\n", "\n");
        Assert.Contains("SessionEnding += (_, _) => _alertHistory?.Flush(TimeSpan.FromSeconds(2));", code);
        int made = code.IndexOf("_alertHistory = new AlertHistory(", StringComparison.Ordinal);
        int flushed = code.IndexOf("SessionEnding += (_, _) => _alertHistory?.Flush(", StringComparison.Ordinal);
        Assert.True(made > 0 && flushed > made, "the handler is added where the history is made");
    }

    /// <summary>P96: the same moment, for the settings. A hub or HUD position changed within 200 ms of a sign-out was
    /// lost, because the delayed save had not fired and OnExit may not run. Flush writes only what is pending (and
    /// never over a settings file that failed to load, SettingsServiceSaveTests). It is Flush and not Dispose because
    /// OnExit may still run and lets go of the service; Flush only writes what is pending. WPF ends the app as soon as Windows
    /// asks the session to end and nothing vetoes it, so a shutdown cancelled afterwards leaves MultiPreview closed (ruling 4,
    /// P95). It is added first of the session-end handlers that the history belongs to:
    /// the player's settings, then the history, then the Notification Center.</summary>
    [Fact]
    public void TheSettings_AreSavedWhenWindowsSignsOutOrShutsDown_FirstAndWithoutLettingGoOfTheService()
    {
        var code = AppCode.Replace("\r\n", "\n");
        const string flush = "SessionEnding += (_, _) => _settings?.Flush();";
        Assert.Equal(1, code.Split(flush).Length - 1);
        Assert.DoesNotContain("SessionEnding += (_, _) => _settings?.Dispose", code);
        int at = code.IndexOf(flush, StringComparison.Ordinal);
        int history = code.IndexOf("SessionEnding += (_, _) => _alertHistory?.Flush(", StringComparison.Ordinal);
        int notifications = code.IndexOf("SessionEnding += (_, _) => _notificationsWay?.SessionEnding();", StringComparison.Ordinal);
        Assert.True(at > 0 && at < history && history < notifications, "the settings are written before the history and the notifications");
        Assert.True(SourceText.StandsAlone(code, at), "the handler is added unconditionally");
    }

    /// <summary>Fix round A (T2-9): the two history cards only save (ApplyScope.Save). What carries a saved change to the
    /// running history is the Applied event: the applier raises it after every apply, whatever was asked for
    /// (SettingsApplierTests), each settings window passes it on as SettingsApplied, and App listens to both.</summary>
    [Fact]
    public void ASavedSettingsChange_ReachesTheLiveSettings_FromBothSettingsWindows()
    {
        var code = AppCode.Replace("\r\n", "\n");
        Assert.Contains("shell.SettingsApplied += applyLiveSettings;", code);
        Assert.Contains("legacy.SettingsApplied += applyLiveSettings;", code);
        Assert.Contains("applier.Applied += () => SettingsApplied?.Invoke();",
            File.ReadAllText(RepoPaths.File("SettingsUi", "SettingsShell.xaml.cs")));
        Assert.Contains("_applier.Applied += () => SettingsApplied?.Invoke();",
            File.ReadAllText(RepoPaths.File("Views", "SettingsWindow.xaml.cs")));
    }

    /// <summary>Fix round A (T4-2): the tray menu is there before the deferred startup made the history. Asked for then,
    /// the window is not opened, and the debug log says why (no message box: it is there a moment later).</summary>
    [Fact]
    public void TheHistoryWindow_AskedForBeforeTheHistoryExists_IsNotOpened_AndTheDebugLogSaysSo()
    {
        var code = AppCode.Replace("\r\n", "\n");
        int start = code.IndexOf("private void OpenAlertHistory()", StringComparison.Ordinal);
        var open = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        int notYet = open.IndexOf("if (_alertHistory == null || _settings == null)", StringComparison.Ordinal);
        int said = open.IndexOf("Debug.WriteLine(\"[App:History] ", StringComparison.Ordinal);
        int window = open.IndexOf("new AlertHistoryWindow(", StringComparison.Ordinal);
        Assert.True(notYet > 0 && said > notYet && window > said, "the check, the debug line, then the window");
        Assert.Equal(1, open.Split("Debug.WriteLine(").Length - 1);
        Assert.DoesNotContain("MessageBox.Show(\"", open);                      // the only message box is the Clear question's
        Assert.Contains("if (_isShuttingDown) return;", open);                  // closing is no news
    }

    /// <summary>IDEAS #1: the history window opens from the hub's menu, the tray and the settings window, each through
    /// the one method that keeps a single window; and its Switch goes the way a toast click goes.</summary>
    [Fact]
    public void TheHistoryWindow_HasThreeWaysIn_AndSwitchesLikeAToastClick()
    {
        var code = AppCode.Replace("\r\n", "\n");
        Assert.Contains("_alertHub.HistoryRequested += () => Application.Current?.Dispatcher.BeginInvoke(new Action(OpenAlertHistory));", code);
        Assert.Contains("OpenAlertHistory = () => Application.Current?.Dispatcher.BeginInvoke(new Action(OpenAlertHistory)),", code);
        Assert.Contains("OpenAlertHistory = OpenAlertHistory,", code);
        Assert.Equal(1, code.Split("new AlertHistoryWindow(").Length - 1);

        int start = code.IndexOf("private bool SwitchToCharacter(string name)", StringComparison.Ordinal);
        var switching = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        Assert.Contains("_thumbnailManager.GetHwndForCharacter(name) == IntPtr.Zero) return false;", switching);
        Assert.Contains("_thumbnailManager.ActivateEveWindow(IntPtr.Zero, name);", switching);
        // The toast click it copies:
        Assert.Contains("_thumbnailManager.ActivateEveWindow(IntPtr.Zero, charName);", code);
        Assert.Contains("SwitchTo = SwitchToCharacter,", code);
    }

    /// <summary>IDEAS #8: App loads the rules before the log monitor starts reading, hands them on again after every
    /// save, gives the settings window the same store, and records a rule's alert with the rule's name and what it
    /// matched. The matched text is taken first: it is only there while the alert is being raised.</summary>
    [Fact]
    public void TheCustomRules_AreLoadedBeforeTheMonitorReads_FollowEverySave_AndReachTheHistory()
    {
        var code = AppCode.Replace("\r\n", "\n");
        int made = code.IndexOf("_customAlerts = new CustomAlertStore(AppPaths.ConfigDir, ErrorLog.Shared);", StringComparison.Ordinal);
        int loaded = code.IndexOf("_customAlerts.Load();", StringComparison.Ordinal);
        int followed = code.IndexOf("_customAlerts.Changed += ApplyCustomRules;", StringComparison.Ordinal);
        int applied = code.IndexOf("            ApplyCustomRules();", StringComparison.Ordinal);
        int started = code.IndexOf("_logMonitor.Start(", StringComparison.Ordinal);
        Assert.True(made > 0 && loaded > made && followed > loaded && applied > followed && started > applied,
            "the rules are made, loaded, followed and applied, in that order, before the log monitor starts");

        int start = code.IndexOf("private void ApplyCustomRules()", StringComparison.Ordinal);
        var apply = code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
        Assert.Contains("CustomAlertTypes.Publish(rules);", apply);
        Assert.Contains("_logMonitor.SetCustomRules(CustomAlertEngine.Build(rules, ErrorLog.Shared));", apply);
        Assert.Contains("CustomAlerts = _customAlerts,", code);

        start = code.IndexOf("_logMonitor.AlertTriggered += (charName, alertType, severity) =>", StringComparison.Ordinal);
        var handler = code[start..code.IndexOf("\n            };", start, StringComparison.Ordinal)];
        int taken = handler.IndexOf("var matched = _logMonitor.RaisingCustomText;", StringComparison.Ordinal);
        int named = handler.IndexOf("var rule = CustomAlertTypes.Find(alertType)?.Name;", StringComparison.Ordinal);
        int dispatched = handler.IndexOf("AlertDispatcher.Dispatch(", StringComparison.Ordinal);
        Assert.True(taken > 0 && dispatched > taken, "the matched text is taken before anything else is done with the alert");
        // T7-3: and so is the rule's name. The toast and the sound are posted and show or play later; the rule may be renamed or deleted meanwhile.
        Assert.True(named > taken && dispatched > named, "the rule's name is taken beside the matched text, before the alert is dispatched");
        Assert.Equal(1, handler.Split("CustomAlertTypes.Find(").Length - 1);
        Assert.Contains("outcome, rule, matched, soundHeld));", handler);
    }
}
