using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #9: the daily downtime at 11:00 UTC, counted down in the tray menu, and a balloon at 15 and 5 minutes
/// naming the characters that are logged in. Docking is never logged, so who is in space is not known and not said.
/// Every time is handed in.</summary>
public class DowntimeTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two";
    private static DateTime Utc(int h, int m, int s = 0, int day = 21) => new(2026, 10, day, h, m, s, DateTimeKind.Utc);

    [Fact]
    public void TheNextDowntime_IsElevenUtc_TodayOrTomorrow()
    {
        Assert.Equal(Utc(11, 0), Downtime.NextUtc(Utc(10, 59, 59)));
        Assert.Equal(Utc(11, 0, 0, 22), Downtime.NextUtc(Utc(11, 0)));
        Assert.Equal(Utc(11, 0), Downtime.NextUtc(Utc(0, 0)));
        Assert.Equal(Utc(11, 0), Downtime.NextUtc(Utc(10, 0).ToLocalTime()));   // a local time is the same moment
        Assert.Equal(Utc(11, 0, 0, 25), Downtime.NextUtc(Utc(10, 30, 0, 25)));  // the day the EU's clocks go back: EVE time does not
        Assert.Equal(1, Downtime.MinutesLeft(Utc(10, 59, 1)));
        Assert.Equal(120, Downtime.MinutesLeft(Utc(9, 0)));
        Assert.Equal(1440, Downtime.MinutesLeft(Utc(11, 0)));
    }

    [Fact]
    public void TheLastDowntime_IsTheOneThatBeganAtOrBeforeNow()
    {
        Assert.Equal(Utc(11, 0), Downtime.LastUtc(Utc(11, 0)));                     // 11:00:00 itself is the new one
        Assert.Equal(Utc(11, 0, 0, 20), Downtime.LastUtc(Utc(10, 59, 59)));
        Assert.Equal(Utc(11, 0), Downtime.LastUtc(Utc(23, 59, 59)));
        Assert.Equal(Utc(11, 0), Downtime.LastUtc(Utc(11, 30).ToLocalTime()));      // a local time is the same moment
        Assert.Equal(Utc(11, 0), Downtime.LastUtc(DateTime.SpecifyKind(Utc(11, 30), DateTimeKind.Unspecified)));   // unknown kind: UTC
    }

    [Fact]
    public void TheWarnings_ComeAt15And5Minutes_EachOnce()
    {
        var w = new DowntimeWarnings();
        Assert.Null(w.Due(Utc(10, 44, 59)));
        Assert.Equal(15, w.Due(Utc(10, 45)));
        Assert.Null(w.Due(Utc(10, 45, 30)));
        Assert.Null(w.Due(Utc(10, 54, 59)));
        Assert.Equal(5, w.Due(Utc(10, 55)));
        Assert.Null(w.Due(Utc(10, 59, 59)));
        Assert.Null(w.Due(Utc(11, 0)));
        Assert.Equal(15, w.Due(Utc(10, 45, 0, 22)));                     // the next day's downtime
    }

    [Fact]
    public void StartedInsideAWarning_TellsTheNearestOnce_WithTheMinutesLeft()
    {
        var late = new DowntimeWarnings();
        Assert.Equal(2, late.Due(Utc(10, 58)));
        Assert.Null(late.Due(Utc(10, 58, 30)));
        var early = new DowntimeWarnings();
        Assert.Equal(10, early.Due(Utc(10, 50)));
        Assert.Equal(5, early.Due(Utc(10, 55)));
    }

    [Fact]
    public void TheClockSetBack_DoesNotTellAWarningAgain()
    {
        var w = new DowntimeWarnings();
        Assert.Equal(15, w.Due(Utc(10, 45)));
        Assert.Equal(5, w.Due(Utc(10, 55)));
        Assert.Null(w.Due(Utc(10, 46)));
        Assert.Null(w.Due(Utc(10, 50)));
    }

    [Fact]
    public void TellingFive_MarksFifteen_SoFifteenIsNeverToldAfterIt()
    {
        var w = new DowntimeWarnings();
        Assert.Equal(2, w.Due(Utc(10, 58)));
        Assert.Null(w.Due(Utc(10, 50)));                                  // the same downtime: the 15-minute warning is not told after the 5
        Assert.Equal(15, w.Due(Utc(10, 45, 0, 22)));                      // the next downtime starts afresh
    }

    [Fact]
    public void TheTexts_AreTheCatalogs_AndTheWarningFitsABalloon() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var en = TestStrings.English();
        Assert.Equal(string.Format(en["L.Tray.DowntimeHours"], 2, 13), Downtime.CountdownText(Utc(8, 47)));
        Assert.Equal(string.Format(en["L.Tray.DowntimeMinutes"], 20), Downtime.CountdownText(Utc(10, 40)));

        var two = Downtime.WarningText(5, new[] { A, B });
        Assert.Contains(A, two);
        Assert.Contains(B, two);
        var many = Enumerable.Range(0, 40).Select(i => "Fixture Character Number " + i).ToList();
        var cut = Downtime.WarningText(5, many);
        Assert.True(cut.Length <= Downtime.BalloonMax, cut.Length.ToString());
        Assert.Contains("+", cut);
        Assert.Contains(many[0], cut);
    });

    [Fact]
    public void TheTray_ShowsTheCountdownLine_OnlyWhileOn() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var s = new AppSettings();
        using var tray = new TrayMenu(new TrayMenuActions { Settings = () => s, UtcNow = () => Utc(8, 47) });
        tray.Refresh();
        Assert.False(tray.DowntimeLine.Available);
        s.DowntimeWarnings = true;
        tray.Refresh();
        Assert.True(tray.DowntimeLine.Available);
        Assert.False(tray.DowntimeLine.Enabled);                          // a line to read, not a command
        Assert.Equal(Downtime.CountdownText(Utc(8, 47)), tray.DowntimeLine.Text);
        Assert.DoesNotContain(tray.CommandNames(), name => name.Contains("downtime", StringComparison.OrdinalIgnoreCase));
    });

    [Fact]
    public void TheKey_IsOff_HasACard_AndAnOlderFileLoadsItOff()
    {
        var card = SettingsRegistry.Settings.Single(d => d.Id == "app.general.downtime");
        Assert.Equal((SettingKind.Toggle, "AppSettings.DowntimeWarnings"), (card.Kind, card.Binds.Single()));
        var topic = HelpTopics.ForSetting(card.Id);
        Assert.Equal(("app.general", "downtime"), (topic!.PageId, topic.Id));
        NewKeys.OlderFileLoads("DowntimeWarnings", s => s.DowntimeWarnings, false, s => s.DowntimeWarnings = true, true);
    }

    /// <summary>App asks on the half-second timer: nothing while the switch is off, nothing without a logged-in
    /// character (so a warning is not used up unseen), then a balloon. Read from the source.</summary>
    [Fact]
    public void App_WarnsFromTheHalfSecondTimer_ByABalloon()
    {
        var app = SourceText.Code("App.xaml.cs");
        int timer = app.IndexOf("hotkeyToggleTimer.Tick += (_, _) =>", StringComparison.Ordinal);
        Assert.Contains("FollowDowntime();", app[timer..app.IndexOf("hotkeyToggleTimer.Start();", timer, StringComparison.Ordinal)]);
        int follow = app.IndexOf("private void FollowDowntime()", StringComparison.Ordinal);
        var body = app[follow..app.IndexOf("\n    }", follow, StringComparison.Ordinal)];
        int off = body.IndexOf("if (_settings?.Settings.DowntimeWarnings != true) return;", StringComparison.Ordinal);
        int none = body.IndexOf("if (names.Count == 0) return;", StringComparison.Ordinal);
        int due = body.IndexOf("_downtimeWarnings.Due(DateTime.UtcNow)", StringComparison.Ordinal);
        Assert.True(off > 0 && none > off && due > none, "off, then no character, then the warning");
        Assert.Contains("ShowBalloon(10000, Downtime.WarningText(", body);
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.S.app.general.downtime", "L.S.app.general.downtime.Desc", "L.Tray.DowntimeHours", "L.Tray.DowntimeMinutes",
        "L.Tray.DowntimeWarning", "L.Help.app.general.downtime.Title", "L.Help.app.general.downtime.Body");
}
