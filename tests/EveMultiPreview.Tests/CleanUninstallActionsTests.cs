using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P16, the button: App settings › About › Clean uninstall. The question names what goes, its answers are
/// "also delete my settings" and "keep them", Cancel is the default, the entries are removed before the app closes (so a
/// failure is seen), the settings folder goes last (after everything has stopped writing) and nothing saves after. Every
/// test hands in a fake registry and fake folders; no test runs the real thing.</summary>
public class CleanUninstallActionsTests : IDisposable
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string NotificationKey = @"Software\Classes\AppUserModelId\EveMultiPreview.Alerts";

    private readonly TestSettings _t = new();
    private readonly Func<string, string?>? _stringsBefore = LocalizationService.DetachedStrings;
    private static readonly IReadOnlyDictionary<string, string> En = TestStrings.English();

    /// <summary>The catalog's English answers the code's text, so a toast or a question can be compared with the real words
    /// (without it every text is its own key).</summary>
    public CleanUninstallActionsTests() => LocalizationService.DetachedStrings = key => En.TryGetValue(key, out var text) ? text : null;

    public void Dispose()
    {
        LocalizationService.DetachedStrings = _stringsBefore;
        _t.Dispose();
    }

    private sealed class Reg : IUserRegistry
    {
        public readonly List<string> Asked = new();
        public bool Throws;
        public bool Exists(string key) => false;
        public string? Read(string key, string name) => null;
        public void Write(string key, string name, string value) => throw new NotSupportedException();
        public void Delete(string key)
        {
            Asked.Add("delete-key " + key);
            if (key.Contains("CurrentVersion", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("a whole-key delete under Run");
            if (Throws) throw new UnauthorizedAccessException("no");
        }
        public void DeleteValue(string key, string name)
        {
            Asked.Add("delete-value " + key + "|" + name);
            if (Throws) throw new UnauthorizedAccessException("no");
        }
    }

    private sealed class Folders : IFolderOps
    {
        public readonly List<string> Deleted = new();
        public bool Throws;
        public bool IsLink(string path) => false;
        public bool FileExists(string path) => false;
        public void DeleteTree(string path)
        {
            if (Throws) throw new IOException("a file in the folder is open in another program");
            Deleted.Add(path);
        }
    }

    /// <summary>What the player is shown after the app has closed (the real one is a native message box; no test shows it).</summary>
    private sealed class Told
    {
        public readonly List<(string Title, string Text)> Boxes = new();
        public void Tell(string title, string text) => Boxes.Add((title, text));
    }

    /// <summary>The app's side of the button: remembers the action it was handed and does not run it until the test says
    /// the app has stopped.</summary>
    private sealed class FakeExit
    {
        public int Exits;
        public Action? AfterExit;
        public void Exit(Action afterExit) { Exits++; AfterExit = afterExit; }
    }

    private UninstallPaths Paths() => new(
        ConfigDir: _t.Dir.File(Path.Combine("Roaming", "EVE MultiPreview")),
        AppDataDir: _t.Dir.File(Path.Combine("Roaming", "EVE MultiPreview")),
        UserProfile: _t.Dir.File("profile"),
        ExeDir: _t.Dir.File(Path.Combine("Downloads", "MultiPreview")));

    private SettingsContext Context(FakeExit? exit) => new(_t.Service, _t.Applier,
        new AppServices { ExitForUninstall = exit == null ? null : exit.Exit }, _t.Host);

    private CleanUninstallActions.Seams Seams(Reg registry, Folders folders, UninstallPaths? paths = null, Told? told = null) =>
        new(registry, folders, paths ?? Paths(), told == null ? null : told.Tell);

    // ── where it is ──────────────────────────────────────────────────────────

    [Fact]
    public void TheButton_IsOnTheAboutPage_ADestructiveOne_ThatAsksForItself()
    {
        var section = SettingsRegistry.Page("app.about")!.Sections.Single(s => s.Id == "app.about.uninstall");
        var row = Assert.IsType<ActionRow>(Assert.Single(section.Items));
        var action = Assert.Single(row.Actions);
        Assert.Equal("app.about.cleanUninstall", action.Id);
        Assert.True(action.Destructive);
        Assert.False(action.Confirm, "the button asks its own two-answer question; a second OK/Cancel would stack on it");
        Assert.Contains(AppPages.Help, t => t.PageId == "app.about" && t.Id == "uninstall" && t.SettingIds.Contains(row.Id));
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.S.Sec.app.about.uninstall", "L.S.app.about.uninstallRow", "L.S.app.about.uninstallRow.Desc",
        "L.S.Act.app.about.cleanUninstall", "L.S.Uninstall.Title", "L.S.Uninstall.Body", "L.S.Uninstall.BodyKeep",
        "L.S.Uninstall.WithSettings", "L.S.Uninstall.KeepSettings", "L.S.Uninstall.Failed", "L.S.Uninstall.NotHere", "L.S.Uninstall.LeftBehind",
        "L.S.Uninstall.BodyBackups",
        "L.Help.app.about.uninstall.Title", "L.Help.app.about.uninstall.Body");

    // ── the question ─────────────────────────────────────────────────────────

    [Fact]
    public void ItAsksFirst_WithCancelAsTheDefault_AndNamesNoPathOfThePlayer()
    {
        _t.Host.ChoiceAnswer = null;
        var exit = new FakeExit();
        var paths = Paths();

        CleanUninstallActions.RunWith(Context(exit), Seams(new Reg(), new Folders(), paths));

        Assert.Single(_t.Host.ChoiceButtons);
        Assert.Equal(new[] { SafeAnswer.Cancel }, _t.Host.ChoiceSafe);     // both answers remove something
        var body = Assert.Single(_t.Host.ConfirmBodies);
        Assert.DoesNotContain(paths.ConfigDir, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(paths.UserProfile, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.UserName, body, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(_t.Host.ChoiceButtons[0].Yes, _t.Host.ChoiceButtons[0].No);
    }

    [Fact]
    public void Cancel_RemovesNothing_AndDoesNotClose()
    {
        _t.Host.ChoiceAnswer = null;
        var registry = new Reg();
        var folders = new Folders();
        var exit = new FakeExit();

        CleanUninstallActions.RunWith(Context(exit), Seams(registry, folders));

        Assert.Empty(registry.Asked);
        Assert.Empty(folders.Deleted);
        Assert.Equal(0, exit.Exits);
        Assert.Empty(_t.Host.Toasts);
    }

    // ── the answers ──────────────────────────────────────────────────────────

    [Fact]
    public void KeepMySettings_RemovesTheEntriesBeforeClosing_AndNeverTheFolder()
    {
        _t.Host.ChoiceAnswer = false;
        var registry = new Reg();
        var folders = new Folders();
        var exit = new FakeExit();

        CleanUninstallActions.RunWith(Context(exit), Seams(registry, folders));

        Assert.Equal(new[]
        {
            "delete-value " + RunKey + "|EVE MultiPreview",
            "delete-value " + ApprovedKey + "|EVE MultiPreview",
            "delete-key " + NotificationKey,
        }, registry.Asked);                                      // already, while the window is still open
        Assert.Equal(1, exit.Exits);
        exit.AfterExit!();                                       // the app has stopped
        Assert.Empty(folders.Deleted);
    }

    [Fact]
    public void AlsoDeleteMySettings_RemovesTheEntries_ThenClosesThenDeletesTheFolderLast()
    {
        _t.Host.ChoiceAnswer = true;
        var registry = new Reg();
        var folders = new Folders();
        var exit = new FakeExit();
        var paths = Paths();

        CleanUninstallActions.RunWith(Context(exit), Seams(registry, folders, paths));

        Assert.Equal(3, registry.Asked.Count);
        Assert.Equal(1, exit.Exits);
        Assert.Empty(folders.Deleted);                           // NOT yet: the app is still writing until it has stopped
        exit.AfterExit!();
        Assert.Equal(new[] { paths.ConfigDir }, folders.Deleted);
        Assert.Equal(6, registry.Asked.Count);                   // the entries once more: a window that closed may have written one back
    }

    [Fact]
    public void NothingIsSaved_ByTheButton()
    {
        _t.Host.ChoiceAnswer = true;
        var before = File.Exists(_t.Service.SettingsPath) ? File.ReadAllBytes(_t.Service.SettingsPath) : null;
        var exit = new FakeExit();

        CleanUninstallActions.RunWith(Context(exit), Seams(new Reg(), new Folders()));
        exit.AfterExit!();

        Assert.DoesNotContain("save", _t.Calls);
        Assert.Equal(0, _t.Host.Reloads);
        Assert.Equal(before, File.Exists(_t.Service.SettingsPath) ? File.ReadAllBytes(_t.Service.SettingsPath) : null);
    }

    // ── what goes wrong ──────────────────────────────────────────────────────

    [Fact]
    public void AnEntryThatCannotBeRemoved_KeepsTheAppOpen_DeletesNothingMore_AndSaysHowMany()
    {
        _t.Host.ChoiceAnswer = true;
        var registry = new Reg { Throws = true };
        var folders = new Folders();
        var exit = new FakeExit();

        CleanUninstallActions.RunWith(Context(exit), Seams(registry, folders));

        Assert.Equal(3, registry.Asked.Count);                   // every step was tried
        Assert.Equal(0, exit.Exits);
        Assert.Empty(folders.Deleted);
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Uninstall.Failed"), 3), Assert.Single(_t.Host.Toasts));
    }

    [Fact]
    public void WhereTheSettingsFolderIsTheProgramsOwn_OnlyTheEntriesAreOffered_AndTheFolderStaysAfterwards()
    {
        var paths = Paths() with { ConfigDir = Paths().ExeDir };          // portable: the settings sit beside the exe
        var registry = new Reg();
        var folders = new Folders();
        var exit = new FakeExit();

        CleanUninstallActions.RunWith(Context(exit), Seams(registry, folders, paths));

        Assert.Empty(_t.Host.ChoiceButtons);                              // no "delete my settings" answer to give
        Assert.Single(_t.Host.Confirms);                                  // a plain OK / Cancel instead
        Assert.Equal(3, registry.Asked.Count);
        Assert.Equal(1, exit.Exits);
        exit.AfterExit!();
        Assert.Empty(folders.Deleted);
    }

    [Fact]
    public void WhereTheSettingsFolderIsTheProgramsOwn_CancelRemovesNothing()
    {
        _t.Host.ConfirmAnswer = false;
        var paths = Paths() with { ConfigDir = Paths().ExeDir };
        var registry = new Reg();
        var exit = new FakeExit();

        CleanUninstallActions.RunWith(Context(exit), Seams(registry, new Folders(), paths));

        Assert.Equal(new[] { SafeAnswer.Cancel }, _t.Host.ConfirmSafe);
        Assert.Empty(registry.Asked);
        Assert.Equal(0, exit.Exits);
    }

    /// <summary>Final review m3: the player chose a folder for MultiPreview's EVE-settings backups inside the settings folder.
    /// The texts promise those backups are kept, so "delete my settings" is not offered (like the portable case), the dialog
    /// says why, and the folder is not deleted at exit.</summary>
    [Fact]
    public void WhereTheChosenBackupFolderIsInsideTheSettingsFolder_OnlyTheEntriesAreOffered_AndTheFolderStays()
    {
        var paths = Paths();
        _t.Service.Settings.EveBackupDir = Path.Combine(paths.ConfigDir, "My EVE backups");
        var registry = new Reg();
        var folders = new Folders();
        var exit = new FakeExit();

        CleanUninstallActions.RunWith(Context(exit), Seams(registry, folders, paths));

        Assert.Empty(_t.Host.ChoiceButtons);                              // no "delete my settings" answer to give
        Assert.Single(_t.Host.Confirms);                                  // a plain OK / Cancel instead
        Assert.Equal(SettingsContext.Str("L.S.Uninstall.BodyBackups"), Assert.Single(_t.Host.ConfirmBodies));
        Assert.DoesNotContain(paths.ConfigDir, _t.Host.ConfirmBodies[0], StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, registry.Asked.Count);
        Assert.Equal(1, exit.Exits);
        exit.AfterExit!();
        Assert.Empty(folders.Deleted);
    }

    [Fact]
    public void WhereTheBackupsAreElsewhere_TheDeleteAnswerIsStillOffered()
    {
        var paths = Paths();
        foreach (var chosen in new[] { "", Path.Combine(_t.Dir.File("Local"), "CCP", "EVE", "EVEMPBackups"), paths.ConfigDir + "2" })
        {
            _t.Service.Settings.EveBackupDir = chosen;
            _t.Host.ChoiceAnswer = true;
            var folders = new Folders();
            var exit = new FakeExit();

            CleanUninstallActions.RunWith(Context(exit), Seams(new Reg(), folders, paths));
            exit.AfterExit!();

            Assert.Equal(new[] { paths.ConfigDir }, folders.Deleted);
        }
        Assert.Equal(3, _t.Host.ChoiceButtons.Count);                     // asked the two-answer question every time
    }

    [Fact]
    public void InAWindowOpenedWithoutTheApp_ItDoesNothingAndSaysSo()
    {
        var registry = new Reg();

        CleanUninstallActions.RunWith(Context(null), Seams(registry, new Folders()));

        Assert.Empty(registry.Asked);
        Assert.Empty(_t.Host.Confirms);
        Assert.Single(_t.Host.Toasts);
    }

    /// <summary>T1-I2: the folder is deleted after the window is gone, so a delete that fails part-way would be silent. The
    /// player is told once, by name (%APPDATA%\EVE MultiPreview, never the real path), that part of the folder stayed.</summary>
    [Fact]
    public void AtExit_AFolderThatCannotBeFullyDeleted_IsToldToThePlayer_WithoutAPath()
    {
        _t.Host.ChoiceAnswer = true;
        var folders = new Folders { Throws = true };
        var exit = new FakeExit();
        var told = new Told();
        var paths = Paths();

        CleanUninstallActions.RunWith(Context(exit), Seams(new Reg(), folders, paths, told));

        Assert.Equal(1, exit.Exits);
        Assert.Empty(told.Boxes);                                              // not while the window is still open
        exit.AfterExit!();                                                     // the app has stopped; the delete fails
        var (title, text) = Assert.Single(told.Boxes);
        Assert.Equal(SettingsContext.Str("L.S.Uninstall.Title"), title);
        Assert.Equal(SettingsContext.Str("L.S.Uninstall.LeftBehind"), text);
        Assert.Contains(@"%APPDATA%\EVE MultiPreview", text);
        Assert.DoesNotContain(paths.ConfigDir, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AtExit_WhenEverythingWasRemoved_NothingIsShown_AndAnEntryThatStaysIsToldToo()
    {
        var told = new Told();
        var exit = new FakeExit();
        _t.Host.ChoiceAnswer = true;
        CleanUninstallActions.RunWith(Context(exit), Seams(new Reg(), new Folders(), told: told));
        exit.AfterExit!();
        Assert.Empty(told.Boxes);

        // An entry written back by the closing window that then cannot be removed is told too (no folder step in it).
        _t.Host.ChoiceAnswer = false;
        var failing = new Reg();
        var later = new FakeExit();
        CleanUninstallActions.RunWith(Context(later), Seams(failing, new Folders(), told: told));
        failing.Throws = true;
        later.AfterExit!();
        Assert.Single(told.Boxes);
    }

    [Fact]
    public void TheRealButton_ShowsThatMessageThroughANativeBox_AndNothingElseDoes()
    {
        var code = SourceText.Code("SettingsUi", "Pages", "CleanUninstallActions.cs");
        Assert.Contains("new Seams(new User" + "Registry(), new FolderOps(), UninstallPaths.Current(), NativeBox)", code);   // split: no test file may spell the real registry's constructor
        Assert.Contains("seams.TellAtExit?.Invoke(title, leftBehind)", code);
        Assert.Equal(2, code.Split("MessageBoxW(").Length - 1);                  // the declaration, and the one call in NativeBox
        Assert.DoesNotContain("MessageBox.Show", code);                         // no WPF box: the app's windows are gone by then
    }

    // ── what the app does with it ────────────────────────────────────────────

    /// <summary>App can't run in a test: its half of the button is read. The exit it offers saves nothing and does not
    /// follow the notification switch (that would write the key back), sets the shutting-down flag first so the
    /// settings window closing writes nothing live, and runs what it was handed as the very last thing of OnExit: after
    /// the settings service has been let go of (its Dispose writes a change that was waiting) and the history has been
    /// closed.</summary>
    [Fact]
    public void App_ClosesWithoutSaving_AndRunsTheLastStepAfterEveryServiceHasStopped()
    {
        var app = SourceText.Code("App.xaml.cs");
        int at = app.IndexOf("    private void ExitForUninstall(Action afterExit)\n", StringComparison.Ordinal);
        Assert.True(at > 0, "App has the exit for the uninstall");
        var body = app[at..app.IndexOf("\n    }\n", at, StringComparison.Ordinal)];
        Assert.DoesNotContain("Save", body);
        Assert.DoesNotContain("FollowNotifications", body);
        Assert.DoesNotContain("SaveStatWindowPositions", body);
        int flag = body.IndexOf("_isShuttingDown = true;", StringComparison.Ordinal);
        int kept = body.IndexOf("_afterExit = afterExit;", StringComparison.Ordinal);
        int shutdown = body.IndexOf("Shutdown();", StringComparison.Ordinal);
        Assert.True(kept >= 0 && flag > kept && shutdown > flag, "the last step is kept, the flag set, and only then the shutdown begins");

        int exit = app.IndexOf("protected override void OnExit(", StringComparison.Ordinal);
        int settingsLetGo = app.IndexOf("        _settings?.Dispose();\n", exit, StringComparison.Ordinal);
        int release = app.IndexOf("_singleInstanceMutex?.ReleaseMutex();", exit, StringComparison.Ordinal);
        int mutex = app.IndexOf("        _singleInstanceMutex = null;\n", exit, StringComparison.Ordinal);
        int last = app.IndexOf("_afterExit?.Invoke();", exit, StringComparison.Ordinal);
        int baseExit = app.IndexOf("        base.OnExit(e);\n", exit, StringComparison.Ordinal);
        // T1-M5: the folder is deleted while this process still owns the single-instance mutex (a second MultiPreview started
        // meanwhile waits for it instead of making the folder again): after the services are let go of, before the mutex goes.
        Assert.True(settingsLetGo > 0 && last > settingsLetGo && release > last && mutex > release && baseExit > mutex, "the last step runs after the services are let go of and before the mutex is released");
        Assert.Equal(1, app.Split("_afterExit?.Invoke();").Length - 1);
        Assert.Contains("                    ExitForUninstall = ExitForUninstall,\n", app);
    }

    /// <summary>Final review m1 and m2: the last step stands in a finally behind the disposals, so a Dispose that throws cannot
    /// skip it (the entries were already removed: the player would get no delete and no message). Before it, the trace
    /// listeners are closed and cleared: a Debug build's listener holds Logs\debug_log.txt open and the delete would always
    /// leave part of the folder.</summary>
    [Fact]
    public void App_TheLastStep_StandsInAFinallyBehindTheDisposals_AndTheDebugLogIsClosedFirst()
    {
        var app = SourceText.Code("App.xaml.cs");
        int exit = app.IndexOf("protected override void OnExit(", StringComparison.Ordinal);
        const string tryOpen = "        try\n        {\n            _keepAwake.Follow(false);";
        const string tryEnd = "            _trayMenu?.Dispose();\n        }\n        finally\n        {\n";
        int open = app.IndexOf(tryOpen, exit, StringComparison.Ordinal);
        int settingsLetGo = app.IndexOf("            _settings?.Dispose();\n", exit, StringComparison.Ordinal);
        int trayLetGo = app.IndexOf(tryEnd, exit, StringComparison.Ordinal);
        Assert.True(open > exit, "the disposals stand in one try");
        Assert.True(settingsLetGo > open && trayLetGo > settingsLetGo, "the try holds the disposals, and its finally follows the last of them");
        int finallyAt = trayLetGo + tryEnd.Length;

        int close = app.IndexOf("foreach (System.Diagnostics.TraceListener listener in System.Diagnostics.Trace.Listeners) listener.Close();", finallyAt, StringComparison.Ordinal);
        int clear = app.IndexOf("System.Diagnostics.Trace.Listeners.Clear();", finallyAt, StringComparison.Ordinal);
        int last = app.IndexOf("_afterExit?.Invoke();", finallyAt, StringComparison.Ordinal);
        int release = app.IndexOf("_singleInstanceMutex?.ReleaseMutex();", exit, StringComparison.Ordinal);
        Assert.True(close > 0 && close < clear && clear < last && last < release, "in the finally: every listener closed, the list cleared, then the last step, then the mutex");
        Assert.Equal(1, app.Split("_afterExit?.Invoke();").Length - 1);
        Assert.Equal(1, app.Split("Trace.Listeners.Clear();").Length - 1);   // cleared, not only closed: a closed listener opens its file again on the next write
        Assert.Contains("if (_afterExit != null)", app[finallyAt..last]);       // an ordinary exit keeps its log to the end
        Assert.DoesNotContain("\n        }\n", app[finallyAt..last]);          // the last step is still inside the finally, not behind its closing brace
    }
}
