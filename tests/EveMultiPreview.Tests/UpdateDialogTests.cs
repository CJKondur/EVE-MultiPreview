using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Button = System.Windows.Controls.Button;

namespace EveMultiPreview.Tests;

/// <summary>Plan 4 Task 7: the update dialog in the F2 look. Its buttons and what they do are unchanged; the text is
/// translated; the release notes are formatted; the startup check's dialog no longer takes focus. Nothing here downloads.</summary>
public class UpdateDialogTests
{
    private const string Notes = "### 🐛 Bug Fixes\r\n\r\n- **The tray menu:** no longer hides behind thumbnails.\r\n* **Pop-ups:** never steal focus.\r\n\r\nThanks to everyone who reported it.";

    private static UpdateService Service(string version = "2.3.99", string? notes = Notes)
    {
        var service = new UpdateService();
        service.Select(new UpdateService.ReleaseInfo(version, "https://example.invalid/EVE.MultiPreview.exe", notes, "https://example.invalid/release", false));
        return service;
    }

    private static T Find<T>(Window w, string name) where T : class => (T)w.FindName(name);

    private readonly TestUpdateDialog _dialogs = new();      // every dialog here installs into a recorder, never for real

    /// <summary>Review Focus 4: an update found while the player is in EVE must not pull focus out of the game.</summary>
    [Fact]
    public void StartupCheckDialog_DoesNotTakeFocus() => Sta.Run(() =>
    {
        Assert.False(_dialogs.StartupCheck(Service()).ShowActivated);
        Assert.True(_dialogs.New(Service()).ShowActivated);   // About › Check now and Install: opened by a click, in front as before
    });

    [Fact]
    public void App_ShowsTheStartupDialogWithoutFocus()
    {
        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs"));
        Assert.Contains("UpdateDialog.ForStartupCheck" + "(updateService)", app);
        Assert.DoesNotContain("new " + "UpdateDialog(", app);
    }

    /// <summary>Every way source code can make an update dialog: its constructor, under whatever namespace it is
    /// written and also with a target-typed new, and the factory for the startup check.</summary>
    private static readonly System.Text.RegularExpressions.Regex MakesADialog = new(
        @"new\s+(?:global::)?(?:\w+\s*\.\s*)*UpdateDialog\s*\(|\b(?:\w+\s*\.\s*)*UpdateDialog\s+\w+\s*=\s*new\s*\(|\bForStartupCheck\s*\(");

    /// <summary>A dialog's install step is UpdateService.ApplyUpdate, which writes the updater script, starts it and
    /// ends the app. No test may hold a dialog with that step: every one comes from TestUpdateDialog, which gives it a
    /// recorder, the startup check's dialog too.</summary>
    [Fact]
    public void EveryDialogATestOpens_ComesFromHere()
    {
        var folder = RepoPaths.File("tests", "EveMultiPreview.Tests");
        var separator = Path.DirectorySeparatorChar;
        var files = Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{separator}bin{separator}") && !f.Contains($"{separator}obj{separator}")).ToList();
        Assert.Contains(files, f => Path.GetFileName(f) == "TestUpdateDialog.cs");
        var offenders = files.Where(f => Path.GetFileName(f) != "TestUpdateDialog.cs" && MakesADialog.IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName).ToList();
        Assert.True(offenders.Count == 0, "These tests make an update dialog themselves (use TestUpdateDialog.New or StartupCheck): " + string.Join(", ", offenders));

        // The helper is the one file that may, and each of its two ways gives the recorder.
        var helper = File.ReadAllText(Path.Combine(folder, "TestUpdateDialog.cs"));
        Assert.Contains("ApplyStep = Record,", helper);
        Assert.Contains("UpdateDialog.ForStartupCheck" + "(service, Record, Logged.Add)", helper);
        Assert.Equal(2, MakesADialog.Matches(helper).Count + System.Text.RegularExpressions.Regex.Matches(helper, @"=>\s*new\(service,").Count);
        Assert.DoesNotContain("ApplyUpdate(", helper);
        // The marker an install leaves (IDEAS P60) is written inside ApplyUpdate only: a dialog that holds a recorder can never write one.
        Assert.DoesNotContain("PendingUpdate", File.ReadAllText(RepoPaths.File("Views", "UpdateDialog.xaml.cs")));
        // And the dialog's default step is the real one, so the app installs.
        var dialog = File.ReadAllText(RepoPaths.File("Views", "UpdateDialog.xaml.cs"));
        Assert.Contains("(ApplyStep ?? _updateService.ApplyUpdate)(", dialog);
        Assert.Contains("new(updateService) { ShowActivated = false, ApplyStep = applyStep, ErrorSink = errorSink };", dialog);
    }

