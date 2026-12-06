using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #57: the settings move from beside the exe to %APPDATA%\EVE MultiPreview. Every test passes its own
/// temp folders as the exe folder and the AppData folder: the real ones are never touched.</summary>
public class SettingsHomeTests : IDisposable
{
    private readonly TempDir _t = new();
    private string Exe => _t.File("exe");
    private string AppData => Path.Combine(_t.Path, "Roaming", AppPaths.AppDataFolderName);
    private string ExeFile => Path.Combine(Exe, AppPaths.SettingsFileName);
    private string AppFile => Path.Combine(AppData, AppPaths.SettingsFileName);

    public SettingsHomeTests()
    {
        Directory.CreateDirectory(Exe);
        Directory.CreateDirectory(Path.GetDirectoryName(AppData)!);
    }

    public void Dispose() => _t.Dispose();

    /// <summary>A settings file as Save writes it, with one setting changed, so a file of defaults can't pass for it.</summary>
    private static string SettingsText() => SettingsService.Canonical(new AppSettings { ShowSessionTimer = true });
    private static string DefaultsText() => SettingsService.Canonical(new AppSettings());

    /// <summary>A directory junction, made with cmd's mklink /J: no admin rights needed, and no window.</summary>
    internal static void Junction(string link, string target)
    {
        var psi = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var arg in new[] { "/c", "mklink", "/J", link, target }) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit(10_000);
        Assert.True(Directory.Exists(link), "mklink /J failed: " + output);
    }

    [Fact]
    public void FirstStart_CopiesTheSettingsAndLeavesTheOriginal()
    {
        File.WriteAllText(ExeFile, SettingsText());
        var saved = new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(ExeFile, saved);
        File.WriteAllText(Path.Combine(Exe, "layout_presets.json"), "[]");
        Directory.CreateDirectory(Path.Combine(Exe, "Backups"));
        File.WriteAllText(Path.Combine(Exe, "Backups", "EVE MultiPreview_2026-08-01_10-00-00.json"), SettingsText());
        var original = File.ReadAllBytes(ExeFile);

        var home = SettingsHome.Resolve(Exe, AppData);

        Assert.Equal(AppData, home.ConfigDir);
        Assert.True(home.Moved);
        Assert.False(home.Portable);
        Assert.True(home.NoteNeeded);
        Assert.Equal(original, File.ReadAllBytes(AppFile));                 // the same bytes in AppData
        Assert.Equal(original, File.ReadAllBytes(ExeFile));                 // the original is untouched…
        Assert.Equal(saved, File.GetLastWriteTimeUtc(ExeFile));             // …even its time
        Assert.Equal(saved, File.GetLastWriteTimeUtc(AppFile));             // the copy keeps it, so the original isn't "newer"
        Assert.Equal("[]", File.ReadAllText(Path.Combine(AppData, "layout_presets.json")));
        Assert.True(File.Exists(Path.Combine(AppData, "Backups", "EVE MultiPreview_2026-08-01_10-00-00.json")));
        Assert.Empty(Directory.GetFiles(_t.Path, "*.tmp", SearchOption.AllDirectories));
        Assert.Contains(home.Notes, n => n.StartsWith("Settings moved", StringComparison.Ordinal));
    }

    [Fact]
    public void SecondStart_UsesAppDataAndCopiesNothing()
    {
        File.WriteAllText(ExeFile, SettingsText());
        File.SetLastWriteTimeUtc(ExeFile, DateTime.UtcNow.AddDays(-1));
        SettingsHome.Resolve(Exe, AppData);
        var settings = new SettingsService(AppFile);
        settings.Load();
        settings.Settings.ShowSessionTimer = false;                          // a change made in the new place
        settings.Save();
        var saved = File.ReadAllBytes(AppFile);
        File.WriteAllText(Path.Combine(Exe, AppPaths.MovedNoteName), "note");

        var again = SettingsHome.Resolve(Exe, AppData);

        Assert.Equal(AppData, again.ConfigDir);
        Assert.False(again.Moved);
        Assert.Null(again.OtherCopy);                                        // the copy beside the exe is older: no question
        Assert.False(again.NoteNeeded);                                      // the note is there
        Assert.Equal(saved, File.ReadAllBytes(AppFile));
    }

    [Fact]
    public void ANewerDifferentFileBesideTheExe_IsOffered()
    {
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, SettingsText());
        File.SetLastWriteTimeUtc(AppFile, new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(ExeFile, DefaultsText());                                                  // other settings…
        File.SetLastWriteTimeUtc(ExeFile, new DateTime(2026, 10, 5, 0, 0, 0, DateTimeKind.Utc));     // …saved later
        Assert.Equal(ExeFile, SettingsHome.Resolve(Exe, AppData).OtherCopy);

        File.SetLastWriteTimeUtc(ExeFile, new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc));      // older: never asked
        Assert.Null(SettingsHome.Resolve(Exe, AppData).OtherCopy);

        File.Copy(AppFile, ExeFile, overwrite: true);                                                // the same bytes, newer
        File.SetLastWriteTimeUtc(ExeFile, new DateTime(2026, 10, 9, 0, 0, 0, DateTimeKind.Utc));
        Assert.Null(SettingsHome.Resolve(Exe, AppData).OtherCopy);
    }

    [Fact]
    public void PortableMarker_KeepsEverythingBesideTheExe()
    {
        File.WriteAllText(Path.Combine(Exe, AppPaths.PortableMarkerName), "");
        File.WriteAllText(ExeFile, SettingsText());

        var home = SettingsHome.Resolve(Exe, AppData);

        Assert.Equal(Exe, home.ConfigDir);
        Assert.True(home.Portable);
        Assert.False(home.Moved);
        Assert.False(home.NoteNeeded);
        Assert.False(Directory.Exists(AppData));                             // nothing made in AppData

        // Explorer with hidden extensions makes portable.txt.txt: still portable.
        File.Move(Path.Combine(Exe, AppPaths.PortableMarkerName), Path.Combine(Exe, AppPaths.PortableMarkerName + ".txt"));
        Assert.True(SettingsHome.Resolve(Exe, AppData).Portable);

        // Turned portable after a move: the AppData file is the newer one, and is offered.
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, DefaultsText());
        File.SetLastWriteTimeUtc(AppFile, File.GetLastWriteTimeUtc(ExeFile).AddDays(1));
        Assert.Equal(AppFile, SettingsHome.Resolve(Exe, AppData).OtherCopy);
    }

    [Fact]
    public void ANewPlayer_StartsInAppData()
    {
        var home = SettingsHome.Resolve(Exe, AppData);

        Assert.Equal(AppData, home.ConfigDir);
        Assert.False(home.Moved);
        Assert.False(home.NoteNeeded);
        Assert.True(Directory.Exists(AppData));
        Assert.False(File.Exists(AppFile));                                  // Load creates it (importing EVE-O Preview, as before)
        Assert.Empty(Directory.GetFileSystemEntries(Exe));                   // nothing written beside the exe
    }

    [Fact]
    public void AnUnreadableFile_StaysBesideTheExeUntilItLoads()
    {
        File.WriteAllText(ExeFile, "{ \"global_Settings\": ");

        var home = SettingsHome.Resolve(Exe, AppData);

        Assert.Equal(Exe, home.ConfigDir);
        Assert.False(home.Moved);
        Assert.False(File.Exists(AppFile));
        Assert.Contains(home.Notes, n => n.Contains("can't be read"));

        File.WriteAllText(ExeFile, SettingsText());                          // restored: the next start moves it
        Assert.True(SettingsHome.Resolve(Exe, AppData).Moved);
    }

    [Fact]
    public void ALinkedSettingsFolder_IsNeverWrittenThrough()
    {
        var elsewhere = _t.File("elsewhere");
        Directory.CreateDirectory(elsewhere);
        Junction(AppData, elsewhere);
        File.WriteAllText(ExeFile, SettingsText());

        var home = SettingsHome.Resolve(Exe, AppData);

        Assert.Equal(Exe, home.ConfigDir);
        Assert.Empty(Directory.GetFileSystemEntries(elsewhere));
        Assert.Contains("is a link", Assert.Single(home.Errors));               // counted, so the tray shows it
        Assert.Empty(home.Notes);
        Assert.True(SettingsHome.IsLink(AppData));
        Assert.False(SettingsHome.IsLink(Exe));
        Assert.False(SettingsHome.IsLink(ExeFile));
        Assert.False(SettingsHome.IsLink(_t.File("missing")));
    }

    [Fact]
    public void ALinkedBackupsFolder_IsLeftBehind()
    {
        var elsewhere = _t.File("elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "secret.json"), "{}");
        Junction(Path.Combine(Exe, "Backups"), elsewhere);
        File.WriteAllText(ExeFile, SettingsText());

        var home = SettingsHome.Resolve(Exe, AppData);

        Assert.True(home.Moved);
        Assert.False(File.Exists(Path.Combine(AppData, "Backups", "secret.json")));
    }

    [Fact]
    public void ACopy_NeverWritesThroughALink()
    {
        var elsewhere = _t.File("elsewhere");
        Directory.CreateDirectory(elsewhere);
        var link = _t.File("target.json");
        Junction(link, elsewhere);                                           // a link where the copy is about to go
        File.WriteAllText(ExeFile, SettingsText());

        Assert.ThrowsAny<Exception>(() => SettingsHome.CopyNoFollow(ExeFile, link, overwrite: true));
        Assert.Empty(Directory.GetFileSystemEntries(elsewhere));
        Assert.Empty(Directory.GetFiles(_t.Path, "*.tmp"));
    }

    [Fact]
    public void TheCheck_WantsTheSameBytesAndTheSameSettings()
    {
        var original = _t.File("a.json");
        var copy = _t.File("b.json");
        File.WriteAllText(original, SettingsText());
        File.Copy(original, copy);
        Assert.True(SettingsHome.IsSameSettingsFile(copy, original));

        File.WriteAllText(copy, SettingsText() + " ");                       // the same settings, other bytes: not a true copy
        Assert.False(SettingsHome.IsSameSettingsFile(copy, original));
        File.WriteAllText(copy, SettingsText()[..100]);                      // cut short
        Assert.False(SettingsHome.IsSameSettingsFile(copy, original));

        File.WriteAllText(original, "{ \"global_Settings\": ");               // the same bytes, but they don't load
        File.Copy(original, copy, overwrite: true);
        Assert.False(SettingsHome.IsSameSettingsFile(copy, original));
    }

    [Fact]
    public void ACopyThatFailsTheCheck_LeavesNoTargetAndNoTempFile()
    {
        var source = _t.File("a.json");
        var target = _t.File("b.json");
        File.WriteAllText(source, "{ \"global_Settings\": ");

        Assert.ThrowsAny<Exception>(() => SettingsHome.CopyNoFollow(source, target, overwrite: false, verifySettings: true));

        Assert.False(File.Exists(target));
        Assert.Empty(Directory.GetFiles(_t.Path, "*.tmp"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("emp-relative-appdata-test")]
    public void AnAppDataPathThatIsNotFull_KeepsTheSettingsBesideTheExe(string appData)
    {
        File.WriteAllText(ExeFile, SettingsText());

        var home = SettingsHome.Resolve(Exe, appData);

        Assert.Equal(Exe, home.ConfigDir);
        Assert.False(home.Moved);
        Assert.False(home.NoteNeeded);
        Assert.Equal(new[] { ExeFile }, Directory.GetFileSystemEntries(Exe));
        Assert.False(Directory.Exists(Path.GetFullPath("emp-relative-appdata-test")));   // nothing made where the app started
        Assert.Contains("not a full path", Assert.Single(home.Errors));
        Assert.Empty(home.Notes);
    }

    /// <summary>A fallback to the exe folder is recorded as an error (counted, once), other lines as notes.</summary>
    [Fact]
    public void AFallbackToTheExeFolder_IsCountedAsAnError()
    {
        File.WriteAllText(ExeFile, SettingsText());
        var log = new ErrorLog(() => _t.File(Path.Combine("Logs", "error_log.txt")));

        SettingsHome.Report(SettingsHome.Resolve(Exe, ""), log, new DateTime(2026, 10, 9, 14, 2, 0));

        Assert.Equal(1, log.Count);
        Assert.Contains("not a full path", File.ReadAllText(log.FilePath));

        var moved = SettingsHome.Resolve(Exe, AppData);                       // a normal first start: a note, no error
        Assert.Empty(moved.Errors);
        SettingsHome.Report(moved, log, new DateTime(2026, 10, 9, 14, 3, 0));
        Assert.Equal(1, log.Count);
        Assert.Contains("Settings moved", File.ReadAllText(log.FilePath));
    }

    /// <summary>portable.txt wins over an AppData path that can't be used: the install is portable, nothing is an
    /// error, and no file in that unusable place is offered.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("emp-relative-appdata-test")]
    public void APortableInstall_WithAnUnusableAppDataPath_IsStillPortable(string appData)
    {
        File.WriteAllText(Path.Combine(Exe, AppPaths.PortableMarkerName), "");
        File.WriteAllText(ExeFile, SettingsText());

        var home = SettingsHome.Resolve(Exe, appData);

        Assert.True(home.Portable);
        Assert.Equal(Exe, home.ConfigDir);
        Assert.Null(home.OtherCopy);
        Assert.Empty(home.Errors);
        Assert.Empty(home.Notes);
    }

    [Fact]
    public void APortableInstall_IsNotOfferedAFileInALinkedAppDataFolder()
    {
        var elsewhere = _t.File("elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, AppPaths.SettingsFileName), DefaultsText());
        Junction(AppData, elsewhere);
        File.WriteAllText(Path.Combine(Exe, AppPaths.PortableMarkerName), "");
        File.WriteAllText(ExeFile, SettingsText());
        File.SetLastWriteTimeUtc(ExeFile, DateTime.UtcNow.AddDays(-1));         // the linked file is the newer one

        var home = SettingsHome.Resolve(Exe, AppData);

        Assert.True(home.Portable);
        Assert.Null(home.OtherCopy);
        Assert.Empty(home.Errors);
    }

    /// <summary>Fix wave A3. After a completed move the settings file goes missing while the settings folder holds copies
    /// saved after the file beside the exe. That older file is not copied back: the file stays missing, for the prompt.</summary>
    [Fact]
    public void AMissingFile_WithNewerBackups_IsNotCopiedBack()
    {
        var old = new DateTime(2026, 9, 1);
        File.WriteAllText(ExeFile, SettingsText());
        File.SetLastWriteTime(ExeFile, old);
        Directory.CreateDirectory(Path.Combine(AppData, "Backups"));
        var copy = Path.Combine(AppData, "Backups", "EVE MultiPreview_auto_2026-10-07_09-00-00.json");
        File.WriteAllText(copy, DefaultsText());
        File.SetLastWriteTime(copy, new DateTime(2026, 10, 7, 9, 0, 0));

        var home = SettingsHome.Resolve(Exe, AppData);

        Assert.Equal(AppData, home.ConfigDir);
        Assert.False(home.Moved);
        Assert.Null(home.OtherCopy);
        Assert.True(home.NoteNeeded);                                            // no note beside the exe yet
        Assert.False(File.Exists(AppFile));
        Assert.Contains("is missing", Assert.Single(home.Notes));
        Assert.Empty(home.Errors);
        Assert.Equal(new[] { ExeFile }, Directory.GetFileSystemEntries(Exe));    // nothing written beside the exe

        // The same when the file beside the exe can't be read: the newer copies are what the player gets offered.
        File.WriteAllText(ExeFile, "{ \"global_Settings\": ");
        File.SetLastWriteTime(ExeFile, old);
        Assert.Equal(AppData, SettingsHome.Resolve(Exe, AppData).ConfigDir);
        Assert.False(File.Exists(AppFile));

        // A copy of the same age (the first startup copy after the move) is not newer: copied back, as before.
        File.WriteAllText(ExeFile, SettingsText());
        File.SetLastWriteTime(ExeFile, old);
        File.SetLastWriteTime(copy, old);
        Assert.True(SettingsHome.Resolve(Exe, AppData).Moved);
        Assert.Equal(File.ReadAllBytes(ExeFile), File.ReadAllBytes(AppFile));
    }

    /// <summary>A newer file in Backups that doesn't load is not a copy of the settings: no reason to ask.</summary>
    [Fact]
    public void AMissingFile_WithOnlyUnusableNewerBackups_IsCopiedBack()
    {
        File.WriteAllText(ExeFile, SettingsText());
        File.SetLastWriteTime(ExeFile, new DateTime(2026, 9, 1));
        Directory.CreateDirectory(Path.Combine(AppData, "Backups"));
        File.WriteAllText(Path.Combine(AppData, "Backups", "EVE MultiPreview_auto_2026-10-07_09-00-00.json"), "{ \"global_Settings\": ");
        File.WriteAllText(Path.Combine(AppData, "Backups", "EVE MultiPreview_unreadable_2026-10-08_09-00-00.json"), DefaultsText());
        File.WriteAllText(Path.Combine(AppData, "Backups", "layout_presets_exe-folder_2026-10-08_09-00-00.json"), "{\"Presets\": []}");

        var home = SettingsHome.Resolve(Exe, AppData);

        Assert.True(home.Moved);
        Assert.Equal(File.ReadAllBytes(ExeFile), File.ReadAllBytes(AppFile));
    }

    /// <summary>The first move must be repeatable: the presets and backups go first, so a move that stops before the
    /// settings file is copied (here: the copy fails once) starts over on the next start and loses nothing.</summary>
    [Fact]
    public void AMoveInterruptedAfterTheExtras_CompletesOnTheNextStart()
    {
        File.WriteAllText(ExeFile, SettingsText());
        File.SetLastWriteTimeUtc(ExeFile, new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(Path.Combine(Exe, "layout_presets.json"), "[]");
        Directory.CreateDirectory(Path.Combine(Exe, "Backups"));
        var backup = Path.Combine(Exe, "Backups", "EVE MultiPreview_2026-08-01_10-00-00.json");
        File.WriteAllText(backup, DefaultsText());
        File.SetLastWriteTimeUtc(backup, new DateTime(2026, 8, 1, 10, 0, 0, DateTimeKind.Utc));
        Directory.CreateDirectory(AppFile);                                     // a folder where the settings file goes: that copy fails

        var interrupted = SettingsHome.Resolve(Exe, AppData);

        Assert.Equal(Exe, interrupted.ConfigDir);                               // this run stays beside the exe
        Assert.False(interrupted.Moved);
        Assert.Equal("[]", File.ReadAllText(Path.Combine(AppData, "layout_presets.json")));   // the extras went first
        Assert.True(File.Exists(Path.Combine(AppData, "Backups", "EVE MultiPreview_2026-08-01_10-00-00.json")));

        Directory.Delete(AppFile);
        var again = SettingsHome.Resolve(Exe, AppData);

        Assert.True(again.Moved);
        Assert.Equal(AppData, again.ConfigDir);
        Assert.Equal(File.ReadAllBytes(ExeFile), File.ReadAllBytes(AppFile));
        Assert.Equal("[]", File.ReadAllText(Path.Combine(AppData, "layout_presets.json")));
        Assert.Equal(new[] { "EVE MultiPreview_2026-08-01_10-00-00.json" }, Directory.GetFiles(Path.Combine(AppData, "Backups")).Select(Path.GetFileName));
        Assert.Empty(Directory.GetFiles(_t.Path, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void AnExeInsideTheAppDataFolder_HasNothingToMove()
    {
        Directory.CreateDirectory(AppData);
        File.WriteAllText(Path.Combine(AppData, AppPaths.SettingsFileName), SettingsText());

        var home = SettingsHome.Resolve(AppData, AppData);

        Assert.Equal(AppData, home.ConfigDir);
        Assert.False(home.Moved);
        Assert.False(home.NoteNeeded);
        Assert.Null(home.OtherCopy);
        Assert.Empty(home.Notes);
        Assert.Equal(new[] { AppFile }, Directory.GetFileSystemEntries(AppData));
    }

    [Fact]
    public void ANewerCorruptFileBesideTheExe_IsNotOffered()
    {
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, SettingsText());
        File.SetLastWriteTimeUtc(AppFile, new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc));
        File.WriteAllText(ExeFile, "{ \"global_Settings\": ");
        File.SetLastWriteTimeUtc(ExeFile, new DateTime(2026, 10, 5, 0, 0, 0, DateTimeKind.Utc));

        Assert.Null(SettingsHome.Resolve(Exe, AppData).OtherCopy);
    }

    [Fact]
    public void AnAppDataFolderThatCantBeMade_KeepsTheSettingsBesideTheExe()
    {
        File.WriteAllText(AppData, "a file where the folder should go");
        File.WriteAllText(ExeFile, SettingsText());

        var home = SettingsHome.Resolve(Exe, AppData);

        Assert.Equal(Exe, home.ConfigDir);
        Assert.False(home.Moved);
        Assert.Equal(SettingsText(), File.ReadAllText(ExeFile));
        Assert.StartsWith("Settings stay next to the exe this time: ", Assert.Single(home.Notes));   // says why, once
        Assert.Equal("a file where the folder should go", File.ReadAllText(AppData));               // and wrote nothing over it
    }

    [Fact]
    public void ValidJsonThatIsNotASettingsFile_LeavesTheOriginalUntouched()
    {
        File.WriteAllText(ExeFile, "{}");
        var saved = new DateTime(2026, 9, 1, 12, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(ExeFile, saved);

        var home = SettingsHome.Resolve(Exe, AppData);

        Assert.True(home.Moved);                                             // "{}" loads (as defaults), so it moves like any file
        Assert.Equal("{}", File.ReadAllText(AppFile));
        Assert.Equal("{}", File.ReadAllText(ExeFile));
        Assert.Equal(saved, File.GetLastWriteTimeUtc(ExeFile));
        Assert.Empty(Directory.GetFiles(_t.Path, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void AFolderNamedPortableTxt_IsNotTheMarker()
    {
        Directory.CreateDirectory(Path.Combine(Exe, AppPaths.PortableMarkerName));
        File.WriteAllText(ExeFile, SettingsText());

        Assert.False(SettingsHome.IsPortable(Exe));
        Assert.Equal(AppData, SettingsHome.Resolve(Exe, AppData).ConfigDir);
    }

    [Fact]
    public void Load_SaysWhyItFailed()
    {
        File.WriteAllText(ExeFile, "{ \"global_Settings\": ");
        var svc = new SettingsService(ExeFile);
        svc.Load();
        Assert.False(svc.LoadedSuccessfully);
        Assert.IsAssignableFrom<System.Text.Json.JsonException>(svc.LastLoadError);

        File.WriteAllText(ExeFile, SettingsText());
        svc.Load();
        Assert.True(svc.LoadedSuccessfully);
        Assert.Null(svc.LastLoadError);
        Assert.True(svc.Settings.ShowSessionTimer);
    }

    [Fact]
    public void UseTheNewerFile_KeepsTheCurrentOneInBackups()
    {
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, DefaultsText());
        File.SetLastWriteTimeUtc(AppFile, DateTime.UtcNow.AddHours(-2));
        File.WriteAllText(ExeFile, SettingsText());
        File.SetLastWriteTimeUtc(ExeFile, DateTime.UtcNow.AddHours(-1));
        var current = File.ReadAllBytes(AppFile);
        var svc = new SettingsService(AppFile);
        svc.Load();
        var asked = new List<IReadOnlyList<string>>();

        Assert.True(SettingsHome.OfferOtherCopy(svc, ExeFile, (_, _, choices) => { asked.Add(choices); return 1; },
            (_, english) => english, new DateTime(2026, 10, 9, 14, 2, 0)));

        Assert.Equal(new[] { "Keep my current settings", "Use the newer file" }, asked.Single());   // the safe one is first
        Assert.True(svc.Settings.ShowSessionTimer);                                      // loaded from the newer file
        Assert.Equal(File.ReadAllBytes(ExeFile), File.ReadAllBytes(AppFile));
        Assert.Equal(current, File.ReadAllBytes(Path.Combine(AppData, "Backups", "EVE MultiPreview_replaced_2026-10-09_14-02-00.json")));
        Assert.Null(SettingsHome.NewerOther(AppFile, ExeFile));                         // not asked again
    }

    [Fact]
    public void KeepMySettings_EndsTheQuestion_AndClosingItAsksAgain()
    {
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, DefaultsText());
        File.SetLastWriteTimeUtc(AppFile, DateTime.UtcNow.AddHours(-2));
        File.WriteAllText(ExeFile, SettingsText());
        File.SetLastWriteTimeUtc(ExeFile, DateTime.UtcNow.AddHours(-1));
        var current = File.ReadAllBytes(AppFile);
        var svc = new SettingsService(AppFile);
        svc.Load();

        Assert.False(SettingsHome.OfferOtherCopy(svc, ExeFile, (_, _, _) => null, (_, e) => e, DateTime.Now));   // closed
        Assert.Equal(ExeFile, SettingsHome.NewerOther(AppFile, ExeFile));                                         // asked again

        Assert.False(SettingsHome.OfferOtherCopy(svc, ExeFile, (_, _, _) => 0, (_, e) => e, DateTime.Now));      // keep (the first button)
        Assert.Equal(current, File.ReadAllBytes(AppFile));
        Assert.False(svc.Settings.ShowSessionTimer);
        Assert.Null(SettingsHome.NewerOther(AppFile, ExeFile));
        Assert.False(Directory.Exists(Path.Combine(AppData, "Backups")));
    }

    /// <summary>With the real dialog under the settings-file question: Enter (the default button) keeps the current settings,
    /// Esc changes nothing; neither takes the other file.</summary>
    [Fact]
    public void TheSettingsQuestion_EnterKeeps_AndEscChangesNothing() => Sta.Run(() =>
    {
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, DefaultsText());
        File.SetLastWriteTimeUtc(AppFile, DateTime.UtcNow.AddHours(-2));
        File.WriteAllText(ExeFile, SettingsText());
        File.SetLastWriteTimeUtc(ExeFile, DateTime.UtcNow.AddHours(-1));
        var current = File.ReadAllBytes(AppFile);
        var svc = new SettingsService(AppFile);
        svc.Load();
        string? defaultButton = null;
        int? Ask(string title, string body, IReadOnlyList<string> choices, bool press)
        {
            var dialog = new EveMultiPreview.Views.StartupDialog(title, body, choices) { Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
            dialog.Show();
            var buttons = SurfaceHarness.Descendants(dialog).OfType<System.Windows.Controls.Button>().ToList();
            defaultButton = ((System.Windows.Controls.TextBlock)buttons.Single(b => b.IsDefault).Content).Text;
            if (press) buttons.Single(b => b.IsDefault).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));   // Enter
            else System.Windows.Input.ApplicationCommands.Close.Execute(null, dialog);                                                                              // Esc
            return dialog.Choice;
        }

        Assert.False(SettingsHome.OfferOtherCopy(svc, ExeFile, (t, b, c) => Ask(t, b, c, press: true), (_, e) => e, DateTime.UtcNow));
        Assert.Equal("Keep my current settings", defaultButton);
        Assert.Equal(current, File.ReadAllBytes(AppFile));
        Assert.False(svc.Settings.ShowSessionTimer);
        Assert.False(Directory.Exists(Path.Combine(AppData, "Backups")));                // nothing was replaced, so nothing was backed up
        Assert.Null(SettingsHome.NewerOther(AppFile, ExeFile));                           // keeping ends the question

        File.SetLastWriteTimeUtc(ExeFile, DateTime.UtcNow.AddDays(1));                    // the other file changed again
        Assert.False(SettingsHome.OfferOtherCopy(svc, ExeFile, (t, b, c) => Ask(t, b, c, press: false), (_, e) => e, DateTime.UtcNow));
        Assert.Equal(current, File.ReadAllBytes(AppFile));
        Assert.Equal(ExeFile, SettingsHome.NewerOther(AppFile, ExeFile));                 // Esc: asked again
    });

    [Fact]
    public void Downgrade_HandsTheCurrentSettingsToTheExeFolder()
    {
        File.WriteAllText(ExeFile, DefaultsText());                          // the copy from before the move
        var stale = File.ReadAllBytes(ExeFile);
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, SettingsText());                          // today's settings
        var now = new DateTime(2026, 10, 9, 14, 2, 0);

        Assert.Equal(HandBackState.Done, SettingsHome.HandBack(AppFile, Exe, now).State);

        Assert.Equal(File.ReadAllBytes(AppFile), File.ReadAllBytes(ExeFile));          // the older version reads today's settings
        Assert.Equal(stale, File.ReadAllBytes(Path.Combine(AppData, "Backups", "EVE MultiPreview_exe-folder_2026-10-09_14-02-00.json")));
        Assert.Equal(File.GetLastWriteTimeUtc(AppFile), File.GetLastWriteTimeUtc(ExeFile)); // not "newer": no question on return
        Assert.Null(SettingsHome.Resolve(Exe, AppData).OtherCopy);
        Assert.Equal(HandBackState.NothingToDo, SettingsHome.HandBack(AppFile, Exe, now).State);   // already the same: nothing to do
    }

    [Fact]
    public void ChangesMadeInAnOlderVersion_AreOfferedOnReturn()
    {
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, DefaultsText());
        File.SetLastWriteTimeUtc(AppFile, DateTime.UtcNow.AddHours(-3));
        Assert.Equal(HandBackState.Done, SettingsHome.HandBack(AppFile, Exe, DateTime.Now).State);
        var older = new SettingsService(ExeFile);                            // the older version, beside the exe
        older.Load();
        older.Settings.ShowSessionTimer = true;
        older.Save();

        var home = SettingsHome.Resolve(Exe, AppData);                       // back on this version

        Assert.Equal(AppData, home.ConfigDir);
        Assert.Equal(ExeFile, home.OtherCopy);
    }

    [Fact]
    public void Portable_HasNothingToHandBack()
    {
        File.WriteAllText(ExeFile, SettingsText());
        Assert.Equal(HandBackState.NothingToDo, SettingsHome.HandBack(ExeFile, Exe, DateTime.Now).State);
        Assert.False(Directory.Exists(Path.Combine(Exe, "Backups")));
    }

    [Fact]
    public void TheNote_IsWrittenBesideTheExe()
    {
        Assert.True(SettingsHome.WriteNote(Exe, "Line one\nLine two"));

        var path = Path.Combine(Exe, AppPaths.MovedNoteName);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(path).Take(3));   // Notepad shows every language
        Assert.Equal("Line one\r\nLine two", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(Exe));                                           // no temporary file left
    }

    [Fact]
    public void TheUpdater_ReadsItsPathsFromTheEnvironment()
    {
        string[] paths = { @"C:\Users\O'Neil\AppData\Roaming\EVE MultiPreview\EVE MultiPreview.json", @"C:\Users\Виктор\AppData\Roaming\EVE MultiPreview\Backups",
            @"C:\Games\EMP René\", @"C:\Temp\张伟\EVE.MultiPreview.exe" };
        const string running = @"C:\Games\EMP René\Renamed by Zoë.exe";
        var env = UpdateService.UpdaterEnvironment(paths[2], paths[0], paths[1], paths[3], 4242, running, 52_428_800L);

        Assert.Equal(new[] { ("EMP_APPDIR", @"C:\Games\EMP René"), ("EMP_CONFIG", paths[0]), ("EMP_BACKUPS", paths[1]), ("EMP_NEWEXE", paths[3]), ("EMP_PID", "4242"),
            ("EMP_EXE", running), ("EMP_LEN", "52428800") }, env);
        Assert.Contains(("EMP_EXE", ""), UpdateService.UpdaterEnvironment("a", "b", "c", "d", 1, null, 7));   // not known: the script falls back to the two names
        var script = UpdateService.UpdaterScript;
        Assert.All(paths.Append(running), p => Assert.DoesNotContain(p, script));
        Assert.All(new[] { "EMP_APPDIR", "EMP_CONFIG", "EMP_BACKUPS", "EMP_NEWEXE", "EMP_PID", "EMP_EXE", "EMP_LEN" }, name => Assert.Contains("$env:" + name, script));
        Assert.All(script, c => Assert.True(c < 128, $"non-ASCII character U+{(int)c:X4} in the updater script"));
        Assert.Contains("-LiteralPath", script);
        Assert.Contains("Split-Path -LiteralPath $newExe", script);
        Assert.DoesNotContain("]::", script);                 // no .NET calls: it must run in Constrained Language mode
        Assert.Contains("New-Item -ItemType Directory -Force -Path $backupDir", script);
        Assert.Contains("$item.LinkType", script);            // a OneDrive folder is a reparse point, but not a link
        Assert.DoesNotContain("ReparsePoint", script);
        Assert.Contains(@"TrimEnd('\', '/')", script);
        Assert.Contains("-WorkingDirectory $env:TEMP", script);
        Assert.True(UpdateService.IsOlder("2.3.42", "2.4.0"));
        Assert.False(UpdateService.IsOlder("2.4.1", "2.4.0"));
        Assert.False(UpdateService.IsOlder(null, "2.4.0"));
    }

    /// <summary>IDEAS P52: the script waited for a process NAMED "EVE MultiPreview". A freshly downloaded copy runs as
    /// EVE.MultiPreview (and a renamed copy as anything), so for it the script waited two seconds and no longer: if the
    /// old copy was still closing, the new one found it running, said so and quit, and nothing was left running. The
    /// script now waits for the process that started it, by its id, before anything else. Still a constant of cmdlets.</summary>
    [Fact]
    public void TheUpdater_WaitsForTheProcessThatStartedIt_ByItsId_BeforeAnythingElse()
    {
        const string wait = "Wait-Process -Id $env:EMP_PID -Timeout 30 -ErrorAction SilentlyContinue";
        var lines = UpdateService.UpdaterScript.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();

        Assert.Single(lines, l => l == wait);                             // a statement of its own, once
        int at = lines.IndexOf(wait);
        // In front of it only the four paths are read and checked: nothing sleeps, and nothing touches a file.
        Assert.Equal(new[] { "$appDir = $env:EMP_APPDIR", "$configFile = $env:EMP_CONFIG", "$backupDir = $env:EMP_BACKUPS", "$newExe = $env:EMP_NEWEXE",
            "if (-not $appDir -or -not $newExe) { exit 1 }" }, lines.Take(at));
        Assert.Equal("Start-Sleep -Seconds 2", lines[at + 1]);            // then what it always did: a pause, and the wait by name
        Assert.Contains("Get-Process -Name 'EVE MultiPreview'", lines[at + 3]);
        Assert.True(at < lines.FindIndex(l => l.StartsWith("Copy-Item", StringComparison.Ordinal)));

        var id = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains(("EMP_PID", id), UpdateService.UpdaterEnvironment("a", "b", "c", "d", Environment.ProcessId, null, 1));
        var code = (File.ReadAllText(RepoPaths.File("Services", "UpdateService.cs")) + File.ReadAllText(RepoPaths.File("Services", "UpdateService.Windows.cs")));
        Assert.Contains("UpdaterEnvironment(appDir, AppPaths.SettingsPath, AppPaths.BackupsDir, downloadedExePath, Environment.ProcessId, Environment.ProcessPath, verifiedLength)", code);
    }

    /// <summary>The updater script as its statements: trimmed, without empty lines and comments.</summary>
    private static List<string> UpdaterStatements() =>
        UpdateService.UpdaterScript.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();

    /// <summary>The copy of the new exe can fail: the download was quarantined or cleaned away in the seconds after it
    /// was checked, or the exe in the app folder is locked. The script used to remove the dot-named exe and its pdb
    /// whatever the copy had answered. On a freshly downloaded install (every new player before the first update) that
    /// is the only exe there is: the folder ended empty and nothing started. Now the copy's answer is kept, the old
    /// files are removed only behind a copy that succeeded, nothing is removed when it failed, and what is started
    /// then is the exe that was running.</summary>
    [Fact]
    public void TheUpdater_RemovesNothing_UnlessTheNewExeIsInPlace()
    {
        var lines = UpdaterStatements();
        int got = lines.IndexOf(LengthRead);
        Assert.True(got > 0, "the read of the new exe's length is not the statement it was");
        // The whole replacement, statement by statement: the answer is kept in $copied once on each of its three ways out, and
        // the very next statement after the rename: nothing may run in between.
        Assert.Equal(ReplaceBlock, lines.Skip(got + 1).Take(ReplaceBlock.Length));
        Assert.Equal(3, lines.Count(l => l.Contains("$copied =", StringComparison.Ordinal)));
        int copy = got + ReplaceBlock.Length;                              // the last statement of the block: the end of the else
        Assert.Equal("if ($copied) {", lines[copy + 1]);
        int otherwise = lines.IndexOf("} else {", copy);
        int restart = lines.FindIndex(copy, l => l.StartsWith("Start-Process", StringComparison.Ordinal));
        Assert.True(copy < otherwise && otherwise < restart);
        // The four names are worked out before the copy, so no branch needs anything the other one set.
        Assert.Equal(new[] { "$oldExe = Join-Path $appDir 'EVE MultiPreview.exe'", "$dotExe = Join-Path $appDir 'EVE.MultiPreview.exe'",
            "$dotPdb = Join-Path $appDir 'EVE.MultiPreview.pdb'", "$tmpExe = Join-Path $appDir 'EVE MultiPreview.exe.new'" }, lines.Skip(got - 4).Take(4));

        // What is removed, and where: the dot-named exe and pdb only behind a copy that succeeded.
        var removals = Enumerable.Range(0, lines.Count).Where(i => lines[i].Contains("Remove-Item", StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "Remove-Item -LiteralPath $dotExe -Force -ErrorAction SilentlyContinue", "Remove-Item -LiteralPath $dotPdb -Force -ErrorAction SilentlyContinue",
            "Remove-Item -LiteralPath $downloadDir -Recurse -Force -ErrorAction SilentlyContinue" }, removals.Select(i => lines[i]));
        Assert.All(removals.Take(2), i => Assert.InRange(i, copy + 2, otherwise - 1));
        Assert.True(removals[2] > restart);                                // the download's own folder, as before, at the very end
        // When the copy failed nothing is removed, moved or copied before the restart.
        Assert.All(lines.Skip(otherwise).Take(restart - otherwise), l => Assert.DoesNotMatch("Remove-Item|Move-Item|Copy-Item|Rename-Item|Clear-Content|Set-Content", l));

        // What is started: the new exe after a copy; else the exe that was running, else whichever of the two names is there.
        Assert.Equal("$startExe = $oldExe", lines[otherwise - 1]);
        Assert.Equal(new[]
        {
            "$startExe = $env:EMP_EXE",
            "if (-not $startExe -or -not (Test-Path -LiteralPath $startExe -PathType Leaf)) { $startExe = $oldExe }",
            "if (-not (Test-Path -LiteralPath $startExe -PathType Leaf)) { $startExe = $dotExe }",
            "}",
        }, lines.Skip(otherwise + 1).Take(4));
        Assert.Equal(new[] { "if (Test-Path -LiteralPath $startExe -PathType Leaf) {", "Start-Process -FilePath $startExe -WorkingDirectory $env:TEMP", "}" },
            lines.Skip(restart - 1).Take(3));
        Assert.Single(lines, l => l.Contains("Start-Process", StringComparison.Ordinal));
        // $copied is set by the three ways out of the replacement and by nothing else (the count above), and read by one "if".
        Assert.Single(lines, l => l.Contains("if ($copied)", StringComparison.Ordinal));
    }

    private const string LengthRead = "$got = (Get-Item -LiteralPath $newExe -ErrorAction SilentlyContinue).Length";

    /// <summary>The replacement of the exe, as the statements the script has for it (after the length is read).</summary>
    private static readonly string[] ReplaceBlock =
    {
        "if (-not $env:EMP_LEN -or $got -ne $env:EMP_LEN) {",
        "$copied = $false",
        "} else {",
        "Copy-Item -LiteralPath $newExe -Destination $tmpExe -Force",
        "if (-not $? -or (Get-Item -LiteralPath $tmpExe -ErrorAction SilentlyContinue).Length -ne $env:EMP_LEN) {",
        "$copied = $false",
        "} else {",
        "Move-Item -LiteralPath $tmpExe -Destination $oldExe -Force",
        "$copied = $?",
        "}",
        "}",
    };

    /// <summary>IDEAS P60: the length of the file that was verified travels to the script as EMP_LEN (a plain decimal
    /// number, whatever the culture), next to the six values it always had.</summary>
    [Fact]
    public void TheEnvironment_CarriesTheVerifiedLength()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");   // would write 1.234.567.890
            var env = UpdateService.UpdaterEnvironment("a", "b", "c", "d", 9, "e", 1_234_567_890L);

            Assert.Equal(7, env.Count);
            Assert.Equal(("EMP_LEN", "1234567890"), env[6]);
            Assert.Equal(new[] { ("EMP_APPDIR", "a"), ("EMP_CONFIG", "b"), ("EMP_BACKUPS", "c"), ("EMP_NEWEXE", "d"), ("EMP_PID", "9"), ("EMP_EXE", "e") },
                env.Take(6));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    /// <summary>The length is read after the old process is gone and before anything is copied, and a missing EMP_LEN is
    /// as bad as a wrong one: both end in the copy-failed branch, not in a copy.</summary>
    [Fact]
    public void TheScript_ComparesTheLengthBeforeTheCopy()
    {
        var lines = UpdaterStatements();
        int wait = lines.FindIndex(l => l.StartsWith("Wait-Process", StringComparison.Ordinal));
        int got = lines.IndexOf(LengthRead);
        int firstCopy = lines.FindIndex(l => l.StartsWith("Copy-Item -LiteralPath $newExe", StringComparison.Ordinal));
        Assert.True(wait >= 0 && wait < got && got < firstCopy, "the length is read after the wait and before the first copy of the new exe");
        Assert.Single(lines, l => l.StartsWith("$got =", StringComparison.Ordinal));
        Assert.Equal("if (-not $env:EMP_LEN -or $got -ne $env:EMP_LEN) {", lines[got + 1]);     // missing or different: no copy
        Assert.Equal("$copied = $false", lines[got + 2]);                                           // the existing "copy failed" answer
        Assert.Equal("} else {", lines[got + 3]);                                                   // the copy is in the else, nowhere else
        Assert.Equal(got + 4, firstCopy);
        // The length is read as a property: Get-FileHash does not run in Constrained Language mode.
        Assert.DoesNotContain("Get-FileHash", UpdateService.UpdaterScript);
    }

    /// <summary>The new exe is copied beside the old one under a second name, its length is checked again, and only then
    /// does a rename put it over the old exe. The old exe is never the target of a copy, so a copy that dies half way
    /// leaves the old exe whole.</summary>
    [Fact]
    public void TheScript_CopiesToASecondNameThenRenames()
    {
        var lines = UpdaterStatements();
        Assert.Contains("$tmpExe = Join-Path $appDir 'EVE MultiPreview.exe.new'", lines);
        int copy = lines.IndexOf("Copy-Item -LiteralPath $newExe -Destination $tmpExe -Force");
        int again = lines.FindIndex(copy, l => l.Contains("Get-Item -LiteralPath $tmpExe", StringComparison.Ordinal) && l.Contains(".Length -ne $env:EMP_LEN", StringComparison.Ordinal));
        int move = lines.IndexOf("Move-Item -LiteralPath $tmpExe -Destination $oldExe -Force");
        Assert.True(copy > 0 && copy < again && again < move, "copy, then the second length check, then the rename");
        Assert.Equal(1, lines.Count(l => l.StartsWith("Copy-Item -LiteralPath $newExe", StringComparison.Ordinal)));
        Assert.DoesNotContain(lines, l => l.StartsWith("Copy-Item", StringComparison.Ordinal) && l.Contains("-Destination $oldExe", StringComparison.Ordinal));
        Assert.Single(lines, l => l.Contains("-Destination $oldExe", StringComparison.Ordinal));  // only the rename
        Assert.Single(lines, l => l.StartsWith("Move-Item", StringComparison.Ordinal));
    }

    /// <summary>What is started is a file: a folder that has the exe's name is not an exe (Test-Path says yes to both).</summary>
    [Fact]
    public void TheScript_StartsOnlyAFile()
    {
        var tests = UpdaterStatements().Where(l => l.Contains("Test-Path -LiteralPath $startExe", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, tests.Count);
        Assert.All(tests, l => Assert.Contains("Test-Path -LiteralPath $startExe -PathType Leaf", l));
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(UpdateService.UpdaterScript, @"\$startExe -PathType Leaf").Count);
    }

    /// <summary>A length that is missing or differs, or a second copy that came out short, ends in "$copied = $false" and
    /// nothing else: no Remove-Item, Move-Item or Copy-Item runs in either failure branch, and the old exe is started.</summary>
    [Fact]
    public void TheScript_RemovesNothingOnAFailedCopy()
    {
        var lines = UpdaterStatements();
        int got = lines.IndexOf(LengthRead);
        var outerFailure = lines.Skip(got + 2).TakeWhile(l => l != "} else {").ToList();
        Assert.Equal(new[] { "$copied = $false" }, outerFailure);
        int inner = lines.FindIndex(got, l => l.StartsWith("if (-not $? -or", StringComparison.Ordinal));
        var innerFailure = lines.Skip(inner + 1).TakeWhile(l => l != "} else {").ToList();
        Assert.Equal(new[] { "$copied = $false" }, innerFailure);
        Assert.Equal(2, lines.Count(l => l == "$copied = $false"));
        // the dot-named files and the temporary name are never removed: only behind "if ($copied)" the two dot-named ones
        Assert.DoesNotContain(lines, l => l.Contains("Remove-Item", StringComparison.Ordinal) && l.Contains("$tmpExe", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("Remove-Item", StringComparison.Ordinal) && l.Contains("$oldExe", StringComparison.Ordinal));
    }

    /// <summary>Parses (never runs) the script with Windows PowerShell 5.1's own parser, hidden and with output redirected,
    /// and reads from the parsed script: the commands it calls (cmdlets only: it must run in Constrained Language mode;
    /// the wait for the old process is the first of them); where each Remove-Item stands (the two for the dot-named
    /// files inside the block of "if ($copied)", never in its else); and what Start-Process is given.</summary>
    [Fact]
    public void TheUpdater_ParsesInWindowsPowerShell()
    {
        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(powershell)) return;   // no Windows PowerShell here: nothing to parse with
        var script = _t.File("update.ps1");
        File.WriteAllText(script, UpdateService.UpdaterScript, new System.Text.UTF8Encoding(true));
        var psi = new ProcessStartInfo(powershell)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        const string ast = "System.Management.Automation.Language";
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Command",
            $"$errs=$null; $ast=[{ast}.Parser]::ParseFile($env:EMP_TEST_SCRIPT,[ref]$null,[ref]$errs); 'errors=' + $errs.Count; "
            + $"$cmds = $ast.FindAll({{ $args[0] -is [{ast}.CommandAst] }}, $true); 'commands=' + (($cmds | ForEach-Object {{ $_.GetCommandName() }}) -join ','); "
            // The block that runs when the copy succeeded: the first clause of the one "if ($copied)".
            + $"$ifs = @($ast.FindAll({{ $args[0] -is [{ast}.IfStatementAst] -and $args[0].Clauses[0].Item1.Extent.Text -eq '$copied' }}, $true)); 'ifs=' + $ifs.Count; "
            + "$then = $ifs[0].Clauses[0].Item2.Extent; 'else=' + ($null -ne $ifs[0].ElseClause); "
            + "'removes=' + ((@($cmds | Where-Object { $_.GetCommandName() -eq 'Remove-Item' }) | ForEach-Object { $_.CommandElements[2].Extent.Text + ':' + "
            + "($_.Extent.StartOffset -ge $then.StartOffset -and $_.Extent.EndOffset -le $then.EndOffset) }) -join ','); "
            + "'starts=' + ((@($cmds | Where-Object { $_.GetCommandName() -eq 'Start-Process' }) | ForEach-Object { $_.CommandElements[2].Extent.Text }) -join ',')" })
            psi.ArgumentList.Add(arg);
        psi.Environment["EMP_TEST_SCRIPT"] = script;   // not inside the command text: a quote in TEMP can't break it
        using var process = Process.Start(psi)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit(60_000);
        var answer = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('=', 2)).Where(parts => parts.Length == 2).ToDictionary(parts => parts[0], parts => parts[1]);
        Assert.True(answer.GetValueOrDefault("errors") == "0", $"parse errors: {output} {error}");

        var commands = answer["commands"].Split(',');
        Assert.Equal("Wait-Process", commands[0]);
        Assert.True(Array.IndexOf(commands, "Wait-Process") < Array.IndexOf(commands, "Get-Process"));
        var cmdlets = new[]
        {
            "Wait-Process", "Start-Sleep", "Get-Process", "Test-Path", "Get-Item", "New-Item", "Out-Null", "Get-Date", "Join-Path", "Copy-Item",
            "Move-Item", "Remove-Item", "Start-Process", "Split-Path",
        };
        Assert.Empty(commands.Except(cmdlets));

        Assert.Equal("1", answer["ifs"]);                                  // one "if ($copied)", with an else
        Assert.Equal("True", answer["else"]);
        Assert.Equal("$dotExe:True,$dotPdb:True,$downloadDir:False", answer["removes"]);
        Assert.Equal("$startExe", answer["starts"]);
    }

    [Fact]
    public void HandBack_ReportsFailure_AndLeavesNoSpareBackupWhenTheCurrentSettingsDontLoad()
    {
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, "{ not settings");
        File.WriteAllText(ExeFile, DefaultsText());
        var stale = File.ReadAllBytes(ExeFile);

        var result = SettingsHome.HandBack(AppFile, Exe, DateTime.Now);

        Assert.Equal(HandBackState.Failed, result.State);
        Assert.False(string.IsNullOrEmpty(result.Reason));
        Assert.Equal(stale, File.ReadAllBytes(ExeFile));
        Assert.False(Directory.Exists(Path.Combine(AppData, "Backups")));
    }

    [Fact]
    public void HandBack_AlsoHandsOverThePresets()
    {
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, SettingsText());
        File.WriteAllText(Path.Combine(AppData, "layout_presets.json"), "[{\"new\":1}]");
        File.WriteAllText(Path.Combine(Exe, "layout_presets.json"), "[{\"old\":1}]");
        var now = new DateTime(2026, 10, 9, 14, 2, 0);

        Assert.Equal(HandBackState.Done, SettingsHome.HandBack(AppFile, Exe, now).State);

        Assert.Equal("[{\"new\":1}]", File.ReadAllText(Path.Combine(Exe, "layout_presets.json")));
        Assert.Equal("[{\"old\":1}]", File.ReadAllText(Path.Combine(AppData, "Backups", "layout_presets_exe-folder_2026-10-09_14-02-00.json")));
    }

    [Fact]
    public void HandBack_DoesNothingForPresetsThatDontExist()
    {
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, SettingsText());
        SettingsHome.HandBack(AppFile, Exe, DateTime.Now);
        Assert.False(File.Exists(Path.Combine(Exe, "layout_presets.json")));
    }

    [Fact]
    public void HandBack_RefusesALinkedBackupsFolder_AndALinkedExeFile()
    {
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, SettingsText());
        File.WriteAllText(ExeFile, DefaultsText());
        var stale = File.ReadAllBytes(ExeFile);
        var elsewhere = _t.File("elsewhere");
        Directory.CreateDirectory(elsewhere);
        Junction(Path.Combine(AppData, "Backups"), elsewhere);

        var linkedBackups = SettingsHome.HandBack(AppFile, Exe, DateTime.Now);

        Assert.Equal(HandBackState.Failed, linkedBackups.State);
        Assert.Equal(stale, File.ReadAllBytes(ExeFile));      // not overwritten without a backup
        Assert.Empty(Directory.GetFiles(elsewhere));

        Directory.Delete(Path.Combine(AppData, "Backups"));   // removes the junction only
        File.Delete(ExeFile);
        Junction(ExeFile, elsewhere);                         // the exe-side file is a link

        Assert.Equal(HandBackState.Failed, SettingsHome.HandBack(AppFile, Exe, DateTime.Now).State);
        Assert.Empty(Directory.GetFiles(elsewhere));
    }

    [Fact]
    public void UseTheNewerFile_RefusesALinkedBackupsFolder_AndALinkedOtherFile()
    {
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, DefaultsText());
        File.WriteAllText(ExeFile, SettingsText());
        var current = File.ReadAllBytes(AppFile);
        var elsewhere = _t.File("elsewhere");
        Directory.CreateDirectory(elsewhere);
        Junction(Path.Combine(AppData, "Backups"), elsewhere);

        Assert.False(SettingsHome.UseOtherCopy(AppFile, ExeFile, DateTime.Now));
        Assert.Equal(current, File.ReadAllBytes(AppFile));
        Assert.Empty(Directory.GetFiles(elsewhere));

        Directory.Delete(Path.Combine(AppData, "Backups"));
        File.Delete(ExeFile);
        Junction(ExeFile, elsewhere);
        Assert.False(SettingsHome.UseOtherCopy(AppFile, ExeFile, DateTime.Now));
        Assert.Equal(current, File.ReadAllBytes(AppFile));
    }

    [Fact]
    public void TheNote_IsNotWrittenThroughALink()
    {
        var elsewhere = _t.File("elsewhere");
        Directory.CreateDirectory(elsewhere);
        Junction(Path.Combine(Exe, AppPaths.MovedNoteName), elsewhere);

        Assert.False(SettingsHome.WriteNote(Exe, "text"));
        Assert.Empty(Directory.GetFiles(elsewhere));
    }

    /// <summary>Versions up to 2.3.42 read the settings beside the exe, every later one the settings folder. The
    /// hand-back follows the version being installed, whatever version is running (this build may itself be 2.3.42).
    /// A version that can't be read is handed the settings too: a hand-back destroys nothing.</summary>
    [Theory]
    [InlineData("2.3.42", true)]
    [InlineData("2.3.10", true)]
    [InlineData("0.0.1", true)]
    [InlineData("2.3.43", false)]
    [InlineData("2.4.0", false)]
    [InlineData("99.0.0", false)]
    [InlineData("not-a-version", true)]
    [InlineData("", true)]
    [InlineData(null, true)]
    public void TheHandBack_FollowsTheVersionBeingInstalled(string? target, bool handsBack)
    {
        Assert.Equal("2.3.42", SettingsHome.LastExeFolderVersion);
        Assert.Equal(handsBack, SettingsHome.ReadsExeFolder(target));
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, SettingsText());
        var service = new UpdateService();
        service.Select(new UpdateService.ReleaseInfo(target!, "https://example.invalid/x.exe", null, null, false));

        var result = service.HandBackIfNeeded(AppFile, Exe, DateTime.Now);

        Assert.Equal(handsBack ? HandBackState.Done : HandBackState.NothingToDo, result.State);
        Assert.Equal(handsBack, File.Exists(ExeFile));
        if (handsBack) Assert.Equal(File.ReadAllBytes(AppFile), File.ReadAllBytes(ExeFile));
    }

    /// <summary>The rule doesn't look at the running version: the About page's "older version" warning still does.</summary>
    [Fact]
    public void TheHandBackRule_IsNotTheOlderVersionWarning()
    {
        var code = (File.ReadAllText(RepoPaths.File("Services", "UpdateService.cs")) + File.ReadAllText(RepoPaths.File("Services", "UpdateService.Windows.cs")));
        Assert.Contains("SettingsHome.ReadsExeFolder(LatestVersion) ? SettingsHome.HandBack(settingsFile, exeDir, now) : default;", code);
        Assert.True(UpdateService.IsOlder("2.3.42", "2.4.0"));                 // unchanged, for the warning and the update-check pause
        Assert.False(UpdateService.IsOlder("2.3.42", "2.3.42"));               // …which is why it can't decide the hand-back
    }

    /// <summary>The merge can't be done (the current file isn't JSON): the other file is copied as it is, checked, after
    /// the current one went to Backups.</summary>
    [Fact]
    public void UseTheNewerFile_WhenNothingCanBeCarriedOver_CopiesTheFileAsItIs()
    {
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, "{ \"global_Settings\": ");
        File.WriteAllText(ExeFile, SettingsText());
        var current = File.ReadAllBytes(AppFile);

        Assert.True(SettingsHome.UseOtherCopy(AppFile, ExeFile, new DateTime(2026, 10, 9, 14, 2, 0)));

        Assert.Equal(File.ReadAllBytes(ExeFile), File.ReadAllBytes(AppFile));
        Assert.Equal(current, File.ReadAllBytes(Path.Combine(AppData, "Backups", "EVE MultiPreview_replaced_2026-10-09_14-02-00.json")));
        Assert.Empty(Directory.GetFiles(_t.Path, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void Presets_ThatCantGoAlong_AreReportedButDontFailTheHandBack()
    {
        Directory.CreateDirectory(AppData);
        File.WriteAllText(AppFile, SettingsText());
        File.WriteAllText(Path.Combine(AppData, "layout_presets.json"), "[]");
        var elsewhere = _t.File("elsewhere");
        Directory.CreateDirectory(elsewhere);
        Junction(Path.Combine(Exe, "layout_presets.json"), elsewhere);   // the exe-side presets are a link

        var result = SettingsHome.HandBack(AppFile, Exe, DateTime.Now);

        Assert.Equal(HandBackState.Done, result.State);
        Assert.Contains("layout_presets.json", result.Reason);
        Assert.Equal(File.ReadAllBytes(AppFile), File.ReadAllBytes(ExeFile));   // the settings did go
        Assert.Empty(Directory.GetFiles(elsewhere));
    }

    // ── IDEAS P43: layout presets edited in an older version ────────────────────

    private string ExePresets => Path.Combine(Exe, SettingsHome.PresetsFileName);
    private string AppPresets => Path.Combine(AppData, SettingsHome.PresetsFileName);
    private string AppBackups => Path.Combine(AppData, "Backups");
    private static readonly DateTime Stamp = new(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime PresetsNow = new(2026, 10, 9, 14, 2, 0);

    /// <summary>Layout presets as the app saves them (indented), one slot each.</summary>
    internal static string PresetsText(params string[] names) => System.Text.Json.JsonSerializer.Serialize(
        names.Select(n => new LayoutPreset { Name = n, Slots = { new LayoutSlot { Character = "Fixture Alpha", Fx = 0.1, Fy = 0.1, Fw = 0.2, Fh = 0.2 } } }).ToList(),
        new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

    /// <summary>Presets with a field this version added to the first preset (an older version drops it when it saves).</summary>
    private static string WithFingerprint(string presets) =>
        presets.Replace("\"Name\": \"Wall\",", "\"Name\": \"Wall\",\n    \"MonitorFingerprint\": \"1920x1080\",");

    private static void Put(string file, string text, DateTime utc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        File.SetLastWriteTimeUtc(file, utc);
    }

    /// <summary>Settings and presets in AppData, and a different presets file beside the exe that was saved later: what an
    /// older version leaves after the hand-back and an edit.</summary>
    private void EditedInAnOlderVersion(string exeText)
    {
        Put(AppFile, SettingsText(), Stamp);
        Put(AppPresets, PresetsText("Wall", "Fleet"), Stamp);
        Put(ExePresets, exeText, Stamp.AddDays(3));
    }

    [Fact]
    public void NewerPresetsBesideTheExe_AreOffered_AndNothingIsWritten()
    {
        EditedInAnOlderVersion(PresetsText("Wall", "Fleet", "Mining"));
        var before = (File.ReadAllBytes(AppPresets), File.ReadAllBytes(ExePresets));

        var home = SettingsHome.Resolve(Exe, AppData);

        Assert.Equal(ExePresets, home.OtherPresets);
        Assert.Equal(ExePresets, SettingsHome.NewerPresets(AppData, Exe));
        Assert.Null(home.OtherCopy);                                         // the settings are the same: only the presets are asked about
        Assert.Equal(before.Item1, File.ReadAllBytes(AppPresets));
        Assert.Equal(before.Item2, File.ReadAllBytes(ExePresets));
        Assert.False(Directory.Exists(AppBackups));
    }

    public static IEnumerable<object[]> NotOffered() => new[]
    {
        "older", "same time", "identical bytes", "unparsable", "not a list", "null", "same content, other formatting", "lacks a field this version added",
        "larger than a presets file", "the current file is larger than a presets file",
    }.Select(name => new object[] { name });

    /// <summary>Each case changes ONE thing from the offered file (the control in the first assert), so a rule that
    /// stopped looking at it would offer the file.</summary>
    [Theory]
    [MemberData(nameof(NotOffered))]
    public void ThesePresetsFiles_AreNeverOffered(string name)
    {
        EditedInAnOlderVersion(PresetsText("Wall", "Fleet", "Mining"));
        Assert.NotNull(SettingsHome.NewerPresets(AppData, Exe));             // the control: this one is offered
        switch (name)
        {
            case "older": File.SetLastWriteTimeUtc(ExePresets, Stamp.AddDays(-1)); break;
            case "same time": File.SetLastWriteTimeUtc(ExePresets, Stamp); break;
            case "identical bytes": File.Copy(AppPresets, ExePresets, overwrite: true); File.SetLastWriteTimeUtc(ExePresets, Stamp.AddDays(3)); break;
            case "unparsable": Put(ExePresets, "[ { \"Name\": ", Stamp.AddDays(3)); break;
            case "not a list": Put(ExePresets, "{ \"Presets\": [] }", Stamp.AddDays(3)); break;
            case "null": Put(ExePresets, "null", Stamp.AddDays(3)); break;
            case "same content, other formatting":                           // an older version writing compact JSON
                Put(ExePresets, System.Text.Json.JsonSerializer.Serialize(System.Text.Json.JsonSerializer.Deserialize<List<LayoutPreset>>(File.ReadAllText(AppPresets))),
                    Stamp.AddDays(3));
                Assert.NotEqual(File.ReadAllText(AppPresets), File.ReadAllText(ExePresets));
                break;
            case "larger than a presets file":                               // valid JSON, but more than LayoutPresetService reads
                Put(ExePresets, PresetsText("Wall", "Fleet", "Mining") + new string(' ', (int)LayoutPresetService.MaxFileBytes), Stamp.AddDays(3));
                Assert.True(new FileInfo(ExePresets).Length > LayoutPresetService.MaxFileBytes);
                Assert.True(System.Text.Json.JsonSerializer.Deserialize<List<LayoutPreset>>(File.ReadAllText(ExePresets)) != null);   // it would parse
                break;
            case "the current file is larger than a presets file":
                Put(AppPresets, PresetsText("Wall", "Fleet") + new string(' ', (int)LayoutPresetService.MaxFileBytes), Stamp);
                break;
            case "lacks a field this version added":                         // the older version drops what it doesn't know when it saves
                Put(AppPresets, WithFingerprint(File.ReadAllText(AppPresets)), Stamp);
                Put(ExePresets, PresetsText("Wall", "Fleet"), Stamp.AddDays(3));
                Assert.NotEqual(File.ReadAllText(AppPresets), File.ReadAllText(ExePresets));
                break;
        }

        Assert.Null(SettingsHome.NewerPresets(AppData, Exe));
        Assert.Null(SettingsHome.Resolve(Exe, AppData).OtherPresets);
    }

    /// <summary>The control for the "lacks a field" rule: a value that really differs, or a field only the other file has,
    /// is a change the player made.</summary>
    [Fact]
    public void PresetsThatReallyDiffer_AreOffered_EvenWhenTheyAlsoLackAField()
    {
        EditedInAnOlderVersion(PresetsText("Wall", "Fleet"));
        Put(AppPresets, WithFingerprint(File.ReadAllText(AppPresets)), Stamp);

        Assert.Null(SettingsHome.NewerPresets(AppData, Exe));                                        // only lacking
        Put(ExePresets, PresetsText("Wall", "Fleet").Replace("\"Fx\": 0.1", "\"Fx\": 0.5"), Stamp.AddDays(3));
        Assert.Equal(ExePresets, SettingsHome.NewerPresets(AppData, Exe));                           // a slot was moved
        Put(ExePresets, PresetsText("Wall"), Stamp.AddDays(3));
        Assert.Equal(ExePresets, SettingsHome.NewerPresets(AppData, Exe));                           // a preset was deleted
        Put(ExePresets, PresetsText("Wall", "Fleet").Replace("\"Name\": \"Wall\",", "\"Name\": \"Wall\",\n    \"Extra\": 1,"), Stamp.AddDays(3));
        Assert.Equal(ExePresets, SettingsHome.NewerPresets(AppData, Exe));                           // a field the active file hasn't
    }

    [Fact]
    public void NoPresetsFileInTheSettingsFolder_IsNeverAQuestion()
    {
        Put(AppFile, SettingsText(), Stamp);
        Put(ExePresets, PresetsText("Wall"), Stamp.AddDays(3));
        Assert.Null(SettingsHome.NewerPresets(AppData, Exe));
        Assert.Null(SettingsHome.NewerPresets(AppData, _t.File("nowhere")));
    }

    [Fact]
    public void APortableInstall_IsNeverAskedAboutPresets()
    {
        File.WriteAllText(Path.Combine(Exe, AppPaths.PortableMarkerName), "");
        EditedInAnOlderVersion(PresetsText("Wall"));
        Assert.Null(SettingsHome.Resolve(Exe, AppData).OtherPresets);
    }

    [Fact]
    public void UsingTheOtherPresets_BacksUpTheCurrentOnesFirst_ThenCopiesWithTheirTime()
    {
        EditedInAnOlderVersion(PresetsText("Wall", "Fleet", "Mining"));
        var current = File.ReadAllBytes(AppPresets);
        var edited = File.ReadAllBytes(ExePresets);

        Assert.True(SettingsHome.UseOtherPresets(AppPresets, ExePresets, PresetsNow));

        Assert.Equal(edited, File.ReadAllBytes(AppPresets));
        Assert.Equal(edited, File.ReadAllBytes(ExePresets));                                         // the file beside the exe is untouched
        Assert.Equal(Stamp.AddDays(3), File.GetLastWriteTimeUtc(AppPresets));                        // so it isn't the newer one any more
        Assert.Equal(current, File.ReadAllBytes(Path.Combine(AppBackups, "layout_presets_replaced_2026-10-09_14-02-00.json")));
        Assert.Null(SettingsHome.NewerPresets(AppData, Exe));
        Assert.Empty(Directory.GetFiles(_t.Path, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>No overwrite without a backup: when the backup can't be made the current presets stay as they were.</summary>
    [Fact]
    public void UsingTheOtherPresets_WhenTheBackupCantBeMade_ChangesNothing()
    {
        EditedInAnOlderVersion(PresetsText("Wall", "Fleet", "Mining"));
        var current = File.ReadAllBytes(AppPresets);
        File.WriteAllText(AppBackups, "a file where the Backups folder goes");

        Assert.False(SettingsHome.UseOtherPresets(AppPresets, ExePresets, PresetsNow));

        Assert.Equal(current, File.ReadAllBytes(AppPresets));
        Assert.Empty(Directory.GetFiles(AppData, "*.tmp"));

        File.Delete(AppBackups);
        Put(ExePresets, "[ { \"Name\": ", Stamp.AddDays(3));                                         // and a file that stopped loading is not taken
        Assert.False(SettingsHome.UseOtherPresets(AppPresets, ExePresets, PresetsNow));
        Assert.Equal(current, File.ReadAllBytes(AppPresets));
        Assert.False(Directory.Exists(AppBackups));                                                  // nor backed up for nothing
    }

    [Fact]
    public void TheQuestion_DefaultsToKeeping_AndAnswersLeaveTheFilesRight()
    {
        EditedInAnOlderVersion(PresetsText("Wall", "Fleet", "Mining"));
        var current = File.ReadAllBytes(AppPresets);
        var edited = File.ReadAllBytes(ExePresets);
        string? title = null;
        IReadOnlyList<string>? buttons = null;
        int? Answer(int? pick, string t, IReadOnlyList<string> b) { title = t; buttons = b; return pick; }
        string Str(string _, string english) => english;

        // Closed without an answer: nothing changes, and it is asked again.
        Assert.False(SettingsHome.OfferOtherPresets(AppPresets, ExePresets, (t, _, b) => Answer(null, t, b), Str, PresetsNow));
        Assert.Equal("Newer layout presets were found", title);
        Assert.Equal(new[] { "Keep my current layout presets", "Use the newer layout presets" }, buttons);   // the safe one is first
        Assert.Equal(current, File.ReadAllBytes(AppPresets));
        Assert.Equal(Stamp, File.GetLastWriteTimeUtc(AppPresets));
        Assert.Equal(ExePresets, SettingsHome.NewerPresets(AppData, Exe));

        // Keep: both files keep their bytes, nothing is backed up, and the question waits for the next change.
        Assert.False(SettingsHome.OfferOtherPresets(AppPresets, ExePresets, (t, _, b) => Answer(0, t, b), Str, PresetsNow));
        Assert.Equal(current, File.ReadAllBytes(AppPresets));
        Assert.Equal(edited, File.ReadAllBytes(ExePresets));
        Assert.False(Directory.Exists(AppBackups));
        Assert.Null(SettingsHome.NewerPresets(AppData, Exe));
        Assert.Null(SettingsHome.Resolve(Exe, AppData).OtherPresets);
        File.SetLastWriteTimeUtc(ExePresets, DateTime.UtcNow.AddDays(1));                            // the older version saved again
        Assert.Equal(ExePresets, SettingsHome.NewerPresets(AppData, Exe));

        // Use: backed up, then replaced.
        Assert.True(SettingsHome.OfferOtherPresets(AppPresets, ExePresets, (t, _, b) => Answer(1, t, b), Str, PresetsNow));
        Assert.Equal(edited, File.ReadAllBytes(AppPresets));
        Assert.Equal(current, File.ReadAllBytes(Path.Combine(AppBackups, "layout_presets_replaced_2026-10-09_14-02-00.json")));
    }

    [Fact]
    public void ThePresetsQuestion_NamesBothFiles()
    {
        EditedInAnOlderVersion(PresetsText("Wall", "Fleet", "Mining"));
        string? body = null;
        SettingsHome.OfferOtherPresets(AppPresets, ExePresets, (_, b, _) => { body = b; return null; }, (_, english) => english, PresetsNow);
        Assert.Contains(AppPresets, body);
        Assert.Contains(ExePresets, body);
        Assert.DoesNotContain("{0}", body);
    }

    /// <summary>Enter presses the default button and Esc closes the dialog without an answer: with the real dialog under the
    /// question, neither takes the other file, whatever the order of the buttons.</summary>
    [Fact]
    public void ThePresetsQuestion_EnterKeeps_AndEscChangesNothing() => Sta.Run(() =>
    {
        EditedInAnOlderVersion(PresetsText("Wall", "Fleet", "Mining"));
        var current = File.ReadAllBytes(AppPresets);
        var edited = File.ReadAllBytes(ExePresets);
        string? defaultButton = null;
        string[] shown = Array.Empty<string>();
        int? Ask(string title, string body, IReadOnlyList<string> choices, bool press)
        {
            var dialog = new EveMultiPreview.Views.StartupDialog(title, body, choices) { Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
            dialog.Show();
            var buttons = SurfaceHarness.Descendants(dialog).OfType<System.Windows.Controls.Button>().ToList();
            shown = buttons.Select(b => ((System.Windows.Controls.TextBlock)b.Content).Text).ToArray();
            defaultButton = shown[buttons.FindIndex(b => b.IsDefault)];
            if (press) buttons.Single(b => b.IsDefault).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));   // Enter
            else System.Windows.Input.ApplicationCommands.Close.Execute(null, dialog);                                                                              // Esc
            Assert.False(dialog.IsVisible);
            return dialog.Choice;
        }
        string Str(string _, string english) => english;

        Assert.False(SettingsHome.OfferOtherPresets(AppPresets, ExePresets, (t, b, c) => Ask(t, b, c, press: true), Str, PresetsNow));
        Assert.Equal("Keep my current layout presets", defaultButton);                               // Enter is "keep"
        Assert.Equal("Keep my current layout presets", shown[0]);
        Assert.Equal(current, File.ReadAllBytes(AppPresets));
        Assert.Equal(edited, File.ReadAllBytes(ExePresets));
        Assert.False(Directory.Exists(AppBackups));

        File.SetLastWriteTimeUtc(ExePresets, DateTime.UtcNow.AddDays(1));                            // keeping dated the current file: newer again
        Assert.False(SettingsHome.OfferOtherPresets(AppPresets, ExePresets, (t, b, c) => Ask(t, b, c, press: false), Str, PresetsNow));
        Assert.Equal(current, File.ReadAllBytes(AppPresets));                                        // Esc: no answer, nothing changed
        Assert.Equal(ExePresets, SettingsHome.NewerPresets(AppData, Exe));                           // and it is asked again
        Assert.False(Directory.Exists(AppBackups));
    });

    /// <summary>A presets file larger than one can be is never read whole, offered, retried or taken, the way the layouts
    /// service refuses it.</summary>
    [Fact]
    public void AHugePresetsFile_IsNeverTaken_RetriedOrOffered()
    {
        var huge = PresetsText("Wall", "Fleet", "Mining") + new string(' ', (int)LayoutPresetService.MaxFileBytes);
        EditedInAnOlderVersion(huge);
        var current = File.ReadAllBytes(AppPresets);
        Assert.False(SettingsHome.UseOtherPresets(AppPresets, ExePresets, PresetsNow));              // not taken, not backed up for nothing
        Assert.Equal(current, File.ReadAllBytes(AppPresets));
        Assert.False(Directory.Exists(AppBackups));

        File.Delete(AppPresets);                                                                     // no presets in the settings folder: the retry would copy
        SettingsHome.Resolve(Exe, AppData);
        Assert.False(File.Exists(AppPresets));
        Put(ExePresets, PresetsText("Wall", "Fleet"), Stamp);                                        // control: a presets file of the usual size is copied
        SettingsHome.Resolve(Exe, AppData);
        Assert.True(File.Exists(AppPresets));
    }

    /// <summary>A presets folder that is a link is never read, offered or retried: NewerPresets looks at the folders as well
    /// as the files, so the same files in plain folders (the control) are offered.</summary>
    [Fact]
    public void LinkedFolders_AreNeverOfferedPresets()
    {
        EditedInAnOlderVersion(PresetsText("Wall", "Fleet", "Mining"));
        Assert.Equal(ExePresets, SettingsHome.NewerPresets(AppData, Exe));                           // the control

        var linkedExe = _t.File("linked exe");
        Junction(linkedExe, Exe);
        Assert.Null(SettingsHome.NewerPresets(AppData, linkedExe));

        var linkedApp = _t.File("linked app");
        Junction(linkedApp, AppData);
        Assert.Null(SettingsHome.NewerPresets(linkedApp, Exe));
    }

    /// <summary>The retry and the first move both leave a presets file that is a link where it is: nothing is written through
    /// it, nothing copied from it.</summary>
    [Fact]
    public void ALinkWhereThePresetsFileGoes_IsNeitherRetriedNorOffered()
    {
        Put(AppFile, SettingsText(), Stamp);
        var elsewhere = _t.File("elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "inside.json"), PresetsText("Wall"));
        Junction(ExePresets, elsewhere);                                                             // the exe-side presets are a link
        var home = SettingsHome.Resolve(Exe, AppData);
        Assert.False(File.Exists(AppPresets));
        Assert.Null(home.OtherPresets);
        Assert.DoesNotContain(home.Notes, n => n.StartsWith("Layout presets copied", StringComparison.Ordinal));

        Directory.Delete(ExePresets);                                                                // and the settings folder's presets are a link
        Put(ExePresets, PresetsText("Wall", "Fleet"), Stamp.AddDays(3));
        Junction(AppPresets, elsewhere);
        var second = SettingsHome.Resolve(Exe, AppData);
        Assert.Null(second.OtherPresets);
        Assert.Equal(new[] { "inside.json" }, Directory.GetFiles(elsewhere).Select(Path.GetFileName));   // nothing was written through it
    }

    /// <summary>A first move whose copy of the presets failed (here a folder sits where the file goes) is retried at the
    /// next start, not left behind for good; an existing presets file or one that doesn't load is never touched.</summary>
    [Fact]
    public void AFailedFirstMoveCopyOfThePresets_IsRetriedAtTheNextStart()
    {
        Put(ExeFile, SettingsText(), Stamp);
        Put(ExePresets, PresetsText("Wall", "Fleet"), Stamp);
        Directory.CreateDirectory(AppPresets);                                                       // that copy fails

        var first = SettingsHome.Resolve(Exe, AppData);

        Assert.True(first.Moved);                                                                    // the settings went
        Assert.Contains(first.Notes, n => n.StartsWith("Not copied", StringComparison.Ordinal));
        Assert.True(Directory.Exists(AppPresets));

        Directory.Delete(AppPresets);                                                                // whatever stopped it is gone
        var second = SettingsHome.Resolve(Exe, AppData);

        Assert.False(second.Moved);
        Assert.Equal(File.ReadAllBytes(ExePresets), File.ReadAllBytes(AppPresets));
        Assert.Contains(second.Notes, n => n.StartsWith("Layout presets copied", StringComparison.Ordinal));
        Assert.Null(second.OtherPresets);                                                            // same bytes: nothing to ask
        Assert.Empty(Directory.GetFiles(_t.Path, "*.tmp", SearchOption.AllDirectories));

        var third = SettingsHome.Resolve(Exe, AppData);                                              // and only once
        Assert.DoesNotContain(third.Notes, n => n.StartsWith("Layout presets copied", StringComparison.Ordinal));
    }

    [Fact]
    public void TheRetry_NeverOverwrites_AndNeverCopiesAFileThatDoesntLoad()
    {
        Put(AppFile, SettingsText(), Stamp);
        Put(ExePresets, "[ { \"Name\": ", Stamp.AddDays(3));
        var home = SettingsHome.Resolve(Exe, AppData);
        Assert.False(File.Exists(AppPresets));                                                       // garbage stays where it is
        Assert.DoesNotContain(home.Notes, n => n.StartsWith("Layout presets copied", StringComparison.Ordinal));

        Put(ExePresets, PresetsText("Wall"), Stamp.AddDays(3));
        Put(AppPresets, PresetsText("Wall", "Fleet"), Stamp);
        var current = File.ReadAllBytes(AppPresets);
        SettingsHome.Resolve(Exe, AppData);
        Assert.Equal(current, File.ReadAllBytes(AppPresets));                                        // the existing file is the player's
    }

    // ── IDEAS P43, case (c): the exe-folder file is unreadable ─────────────────

    [Fact]
    public void AnUnreadableFileBesideTheExe_MakesTheRestorePromptListTheSettingsFoldersBackups()
    {
        File.WriteAllText(ExeFile, "{ \"global_Settings\": ");
        File.SetLastWriteTime(ExeFile, new DateTime(2026, 10, 8));                                    // newer than every backup
        Put(Path.Combine(AppBackups, "EVE MultiPreview_auto_2026-10-01_09-00-00.json"), SettingsText(), new DateTime(2026, 10, 1, 9, 0, 0, DateTimeKind.Utc));

        var home = SettingsHome.Resolve(Exe, AppData);

        Assert.Equal(Exe, home.ConfigDir);                                                           // the settings stay beside the exe
        Assert.Equal(AppBackups, home.OtherBackups);

        Directory.Delete(AppBackups, recursive: true);                                               // no backups folder: nothing to list
        Assert.Null(SettingsHome.Resolve(Exe, AppData).OtherBackups);
        File.WriteAllText(ExeFile, SettingsText());                                                  // readable: the move happens, nothing extra
        var moved = SettingsHome.Resolve(Exe, AppData);
        Assert.True(moved.Moved);
        Assert.Null(moved.OtherBackups);
    }
}
