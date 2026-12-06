using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Button = System.Windows.Controls.Button;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #49: a copy of the settings at each start (the last ten), and a restore prompt instead of a session on
/// defaults when the file can't be read. The prompt's question is answered by the test; dialogs only show off-screen.</summary>
public class BackupRestoreTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private string Backups => Path.Combine(_t.Service.ConfigDirectory, "Backups");

    private string Put(string name, string text, DateTime saved)
    {
        Directory.CreateDirectory(Backups);
        var path = Path.Combine(Backups, name);
        File.WriteAllText(path, text);
        File.SetLastWriteTime(path, saved);
        return path;
    }

    private void Break() => File.WriteAllText(_t.Service.SettingsPath, "{ \"global_Settings\": ");

    [Fact]
    public void StartupCopies_SkipUnchangedFilesAndKeepTen()
    {
        var manual = Put("EVE MultiPreview_2026-01-01_10-00-00.json", "{}", new DateTime(2026, 1, 1));          // Back up now
        var update = Put("EVE MultiPreview_pre-update_2026-01-02_10-00-00.json", "{}", new DateTime(2026, 1, 2)); // the updater
        var day = new DateTime(2026, 10, 1, 9, 0, 0);

        Assert.NotNull(SettingsBackup.KeepStartupCopy(_t.Service, day));
        Assert.Null(SettingsBackup.KeepStartupCopy(_t.Service, day.AddHours(1)));       // nothing changed: no second copy
        for (int i = 1; i <= 14; i++)
        {
            _t.Service.Settings.SettingsWindowWidth = 1000 + i;                          // a change each day
            _t.Service.Save();
            Assert.NotNull(SettingsBackup.KeepStartupCopy(_t.Service, day.AddDays(i)));
        }

        var copies = Directory.GetFiles(Backups, "EVE MultiPreview_auto_*.json").Select(f => Path.GetFileName(f)!).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Equal(SettingsBackup.StartupCopiesKept, copies.Count);
        Assert.Equal("EVE MultiPreview_auto_2026-10-06_09-00-00.json", copies[0]);      // the five oldest went
        Assert.Equal("EVE MultiPreview_auto_2026-10-15_09-00-00.json", copies[^1]);
        Assert.Equal(File.ReadAllBytes(_t.Service.SettingsPath), File.ReadAllBytes(Path.Combine(Backups, copies[^1])));
        Assert.True(File.Exists(manual));                                                // never deleted
        Assert.True(File.Exists(update));
    }

    [Fact]
    public void Choices_AreTheFilesThatLoad_NewestFirst()
    {
        var good = SettingsService.Canonical(new AppSettings());
        var auto = Put("EVE MultiPreview_auto_2026-10-08_09-00-00.json", good, new DateTime(2026, 10, 8, 9, 0, 0));
        var mine = Put("EVE MultiPreview_2026-10-01_12-00-00.json", good, new DateTime(2026, 10, 1, 12, 0, 0));
        var update = Put("EVE MultiPreview_pre-update_2026-10-05_18-00-00.json", good, new DateTime(2026, 10, 5, 18, 0, 0));
        Put("EVE MultiPreview_auto_2026-10-09_09-00-00.json", "{ \"global_Settings\": ", new DateTime(2026, 10, 9, 9, 0, 0)); // broken
        Put("EVE MultiPreview_unreadable_2026-10-07_09-00-00.json", good, new DateTime(2026, 10, 7, 9, 0, 0));   // a kept unreadable file
        Put("notes.json", "{\"Presets\": []}", new DateTime(2026, 10, 9));                                         // not settings
        var beside = _t.Dir.File("beside.json");
        File.WriteAllText(beside, good);
        File.SetLastWriteTime(beside, new DateTime(2026, 9, 1));

        var choices = SettingsRestore.Choices(Backups, beside);

        Assert.Equal(new[] { auto, update, mine, beside }, choices.Select(c => c.Path));
        Assert.Equal(new[] { RestoreKind.StartupCopy, RestoreKind.BeforeUpdate, RestoreKind.Backup, RestoreKind.BesideExe },
            choices.Select(c => c.Kind));
        Assert.Equal("Restore from " + new DateTime(2026, 10, 8, 9, 0, 0).ToString("g", CultureInfo.CurrentCulture) + " (copy taken when MultiPreview started)",
            SettingsRestore.Label(choices[0], (_, english) => english));
    }

    [Fact]
    public void Restore_KeepsTheUnreadableFileAndLoadsTheCopy()
    {
        _t.Service.Settings.ShowSessionTimer = true;
        _t.Service.Save();
        var copy = SettingsBackup.KeepStartupCopy(_t.Service, new DateTime(2026, 10, 8, 9, 0, 0))!;
        Break();
        var broken = File.ReadAllBytes(_t.Service.SettingsPath);
        _t.Service.Load();
        Assert.False(_t.Service.LoadedSuccessfully);
        string? title = null, body = null;
        IReadOnlyList<string>? buttons = null;

        Assert.True(SettingsRestore.Offer(_t.Service, null, (t, b, c) => { title = t; body = b; buttons = c; return 0; },
            (_, english) => english, new DateTime(2026, 10, 9, 14, 2, 0)));

        Assert.True(_t.Service.LoadedSuccessfully);
        Assert.True(_t.Service.Settings.ShowSessionTimer);
        Assert.Equal(File.ReadAllBytes(copy), File.ReadAllBytes(_t.Service.SettingsPath));
        Assert.Equal(broken, File.ReadAllBytes(Path.Combine(Backups, "EVE MultiPreview_unreadable_2026-10-09_14-02-00.json")));
        Assert.Equal("Your settings couldn't be read", title);
        Assert.Contains(_t.Service.SettingsPath, body);
        Assert.Equal(2, buttons!.Count);
        Assert.Equal("Start with defaults (your file is kept)", buttons[^1]);
    }

    [Fact]
    public void StartWithDefaults_LeavesTheFileAsItWas()
    {
        SettingsBackup.KeepStartupCopy(_t.Service, new DateTime(2026, 10, 8, 9, 0, 0));
        Break();
        var broken = File.ReadAllBytes(_t.Service.SettingsPath);
        _t.Service.Load();

        Assert.False(SettingsRestore.Offer(_t.Service, null, (_, _, c) => c.Count - 1, (_, e) => e, DateTime.Now));   // the last button
        Assert.False(SettingsRestore.Offer(_t.Service, null, (_, _, _) => null, (_, e) => e, DateTime.Now));          // closed

        Assert.False(_t.Service.LoadedSuccessfully);
        _t.Service.Save();                                                                // saving stays blocked…
        Assert.Equal(broken, File.ReadAllBytes(_t.Service.SettingsPath));                 // …so the file is as it was
        Assert.Single(Directory.GetFiles(Backups));                                       // only the startup copy
    }

    [Fact]
    public void NoBackup_SaysSo_AndOffersOnlyDefaults()
    {
        Break();
        _t.Service.Load();
        string? body = null;
        IReadOnlyList<string>? buttons = null;

        Assert.False(SettingsRestore.Offer(_t.Service, null, (_, b, c) => { body = b; buttons = c; return 0; }, (_, e) => e, DateTime.Now));

        Assert.Contains("There is no backup to restore.", body);
        Assert.Equal(new[] { "Start with defaults (your file is kept)" }, buttons);
    }

    /// <summary>The files other features keep as the only copy of something they overwrote (Tasks 1-2), and the player's own
    /// backups, are never pruned, however old their names look; neither are look-alike names the feature didn't write.</summary>
    [Fact]
    public void Pruning_LeavesEverythingElseAlone()
    {
        var keep = new[]
        {
            Put("EVE MultiPreview_replaced_2020-01-01_00-00-00.json", "{}", new DateTime(2020, 1, 1)),
            Put("EVE MultiPreview_exe-folder_2020-01-01_00-00-00.json", "{}", new DateTime(2020, 1, 1)),
            Put("layout_presets_exe-folder_2020-01-01_00-00-00.json", "{}", new DateTime(2020, 1, 1)),
            Put("EVE MultiPreview_unreadable_2020-01-01_00-00-00.json", "{", new DateTime(2020, 1, 1)),
            Put("EVE MultiPreview_pre-update_2020-01-01_00-00-00.json", "{}", new DateTime(2020, 1, 1)),
            Put("EVE MultiPreview_2020-01-01_00-00-00.json", "{}", new DateTime(2020, 1, 1)),
            Put("EVE MultiPreview_auto_mine.json", "{}", new DateTime(2020, 1, 1)),                       // a name the feature never writes
            Put("EVE MultiPreview_auto_2020-01-01_00-00-00.json.bak", "{}", new DateTime(2020, 1, 1)),
            Put("my EVE MultiPreview_auto_2020-01-01_00-00-00.json", "{}", new DateTime(2020, 1, 1)),
        };
        var day = new DateTime(2026, 10, 1, 9, 0, 0);
        for (int i = 0; i < SettingsBackup.StartupCopiesKept + 5; i++)
        {
            _t.Service.Settings.SettingsWindowWidth = 1000 + i;
            _t.Service.Save();
            SettingsBackup.KeepStartupCopy(_t.Service, day.AddDays(i));
        }

        Assert.All(keep, f => Assert.True(File.Exists(f), f));
        Assert.Equal(SettingsBackup.StartupCopiesKept, Directory.GetFiles(Backups, "EVE MultiPreview_auto_2026-*.json").Length);
    }

    [Fact]
    public void Choices_LeaveOutThePresetsCopyAndFilesThatDontLoad()
    {
        var good = SettingsService.Canonical(new AppSettings());
        var presets = Put("layout_presets_exe-folder_2026-10-09_09-00-00.json", "{\"Presets\": []}", new DateTime(2026, 10, 9));
        var replaced = Put("EVE MultiPreview_replaced_2026-10-08_09-00-00.json", good, new DateTime(2026, 10, 8));

        var paths = SettingsRestore.Choices(Backups, null).Select(c => c.Path).ToList();

        Assert.DoesNotContain(presets, paths);
        Assert.Contains(replaced, paths);                                                // a settings file that was overwritten: worth offering
    }

    [Fact]
    public void Restore_WhenTheCopyCantBeMade_ChangesNothing()
    {
        Break();
        var broken = File.ReadAllBytes(_t.Service.SettingsPath);
        var gone = new RestoreChoice(Path.Combine(Backups, "missing.json"), DateTime.Now, RestoreKind.Backup);

        Assert.False(SettingsRestore.Restore(_t.Service, gone, new DateTime(2026, 10, 9, 14, 2, 0)));

        Assert.Equal(broken, File.ReadAllBytes(_t.Service.SettingsPath));
    }

    [Fact]
    public void StartupCopies_NeverTakeAFileThatDoesntLoad()
    {
        var good = SettingsBackup.KeepStartupCopy(_t.Service, new DateTime(2026, 10, 8, 9, 0, 0))!;
        Break();
        _t.Service.Load();
        Assert.False(_t.Service.LoadedSuccessfully);
        Assert.Null(SettingsBackup.KeepStartupCopy(_t.Service, new DateTime(2026, 10, 9, 9, 0, 0)));
        Assert.Equal(new[] { good }, Directory.GetFiles(Backups));

        File.WriteAllText(_t.Service.SettingsPath, "{}");                                 // loads (as defaults) but isn't a settings file
        _t.Service.Load();
        Assert.True(_t.Service.LoadedSuccessfully);
        Assert.Null(SettingsBackup.KeepStartupCopy(_t.Service, new DateTime(2026, 10, 10, 9, 0, 0)));
        Assert.Equal(new[] { good }, Directory.GetFiles(Backups));
    }

    [Fact]
    public void StartupCopies_AClockSetBack_StillSortsNewest()
    {
        KeepAt(new DateTime(2026, 10, 8, 9, 0, 0));
        var back = KeepAt(new DateTime(2026, 1, 1, 9, 0, 0));
        Assert.Equal("EVE MultiPreview_auto_2026-10-08_09-00-01.json", Path.GetFileName(back));

        string KeepAt(DateTime at)
        {
            _t.Service.Settings.SettingsWindowWidth += 1;
            _t.Service.Save();
            return SettingsBackup.KeepStartupCopy(_t.Service, at)!;
        }
    }

    [Fact]
    public void Offer_AfterAFailedRestore_AsksAgainAndTheNextCopyWorks()
    {
        var good = SettingsService.Canonical(new AppSettings());
        var first = Put("EVE MultiPreview_auto_2026-10-09_09-00-00.json", good, new DateTime(2026, 10, 9, 9, 0, 0));
        Put("EVE MultiPreview_2026-10-01_12-00-00.json", good, new DateTime(2026, 10, 1, 12, 0, 0));
        Break();
        _t.Service.Load();
        var bodies = new List<string>();

        var ok = SettingsRestore.Offer(_t.Service, null, (_, b, _) =>
        {
            bodies.Add(b);
            if (bodies.Count == 1) File.WriteAllText(first, "{ \"global_Settings\": ");   // goes bad after it was listed
            return 0;
        }, (_, e) => e, new DateTime(2026, 10, 9, 14, 2, 0));

        Assert.True(ok);
        Assert.True(_t.Service.LoadedSuccessfully);
        Assert.Equal(2, bodies.Count);
        Assert.StartsWith("That copy couldn't be restored. Pick another.", bodies[1]);
        Assert.DoesNotContain("couldn't be restored", bodies[0]);
    }

    /// <summary>Fix wave A4: the file failed to load because another program held it, and is free again when the player
    /// answers. It is loaded as it is: nothing is restored over it, and it is not filed as unreadable.</summary>
    [Fact]
    public void Offer_WhenTheLockClearedMeanwhile_LoadsTheFileItself()
    {
        SettingsBackup.KeepStartupCopy(_t.Service, new DateTime(2026, 10, 8, 9, 0, 0));   // an older copy, of the defaults
        _t.Service.Settings.ShowSessionTimer = true;
        _t.Service.Save();                                                                // today's settings
        var current = File.ReadAllBytes(_t.Service.SettingsPath);
        var held = new FileStream(_t.Service.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None);
        try
        {
            _t.Service.Load(recordFailure: false);
            Assert.IsAssignableFrom<IOException>(_t.Service.LastLoadError);

            Assert.True(SettingsRestore.Offer(_t.Service, null, (_, _, _) => { held.Dispose(); return 0; },   // "Restore from…"
                (_, english) => english, new DateTime(2026, 10, 9, 14, 2, 0)));

            Assert.True(_t.Service.LoadedSuccessfully);
            Assert.True(_t.Service.Settings.ShowSessionTimer);                            // the current settings, not the copy
            Assert.Equal(current, File.ReadAllBytes(_t.Service.SettingsPath));
            Assert.Empty(Directory.GetFiles(Backups, "EVE MultiPreview_unreadable_*"));
        }
        finally { held.Dispose(); }
    }

    /// <summary>A file that is still held when the player answers can't be kept or replaced: the restore fails and the
    /// prompt asks again, as for any copy that couldn't be restored.</summary>
    [Fact]
    public void Offer_WhileTheFileIsStillLocked_AsksAgain()
    {
        SettingsBackup.KeepStartupCopy(_t.Service, new DateTime(2026, 10, 8, 9, 0, 0));
        using var held = new FileStream(_t.Service.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None);
        _t.Service.Load(recordFailure: false);
        int asked = 0;

        Assert.False(SettingsRestore.Offer(_t.Service, null, (_, _, c) => asked++ == 0 ? 0 : c.Count - 1, (_, e) => e, DateTime.Now));

        Assert.Equal(2, asked);
        Assert.False(_t.Service.LoadedSuccessfully);
        Assert.Empty(Directory.GetFiles(Backups, "EVE MultiPreview_unreadable_*"));
    }

    // ── IDEAS P91: an unreadable file says on which line the first problem is ──

    /// <summary>The line is the parser's, plus one (it counts from 0, a text editor from 1). A value of the wrong kind,
    /// a syntax error and a file cut short each give their own line; an error with no position gives none.</summary>
    [Fact]
    public void FailedLine_IsTheOneBasedLineTheParserStoppedOn_AndNullWhenThereIsNone()
    {
        var (wrongKind, wrongKindLine) = BrokenSettings.WrongKind();
        var cases = new (string Text, int Line)[]
        {
            (wrongKind, wrongKindLine),                                                     // deep inside a character's entry
            ("{\n  \"global_Settings\": {},\n  \"x\": oops\n}", 3),                       // not JSON, on the third line
            ("{ \"global_Settings\": ", 1),                                                 // cut short: the only line
        };
        int n = 0;
        foreach (var (text, line) in cases)
        {
            var file = _t.Dir.File($"p91-{n++}.json");
            File.WriteAllText(file, text);
            var svc = new SettingsService(file);
            svc.Load(recordFailure: false);
            Assert.IsAssignableFrom<System.Text.Json.JsonException>(svc.LastLoadError);
            Assert.Equal(line, SettingsService.FailedLine(svc.LastLoadError));
        }

        Assert.Null(SettingsService.FailedLine(null));
        Assert.Null(SettingsService.FailedLine(new IOException("held by another program")));
        Assert.Null(SettingsService.FailedLine(new System.Text.Json.JsonException("no position")));
        Assert.Null(SettingsService.FailedLine(Record.Exception(() => SettingsService.ParseJson("{}"))));   // "not a settings file": no line of its own
    }

    /// <summary>The restore prompt (with a copy to restore and with none) names the line, and nothing else from the
    /// file: not the character the bad value sits under, not the value, not the parser's path.</summary>
    [Fact]
    public void Offer_NamesTheLineOfTheFirstProblem_ButNothingFromTheFile()
    {
        var (text, line) = BrokenSettings.WrongKind();
        File.WriteAllText(_t.Service.SettingsPath, text);
        _t.Service.Load(recordFailure: false);
        Assert.False(_t.Service.LoadedSuccessfully);
        string? none = null, withCopy = null;

        Assert.False(SettingsRestore.Offer(_t.Service, null, (_, b, _) => { none = b; return null; }, (_, e) => e, DateTime.Now));
        Put("EVE MultiPreview_auto_2026-10-08_09-00-00.json", SettingsService.Canonical(new AppSettings()), new DateTime(2026, 10, 8));
        Assert.False(SettingsRestore.Offer(_t.Service, null, (_, b, c) => { withCopy = b; return c.Count - 1; }, (_, e) => e, DateTime.Now));

        foreach (var body in new[] { none!, withCopy! })
        {
            Assert.Contains(BrokenSettings.Where(line), body);
            Assert.Contains(_t.Service.SettingsPath, body);                                  // what it said before is still there
            Assert.DoesNotContain(BrokenSettings.Name, body);
            Assert.DoesNotContain("Fixture", body);
            Assert.DoesNotContain(BrokenSettings.BadValue, body);
            Assert.DoesNotContain("$.", body);                                               // the parser's path
            Assert.DoesNotContain("Path", body);
        }
    }

    /// <summary>A failed restore asks again with the same line: the line is the file's, not the first prompt's.</summary>
    [Fact]
    public void Offer_AfterAFailedRestore_StillNamesTheLine()
    {
        var (text, line) = BrokenSettings.WrongKind();
        File.WriteAllText(_t.Service.SettingsPath, text);
        _t.Service.Load(recordFailure: false);
        var copy = Put("EVE MultiPreview_auto_2026-10-08_09-00-00.json", SettingsService.Canonical(new AppSettings()), new DateTime(2026, 10, 8));
        var bodies = new List<string>();

        Assert.False(SettingsRestore.Offer(_t.Service, null, (_, b, c) =>
        {
            bodies.Add(b);
            if (bodies.Count > 1) return c.Count - 1;
            File.Delete(copy);                                                               // gone before it is restored
            return 0;
        }, (_, e) => e, DateTime.Now));

        Assert.Equal(2, bodies.Count);
        Assert.All(bodies, body => Assert.Contains(BrokenSettings.Where(line), body));
    }

    /// <summary>A file another program holds fails with an IOException, which has no line: the prompt names none.</summary>
    [Fact]
    public void Offer_AFileHeldByAnotherProgram_HasNoLineToName()
    {
        _t.Service.Settings.ShowSessionTimer = true;
        _t.Service.Save();
        var keys = new List<string>();
        using var held = new FileStream(_t.Service.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None);
        _t.Service.Load(recordFailure: false);
        Assert.IsAssignableFrom<IOException>(_t.Service.LastLoadError);

        SettingsRestore.Offer(_t.Service, null, (_, _, _) => null, (key, english) => { keys.Add(key); return english; }, DateTime.Now);

        Assert.Contains("L.Start.Restore.Title", keys);                                   // the prompt was asked
        Assert.DoesNotContain("L.Start.Restore.Where", keys);
    }

    private static StartupDialog OffScreen(StartupDialog dialog)
    {
        dialog.Left = -10000;
        dialog.Top = -10000;
        dialog.ShowActivated = false;
        dialog.ShowInTaskbar = false;
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        return dialog;
    }

    [Fact]
    public void TheStartupDialog_ReturnsTheButtonPressed() => Sta.Run(() =>
    {
        foreach (var (label, expected) in new[] { ("Restore", (int?)0), ("Start with defaults", 1) })
        {
            var dialog = OffScreen(new StartupDialog("Your settings couldn't be read", "Body", new[] { "Restore", "Start with defaults" }));
            dialog.Show();
            var buttons = SurfaceHarness.Descendants(dialog).OfType<Button>().ToList();
            Assert.Equal(new[] { "Restore", "Start with defaults" }, buttons.Select(b => ((TextBlock)b.Content).Text));
            Assert.Same(dialog.FindResource("Fx.PrimaryButton"), buttons[0].Style);   // the suggested one stands out
            buttons.Single(b => ((TextBlock)b.Content).Text == label).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(expected, dialog.Choice);
            Assert.False(dialog.IsVisible);
        }
    });

    [Fact]
    public void TheStartupDialog_ClosedWithoutAnAnswer_IsNull() => Sta.Run(() =>
    {
        var dialog = OffScreen(new StartupDialog("T", "B", new[] { "A" }));
        dialog.Show();
        dialog.Close();                                                                   // the X
        Assert.Null(dialog.Choice);
    });

    /// <summary>The +40 % pseudo-locale and 25 backups: nothing is cut off, and the list scrolls rather than growing
    /// past the screen.</summary>
    [Fact]
    public void TheStartupDialog_FitsLongTextAndManyBackups() => Sta.Run(() =>
    {
        var s = SurfaceHarness.Catalog("pseudo");
        using var harness = new SurfaceHarness(s);
        var labels = Enumerable.Range(0, 25).Select(i => string.Format(s["L.Start.Restore.Item"], $"09/10/2026 14:{i:00}", s["L.Start.Restore.Startup"]))
            .Append(s["L.Start.Restore.Defaults"]).ToList();
        var dialog = harness.Show(new StartupDialog(s["L.Start.Restore.Title"],
            string.Format(s["L.Start.Restore.Body"], @"C:\Users\Someone\AppData\Roaming\EVE MultiPreview\EVE MultiPreview.json"), labels));

        Assert.Empty(SurfaceHarness.CutOff(dialog));
        Assert.True(dialog.ActualHeight < 800, $"height {dialog.ActualHeight}");
    });

    /// <summary>IDEAS P43, case (c): a second Backups folder is listed the same way (the settings folder's, while the settings
    /// stay beside the exe because the file there can't be read). Files that don't load are not offered.</summary>
    [Fact]
    public void Choices_ListASecondBackupsFolderToo_NewestFirst()
    {
        var good = SettingsService.Canonical(new AppSettings());
        var mine = Put("EVE MultiPreview_auto_2026-10-08_09-00-00.json", good, new DateTime(2026, 10, 8, 9, 0, 0));
        var more = _t.Dir.File("More");
        Directory.CreateDirectory(more);
        var theirs = Path.Combine(more, "EVE MultiPreview_pre-update_2026-10-09_09-00-00.json");
        File.WriteAllText(theirs, good);
        File.SetLastWriteTime(theirs, new DateTime(2026, 10, 9, 9, 0, 0));
        var broken = Path.Combine(more, "EVE MultiPreview_auto_2026-10-10_09-00-00.json");
        File.WriteAllText(broken, "{ \"global_Settings\": ");
        File.SetLastWriteTime(broken, new DateTime(2026, 10, 10, 9, 0, 0));

        var choices = SettingsRestore.Choices(Backups, null, more);

        Assert.Equal(new[] { theirs, mine }, choices.Select(c => c.Path));
        Assert.Equal(new[] { RestoreKind.BeforeUpdate, RestoreKind.StartupCopy }, choices.Select(c => c.Kind));
        Assert.Equal(new[] { mine }, SettingsRestore.Choices(Backups, null).Select(c => c.Path));                      // without it: only this folder's
        Assert.Equal(new[] { mine }, SettingsRestore.Choices(Backups, null, _t.Dir.File("missing")).Select(c => c.Path));
    }

    [Fact]
    public void Offer_WithASecondBackupsFolder_ListsItsCopiesAndRestoresOne()
    {
        var good = SettingsService.Canonical(new AppSettings { ShowSessionTimer = true });
        var more = _t.Dir.File("More");
        Directory.CreateDirectory(more);
        var theirs = Path.Combine(more, "EVE MultiPreview_auto_2026-10-09_09-00-00.json");
        File.WriteAllText(theirs, good);
        Break();
        _t.Service.Load();
        IReadOnlyList<string>? buttons = null;

        var ok = SettingsRestore.Offer(_t.Service, null, (_, _, c) => { buttons = c; return 0; }, (_, e) => e,
            new DateTime(2026, 10, 9, 14, 2, 0), more);

        Assert.True(ok);
        Assert.Equal(2, buttons!.Count);                                             // the copy, and "Start with defaults"
        Assert.True(_t.Service.Settings.ShowSessionTimer);
        Assert.Equal(File.ReadAllBytes(theirs), File.ReadAllBytes(_t.Service.SettingsPath));
    }
}