    /// <summary>The pattern of the test above catches each way of making a dialog, and nothing of the helper's own
    /// names. (The examples are put together from two pieces, so this file doesn't hold one itself.)</summary>
    [Theory]
    [InlineData("var d = new " + "UpdateDialog(service);", true)]
    [InlineData("var d = new " + "UpdateDialog (service) { Owner = this };", true)]
    [InlineData("var d = new Views." + "UpdateDialog(service);", true)]
    [InlineData("var d = new EveMultiPreview.Views." + "UpdateDialog(service);", true)]
    [InlineData("var d = new global::EveMultiPreview.Views." + "UpdateDialog(service);", true)]
    [InlineData("var d = new\n    Views ." + " UpdateDialog(service);", true)]
    [InlineData("UpdateDialog d = " + "new(service);", true)]
    [InlineData("Views.UpdateDialog d = " + "new(service);", true)]
    [InlineData("var d = UpdateDialog.ForStartupCheck" + "(service);", true)]
    [InlineData("var d = Views.UpdateDialog.ForStartupCheck" + " (service);", true)]
    [InlineData("private readonly TestUpdateDialog _dialogs = new();", false)]
    [InlineData("var dialogs = new TestUpdateDialog();", false)]
    [InlineData("var d = _dialogs.New(service);", false)]
    [InlineData("var d = _dialogs.StartupCheck(service);", false)]
    [InlineData("public class UpdateDialogTests", false)]
    [InlineData("typeof(UpdateDialog).GetField(\"_downloadedPath\")", false)]
    public void ThePatternForMakingADialog_CatchesEveryWay(string code, bool makesOne) =>
        Assert.Equal(makesOne, MakesADialog.IsMatch(code));

