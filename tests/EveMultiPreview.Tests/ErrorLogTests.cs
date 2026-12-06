using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #55: errors are counted and written once per kind; a marker tells an unexpected end from a clean
/// exit; logs live in the settings folder (IDEAS #57). Every file goes to a temp folder.</summary>
public class ErrorLogTests : IDisposable
{
    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    [Fact]
    public void EveryErrorIsCounted_ButOnlyTheFirstOfAKindIsWritten()
    {
        var log = new ErrorLog(() => _t.File(Path.Combine("Logs", "error_log.txt")));
        int changed = 0;
        log.Changed += () => changed++;
        var now = new DateTime(2026, 10, 9, 14, 2, 0);

        for (int i = 0; i < 500; i++) log.Record(new System.Runtime.InteropServices.COMException("DWM went away"), "UI (window race)", now);
        log.Record(new InvalidOperationException("Something else"), "App", now);

        Assert.Equal(501, log.Count);
        Assert.Equal(501, changed);
        var text = File.ReadAllText(log.FilePath);
        Assert.Single(Regex.Matches(text, "DWM went away"));                    // a repeating error can't grow the file
        Assert.Contains("App: InvalidOperationException: Something else", text);
        Assert.Single(Regex.Matches(text, "===== EVE MultiPreview v"));         // one header per session
    }

    [Fact]
    public void Notes_AreWrittenButNotCounted()
    {
        var log = new ErrorLog(() => _t.File("error_log.txt"));
        log.Note("[Hotkey:Watchdog] mouse hook put back", DateTime.Now);
        Assert.Equal(0, log.Count);
        Assert.Contains("mouse hook put back", File.ReadAllText(log.FilePath));
    }

    [Fact]
    public void AnUnwritableLogOrABadHandler_NeverThrows()
    {
        File.WriteAllText(_t.File("blocker"), "");                               // a file where the Logs folder should be
        var log = new ErrorLog(() => _t.File(Path.Combine("blocker", "error_log.txt")));
        log.Changed += () => throw new InvalidOperationException("a bad handler");

        log.Record(new Exception("x"), "App", DateTime.Now);
        log.Note("y", DateTime.Now);

        Assert.Equal(1, log.Count);
    }

    private sealed class BrokenException : Exception
    {
        public override string Message => throw new InvalidOperationException("the message can't be read");
        public override string? StackTrace => throw new InvalidOperationException("nor the stack");
    }

    /// <summary>Record runs inside the app's last-chance handlers: nothing it is handed may make it throw, and what it
    /// is handed is still counted and written.</summary>
    [Fact]
    public void Record_NeverThrows_WhateverItIsHanded()
    {
        var log = new ErrorLog(() => _t.File("error_log.txt"));
        int changed = 0;
        log.Changed += () => changed++;
        var now = new DateTime(2026, 10, 9, 14, 2, 0);

        log.Record(null!, "App", now);
        log.Record(new BrokenException(), "App", now);
        log.Record(new Exception("fine"), null!, now);

        Assert.Equal(3, log.Count);
        Assert.Equal(3, changed);
        var text = File.ReadAllText(log.FilePath);
        Assert.Contains("App: (no exception)", text);
        Assert.Contains("App: BrokenException", text);
        Assert.Contains("Exception: fine", text);
    }

    /// <summary>The error that ends the process is the one a bug report needs: it is written past the once-per-kind
    /// rule and past the 100 entries a session may write.</summary>
    [Fact]
    public void ACrash_IsAlwaysWritten()
    {
        var log = new ErrorLog(() => _t.File("error_log.txt"));
        var now = new DateTime(2026, 10, 9, 14, 2, 0);
        log.Record(new InvalidOperationException("the same thing"), "App", now);          // seen once already
        for (int i = 0; i < 150; i++) log.Record(new Exception("distinct " + i), "App", now);   // past the cap
        Assert.Contains("further errors are counted but not written", File.ReadAllText(log.FilePath));

        log.RecordCrash(new InvalidOperationException("the same thing"), now);
        log.RecordCrash(new InvalidOperationException("the same thing"), now);

        Assert.Equal(153, log.Count);
        var text = File.ReadAllText(log.FilePath);
        Assert.Equal(2, Regex.Matches(text, "Crash: InvalidOperationException: the same thing").Count);
        Assert.Single(Regex.Matches(text, "further errors are counted but not written"));  // the crash doesn't repeat that line
    }

