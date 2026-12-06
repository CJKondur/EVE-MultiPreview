using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>P66 (3) and P98 (6): the hour the clocks change. Log file times are read and compared in UTC, which
/// daylight saving time does not move, and the timers that only measure "how long ago" do not read the wall clock. In
/// the repeated hour (EU 2026-10-25, US 2026-11-01) a local reading of a log made the OLD session's log look newer
/// than the new one, so the new log was not taken on until its local time had passed the old one's: up to an hour
/// of lost rule alerts. Every time here is built in UTC and the tests assert on ordering, never on a local-time
/// conversion, so none of them depends on the machine's time zone; the instants below are the moments the clocks go
/// back in the EU and in the four US zones, so the old code fails in whichever of them the machine is.</summary>
public class ClockChangeTests : IDisposable
{
    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    private static DateTime Utc(int year, int month, int day, int hour, int minute) => new(year, month, day, hour, minute, 0, DateTimeKind.Utc);

    /// <summary>The moments the clocks go back (UTC): the EU, then Eastern, Central, Mountain and Pacific time.</summary>
    public static IEnumerable<object[]> TheHourTheClocksGoBack() => new[]
    {
        new object[] { Utc(2026, 10, 25, 1, 0) },
        new object[] { Utc(2026, 11, 1, 6, 0) },
        new object[] { Utc(2026, 11, 1, 7, 0) },
        new object[] { Utc(2026, 11, 1, 8, 0) },
        new object[] { Utc(2026, 11, 1, 9, 0) },
    };

    private string Put(string name, DateTime writtenUtc, DateTime? createdUtc = null)
    {
        var path = _t.File(name);
        File.WriteAllText(path, "log");
        File.SetCreationTimeUtc(path, createdUtc ?? writtenUtc);
        File.SetLastWriteTimeUtc(path, writtenUtc);
        return path;
    }

    private static IEnumerable<ITuple> LogTimes(string folder, string pattern, DateTime now)
    {
        var method = typeof(LogMonitorService).GetMethod("LogTimes", BindingFlags.NonPublic | BindingFlags.Static)!;
        return ((IEnumerable)method.Invoke(null, new object[] { folder, pattern, now })!).Cast<ITuple>();
    }

    // ── the times a scan reads ──

    /// <summary>What a scan gets for each file is UTC, whether the folder's listing or the file itself is asked
    /// (a log with a sign of life in the last 7 days is asked itself).</summary>
    [Fact]
    public void LogTimes_AreUtc()
    {
        var now = Utc(2026, 11, 1, 6, 20);
        var asked = Put("recent.txt", Utc(2026, 11, 1, 5, 30), Utc(2026, 11, 1, 5, 0));
        var listed = Put("old.txt", Utc(2026, 1, 5, 12, 0), Utc(2026, 1, 5, 11, 0));

        var times = LogTimes(_t.Path, "*.txt", now).ToDictionary(x => (string)x[0]!, x => ((DateTime)x[1]!, (DateTime)x[2]!));

        Assert.Equal((Utc(2026, 11, 1, 5, 30), Utc(2026, 11, 1, 5, 0)), times[asked]);
        Assert.Equal((Utc(2026, 1, 5, 12, 0), Utc(2026, 1, 5, 11, 0)), times[listed]);
        Assert.All(times.Values, t => Assert.Equal((DateTimeKind.Utc, DateTimeKind.Utc), (t.Item1.Kind, t.Item2.Kind)));
    }