    [Fact]
    public void Dialog_KeepsItsThreeButtons_AndSaysWhichVersion() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var service = Service();
        var dialog = h.Show(_dialogs.New(service));
        Assert.Equal(new[] { "Release page", "Later", "Update now" },
            new[] { "BtnReleaseNotes", "BtnLater", "BtnUpdateNow" }.Select(n => (string)Find<Button>(dialog, n).Content));
        Assert.Equal($"Version 2.3.99 is ready. You have {service.CurrentVersion}.", Find<TextBlock>(dialog, "TxtVersionInfo").Text);
        Assert.Equal("Update available", Find<TextBlock>(dialog, "TxtHeader").Text);
    });

    [Fact]
    public void InstallingAnOlderVersion_SaysSo() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var dialog = h.Show(_dialogs.New(Service("1.0.0"), specificVersion: true));
        Assert.Equal("Install v1.0.0", Find<TextBlock>(dialog, "TxtHeader").Text);
        Assert.Contains("OLDER v1.0.0", Find<TextBlock>(dialog, "TxtVersionInfo").Text);
        Assert.Equal("Install", Find<Button>(dialog, "BtnUpdateNow").Content);
    });

    [Fact]
    public void ReleaseNotes_HeadingsAndLabelsBold_BulletsAsBullets()
    {
        var blocks = ReleaseNotesMarkup.Parse(Notes);
        Assert.Equal(4, blocks.Count);
        Assert.IsType<HelpParagraph>(blocks[0]);
        Assert.Equal(new[] { ("🐛 Bug Fixes", true) }, blocks[0].Runs.Select(r => (r.Text, r.Bold)));
        Assert.IsType<HelpBullet>(blocks[1]);
        Assert.Equal(new[] { ("The tray menu:", true), (" no longer hides behind thumbnails.", false) }, blocks[1].Runs.Select(r => (r.Text, r.Bold)));
        Assert.IsType<HelpBullet>(blocks[2]);                                   // "* " bullets too
        Assert.IsType<HelpParagraph>(blocks[3]);
        Assert.Empty(ReleaseNotesMarkup.Parse(null));
        Assert.Empty(ReleaseNotesMarkup.Parse("  \n "));
    }

    [Fact]
    public void NoNotes_SaysSo() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var dialog = h.Show(_dialogs.New(Service(notes: null)));
        var texts = SurfaceHarness.Texts(Find<StackPanel>(dialog, "NotesPanel")).Select(t => t.Text).ToList();
        Assert.Equal(new[] { "What's new", "No release notes available." }, texts);
    });

    /// <summary>Compare snapshots/phase2-update-en.png with the reference's update dialog.</summary>
    [Theory]
    [InlineData("en", false)]
    [InlineData("pseudo", false)]
    [InlineData("pseudo", true)]
    [InlineData("de", true)]
    [InlineData("ja", false)]
    public void Dialog_FitsInEveryLanguage(string lang, bool install) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog(lang), lang is "ja" or "zh" or "ko" ? lang : null);
        var dialog = h.Show(_dialogs.New(Service(install ? "1.0.0" : "2.3.99"), specificVersion: install));
        dialog.UpdateLayout();
        var problems = SurfaceHarness.CutOff(dialog).Concat(SurfaceHarness.RawKeys(dialog)).ToList();
        Assert.True(problems.Count == 0, $"{lang}: " + string.Join(" | ", problems));
        if (lang is "en" or "pseudo") Snapshot.Save((FrameworkElement)dialog.Content, $"phase2-update-{lang}{(install ? "-install" : "")}");
    });

    [Fact]
    public void UpdateStrings_HaveNoEmoji() =>
        Assert.True(SurfaceHarness.SymbolsIn("L.Upd.").Count == 0, string.Join(", ", SurfaceHarness.SymbolsIn("L.Upd.")));

    [Theory]
    [InlineData("https://github.com/x/y/releases/tag/v1", true)]
    [InlineData("https://GitHub.com/x/y", true)]
    [InlineData("http://github.com/x/y/releases/tag/v1", false)]
    [InlineData("https://evil.example/github.com", false)]
    [InlineData("https://github.com.evil.example/x", false)]
    [InlineData("file:///c:/x", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ReleasePage_OnlyOpensAnHttpsGitHubPage(string? url, bool expected) =>
        Assert.Equal(expected, UpdateDialog.IsSafeReleaseUrl(url));

    [Fact]
    public void ReleaseNotes_HashWithoutASpace_IsText_AndHeadingsLoseTheirBoldMarkers()
    {
        var blocks = ReleaseNotesMarkup.Parse("#108 fixed X\n\n## Fixed\n\n## The **bold** one");
        Assert.Equal(3, blocks.Count);
        Assert.Equal(new[] { ("#108 fixed X", false) }, blocks[0].Runs.Select(r => (r.Text, r.Bold)));
        Assert.Equal(new[] { ("Fixed", true) }, blocks[1].Runs.Select(r => (r.Text, r.Bold)));
        Assert.Equal("The bold one", string.Concat(blocks[2].Runs.Select(r => r.Text)));
        Assert.DoesNotContain("*", string.Concat(blocks[2].Runs.Select(r => r.Text)));
        Assert.All(blocks[2].Runs, r => Assert.True(r.Bold));
    }

    [Fact]
    public void ReleaseNotes_AreCapped()
    {
        var blocks = ReleaseNotesMarkup.Parse(string.Join("\n\n", Enumerable.Range(0, 10000).Select(i => "line " + i)));
        Assert.Equal(ReleaseNotesMarkup.MaxBlocks + 1, blocks.Count);
        Assert.Equal("\u2026", string.Concat(blocks[^1].Runs.Select(r => r.Text)));
        Assert.IsType<HelpParagraph>(blocks[^1]);
    }

    /// <summary>A failed hand-back warns in the status line, names the button, and arms the second click. No window is shown.</summary>
    [Fact]
    public void AFailedHandBack_WarnsAndArmsTheSecondClick() => Sta.Run(() =>
    {
        var dialog = _dialogs.New(Service("1.0.0"), specificVersion: true);
        Assert.False(dialog.InstallsAnyway);

        dialog.ShowHandBackFailed("Install");

        var status = Find<TextBlock>(dialog, "TxtStatus");
        Assert.True(dialog.InstallsAnyway);
        Assert.Equal(Visibility.Visible, status.Visibility);
        Assert.Equal("Your current settings couldn't be given to the older version. It will start with the settings last saved beside the exe. Click Install again to install anyway.", status.Text);
        Assert.True(Find<Button>(dialog, "BtnUpdateNow").IsEnabled);
    });

    /// <summary>A downgrade turns the startup check off before the hand-back result is known: closing without installing puts it back.</summary>
    [Fact]
    public void ACancelledDowngrade_RestoresTheUpdateCheck() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        bool check = true;
        var dialog = h.Show(_dialogs.New(Service("1.0.0"), specificVersion: true, () => check = false, () => check = true));

        dialog.BeginApply();
        Assert.False(check);
        dialog.ShowHandBackFailed("Install");
        dialog.Close();

        Assert.True(check);
    });

    /// <summary>An install shuts the app down from inside ApplyUpdate, which closes the dialog before the call returns:
    /// the dialog must already count as applied, or closing would put the startup update check back on. A hand-back
    /// that failed (nothing installed) and a throw take that back.</summary>
    [Fact]
    public void TheDialog_CountsAsAppliedBeforeTheInstallShutsTheAppDown()
    {
        var code = File.ReadAllText(RepoPaths.File("Views", "UpdateDialog.xaml.cs")).Replace("\r\n", "\n");
        int start = code.IndexOf("private async void OnUpdateNow(", StringComparison.Ordinal);
        var body = code[start..];
        int applied = body.IndexOf("_applied = true;", StringComparison.Ordinal);
        int call = body.IndexOf("(ApplyStep ?? _updateService.ApplyUpdate)(", StringComparison.Ordinal);
        Assert.True(applied > 0 && applied < call, "_applied must be set before ApplyUpdate is called");
        Assert.Equal(2, body.Split("_applied = false;").Length - 1);                 // the failed hand-back, and the catch
        Assert.Contains("catch (Exception ex)\n        {\n            _applied = false;", body);
    }

    [Fact]
    public void TheHandBackLogLine_SaysWhenOnlyThePresetsFailed()
    {
        const string reason = "layout_presets.json was not handed back (IOException: in use)";
        Assert.Equal("Settings hand-back to the older version failed: the disk is full",
            UpdateDialog.HandBackLogLine(new HandBackResult(HandBackState.Failed, "the disk is full")));
        foreach (var state in new[] { HandBackState.Done, HandBackState.NothingToDo })   // presets alone: never "failed"
        {
            var line = UpdateDialog.HandBackLogLine(new HandBackResult(state, reason));
            Assert.Contains("only the layout presets were not handed back", line);
            Assert.EndsWith(reason, line);
            Assert.DoesNotContain("failed", line);
        }
    }

    [Fact]
    public void ADialogClosedBeforeAnyApply_ChangesNothing() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        bool undone = false;
        h.Show(_dialogs.New(Service("1.0.0"), specificVersion: true, () => { }, () => undone = true)).Close();
        Assert.False(undone);
    });
}