    /// <summary>A settings file broken under a key that is a character's name. The parser's message carries that name
    /// in its path; the error log, which players attach to bug reports, gets the type and the position only.</summary>
    [Fact]
    public void AJsonError_IsLoggedWithoutTheCharacterNamesInItsPath()
    {
        const string name = "Zed Q'Varr";
        var file = _t.File(AppPaths.SettingsFileName);
        File.WriteAllText(file, "{\n  \"global_Settings\": {},\n  \"_Profiles\": {\n    \"Default\": {\n      \"Thumbnail Positions\": {\n"
            + "        \"" + name + "\": { \"x\": oops }\n      }\n    }\n  }\n}");
        var shared = ErrorLog.Shared.Count;
        var svc = new SettingsService(file);
        svc.Load();                                                               // records to the shared log, as the app does
        var error = Assert.IsAssignableFrom<System.Text.Json.JsonException>(svc.LastLoadError);
        Assert.Contains("Zed", error.Message);                                    // the leak this test is about is real

        var log = new ErrorLog(() => _t.File("error_log.txt"));
        log.Record(error, "Settings", new DateTime(2026, 10, 9, 14, 2, 0));
        log.Record(new IOException("Settings hand-back failed: " + ErrorLog.Describe(error)), "App", new DateTime(2026, 10, 9, 14, 2, 0));

        var text = File.ReadAllText(log.FilePath);
        // The line only, counted from 1 like an editor (the parser counts from 0): `oops` is on line 6 of the file above.
        // No byte position and no column: nothing of the file's content but the number of a line.
        Assert.Contains("Settings: JsonException: line 6\n", text.Replace("\r\n", "\n"));
        Assert.Contains("Settings hand-back failed: JsonException: line 6", text);
        Assert.DoesNotContain("BytePosition", text);
        Assert.DoesNotContain("LineNumber", text);
        Assert.DoesNotContain("Zed", text);
        Assert.DoesNotContain("Varr", text);
        Assert.DoesNotContain("Path:", text);
        Assert.Equal(shared + 1, ErrorLog.Shared.Count);
        Assert.DoesNotContain("Zed", File.Exists(ErrorLog.Shared.FilePath) ? File.ReadAllText(ErrorLog.Shared.FilePath) : "");

        // The same through the settings move's note and the hand-back's reason, which both end up in the log.
        var exe = _t.File("exe");
        Directory.CreateDirectory(exe);
        File.Copy(file, Path.Combine(exe, AppPaths.SettingsFileName));
        var home = SettingsHome.Resolve(exe, _t.File("appdata"));
        Assert.Contains("can't be read (JsonException: line 6)", Assert.Single(home.Notes));
        Assert.DoesNotContain("Zed", string.Concat(home.Notes));
        var handBack = SettingsHome.HandBack(file, exe + "-other", DateTime.Now);
        Assert.Equal(HandBackState.Failed, handBack.State);
        Assert.Contains("JsonException: line 6", handBack.Reason);
        Assert.DoesNotContain("BytePosition", handBack.Reason);
        Assert.DoesNotContain("Zed", handBack.Reason);
    }

    /// <summary>Other exceptions keep their message, except a JSON path the serializer appended to it.</summary>
    [Fact]
    public void Describe_KeepsOtherMessages_ButNeverAJsonPath()
    {
        Assert.Equal("IOException: The disk is full", ErrorLog.Describe(new IOException("The disk is full")));
        Assert.Equal("NotSupportedException: The type is not supported.",
            ErrorLog.Describe(new NotSupportedException("The type is not supported. Path: $._Profiles.Default['Zed Q'Varr'] | LineNumber: 3 | BytePositionInLine: 7.")));
        Assert.Equal("(no exception)", ErrorLog.Describe(null));
        Assert.Equal("JsonException: line ?", ErrorLog.Describe(new System.Text.Json.JsonException("no position. Path: $.x")));
        Assert.Equal("JsonException: line 8", ErrorLog.Describe(new System.Text.Json.JsonException("at 7. Path: $.x", "$.x", 7, 41)));   // from 0 to from 1; the byte position is dropped
    }