    /// <summary>The newest log of a character is the one written last in UTC, whatever its local reading says; the
    /// other way round too, so the test can't pass by the local order alone.</summary>
    [Theory]
    [MemberData(nameof(TheHourTheClocksGoBack))]
    public void TheNewerLogInUtc_WinsAmongOneOwnersChannelLogs(DateTime change)
    {
        var first = change.AddMinutes(-30);                                 // the first pass of the repeated hour
        var second = change.AddMinutes(10);                                 // the second pass: later, but a smaller local reading
        var a = Put("Fleet_20261025_000000_9900000001.txt", first, createdUtc: first.AddHours(-2));
        var b = Put("Fleet_20261025_011000_9900000001.txt", second, createdUtc: second.AddMinutes(-5));
        Assert.Equal(new[] { b }, LogMonitorService.NewestChannelLogs(_t.Path, "Fleet", change.AddHours(1)));

        File.SetLastWriteTimeUtc(a, second);                                // the other way round: A written last
        File.SetLastWriteTimeUtc(b, first);
        Assert.Equal(new[] { a }, LogMonitorService.NewestChannelLogs(_t.Path, "Fleet", change.AddHours(1)));
    }

    /// <summary>The 30-minute window is counted in UTC: a log written 25 minutes ago is in and one written 35 minutes
    /// ago is out, whether the caller's "now" is UTC or local, and whatever the zone is.</summary>
    [Fact]
    public void AGameLogWrittenWithinThirtyMinutesUtc_IsTaken()
    {
        var nowUtc = Utc(2026, 11, 1, 6, 20);
        var inside = Put("20261101_055500_1.txt", nowUtc.AddMinutes(-25));
        Put("20261101_054500_2.txt", nowUtc.AddMinutes(-35));
        var edge = Put("20261101_055000_3.txt", nowUtc.AddMinutes(-30));

        Assert.Equal(new[] { inside, edge }, LogMonitorService.RecentGameLogs(_t.Path, nowUtc));
        Assert.Equal(new[] { inside, edge }, LogMonitorService.RecentGameLogs(_t.Path, nowUtc.ToLocalTime()));
    }

    /// <summary>The same window for Local logs past the twelve newest (P51's floor stays).</summary>
    [Fact]
    public void ALocalLogWrittenWithinThirtyMinutesUtc_BeyondTheTwelfth_IsTaken()
    {
        var nowUtc = Utc(2026, 11, 1, 6, 20);
        var twelve = Enumerable.Range(1, 12).Select(i => Put($"Local_20261101_0600{i:00}_{i}.txt", nowUtc.AddMinutes(-i))).ToList();
        var thirteenth = Put("Local_20261101_055100_13.txt", nowUtc.AddMinutes(-29));
        Put("Local_20261101_054900_14.txt", nowUtc.AddMinutes(-31));

        var expected = twelve.Append(thirteenth).ToList();
        Assert.Equal(expected, LogMonitorService.NewestLocalLogs(_t.Path, nowUtc));
        Assert.Equal(expected, LogMonitorService.NewestLocalLogs(_t.Path, nowUtc.ToLocalTime()));
    }

    /// <summary>MayStillBeOpen compares the same way: UTC times against a "now" of either kind.</summary>
    [Fact]
    public void MayStillBeOpen_ComparesInUtc_WhateverTheKindOfNow()
    {
        var nowUtc = Utc(2026, 11, 1, 6, 20);
        var longAgo = nowUtc.AddDays(-400);
        foreach (var now in new[] { nowUtc, nowUtc.ToLocalTime() })
        {
            Assert.False(LogMonitorService.MayStillBeOpen(longAgo, longAgo.AddHours(3), now));
            Assert.True(LogMonitorService.MayStillBeOpen(nowUtc.AddDays(-7), longAgo, now));                       // the edge is in
            Assert.False(LogMonitorService.MayStillBeOpen(nowUtc.AddDays(-7).AddSeconds(-1), nowUtc.AddDays(-7).AddSeconds(-1), now));
            Assert.True(LogMonitorService.MayStillBeOpen(nowUtc.AddHours(1), longAgo, now));                      // "in the future": still asked
        }
    }

    // ── source pins ──

    private static readonly string MonitorCode = SourceText.Code("Services", "LogMonitorService.cs");

