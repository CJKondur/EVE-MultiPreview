using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>The settings-open sequence of App.OnStartup, run for real in temp folders: no windows, the questions are
/// answered by lambdas, and the retry sleep is a delegate so nothing waits.</summary>
public class StartupSettingsTests : IDisposable
{
    private readonly TempDir _exeDir = new(), _appDataDir = new();
    public void Dispose() { _exeDir.Dispose(); _appDataDir.Dispose(); }

    private static readonly DateTime Now = new(2026, 10, 9, 14, 2, 0);
    private string ExeFile => _exeDir.File(AppPaths.SettingsFileName);
    private string AppFile => _appDataDir.File(AppPaths.SettingsFileName);
    private string Backups => Path.Combine(_appDataDir.Path, "Backups");
    private static string Good(bool timer = false) => SettingsService.Canonical(new AppSettings { ShowSessionTimer = timer });
    private const string Broken = "{ \"global_Settings\": ";
    private const string NewerTitle = "A newer settings file was found";
    private const string RestoreTitle = "Your settings couldn't be read";
    private const string MissingTitle = "Your settings file is missing";

    private static void Write(string path, string text, DateTime saved)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTime(path, saved);
    }

    /// <summary>A settings file in AppData, and a different, newer one beside the exe (an older version ran there).</summary>
    private void NewerOriginalBesideTheExe()
    {
        Write(AppFile, Good(), new DateTime(2026, 9, 1));
        Write(ExeFile, Good(timer: true), new DateTime(2026, 10, 1));
    }

    private sealed class Run
    {
        public readonly List<string> Asked = new();
        public readonly List<string> Bodies = new();
        public readonly List<Exception> Errors = new();
        /// <summary>"language" for every applyLanguage call and "ask" for every question, in the order they happened.</summary>
        public readonly List<string> Events = new();
        public IReadOnlyList<string>? Buttons;
        public int Sleeps;
    }

    private SettingsService? _opening;

    private (SettingsService Svc, Run Run) Open(Func<string, string, IReadOnlyList<string>, int?>? ask = null, string? settingsPath = null,
        Action? onSleep = null, Func<string>? note = null, Action? language = null)
    {
        var home = SettingsHome.Resolve(_exeDir.Path, _appDataDir.Path);
        var svc = new SettingsService(settingsPath ?? Path.Combine(home.ConfigDir, AppPaths.SettingsFileName));
        var run = new Run();
        _opening = svc;
        // As App.CopyBesideExe: the file beside the exe, when the settings folder is elsewhere.
        var besideExe = string.Equals(home.ConfigDir, _exeDir.Path, StringComparison.OrdinalIgnoreCase) ? null : ExeFile;
        StartupSettings.Open(svc, home, _exeDir.Path, besideExe,
            (title, body, choices) =>
            {
                run.Asked.Add(title);
                run.Bodies.Add(body);
                run.Events.Add("ask");
                run.Buttons = choices;
                return ask?.Invoke(title, body, choices);
            },
            (_, english) => english, Now, run.Errors.Add, _ => { run.Sleeps++; onSleep?.Invoke(); },
            () => { run.Events.Add("language"); language?.Invoke(); }, note ?? (() => "the note"));
        return (svc, run);
    }

    /// <summary>The names and bytes of every file in a folder tree: to prove a step wrote nothing.</summary>
    private static Dictionary<string, string> Snapshot(string dir) =>
        Directory.Exists(dir)
            ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(dir, f), f => Convert.ToBase64String(File.ReadAllBytes(f)))
            : new Dictionary<string, string>();

    private static SaveStatus SaveStatusOf(SettingsService svc)
    {
        SaveStatus? status = null;
        void Record(SaveStatus s) => status = s;
        svc.SaveCompleted += Record;
        try { svc.Save(); }
        finally { svc.SaveCompleted -= Record; }
        return status!.Value;
    }

    [Fact]
    public void Loaded_NoOtherCopy_AsksNothing_AndKeepsOneStartupCopy()
    {
        Write(AppFile, Good(), new DateTime(2026, 10, 1));

        var (svc, run) = Open();

        Assert.True(svc.LoadedSuccessfully);
        Assert.Empty(run.Asked);
        Assert.Empty(run.Errors);
        Assert.Single(Directory.GetFiles(Backups, "EVE MultiPreview_auto_*.json"));
    }

    [Fact]
    public void Loaded_NewerOtherCopy_NotPortable_AsksOnce()
    {
        NewerOriginalBesideTheExe();

        var (svc, run) = Open((_, _, _) => 0);                                        // "Keep my current settings", the first button

        Assert.Equal(new[] { NewerTitle }, run.Asked);
        Assert.False(svc.Settings.ShowSessionTimer);                                  // kept
        Assert.Single(Directory.GetFiles(Backups, "EVE MultiPreview_auto_*.json"));
        Assert.Equal(new[] { "language", "ask" }, run.Events);                        // the language is set before the window, and nothing was loaded again
    }

    [Fact]
    public void Loaded_NewerOtherCopy_Portable_NoNote_IsNeverAsked()
    {
        File.WriteAllText(_exeDir.File(AppPaths.PortableMarkerName), "");
        Write(ExeFile, Good(), new DateTime(2026, 9, 1));
        Write(AppFile, Good(timer: true), new DateTime(2026, 10, 1));
        Assert.NotNull(SettingsHome.Resolve(_exeDir.Path, _appDataDir.Path).OtherCopy);   // there is a newer AppData file

        var (svc, run) = Open((_, _, _) => 0);

        Assert.True(svc.LoadedSuccessfully);
        Assert.Empty(run.Asked);
        Assert.False(svc.Settings.ShowSessionTimer);
    }

    [Fact]
    public void Loaded_NewerOtherCopy_Portable_WithTheNote_IsAsked()
    {
        File.WriteAllText(_exeDir.File(AppPaths.PortableMarkerName), "");
        File.WriteAllText(_exeDir.File(AppPaths.MovedNoteName), "a move happened here");
        Write(ExeFile, Good(), new DateTime(2026, 9, 1));
        Write(AppFile, Good(timer: true), new DateTime(2026, 10, 1));

        var (svc, run) = Open((_, _, buttons) => buttons.ToList().IndexOf("Use the newer file"));

        Assert.Equal(new[] { NewerTitle }, run.Asked);
        Assert.True(svc.Settings.ShowSessionTimer);
        Assert.Equal(_exeDir.Path, Path.GetDirectoryName(svc.SettingsPath));
        Assert.Equal(new[] { "language", "ask", "language" }, run.Events);            // set again for the file that was loaded instead
    }

    [Fact]
    public void ACorruptFile_OffersTheOriginalBesideTheExe_AndWritesNoStartupCopy()
    {
        Write(AppFile, Broken, new DateTime(2026, 10, 1));
        Write(ExeFile, Good(timer: true), new DateTime(2026, 9, 1));

        var (svc, run) = Open((_, _, choices) => choices.Count - 1);                  // "Start with defaults"

        Assert.Equal(new[] { RestoreTitle }, run.Asked);
        Assert.Equal(0, run.Sleeps);                                                  // a corrupt file is not tried again: waiting can't fix it
        Assert.Equal(2, run.Buttons!.Count);
        Assert.Contains("the settings file beside MultiPreview.exe", run.Buttons[0]);
        Assert.False(svc.LoadedSuccessfully);
        Assert.Empty(Directory.Exists(Backups) ? Directory.GetFiles(Backups, "EVE MultiPreview_auto_*.json") : Array.Empty<string>());
        Assert.Equal(Broken, File.ReadAllText(AppFile));                              // left as it was
        Assert.Equal(new[] { "language", "ask" }, run.Events);
    }

    /// <summary>IDEAS P91, through the whole start-up sequence: the restore prompt says on which line the first problem
    /// is, and the error that goes to the log is described by that line alone (no character, value or path).</summary>
    [Fact]
    public void ACorruptFile_TheRestorePromptNamesTheLine_AndTheLogGetsTheLineOnly()
    {
        var (text, line) = BrokenSettings.WrongKind();
        Write(AppFile, text, new DateTime(2026, 10, 1));

        var (svc, run) = Open((_, _, choices) => choices.Count - 1);                  // "Start with defaults"

        Assert.False(svc.LoadedSuccessfully);
        Assert.Equal(new[] { RestoreTitle }, run.Asked);
        Assert.Contains(BrokenSettings.Where(line), Assert.Single(run.Bodies));
        Assert.DoesNotContain("Fixture", run.Bodies[0]);
        var logged = ErrorLog.Describe(Assert.Single(run.Errors));
        Assert.Equal($"JsonException: line {line}", logged);
        Assert.Equal(text, File.ReadAllText(AppFile));                                // and the file is still the player's
    }

    [Fact]
    public void ACorruptFile_Restored_SetsTheLanguageAgain()
    {
        Write(AppFile, Broken, new DateTime(2026, 10, 1));
        Write(ExeFile, Good(timer: true), new DateTime(2026, 9, 1));

        var (svc, run) = Open((_, _, _) => 0);                                        // restore the original beside the exe

        Assert.True(svc.LoadedSuccessfully);
        Assert.True(svc.Settings.ShowSessionTimer);
        Assert.Equal(new[] { "language", "ask", "language" }, run.Events);            // before the window, and for the restored file
    }

    [Fact]
    public void ALockedFile_IsTriedAgain_AndLoadsOnceReleased()
    {
        Write(AppFile, Good(timer: true), new DateTime(2026, 10, 1));
        var held = new FileStream(AppFile, FileMode.Open, FileAccess.Read, FileShare.None);
        var recorded = ErrorLog.Shared.Count;
        try
        {
            var (svc, run) = Open(onSleep: () => held.Dispose());

            Assert.Equal(1, run.Sleeps);
            Assert.True(svc.LoadedSuccessfully);
            Assert.True(svc.Settings.ShowSessionTimer);
            Assert.Empty(run.Asked);                                                  // no restore prompt
            Assert.Empty(run.Errors);
            Assert.Equal(recorded, ErrorLog.Shared.Count);                            // the attempts that failed counted for nothing
        }
        finally { held.Dispose(); }
    }

    [Fact]
    public void AFileStillLockedAfterTheRetries_GetsTheRestorePrompt_AndCountsOnce()
    {
        Write(AppFile, Good(), new DateTime(2026, 10, 1));
        using var held = new FileStream(AppFile, FileMode.Open, FileAccess.Read, FileShare.None);
        var recorded = ErrorLog.Shared.Count;

        var (svc, run) = Open();

        Assert.Equal(StartupSettings.Retries, run.Sleeps);
        Assert.False(svc.LoadedSuccessfully);
        Assert.Equal(new[] { RestoreTitle }, run.Asked);
        Assert.IsAssignableFrom<IOException>(Assert.Single(run.Errors));              // one event, one error
        Assert.Equal(recorded, ErrorLog.Shared.Count);                                // Load itself recorded none of the attempts
        var firstProblem = BrokenSettings.Where(0);
        Assert.DoesNotContain(firstProblem[..firstProblem.IndexOf('0')], Assert.Single(run.Bodies));   // a held file has no line to name
    }

    /// <summary>Fix wave A4. Something holds the file at sign-in past the retries, the restore prompt shows, and by the
    /// time the player answers the file is free again. Whatever they pick, the file itself is loaded: restoring an older
    /// copy would file the good current settings as "unreadable" and roll the player back.</summary>
    [Theory]
    [InlineData("restore")]
    [InlineData("defaults")]
    [InlineData("closed")]
    public void ALockThatClearsWhileThePromptIsUp_LoadsTheFileAndRestoresNothing(string answer)
    {
        Write(AppFile, Good(timer: true), new DateTime(2026, 10, 1));                 // today's settings
        Write(Path.Combine(Backups, "EVE MultiPreview_auto_2026-09-20_09-00-00.json"), Good(), new DateTime(2026, 9, 20));   // an older copy
        var current = File.ReadAllBytes(AppFile);
        var held = new FileStream(AppFile, FileMode.Open, FileAccess.Read, FileShare.None);
        try
        {
            var (svc, run) = Open((_, _, choices) =>
            {
                held.Dispose();                                                       // the other program lets go while the prompt is up
                return answer switch { "restore" => 0, "defaults" => choices.Count - 1, _ => null };
            });

            Assert.Equal(new[] { RestoreTitle }, run.Asked);
            Assert.True(svc.LoadedSuccessfully);
            Assert.True(svc.Settings.ShowSessionTimer);                               // the current settings, not the older copy
            Assert.Equal(current, File.ReadAllBytes(AppFile));
            Assert.Empty(Directory.GetFiles(Backups, "EVE MultiPreview_unreadable_*"));
            Assert.Equal(SaveStatus.Saved, SaveStatusOf(svc));                        // and saving works
            Assert.Equal(new[] { "language", "ask", "language" }, run.Events);
        }
        finally { held.Dispose(); }
    }

    [Fact]
    public void AQuestionThatThrows_IsRecorded_AndStartupGoesOn()
    {
        Write(AppFile, Broken, new DateTime(2026, 10, 1));
        var (broken, run1) = Open((_, _, _) => throw new InvalidOperationException("no window"));
        Assert.Contains(run1.Errors, e => e is InvalidOperationException);
        Assert.False(broken.LoadedSuccessfully);
        Assert.Equal(SaveStatus.BlockedAfterLoadError, SaveStatusOf(broken));         // on defaults, and nothing can overwrite the file
        Assert.Equal(Broken, File.ReadAllText(AppFile));

        File.Delete(AppFile);
        NewerOriginalBesideTheExe();
        var (loaded, run2) = Open((_, _, _) => throw new InvalidOperationException("no window"));
        Assert.Contains(run2.Errors, e => e is InvalidOperationException);
        Assert.True(loaded.LoadedSuccessfully);
        Assert.NotEmpty(Directory.GetFiles(Backups, "EVE MultiPreview_auto_*.json")); // the startup copy still happened
    }

    /// <summary>Setting the language has its own guard: a throw there skips neither the question nor the startup copy.</summary>
    [Fact]
    public void ALanguageThatThrows_IsRecorded_AndNothingIsSkipped()
    {
        NewerOriginalBesideTheExe();
        var (loaded, run) = Open((_, _, _) => 0, language: () => throw new FormatException("bad language file"));   // keep
        Assert.Contains(run.Errors, e => e is FormatException);
        Assert.Equal(new[] { NewerTitle }, run.Asked);                                // the newer-file question was still asked
        Assert.True(loaded.LoadedSuccessfully);
        Assert.Single(Directory.GetFiles(Backups, "EVE MultiPreview_auto_*.json"));   // and the startup copy still made

        File.WriteAllText(AppFile, Broken);
        var (broken, run2) = Open((_, _, c) => c.Count - 1, language: () => throw new FormatException("bad language file"));
        Assert.Contains(run2.Errors, e => e is FormatException);
        Assert.Equal(new[] { RestoreTitle }, run2.Asked);                             // the restore prompt too
        Assert.False(broken.LoadedSuccessfully);
    }

    [Fact]
    public void ANoteThatThrows_IsRecorded()
    {
        Write(ExeFile, Good(), new DateTime(2026, 9, 1));                             // first start: moved, note needed

        var (svc, run) = Open(note: () => throw new FormatException("bad translation"));

        Assert.True(svc.LoadedSuccessfully);
        Assert.Contains(run.Errors, e => e is FormatException);
    }

    [Fact]
    public void AFailedLoad_StartedWithDefaults_IsNotAFirstRun()
    {
        Write(AppFile, Broken, new DateTime(2026, 10, 1));
        var (failed, _) = Open((_, _, choices) => choices.Count - 1);
        Assert.False(failed.Settings.SetupCompleted);                                 // defaults say "first run"...
        Assert.False(StartupSettings.NeedsSetupWizard(failed));                       // ...but the wizard stays away

        Write(AppFile, Good(), new DateTime(2026, 10, 2));                            // a file that loads
        var (fresh, _) = Open();
        fresh.Settings.SetupCompleted = false;                                        // a first run, as a new player's file says
        Assert.True(StartupSettings.NeedsSetupWizard(fresh));
    }

    // ── Fix wave A3: a settings file that is missing ─────────────────────────

    /// <summary>After a completed move: the note is beside the exe, the copy from before the move too, and the settings
    /// folder holds startup copies saved after it. Then the settings file itself goes missing.</summary>
    private (string Newest, string Older) MovedThenTheFileWentMissing()
    {
        File.WriteAllText(_exeDir.File(AppPaths.MovedNoteName), "the note");
        Write(ExeFile, Good(), new DateTime(2026, 9, 1));                             // months old
        var older = Path.Combine(Backups, "EVE MultiPreview_auto_2026-10-05_09-00-00.json");
        var newest = Path.Combine(Backups, "EVE MultiPreview_auto_2026-10-07_09-00-00.json");
        Write(older, Good(timer: true), new DateTime(2026, 10, 5, 9, 0, 0));
        Write(newest, SettingsService.Canonical(new AppSettings { ShowSessionTimer = true, LockPositions = true }), new DateTime(2026, 10, 7, 9, 0, 0));
        return (newest, older);
    }

    [Fact]
    public void AMissingFile_WithNewerStartupCopies_AsksBeforeAnythingIsWritten()
    {
        MovedThenTheFileWentMissing();
        var appDataBefore = Snapshot(_appDataDir.Path);
        var exeBefore = Snapshot(_exeDir.Path);
        Dictionary<string, string>? whenAsked = null;

        var (svc, run) = Open((_, _, _) =>
        {
            whenAsked = Snapshot(_appDataDir.Path);
            return null;                                                              // closed with the X
        });

        Assert.Equal(new[] { MissingTitle }, run.Asked);
        Assert.Equal(appDataBefore, whenAsked);                                       // nothing made a file before the answer
        Assert.Equal(4, run.Buttons!.Count);                                          // newest first, then the file beside the exe, then "Start fresh"
        Assert.Contains(new DateTime(2026, 10, 7, 9, 0, 0).ToString("g"), run.Buttons[0]);
        Assert.Contains("copy taken when MultiPreview started", run.Buttons[0]);
        Assert.Contains(new DateTime(2026, 10, 5, 9, 0, 0).ToString("g"), run.Buttons[1]);
        Assert.Contains("the settings file beside MultiPreview.exe", run.Buttons[2]);
        Assert.Equal("Start fresh", run.Buttons[3]);
        Assert.Contains("is missing", run.Bodies[0]);
        Assert.Contains(AppFile, run.Bodies[0]);
        Assert.DoesNotContain("couldn't read", run.Bodies[0]);
        Assert.Contains("\"Start fresh\"", run.Bodies[0]);
        Assert.Contains("Your backups stay in the Backups folder", run.Bodies[0]);
        Assert.Equal(new[] { "language", "ask", "language" }, run.Events);

        // Closed: this session runs on defaults, and nothing is written.
        Assert.False(File.Exists(AppFile));
        Assert.False(svc.LoadedSuccessfully);
        Assert.Equal(SaveStatus.BlockedAfterLoadError, SaveStatusOf(svc));
        Assert.False(StartupSettings.NeedsSetupWizard(svc));
        Assert.Empty(run.Errors);
        Assert.Equal(appDataBefore, Snapshot(_appDataDir.Path));
        Assert.Equal(exeBefore, Snapshot(_exeDir.Path));

        var (_, again) = Open((_, _, _) => null);                                     // …and the prompt returns on the next start
        Assert.Equal(new[] { MissingTitle }, again.Asked);
    }

    [Fact]
    public void AMissingFile_Restore_LoadsThatCopy_WithoutTheWizard()
    {
        var (newest, _) = MovedThenTheFileWentMissing();
        var backupsBefore = Snapshot(Backups);

        var (svc, run) = Open((_, _, _) => 0);                                        // the newest copy

        Assert.Equal(new[] { MissingTitle }, run.Asked);
        Assert.True(svc.LoadedSuccessfully);
        Assert.True(svc.Settings.LockPositions);                                     // the newest copy's settings
        Assert.Equal(File.ReadAllBytes(newest), File.ReadAllBytes(AppFile));
        Assert.False(StartupSettings.NeedsSetupWizard(svc));
        Assert.Equal(SaveStatus.Saved, SaveStatusOf(svc));
        Assert.Empty(run.Errors);
        Assert.Equal(backupsBefore, Snapshot(Backups));                               // nothing was "unreadable", and no second copy of the same file
        Assert.Equal(new[] { "language", "ask", "language" }, run.Events);

        File.WriteAllText(AppFile, File.ReadAllText(newest));                         // (the save above rewrote it)
        var (_, next) = Open();                                                       // the next start asks nothing
        Assert.Empty(next.Asked);
    }

    [Fact]
    public void AMissingFile_TheOlderCopyBesideTheExe_CanBeChosenToo()
    {
        MovedThenTheFileWentMissing();

        var (svc, run) = Open((_, _, choices) => choices.Count - 2);                  // the file beside the exe

        Assert.Equal(new[] { MissingTitle }, run.Asked);                              // asked, not decided for the player
        Assert.True(svc.LoadedSuccessfully);
        Assert.False(svc.Settings.ShowSessionTimer);                                  // the months-old settings, because the player chose them
        Assert.Equal(File.ReadAllBytes(ExeFile), File.ReadAllBytes(AppFile));
        Assert.Empty(run.Errors);
    }

    [Fact]
    public void AMissingFile_StartFresh_IsAFirstRun_AndKeepsTheBackups()
    {
        LegacyConfigGuard.ThrowIfPresent();                                           // Load creates a file here
        MovedThenTheFileWentMissing();
        var backupsBefore = Snapshot(Backups);
        var exeBefore = Snapshot(_exeDir.Path);

        var (svc, run) = Open((_, _, choices) => choices.Count - 1);                  // "Start fresh"

        Assert.Equal(new[] { MissingTitle }, run.Asked);
        Assert.True(svc.LoadedSuccessfully);
        Assert.True(File.Exists(AppFile));                                            // a file of defaults
        Assert.False(svc.Settings.ShowSessionTimer);
        Assert.True(StartupSettings.NeedsSetupWizard(svc));                           // the first-run path: the setup wizard
        Assert.Equal(SaveStatus.Saved, SaveStatusOf(svc));                            // saving allowed
        Assert.Empty(run.Errors);
        Assert.Equal(backupsBefore, Snapshot(Backups));                               // every backup is still there, and none was added
        Assert.Equal(exeBefore, Snapshot(_exeDir.Path));

        var (_, next) = Open();                                                       // the next start: a normal one
        Assert.Empty(next.Asked);
    }

    /// <summary>The only backup is older than the file beside the exe: nothing newer would be lost, so that file is
    /// copied back without a question, as before (a new Windows profile, an interrupted first move).</summary>
    [Fact]
    public void AMissingFile_WithOnlyAnOlderBackup_IsCopiedBackSilently()
    {
        File.WriteAllText(_exeDir.File(AppPaths.MovedNoteName), "the note");
        Write(ExeFile, Good(timer: true), new DateTime(2026, 9, 1));
        Write(Path.Combine(Backups, "EVE MultiPreview_2026-08-01_10-00-00.json"), Good(), new DateTime(2026, 8, 1, 10, 0, 0));
        Write(Path.Combine(Backups, "EVE MultiPreview_auto_2026-09-01_00-00-00.json"), Good(timer: true), new DateTime(2026, 9, 1));   // the same age: not newer

        var (svc, run) = Open();

        Assert.Empty(run.Asked);
        Assert.Empty(run.Errors);
        Assert.True(svc.LoadedSuccessfully);
        Assert.True(svc.Settings.ShowSessionTimer);
        Assert.Equal(File.ReadAllBytes(ExeFile), File.ReadAllBytes(AppFile));
    }

    [Fact]
    public void AMissingFile_WithNothingAnywhere_IsAFirstRun_WithoutAPrompt()
    {
        LegacyConfigGuard.ThrowIfPresent();                                           // Load creates a file here
        Assert.False(StartupSettings.MissingWithCopies(AppFile, ExeFile));            // missing, but there is nothing to restore

        var (svc, run) = Open();

        Assert.Empty(run.Asked);
        Assert.Empty(run.Errors);
        Assert.True(svc.LoadedSuccessfully);
        Assert.True(File.Exists(AppFile));
        Assert.True(StartupSettings.NeedsSetupWizard(svc));
    }

    /// <summary>The look the first question is asked in, as App makes it: App's applyLanguage hook also shows the look the
    /// settings hold (ApplySavedLook), so a question is asked in the look of the file loaded so far, or of the defaults
    /// (Classic) when none was. <paramref name="startIn"/> is the look the process was in, which the question must not show.</summary>
    private string LookOfTheQuestion(EveMultiPreview.SettingsUi.UiStyle startIn)
    {
        string? seen = null;
        EveMultiPreview.SettingsUi.UiStyles.Set(startIn);
        Open((_, _, _) => { seen ??= EveMultiPreview.SettingsUi.UiStyles.Current.Id; return 0; },
            language: () => EveMultiPreview.SettingsUi.UiStyles.Set(_opening!.Settings.UiStyle));
        return seen ?? "no question was asked";
    }

    /// <summary>Spec §10 (Task 1 carry): the missing-file and restore prompts are windows, so they are drawn in the look
    /// the settings name, not in the look the process started in. A missing or unreadable file names none: Classic, the default.</summary>
    [Fact]
    public void TheStartupQuestions_AreAskedInTheLookOfTheSettings() => Sta.Run(() =>
    {
        var ui = EveMultiPreview.SettingsUi.UiStyles.Windows11;
        try
        {
            Write(Path.Combine(Backups, "EVE MultiPreview_2026-10-01_12-00-00.json"), Good(), new DateTime(2026, 10, 1, 12, 0, 0));
            Assert.Equal("classic", LookOfTheQuestion(ui));                              // missing file: the defaults' look

            File.Delete(AppFile);
            Write(AppFile, Broken, new DateTime(2026, 10, 2));
            Assert.Equal("classic", LookOfTheQuestion(ui));                              // unreadable file: restore prompt

            Write(AppFile, SettingsService.Canonical(new AppSettings { UiStyle = "windows11" }), new DateTime(2026, 9, 1));
            Write(ExeFile, Good(timer: true), new DateTime(2026, 10, 1));
            Assert.Equal("windows11", LookOfTheQuestion(EveMultiPreview.SettingsUi.UiStyles.Classic));   // newer-file question: the loaded look
        }
        finally { EveMultiPreview.SettingsUi.UiStyles.Set(ui); }
    });

    /// <summary>Backups but no file beside the exe (the settings never lived there): still a missing file, not a first run.</summary>
    [Fact]
    public void AMissingFile_WithBackupsButNoFileBesideTheExe_Asks()
    {
        Write(Path.Combine(Backups, "EVE MultiPreview_2026-10-01_12-00-00.json"), Good(timer: true), new DateTime(2026, 10, 1, 12, 0, 0));
        Assert.True(StartupSettings.MissingWithCopies(AppFile, ExeFile));

        var (svc, run) = Open((_, _, _) => 0);

        Assert.Equal(new[] { MissingTitle }, run.Asked);
        Assert.Equal(2, run.Buttons!.Count);
        Assert.Contains("a saved copy in the Backups folder", run.Buttons[0]);
        Assert.True(svc.Settings.ShowSessionTimer);
    }

    [Fact]
    public void APortableFolder_WithItsFileDeleted_AsksWhenItHasBackups()
    {
        LegacyConfigGuard.ThrowIfPresent();
        File.WriteAllText(_exeDir.File(AppPaths.PortableMarkerName), "");
        var copy = Path.Combine(_exeDir.Path, "Backups", "EVE MultiPreview_auto_2026-10-07_09-00-00.json");
        Write(copy, Good(timer: true), new DateTime(2026, 10, 7, 9, 0, 0));

        var (svc, run) = Open((_, _, _) => 0);

        Assert.Equal(new[] { MissingTitle }, run.Asked);
        Assert.Equal(2, run.Buttons!.Count);                                          // the copy, and "Start fresh"
        Assert.True(svc.Settings.ShowSessionTimer);
        Assert.Equal(File.ReadAllBytes(copy), File.ReadAllBytes(ExeFile));            // restored beside the exe
        Assert.Empty(Directory.GetFileSystemEntries(_appDataDir.Path));               // nothing in AppData

        File.Delete(ExeFile);
        Directory.Delete(Path.Combine(_exeDir.Path, "Backups"), true);
        var (fresh, none) = Open();                                                   // no backups either: a first run
        Assert.Empty(none.Asked);
        Assert.True(StartupSettings.NeedsSetupWizard(fresh));
    }

    /// <summary>A prompt that can't be shown is a prompt that wasn't answered: nothing is written, exactly as when it is
    /// closed, and it returns on the next start.</summary>
    [Fact]
    public void AMissingFilePromptThatThrows_WritesNothing()
    {
        MovedThenTheFileWentMissing();
        var before = Snapshot(_appDataDir.Path);

        var (svc, run) = Open((_, _, _) => throw new InvalidOperationException("no window"));

        Assert.Contains(run.Errors, e => e is InvalidOperationException);
        Assert.Equal(new[] { MissingTitle }, run.Asked);                              // and no second, different prompt
        Assert.False(File.Exists(AppFile));
        Assert.False(svc.LoadedSuccessfully);
        Assert.False(StartupSettings.NeedsSetupWizard(svc));
        Assert.Equal(before, Snapshot(_appDataDir.Path));
    }

    [Fact]
    public void AMissingFile_ARestoreThatFails_AsksAgain()
    {
        var (newest, _) = MovedThenTheFileWentMissing();
        int asked = 0;

        var (svc, run) = Open((_, _, _) =>
        {
            if (asked++ == 0) File.WriteAllText(newest, Broken);                      // goes bad after it was listed
            return 0;
        });

        Assert.Equal(new[] { MissingTitle, MissingTitle }, run.Asked);
        Assert.StartsWith("That copy couldn't be restored. Pick another.", run.Bodies[1]);
        Assert.DoesNotContain("couldn't be restored", run.Bodies[0]);
        Assert.Equal(3, run.Buttons!.Count);                                          // the bad copy is no longer offered
        Assert.True(svc.LoadedSuccessfully);
        Assert.True(svc.Settings.ShowSessionTimer);                                   // the next copy
        Assert.False(svc.Settings.LockPositions);
    }

    // ── IDEAS P43 ───────────────────────────────────────────────────────────────

    private const string PresetsTitle = "Newer layout presets were found";
    private string AppPresets => _appDataDir.File(SettingsHome.PresetsFileName);
    private string ExePresets => _exeDir.File(SettingsHome.PresetsFileName);

    /// <summary>Settings and presets in AppData, and other presets beside the exe saved later (an older version edited them).</summary>
    private void PresetsEditedInAnOlderVersion()
    {
        Write(AppFile, Good(), new DateTime(2026, 10, 1));
        Write(AppPresets, SettingsHomeTests.PresetsText("Wall", "Fleet"), new DateTime(2026, 10, 1));
        Write(ExePresets, SettingsHomeTests.PresetsText("Wall", "Fleet", "Mining"), new DateTime(2026, 10, 5));
    }

    [Fact]
    public void NewerPresets_AreAskedAboutOnce_AsTheirOwnQuestion_AfterTheSettingsQuestion()
    {
        NewerOriginalBesideTheExe();                                                  // the settings differ too
        Write(AppPresets, SettingsHomeTests.PresetsText("Wall"), new DateTime(2026, 9, 1));
        Write(ExePresets, SettingsHomeTests.PresetsText("Wall", "Fleet"), new DateTime(2026, 10, 1));
        var edited = File.ReadAllBytes(ExePresets);

        var (svc, run) = Open((title, _, buttons) => title == NewerTitle ? 0 : buttons.ToList().IndexOf("Use the newer layout presets"));   // keep the settings, take the presets

        Assert.Equal(new[] { NewerTitle, PresetsTitle }, run.Asked);
        Assert.False(svc.Settings.ShowSessionTimer);                                  // the settings question was its own
        Assert.Equal(edited, File.ReadAllBytes(AppPresets));
        Assert.Single(Directory.GetFiles(Backups, "layout_presets_replaced_*.json"));
        Assert.Empty(run.Errors);

        var (_, next) = Open((_, _, _) => 0);                                         // answered: the next start asks nothing
        Assert.Empty(next.Asked);
    }

    [Fact]
    public void KeepingMyPresets_LeavesBothFilesAlone_AndTheQuestionWaits()
    {
        PresetsEditedInAnOlderVersion();
        var app = File.ReadAllBytes(AppPresets);
        var exe = File.ReadAllBytes(ExePresets);

        var (_, run) = Open((_, _, buttons) => buttons.ToList().IndexOf("Keep my current layout presets"));   // the first button, the safe one

        Assert.Equal(new[] { PresetsTitle }, run.Asked);
        Assert.Equal(app, File.ReadAllBytes(AppPresets));
        Assert.Equal(exe, File.ReadAllBytes(ExePresets));
        Assert.Empty(Directory.GetFiles(Backups, "layout_presets_*"));

        var (_, next) = Open((_, _, _) => 0);
        Assert.Empty(next.Asked);                                                     // not asked again until the file beside the exe changes
        Assert.Equal(app, File.ReadAllBytes(AppPresets));
    }

    [Fact]
    public void ClosingThePresetsQuestion_ChangesNothing_AndItIsAskedAgain()
    {
        PresetsEditedInAnOlderVersion();
        var app = File.ReadAllBytes(AppPresets);

        var (_, first) = Open();                                                      // no answer
        var (svc, second) = Open();

        Assert.Equal(new[] { PresetsTitle }, first.Asked);
        Assert.Equal(new[] { PresetsTitle }, second.Asked);
        Assert.True(svc.LoadedSuccessfully);
        Assert.Equal(app, File.ReadAllBytes(AppPresets));
        Assert.Empty(Directory.GetFiles(Backups, "layout_presets_*"));
    }

    [Fact]
    public void UsingTheNewerPresets_BacksUpFirst_ThenCopies()
    {
        PresetsEditedInAnOlderVersion();
        var app = File.ReadAllBytes(AppPresets);
        var exe = File.ReadAllBytes(ExePresets);

        var (_, run) = Open((_, _, buttons) => buttons.ToList().IndexOf("Use the newer layout presets"));

        Assert.Equal(new[] { PresetsTitle }, run.Asked);
        Assert.Equal(exe, File.ReadAllBytes(AppPresets));
        Assert.Equal(exe, File.ReadAllBytes(ExePresets));
        Assert.Equal(app, File.ReadAllBytes(Assert.Single(Directory.GetFiles(Backups, "layout_presets_replaced_*.json"))));
    }

    [Fact]
    public void WithoutNewerPresets_NothingIsAsked()
    {
        PresetsEditedInAnOlderVersion();
        File.SetLastWriteTime(ExePresets, new DateTime(2026, 9, 1));                  // older

        var (_, run) = Open((_, _, _) => 0);

        Assert.Empty(run.Asked);
    }

    [Fact]
    public void AQuestionThatThrows_AboutThePresets_IsRecorded_AndStartupGoesOn()
    {
        PresetsEditedInAnOlderVersion();

        var (svc, run) = Open((_, _, _) => throw new InvalidOperationException("no window"));

        Assert.Contains(run.Errors, e => e is InvalidOperationException);
        Assert.True(svc.LoadedSuccessfully);
        Assert.Single(Directory.GetFiles(Backups, "EVE MultiPreview_auto_*.json"));   // the startup copy still made
    }

    [Fact]
    public void WhenTheSettingsDontLoad_OnlyTheRestorePromptIsShown()
    {
        PresetsEditedInAnOlderVersion();
        File.WriteAllText(AppFile, Broken);

        var (svc, run) = Open((_, _, choices) => choices.Count - 1);

        Assert.Equal(new[] { RestoreTitle }, run.Asked);
        Assert.False(svc.LoadedSuccessfully);
    }

    /// <summary>Case (c): the settings file is missing from AppData, the one beside the exe can't be read and is newer than
    /// every backup, so the settings stay beside the exe. The restore prompt used to list only that folder's backups.</summary>
    private void UnreadableBesideTheExe_AppDataHasBackups()
    {
        Write(ExeFile, Broken, new DateTime(2026, 10, 8));
        Write(Path.Combine(Backups, "EVE MultiPreview_auto_2026-10-01_09-00-00.json"), Good(timer: true), new DateTime(2026, 10, 1, 9, 0, 0));
    }

    [Fact]
    public void AnUnreadableFileBesideTheExe_TheRestorePromptListsTheSettingsFoldersBackups()
    {
        UnreadableBesideTheExe_AppDataHasBackups();

        var (svc, run) = Open((_, _, _) => 0);                                        // the first copy offered

        Assert.Equal(new[] { RestoreTitle }, run.Asked);
        Assert.Equal(2, run.Buttons!.Count);                                          // that backup, and "Start with defaults"
        Assert.Contains("copy taken when MultiPreview started", run.Buttons[0]);
        Assert.Equal(_exeDir.Path, Path.GetDirectoryName(svc.SettingsPath));          // still the file beside the exe
        Assert.True(svc.LoadedSuccessfully);
        Assert.True(svc.Settings.ShowSessionTimer);                                   // the AppData backup's settings
        Assert.Single(Directory.GetFiles(Path.Combine(_exeDir.Path, "Backups"), "EVE MultiPreview_unreadable_*"));   // the unreadable file is kept
    }

    [Fact]
    public void AnUnreadableFileBesideTheExe_StartWithDefaults_LeavesEverythingAsItWas()
    {
        UnreadableBesideTheExe_AppDataHasBackups();
        var file = File.ReadAllBytes(ExeFile);
        var backups = Snapshot(Backups);

        var (svc, run) = Open((_, _, choices) => choices.Count - 1);

        Assert.Equal(new[] { RestoreTitle }, run.Asked);
        Assert.False(svc.LoadedSuccessfully);
        Assert.Equal(file, File.ReadAllBytes(ExeFile));                               // left as it was (Load's own .bak copy aside)
        Assert.False(Directory.Exists(Path.Combine(_exeDir.Path, "Backups")));        // nothing filed as unreadable
        Assert.Equal(backups, Snapshot(Backups));
    }
}