    /// <summary>A Logs folder that is a link (here a junction) gets no log file: MultiPreview never writes through one.
    /// Errors are still counted. Checked when the settings folder is set.</summary>
    [Fact]
    public void ALinkedLogsFolder_GetsNoLogFiles()
    {
        var elsewhere = _t.File("elsewhere");
        var config = _t.File("config");
        Directory.CreateDirectory(elsewhere);
        Directory.CreateDirectory(config);
        SettingsHomeTests.Junction(Path.Combine(config, "Logs"), elsewhere);
        var before = AppPaths.ConfigDir;
        var settings = DiagnosticsService.GlobalSettings;
        try
        {
            Assert.True(AppPaths.LogsWritable);                                   // the test run's own folder is an ordinary one
            AppPaths.Use(config);
            Assert.False(AppPaths.LogsWritable);
            int counted = ErrorLog.Shared.Count;

            ErrorLog.Shared.Record(new Exception("into a linked Logs folder"), "App", DateTime.Now);
            ErrorLog.Shared.Note("a note into a linked Logs folder", DateTime.Now);
            DiagnosticsService.Initialize();
            DiagnosticsService.GlobalSettings = new AppSettings { EnableDebugLogging_Alerts = true };
            DiagnosticsService.LogAlerts("a debug line into a linked Logs folder");

            Assert.Equal(counted + 1, ErrorLog.Shared.Count);                     // counted, so the tray still says so
            Assert.Empty(Directory.GetFileSystemEntries(elsewhere));              // and nothing went through the link
        }
        finally
        {
            DiagnosticsService.GlobalSettings = settings;
            AppPaths.Use(before);
        }
        Assert.True(AppPaths.LogsWritable);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string newFile, string existingFile, IntPtr security);

    /// <summary>A hard link is a second name for another file, needs no privilege to make, and looks like a plain file.
    /// A write into it would change that other file; the marker replaces the name instead.</summary>
    [Fact]
    public void TheRunMarker_ReplacesAHardLink_InsteadOfWritingIntoItsFile()
    {
        var dir = _t.File("hard");
        var away = _t.File("away");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(away);
        var other = Path.Combine(away, "other.txt");
        File.WriteAllText(other, "someone else's file");
        Assert.True(CreateHardLinkW(Path.Combine(dir, RunMarker.FileName), other, IntPtr.Zero), "couldn't make a hard link");

        var marker = new RunMarker(dir);
        marker.Begin(new DateTime(2026, 10, 9, 14, 2, 0, DateTimeKind.Local));
        Assert.Equal("someone else's file", File.ReadAllText(other));
        Assert.NotEqual("someone else's file", File.ReadAllText(Path.Combine(dir, RunMarker.FileName)));   // the marker is its own file now
        marker.End();
        Assert.Equal("someone else's file", File.ReadAllText(other));
    }

    /// <summary>The run marker is written under a temporary name and moved onto its own, and never through a link.</summary>
    [Fact]
    public void TheRunMarker_IsNeverWrittenThroughALink()
    {
        var started = new DateTime(2026, 10, 9, 14, 2, 0, DateTimeKind.Local);
        var plain = _t.File("plain");
        new RunMarker(plain).Begin(started);
        Assert.Equal(new[] { RunMarker.FileName }, Directory.GetFileSystemEntries(plain).Select(Path.GetFileName));   // no temporary file left
        Assert.Equal(started, new RunMarker(plain).Begin(started.AddHours(1)));  // and it reads back

        var elsewhere = _t.File("elsewhere");
        var linked = _t.File("linked");
        Directory.CreateDirectory(elsewhere);
        Directory.CreateDirectory(linked);
        SettingsHomeTests.Junction(Path.Combine(linked, RunMarker.FileName), elsewhere);   // a link where the marker goes
        var marker = new RunMarker(linked);

        Assert.Null(marker.Begin(started));                                       // a link is not a marker from a last session
        marker.End();

        Assert.Empty(Directory.GetFileSystemEntries(elsewhere));
        Assert.True(SettingsHome.IsLink(Path.Combine(linked, RunMarker.FileName)));   // left alone: not written, not deleted
        Assert.Single(Directory.GetFileSystemEntries(linked));
    }

    /// <summary>A file link is the one a plain write would follow. Windows only lets a process make one with Developer
    /// Mode or as an administrator: where none can be made, this test is reported as skipped, with the reason (it was
    /// the silent end of the test above, which passed there without having shown this half).</summary>
    [FileLinkFact]
    public void TheRunMarker_IsNeverWrittenThroughAFileLink()
    {
        var started = new DateTime(2026, 10, 9, 14, 2, 0, DateTimeKind.Local);
        var elsewhere = _t.File("elsewhere");
        var symlinked = _t.File("symlinked");
        Directory.CreateDirectory(elsewhere);
        Directory.CreateDirectory(symlinked);
        File.CreateSymbolicLink(Path.Combine(symlinked, RunMarker.FileName), Path.Combine(elsewhere, "target.txt"));
        var throughLink = new RunMarker(symlinked);
        Assert.Null(throughLink.Begin(started));
        throughLink.End();
        Assert.Empty(Directory.GetFileSystemEntries(elsewhere));                  // nothing was written through it
        Assert.True(SettingsHome.IsLink(Path.Combine(symlinked, RunMarker.FileName)));
    }