    private static string Body(string code, string from)
    {
        int start = code.IndexOf(from, StringComparison.Ordinal);
        Assert.True(start > 0, $"no {from}");
        return code[start..code.IndexOf("\n    }\n", start, StringComparison.Ordinal)];
    }

    [Fact]
    public void LogTimes_HasNoLocalTimeReads()
    {
        var body = Body(MonitorCode, "private static IEnumerable<(string Path, DateTime Written, DateTime Created)> LogTimes(");
        Assert.Contains(".LastWriteTimeUtc", body);
        Assert.Contains(".CreationTimeUtc", body);
        Assert.Contains("File.GetLastWriteTimeUtc(", body);
        Assert.DoesNotMatch(new Regex(@"(?:LastWriteTime|CreationTime)(?!Utc)"), body);
        Assert.DoesNotContain("File.GetLastWriteTime(", body);
        Assert.DoesNotContain("DateTime.Now", body);
    }

    /// <summary>The functions that compare file times with "now" turn "now" into UTC first.</summary>
    [Fact]
    public void TheCutoffs_AreCountedFromNowInUtc()
    {
        foreach (var name in new[] { "RecentGameLogs(string folder, DateTime now)", "NewestLocalLogs(string folder, DateTime now)" })
        {
            var body = Body(MonitorCode, "public static IReadOnlyList<string> " + name);
            Assert.Contains("now.ToUniversalTime() - GameLogWindow", body);
            Assert.DoesNotContain("now - GameLogWindow", body);
        }
        int at = MonitorCode.IndexOf("public static bool MayStillBeOpen(", StringComparison.Ordinal);
        Assert.True(at > 0, "no MayStillBeOpen");
        var open = MonitorCode[at..MonitorCode.IndexOf("\n\n", at, StringComparison.Ordinal)];       // a block-bodied member: to the blank line after it
        Assert.Contains("ToUniversalTime()", open);
    }

    [Fact]
    public void TheBackfill_ComparesUtcFileTimes()
    {
        Assert.Contains("var fileTime = fi.LastWriteTimeUtc;", MonitorCode);
        Assert.DoesNotContain("fi.LastWriteTime;", MonitorCode);
        Assert.Contains("fileTime > existingTime", MonitorCode);
        Assert.Contains("        _systemTimestamps[character] = DateTime.UtcNow;\n", MonitorCode);
        Assert.DoesNotMatch(new Regex(@"_systemTimestamps\[[^\]]+\] = DateTime\.Now"), MonitorCode);
    }

    [Fact]
    public void TheReaderQuietTime_IsMonotonic()
    {
        Assert.Matches(new Regex(@"private long _lastEventTime = long\.MinValue / 2;"), MonitorCode);
        Assert.Contains("if (Environment.TickCount64 - _lastEventTime < 10_000)", MonitorCode);
        Assert.DoesNotContain("DateTime.Now - _lastEventTime", MonitorCode);
        Assert.DoesNotContain("_lastEventTime = DateTime", MonitorCode);
        int writes = Regex.Matches(MonitorCode, @"_lastEventTime = ").Count;
        int ticks = Regex.Matches(MonitorCode, @"_lastEventTime = Environment\.TickCount64;").Count;
        Assert.True(ticks >= 8, "the reader notes the moment of an event in fewer places than it did");
        Assert.Equal(writes - 1, ticks);                                    // every write but the field's own start value
    }

    [Fact]
    public void TheSessionTimer_CountsFromUtc()
    {
        var window = SourceText.Code("Views", "ThumbnailWindow.cs");
        Assert.Contains("private DateTime _sessionStart = DateTime.UtcNow;", window);
        Assert.Contains("\n        _sessionStart = DateTime.UtcNow;\n", window);
        Assert.Contains("public TimeSpan SessionDuration => DateTime.UtcNow - _sessionStart;", window);
        Assert.DoesNotContain("DateTime.Now - _sessionStart", window);
        Assert.DoesNotMatch(new Regex(@"_sessionStart = DateTime\.Now"), window);
    }
}
