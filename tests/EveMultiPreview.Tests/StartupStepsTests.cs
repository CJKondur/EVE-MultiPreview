using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P93 (each step of the deferred start-up is guarded on its own) and P94 (no character name in the
/// temp perf log).</summary>
public class StartupStepsTests
{
    // ── P93 ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Review Focus 1: a step that throws costs only itself. Step N throws, step N+1 runs, and what is told is
    /// the TYPE, never the message (which here names a character).</summary>
    [Fact]
    public void AStepThatThrows_CostsOnlyItself_TheNextOneRuns_AndOnlyItsTypeIsTold()
    {
        var ran = new List<string>();
        var told = new List<Exception>();
        void Step(string name, Action run) => StartupSteps.Run(name, run, told.Add);

        Step("One", () => ran.Add("one"));
        Step("Two", () => throw new ArgumentOutOfRangeException("slot", "Fixture Alpha has no window"));
        Step("Three", () => ran.Add("three"));

        Assert.Equal(new[] { "one", "three" }, ran);
        var report = Assert.Single(told);
        Assert.Contains("Two", report.Message);
        Assert.Contains(nameof(ArgumentOutOfRangeException), report.Message);
        Assert.DoesNotContain("Fixture", report.Message);
        Assert.DoesNotContain("Fixture", ErrorLog.Describe(report));
        Assert.DoesNotContain("Fixture", report.StackTrace ?? "");
    }

    [Fact]
    public void ARunningStepIsNotTold_AndAReporterThatThrowsCostsNothing()
    {
        var told = 0;
        StartupSteps.Run("Fine", () => { }, _ => told++);
        Assert.Equal(0, told);

        var after = false;
        StartupSteps.Run("Throws", () => throw new InvalidOperationException("x"), _ => throw new InvalidOperationException("the reporter"));
        StartupSteps.Run("After", () => after = true, _ => { });
        Assert.True(after);
    }

    /// <summary>The tick of App.OnStartup is made of these steps, in this order (it did not change), and each
    /// section of the old tick stands inside its own step. The sections are not indented further, so that the pins on
    /// the text of the older plans keep their shape.</summary>
    [Fact]
    public void TheDeferredTick_RunsItsSectionsAsSteps_InTheOldOrder()
    {
        var app = SourceText.Code("App.xaml.cs");
        int tick = app.IndexOf("deferTimer.Tick += (_, _) =>", StringComparison.Ordinal);
        var body = app[tick..app.IndexOf("deferTimer.Start();", tick, StringComparison.Ordinal)];
        Assert.Contains("StartupSteps.Run(name, run, LogError)", body);

        var expected = new (string Name, string Marker)[]
        {
            ("Hotkeys", "_hotkeyService = new HotkeyService();"),
            ("Alert hub", "_alertHub = new AlertHub("),
            ("Broadcast key HUD", "_broadcastHud = new BroadcastHudWindow("),
            ("Log monitor", "_logMonitor = new LogMonitorService();"),
            ("Alert ways", "alertTargets = new AlertTargets"),
            ("Alert history", "_alertHistory = new AlertHistory("),
            ("Alert handler", "_logMonitor.AlertTriggered += (charName, alertType, severity) =>"),
            ("Custom alert rules", "_customAlerts = new CustomAlertStore("),
            ("Alert timer", "_alertTimer = new DispatcherTimer"),
            ("Log monitor start", "_logMonitor.Start("),
            ("Tray icon", "SetupTrayIcon();"),
            ("Alert hub show", "_alertHub.Show();"),
            ("Hotkey events", "_hotkeyService.SuspendToggled += () =>"),
            ("Sound player and presence poll", "_soundPlayer = new MediaPlayer();"),
            ("Unclean exit notice", "ShowUncleanExitNotice(previousStart);"),
            ("Start-up command", "RunCommand(first);"),
            ("Update marker", "PendingUpdate.Settle("),
        };
        var names = Regex.Matches(body, @"\n\s*Step\(""([^""]+)"",").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(expected.Select(e => e.Name), names);

        int from = 0;
        for (int i = 0; i < expected.Length; i++)
        {
            int step = body.IndexOf($"Step(\"{expected[i].Name}\",", from, StringComparison.Ordinal);
            int next = i + 1 < expected.Length ? body.IndexOf($"Step(\"{expected[i + 1].Name}\",", step, StringComparison.Ordinal) : body.Length;
            int marker = body.IndexOf(expected[i].Marker, step, StringComparison.Ordinal);
            Assert.True(step >= from && marker > step && marker < next, $"'{expected[i].Marker}' stands in the step '{expected[i].Name}'");
            from = step;
        }
    }

    // ── P94 ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>IDEAS P94: the hotkey line of the perf log has counts only. The profile here has a hotkey for a
    /// character, a group and a profile name of its own: none of them reaches the line.</summary>
    [Fact]
    public void ThePerfLogsHotkeyLine_HasCountsOnly_NoCharacterGroupOrProfileName()
    {
        var settings = new AppSettings { LastUsedProfile = "Fixture Roam" };
        var profile = new Profile();
        profile.Hotkeys["Fixture Alpha"] = new HotkeyBinding { Key = "F5" };
        profile.Hotkeys["Fixture Bravo"] = new HotkeyBinding { Key = "F6" };
        profile.HotkeyGroups["Fixture Fleet"] = new HotkeyGroup();
        settings.Profiles["Fixture Roam"] = profile;

        var line = PerfLogFile.HotkeyLine(settings, profile);

        Assert.DoesNotContain("Fixture", line);
        Assert.DoesNotContain("F5", line);
        Assert.Contains("CharHotkeys=2", line);
        Assert.Contains("Groups=1", line);
    }

    [Fact]
    public void AnOldPerfLog_IsDeletedAtStart_AndAMissingOrLockedOneIsNoError()
    {
        using var dir = new TempDir();
        var old = dir.File("evemultipreview_perf.log");
        File.WriteAllText(old, "[Hotkey]   char='Fixture Alpha' key='F5'");
        PerfLogFile.Reset(old);
        Assert.False(File.Exists(old));

        PerfLogFile.Reset(old);                                       // nothing there: no error

        File.WriteAllText(old, "x");
        using (new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.None))
            PerfLogFile.Reset(old);                                   // held open by another program: no error either
        Assert.True(File.Exists(old));
    }

    /// <summary>The writer in App.xaml.cs: the file is deleted at start (not emptied), the hotkey line comes from
    /// PerfLogFile (that no PerfLog call puts a name into its text: ConfirmSafetyTests).</summary>
    [Fact]
    public void App_WritesNoNameToThePerfLog_AndDeletesTheOldFileAtStart()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.DoesNotContain("char='", app);
        Assert.DoesNotContain("WriteAllText(_perfLogPath", app);
        Assert.Contains("PerfLogFile.Reset(_perfLogPath);", app);
        Assert.Contains("PerfLog(PerfLogFile.HotkeyLine(", app);
        Assert.True(app.IndexOf("PerfLogFile.Reset(_perfLogPath);", StringComparison.Ordinal) < app.IndexOf("PerfLog(\"🚀 OnStartup entered\");", StringComparison.Ordinal),
            "the old file goes before the first line is written");
    }
}
