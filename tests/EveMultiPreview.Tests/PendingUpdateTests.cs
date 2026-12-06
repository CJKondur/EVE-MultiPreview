using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P60 (4)(5): the marker an install leaves behind, and what the next start makes of it. Nothing here
/// runs the updater, ends the app, or touches Program Files, the registry or the real settings folder: every file is
/// in a temp folder and every clock is handed in.</summary>
public class PendingUpdateTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    // 2026-10-21 12:00 UTC is "now" everywhere in this file; no test reads the machine's clock or zone.
    private static readonly DateTime Now = new(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>A marker as ApplyUpdate writes it (key order and all), with the pieces a test wants to damage.</summary>
    private static string Marker(string from = "2.4.0", string target = "2.5.0", bool checkWas = true, DateTime? written = null) =>
        JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["from"] = from, ["target"] = target, ["checkWas"] = checkWas,
            ["writtenUtc"] = (written ?? Now.AddMinutes(-2)).ToString("o", System.Globalization.CultureInfo.InvariantCulture),
        });

    private static PendingUpdate.Result Judge(string? text, string running = "2.4.0", DateTime? now = null) =>
        PendingUpdate.Judge(text, running, now ?? Now);

    // ── Judge: every branch ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AnUpgradeThatLeftTheOldVersionRunning_JustNow_IsFailed()
    {
        var r = Judge(Marker());
        Assert.Equal(PendingUpdate.Verdict.Failed, r.Verdict);
        Assert.Equal("2.5.0", r.Target);
        Assert.Equal("2.4.0", r.From);
        Assert.False(r.WasDowngrade);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADowngradeThatLeftTheNewerVersionRunning_IsFailed_AndCarriesWhatTheCheckWas(bool checkWas)
    {
        var r = Judge(Marker(from: "2.4.0", target: "2.3.1", checkWas: checkWas));
        Assert.Equal(PendingUpdate.Verdict.Failed, r.Verdict);
        Assert.True(r.WasDowngrade);
        Assert.Equal(checkWas, r.CheckWas);
    }

    [Fact]
    public void TheTargetRunning_IsInstalled_NothingToSay_FreshOrStale()
    {
        var fresh = Judge(Marker(), running: "2.5.0");
        Assert.Equal(PendingUpdate.Verdict.Installed, fresh.Verdict);
        Assert.Equal(PendingUpdate.Verdict.Installed, Judge(Marker(written: Now.AddDays(-3)), running: "2.5.0").Verdict);
        // a downgrade that worked: the older version is the one running now
        Assert.Equal(PendingUpdate.Verdict.Installed, Judge(Marker(from: "2.4.0", target: "2.3.1"), running: "2.3.1").Verdict);
    }

    [Fact]
    public void ADifferentVersionRunning_ThanEitherInTheMarker_IsNothing()
    {
        Assert.Equal(PendingUpdate.Verdict.Nothing, Judge(Marker(), running: "2.4.7").Verdict);
        Assert.Equal(PendingUpdate.Verdict.Nothing, Judge(Marker(), running: "9.9.9").Verdict);
    }

    [Fact]
    public void TheMarkerIsFresh_UnderTenMinutes_AndNotAMomentLonger()
    {
        Assert.Equal(PendingUpdate.Verdict.Failed, Judge(Marker(written: Now - PendingUpdate.Fresh + TimeSpan.FromSeconds(1))).Verdict);
        Assert.Equal(PendingUpdate.Verdict.Nothing, Judge(Marker(written: Now - PendingUpdate.Fresh)).Verdict);
        Assert.Equal(PendingUpdate.Verdict.Nothing, Judge(Marker(written: Now.AddDays(-30))).Verdict);   // an old version left it behind
        Assert.Equal(TimeSpan.FromMinutes(10), PendingUpdate.Fresh);
    }

    [Fact]
    public void AClockSetBack_ByUnderAMinute_StillCounts_ByMore_DoesNot()
    {
        // The time the marker names is ahead of the clock now: the clock moved back since ApplyUpdate wrote it.
        Assert.Equal(PendingUpdate.Verdict.Failed, Judge(Marker(written: Now + PendingUpdate.ClockSlack)).Verdict);
        Assert.Equal(PendingUpdate.Verdict.Nothing, Judge(Marker(written: Now + PendingUpdate.ClockSlack + TimeSpan.FromSeconds(1))).Verdict);
        Assert.Equal(PendingUpdate.Verdict.Nothing, Judge(Marker(written: Now.AddHours(5))).Verdict);   // a whole zone back is not a failure
        Assert.Equal(TimeSpan.FromMinutes(1), PendingUpdate.ClockSlack);
    }

    [Fact]
    public void ATimeWithAnOffset_IsTheSameInstant()
    {
        // 16:58 at +05:00 is 11:58 UTC, two minutes before "now".
        var text = "{\"from\":\"2.4.0\",\"target\":\"2.5.0\",\"checkWas\":true,\"writtenUtc\":\"2026-10-21T16:58:00+05:00\"}";
        Assert.Equal(PendingUpdate.Verdict.Failed, Judge(text).Verdict);
        var stale = "{\"from\":\"2.4.0\",\"target\":\"2.5.0\",\"checkWas\":true,\"writtenUtc\":\"2026-10-21T12:58:00+05:00\"}";   // 07:58 UTC
        Assert.Equal(PendingUpdate.Verdict.Nothing, Judge(stale).Verdict);
    }

    [Fact]
    public void VersionsAreComparedByTheirNumbers_NotTheirSpelling()
    {
        Assert.Equal(PendingUpdate.Verdict.Failed, Judge(Marker(from: "2.4", target: "2.5"), running: "2.4.0").Verdict);
        Assert.Equal(PendingUpdate.Verdict.Installed, Judge(Marker(from: "2.4.0", target: "2.5"), running: "2.5.0").Verdict);
        Assert.Equal(PendingUpdate.Verdict.Failed, Judge(Marker(), running: " 2.4.0 ").Verdict);
    }

    public static IEnumerable<object?[]> Damaged() => new[]
    {
        new object?[] { null },
        new object?[] { "" },
        new object?[] { "   \n " },
        new object?[] { "not json at all" },
        new object?[] { "{\"from\":\"2.4.0\"," },                 // cut short
        new object?[] { "[]" },
        new object?[] { "\"2.4.0\"" },
        new object?[] { "null" },
        new object?[] { "{}" },
        new object?[] { Marker().Replace("\"from\"", "\"was\"") },
        new object?[] { Marker().Replace("\"target\"", "\"to\"") },
        new object?[] { Marker().Replace("\"checkWas\"", "\"check\"") },
        new object?[] { Marker().Replace("\"writtenUtc\"", "\"when\"") },
        new object?[] { Marker().Replace("\"from\":\"2.4.0\"", "\"from\":240") },               // a number where text goes
        new object?[] { Marker().Replace("\"checkWas\":true", "\"checkWas\":\"yes\"") },       // text where a flag goes
        new object?[] { Marker(from: "") },
        new object?[] { Marker(from: "two point four") },
        new object?[] { Marker(target: "2.5.0; calc.exe") },
        new object?[] { Marker(target: "?") },
        new object?[] { Marker().Replace("\"writtenUtc\":\"", "\"writtenUtc\":\"yesterday ") },
    };

    [Theory]
    [MemberData(nameof(Damaged))]
    public void ADamagedMarker_IsNothing_AndNeverThrows(string? text) =>
        Assert.Equal(default, Judge(text));

    [Fact]
    public void AFailedResult_HoldsOnlyVersionNumbers_WhateverTheFileSaid()
    {
        // The note shows these two values: whatever else a file said never reaches it.
        var r = Judge("{\"from\":\"2.4.0\",\"target\":\"2.5.0\",\"checkWas\":true,\"writtenUtc\":\"" + Now.AddMinutes(-1).ToString("o") + "\",\"path\":\"C:\\\\Users\\\\someone\\\\x\"}");
        Assert.Equal(PendingUpdate.Verdict.Failed, r.Verdict);
        Assert.Matches(@"^\d+\.\d+\.\d+$", r.From);
        Assert.Matches(@"^\d+\.\d+\.\d+$", r.Target);
    }

    // ── Write and Take: the file in a folder ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void WhatIsWritten_IsTakenBack_AsFailed_AndTheFileIsGone()
    {
        Assert.True(PendingUpdate.Write(_dir.Path, "2.4.0", "2.3.1", checkWas: true, Now));
        Assert.True(File.Exists(PendingUpdate.PathIn(_dir.Path)));

        var r = PendingUpdate.Take(_dir.Path, "2.4.0", Now.AddMinutes(1));

        Assert.Equal(PendingUpdate.Verdict.Failed, r.Verdict);
        Assert.True(r.WasDowngrade);
        Assert.True(r.CheckWas);
        Assert.False(File.Exists(PendingUpdate.PathIn(_dir.Path)));
        Assert.Empty(Directory.GetFiles(_dir.Path));   // no temp file left either
    }

    [Theory]
    [InlineData("2.5.0", 1)]    // installed
    [InlineData("2.4.0", 30)]   // stale
    [InlineData("2.4.7", 1)]    // some other version
    public void TheFile_IsDeletedEvery_TimeItIsRead(string running, int minutesLater)
    {
        PendingUpdate.Write(_dir.Path, "2.4.0", "2.5.0", checkWas: false, Now);

        var r = PendingUpdate.Take(_dir.Path, running, Now.AddMinutes(minutesLater));

        Assert.NotEqual(PendingUpdate.Verdict.Failed, r.Verdict);
        Assert.False(File.Exists(PendingUpdate.PathIn(_dir.Path)));
    }

    [Fact]
    public void ADamagedOrHugeFile_IsNothing_AndIsDeleted()
    {
        var path = PendingUpdate.PathIn(_dir.Path);
        File.WriteAllText(path, "{ not json");
        Assert.Equal(default, PendingUpdate.Take(_dir.Path, "2.4.0", Now));
        Assert.False(File.Exists(path));

        // A big file is not read at all (a marker is a few dozen bytes), though its first bytes are a good marker.
        File.WriteAllText(path, Marker() + new string(' ', 100_000));
        Assert.Equal(default, PendingUpdate.Take(_dir.Path, "2.4.0", Now));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void NoFile_IsNothing_NothingIsCreated_AndAMissingFolderIsNoError()
    {
        Assert.Equal(default, PendingUpdate.Take(_dir.Path, "2.4.0", Now));
        Assert.Empty(Directory.GetFileSystemEntries(_dir.Path));
        Assert.Equal(default, PendingUpdate.Take(Path.Combine(_dir.Path, "gone"), "2.4.0", Now));
        PendingUpdate.Clear(Path.Combine(_dir.Path, "gone"));
    }

    [Fact]
    public void AFolderAtTheName_IsNotAMarker_AndStaysUntouched()
    {
        Directory.CreateDirectory(PendingUpdate.PathIn(_dir.Path));
        Assert.Equal(default, PendingUpdate.Take(_dir.Path, "2.4.0", Now));
        Assert.True(Directory.Exists(PendingUpdate.PathIn(_dir.Path)));
        Assert.False(PendingUpdate.Write(_dir.Path, "2.4.0", "2.5.0", true, Now));   // nothing is written over it, and no throw
        Assert.True(Directory.Exists(PendingUpdate.PathIn(_dir.Path)));
        Assert.Empty(Directory.GetFiles(_dir.Path));
    }

    [Fact]
    public void AnOlderMarker_IsReplaced_NotMerged()
    {
        PendingUpdate.Write(_dir.Path, "2.0.0", "2.1.0", checkWas: false, Now.AddHours(-1));
        PendingUpdate.Write(_dir.Path, "2.4.0", "2.3.1", checkWas: true, Now);
        var r = PendingUpdate.Take(_dir.Path, "2.4.0", Now);
        Assert.Equal(PendingUpdate.Verdict.Failed, r.Verdict);
        Assert.Equal("2.3.1", r.Target);
        Assert.True(r.CheckWas);
    }

    [Fact]
    public void AVersionThatIsNotANumber_IsNeverWritten()
    {
        Assert.False(PendingUpdate.Write(_dir.Path, "2.4.0", "?", true, Now));        // UpdateService.LatestVersion is null before a check
        Assert.False(PendingUpdate.Write(_dir.Path, "", "2.5.0", true, Now));
        Assert.False(PendingUpdate.Write(_dir.Path, "2.4.0", "2.5.0 && calc", true, Now));
        Assert.False(File.Exists(PendingUpdate.PathIn(_dir.Path)));
    }

    [Fact]
    public void Write_ToAFolderThatCannotTakeIt_ReturnsFalse_AndDoesNotThrow()
    {
        var notAFolder = _dir.File("a-file");
        File.WriteAllText(notAFolder, "x");
        Assert.False(PendingUpdate.Write(notAFolder, "2.4.0", "2.5.0", true, Now));
    }

    /// <summary>Review Focus 5: the file holds version strings, a flag and a UTC time, and nothing that names a place
    /// or a person.</summary>
    [Fact]
    public void TheFile_HoldsVersionsAFlagAndAUtcTime_AndNothingElse()
    {
        PendingUpdate.Write(_dir.Path, "2.4.0", "2.5.0", checkWas: true, Now);
        var text = File.ReadAllText(PendingUpdate.PathIn(_dir.Path));

        using var doc = JsonDocument.Parse(text);
        Assert.Equal(new[] { "checkWas", "from", "target", "writtenUtc" },
            doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal("2.4.0", doc.RootElement.GetProperty("from").GetString());
        Assert.Equal("2.5.0", doc.RootElement.GetProperty("target").GetString());
        Assert.True(doc.RootElement.GetProperty("checkWas").GetBoolean());
        var when = doc.RootElement.GetProperty("writtenUtc").GetString()!;
        Assert.EndsWith("Z", when);
        Assert.Equal(Now, DateTime.Parse(when, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind));

        Assert.DoesNotContain(_dir.Path, text);
        Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.MachineName, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\\", text);
        Assert.DoesNotContain(":\\", text);
    }

    // ── Settle: the downgrade gives the update check back ────────────────────────────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFailedDowngrade_GivesTheCheckBack_AsItWas_AndSavesOnce(bool checkWas)
    {
        PendingUpdate.Write(_dir.Path, "2.4.0", "2.3.1", checkWas, Now);
        var settings = new AppSettings { CheckForUpdatesOnStartup = !checkWas };   // what the downgrade left behind
        int saves = 0;

        var r = PendingUpdate.Settle(_dir.Path, "2.4.0", Now.AddMinutes(1), settings, settingsLoaded: true, () => saves++);

        Assert.Equal(PendingUpdate.Verdict.Failed, r.Verdict);
        Assert.Equal(checkWas, settings.CheckForUpdatesOnStartup);
        Assert.Equal(1, saves);
        Assert.False(File.Exists(PendingUpdate.PathIn(_dir.Path)));
    }

    [Fact]
    public void TheRestoredCheck_IsOnDisk_ThroughARealSettingsFile()
    {
        using var ts = new TestSettings();
        ts.Service.Settings.CheckForUpdatesOnStartup = false;   // the downgrade turned it off, and saved
        ts.Service.Save();
        PendingUpdate.Write(_dir.Path, "2.4.0", "2.3.1", checkWas: true, Now);

        PendingUpdate.Settle(_dir.Path, "2.4.0", Now, ts.Service.Settings, ts.Service.LoadedSuccessfully, ts.Service.Save);

        var again = new SettingsService(ts.Dir.File("EVE MultiPreview.json"));
        again.Load();
        Assert.True(again.Settings.CheckForUpdatesOnStartup);
    }

    [Fact]
    public void AFailedUpgrade_LeavesTheCheckAlone_AndSavesNothing()
    {
        PendingUpdate.Write(_dir.Path, "2.4.0", "2.5.0", checkWas: true, Now);
        var settings = new AppSettings { CheckForUpdatesOnStartup = false };   // the player turned it off himself
        int saves = 0;

        var r = PendingUpdate.Settle(_dir.Path, "2.4.0", Now, settings, settingsLoaded: true, () => saves++);

        Assert.Equal(PendingUpdate.Verdict.Failed, r.Verdict);
        Assert.False(settings.CheckForUpdatesOnStartup);
        Assert.Equal(0, saves);
    }

    [Fact]
    public void AFailedDowngrade_WithSettingsThatFailedToLoad_ChangesNothing_AndSavesNothing()
    {
        PendingUpdate.Write(_dir.Path, "2.4.0", "2.3.1", checkWas: true, Now);
        var settings = new AppSettings { CheckForUpdatesOnStartup = false };
        int saves = 0;

        var r = PendingUpdate.Settle(_dir.Path, "2.4.0", Now, settings, settingsLoaded: false, () => saves++);

        Assert.Equal(PendingUpdate.Verdict.Failed, r.Verdict);          // it is still told…
        Assert.False(settings.CheckForUpdatesOnStartup);                // …but a session on defaults writes nothing
        Assert.Equal(0, saves);
        Assert.False(File.Exists(PendingUpdate.PathIn(_dir.Path)));
    }

    [Theory]
    [InlineData("2.3.1", 1)]   // the downgrade worked
    [InlineData("2.4.0", 20)]  // too old to be this install's
    public void ADowngrade_ThatWorkedOrIsStale_TouchesNoSetting(string running, int minutesLater)
    {
        PendingUpdate.Write(_dir.Path, "2.4.0", "2.3.1", checkWas: true, Now);
        var settings = new AppSettings { CheckForUpdatesOnStartup = false };
        int saves = 0;

        PendingUpdate.Settle(_dir.Path, running, Now.AddMinutes(minutesLater), settings, settingsLoaded: true, () => saves++);

        Assert.False(settings.CheckForUpdatesOnStartup);
        Assert.Equal(0, saves);
        Assert.False(File.Exists(PendingUpdate.PathIn(_dir.Path)));
    }

    [Fact]
    public void ASaveThatThrows_StillGivesTheNote_FindsTheFileGone_AndIsRecordedByTypeOnly()
    {
        // The file is deleted before the save, so a throw cannot make it tell twice; and the throw must not take the
        // note away either (T6-2): Settle gives the result as if the save had worked, and records what went wrong.
        PendingUpdate.Write(_dir.Path, "2.4.0", "2.3.1", checkWas: true, Now);
        var settings = new AppSettings { CheckForUpdatesOnStartup = false };
        var errors = new ErrorLog(() => _dir.File("error_log.txt"));

        var r = PendingUpdate.Settle(_dir.Path, "2.4.0", Now, settings, true,
            () => throw new IOException("disk full at /home/Somebody/settings.json"), errors);

        Assert.Equal(PendingUpdate.Verdict.Failed, r.Verdict);          // the tray note is still due
        Assert.False(File.Exists(PendingUpdate.PathIn(_dir.Path)));     // gone before the save: a throw cannot make it tell twice
        Assert.Equal(1, errors.Count);
        var log = File.ReadAllText(errors.FilePath);
        Assert.Contains("IOException", log);                            // the type
        Assert.DoesNotContain("Somebody", log);                         // never the message: it can hold a path
        Assert.DoesNotContain("disk full", log);
    }

    // ── The note ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheNote_NamesTheTargetAndTheRunningVersion_AndNothingElse()
    {
        var failed = Judge(Marker(from: "2.4.0", target: "2.5.0"));
        var note = PendingUpdate.Note(failed, (_, english) => english);

        Assert.Contains("2.5.0", note);
        Assert.Contains("2.4.0", note);
        Assert.DoesNotContain("{", note);
        Assert.DoesNotContain("\\", note);
        Assert.DoesNotContain(Environment.UserName, note, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheNote_AsksTheCatalog_ByItsKey_AndFallsBackToTheCatalogsEnglish()
    {
        string? asked = null;
        PendingUpdate.Note(Judge(Marker()), (key, english) => { asked = key; return english; });
        Assert.Equal("L.Upd.NotInstalled", asked);
        Assert.Equal(PendingUpdate.NoteEnglish, TestStrings.English()["L.Upd.NotInstalled"]);
    }

    [Fact]
    public void TheNote_IsInNineLanguages_WithTheTwoPlaceholders()
    {
        NewKeys.InNineLanguages("L.Upd.NotInstalled");
        foreach (var lang in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var text = TestStrings.Load(lang)["L.Upd.NotInstalled"];
            Assert.Equal(new[] { "{0}", "{1}" }, Regex.Matches(text, @"\{\d\}").Select(m => m.Value).OrderBy(v => v, StringComparer.Ordinal));
            Assert.Contains("MultiPreview", text);
            Assert.DoesNotContain("\\", text);
        }
    }

    // ── Where the marker is written and read (source pins: ApplyUpdate and App.xaml.cs cannot run in a test) ─────

    [Fact]
    public void ApplyUpdate_WritesTheMarker_AfterTheChecks_AndBeforeTheUpdaterStarts()
    {
        var code = (File.ReadAllText(RepoPaths.File("Services", "UpdateService.cs")) + File.ReadAllText(RepoPaths.File("Services", "UpdateService.Windows.cs"))).Replace("\r\n", "\n");
        int start = code.IndexOf("public HandBackResult ApplyUpdate(", StringComparison.Ordinal);
        var body = code[start..code.IndexOf("public static IReadOnlyList<(string Name, string Value)> UpdaterEnvironment(", start, StringComparison.Ordinal)];   // the next member of UpdateService.Windows.cs

        int verified = body.IndexOf("RequireVerified(downloadedExePath, allowUnverified)", StringComparison.Ordinal);
        int handBackStops = body.IndexOf("if (handBack.State == HandBackState.Failed && !installAnyway) return handBack;", StringComparison.Ordinal);
        int marker = body.IndexOf("PendingUpdate.Write(AppPaths.ConfigDir, CurrentVersion, LatestVersion ?? \"?\", CheckWas, DateTime.UtcNow);", StringComparison.Ordinal);
        int starts = body.IndexOf("Process.Start(psi);", StringComparison.Ordinal);
        Assert.True(verified >= 0 && handBackStops > verified, "the file is checked first");
        Assert.True(marker > handBackStops, "a hand-back that stopped the install leaves no marker");
        Assert.True(starts > marker, "the marker is written before the updater starts");
        Assert.Single(Regex.Matches(code, Regex.Escape("PendingUpdate.Write(")));
        // A start that throws leaves no marker behind: nothing was started that could fail to install.
        Assert.Contains("catch\n        {\n            PendingUpdate.Clear(AppPaths.ConfigDir);\n            throw;\n        }", body);
    }

    [Fact]
    public void OnlyApplyUpdateWritesTheMarker_AndNoDialogOrPageDoes()
    {
        foreach (var file in new[] { new[] { "Views", "UpdateDialog.xaml.cs" }, new[] { "SettingsUi", "Pages", "VersionPickerEditor.cs" }, new[] { "Views", "SettingsWindow.Panels2.cs" } })
            Assert.DoesNotContain("PendingUpdate.Write", File.ReadAllText(RepoPaths.File(file)));
    }

    [Fact]
    public void TheUpdaterScript_KnowsNothingOfTheMarker()
    {
        Assert.DoesNotContain("update_pending", UpdateService.UpdaterScript);
        Assert.DoesNotContain("pending", UpdateService.UpdaterScript, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("checkWas", UpdateService.UpdaterScript, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BothDowngradePaths_HandTheServiceWhatTheCheckWas()
    {
        var picker = File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "VersionPickerEditor.cs"));
        Assert.Contains("service.CheckWas = checkWas;", picker);
        var old = File.ReadAllText(RepoPaths.File("Views", "SettingsWindow.Panels2.cs"));
        Assert.Contains("updateService.CheckWas = checkWas;", old);
        Assert.True(new UpdateService().CheckWas);   // not told: the check is on, the default
    }

    [Fact]
    public void TheStartUp_SettlesTheMarker_InAStepOfItsOwn_AndTellsTheFailureByTheTrayNote()
    {
        var app = SourceText.Code("App.xaml.cs");
        int step = app.IndexOf("Step(\"Update marker\",", StringComparison.Ordinal);
        Assert.True(step > 0, "the start-up has no step for the marker");
        var end = app.IndexOf("#pragma warning restore CS8602, CS8604", step, StringComparison.Ordinal);
        var body = app[step..end];
        Assert.Contains("PendingUpdate.Settle(AppPaths.ConfigDir, SettingsUi.AboutActions.VersionText, DateTime.UtcNow, _settings.Settings, _settings.LoadedSuccessfully, _settings.Save)", body);
        Assert.Contains("PendingUpdate.Verdict.Failed", body);
        Assert.Contains("ShowBalloon(", body);
        Assert.Contains("PendingUpdate.Note(", body);
        Assert.Contains("LocalizationService.Str", body);
        Assert.Single(Regex.Matches(app, Regex.Escape("PendingUpdate.Settle(")));
    }
}