    [Fact]
    public void ACleanExit_LeavesNoMarker_AndAnUnexpectedEndIsReportedOnce()
    {
        var started = new DateTime(2026, 10, 9, 14, 2, 0, DateTimeKind.Local);
        var first = new RunMarker(_t.Path);
        Assert.Null(first.Begin(started));
        first.End();                                                             // a clean exit
        Assert.False(File.Exists(_t.File(RunMarker.FileName)));

        new RunMarker(_t.Path).Begin(started.AddHours(1));                       // …then killed: End never runs

        var third = new RunMarker(_t.Path);
        Assert.Equal(started.AddHours(1), third.Begin(started.AddHours(2)));     // reported…
        third.End();
        Assert.Null(new RunMarker(_t.Path).Begin(started.AddHours(3)));          // …once
    }

    [Fact]
    public void ASecondInstance_NeverClearsTheRunningOnesMarker()
    {
        new RunMarker(_t.Path).Begin(DateTime.Now);
        new RunMarker(_t.Path).End();                                            // the second instance only says "already running"
        Assert.True(File.Exists(_t.File(RunMarker.FileName)));
    }

    [Fact]
    public void LogsAndTheSettingsFile_FollowTheSettingsFolder()
    {
        var before = AppPaths.ConfigDir;
        try
        {
            AppPaths.Use(_t.Path);
            DiagnosticsService.Initialize();
            Assert.True(Directory.Exists(_t.File("Logs")));
            Assert.Equal(_t.File(Path.Combine("Logs", "error_log.txt")), ErrorLog.Shared.FilePath);
            Assert.Equal(_t.File(AppPaths.SettingsFileName), new SettingsService().SettingsPath);
            Assert.Equal(_t.File("Backups"), AppPaths.BackupsDir);
        }
        finally { AppPaths.Use(before); }
    }

    [Fact]
    public void ManyDistinctErrors_CannotFloodTheFile()
    {
        var log = new ErrorLog(() => _t.File("error_log.txt"));
        var now = new DateTime(2026, 10, 9, 14, 2, 0);

        for (int i = 0; i < 5000; i++) log.Record(new Exception("distinct " + i + new string('x', 5000)), "App", now);

        Assert.Equal(5000, log.Count);
        Assert.True(new FileInfo(log.FilePath).Length < 400_000, "the file must stay bounded");
        Assert.Contains("further errors are counted but not written", File.ReadAllText(log.FilePath));
    }

    [Fact]
    public void TheSharedLog_InTests_NeverWritesBesideTheTestHost()
    {
        Assert.NotEqual(AppPaths.ExeDir, Path.GetDirectoryName(Path.GetDirectoryName(ErrorLog.Shared.FilePath)));
        Assert.StartsWith(Path.GetTempPath(), ErrorLog.Shared.FilePath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>T5-2. The Debug output is no place for a parser's message: a JsonException's names the JSON path of the
    /// value that failed, and in a settings file a path is made of character names. The four lines that took a
    /// settings error there print ErrorLog.Describe (the type and the line) instead.</summary>
    [Theory]
    [InlineData("App.xaml.cs", "Logged error")]
    [InlineData("App.xaml.cs", "Quietly handled")]
    [InlineData("Services/SettingsService.cs", "Failed to migrate EVE-O config")]
    [InlineData("Services/SettingsService.cs", "Save error")]
    public void TheDebugLine_ForAnErrorThatMayCarryASettingsPath_PrintsDescribe_NotTheMessage(string file, string key)
    {
        var lines = File.ReadAllText(RepoPaths.File(file.Split('/'))).Replace("\r\n", "\n").Split('\n')
            .Where(l => l.Contains("Debug.WriteLine(") && l.Contains(key)).ToList();
        Assert.Single(lines);
        Assert.Contains("ErrorLog.Describe(", lines[0]);
        Assert.DoesNotContain(".Message", lines[0]);
    }
}
