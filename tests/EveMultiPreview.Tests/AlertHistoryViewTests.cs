using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #1: what the history window shows, worked out without a window: ranges, filters, repeats folded
/// into one row, ages.</summary>
public class AlertHistoryViewTests
{
    private static readonly DateTime Noon = new(2026, 10, 10, 12, 0, 0, DateTimeKind.Utc);

    private static AlertHistoryEntry Alert(double minutesAgo, string character = "Fixture Alpha", string type = "attack",
        string severity = "critical", string system = "Jita", string? source = null, string? text = null) =>
        AlertHistory.Entry(Noon.AddMinutes(-minutesAgo), character, type, severity, system, AlertOutcome.Shown, source, text);

    private static string Name(AlertHistoryEntry e) => e.Source.Length > 0 ? e.Source : "name of " + e.EventKey;

    [Fact]
    public void Ranges_StartAtMidnight_SevenDaysBack_OrNever()
    {
        var now = new DateTime(2026, 10, 10, 15, 30, 0, DateTimeKind.Local);
        Assert.Equal(new DateTime(2026, 10, 10, 0, 0, 0, DateTimeKind.Local).ToUniversalTime(), AlertHistoryView.SinceUtc(HistoryRange.Today, now));
        Assert.Equal(now.AddDays(-7).ToUniversalTime(), AlertHistoryView.SinceUtc(HistoryRange.Week, now));
        Assert.Equal(DateTime.MinValue, AlertHistoryView.SinceUtc(HistoryRange.All, now));
    }

    [Fact]
    public void RepeatsOfTheSameAlertForTheSameCharacter_AreOneRowWithACount()
    {
        var entries = new[]
        {
            Alert(0), Alert(1), Alert(2),                                   // three in a row
            Alert(3, "Fixture Bravo Two"),                                  // another character between
            Alert(4),
            Alert(5, type: "decloak"),                                      // another alert for the same character
            Alert(6, "fixture alpha", "decloak"),                           // the same character, spelled in another case
        };
        var rows = AlertHistoryView.Collapse(entries);
        Assert.Equal(new[] { 3, 1, 1, 2 }, rows.Select(r => r.Count));
        Assert.Equal(new[] { 0, 3, 4, 5 }, rows.Select(r => (int)(Noon - r.Newest.TimeUtc).TotalMinutes));
        Assert.Equal(Noon.AddMinutes(-2), rows[0].OldestUtc);
        Assert.Equal(Noon.AddMinutes(-6), rows[3].OldestUtc);
        Assert.Equal(entries.Length, rows.Sum(r => r.Count));
        Assert.Empty(AlertHistoryView.Collapse(new List<AlertHistoryEntry>()));
    }

    private static AlertHistoryEntry Rule(double minutesAgo, string text, string system = "HED-GP", AlertOutcome outcome = AlertOutcome.Shown) =>
        AlertHistory.Entry(Noon.AddMinutes(-minutesAgo), "Fixture Alpha", "custom:ab12cd34", "warning", system, outcome, "Cyno watch", text);

    /// <summary>T3-2: a row shows one matched text, one system and one outcome, so a run ends where any of them
    /// changes. Three matches of one rule with three different lines used to be one row that showed only the last.</summary>
    [Fact]
    public void ARun_EndsWhereTheMatchedTextTheSystemOrTheOutcomeChanges()
    {
        var entries = new[]
        {
            Rule(0, "golden delta > cyno up"), Rule(1, "golden delta > cyno up"),     // the same line twice: one row
            Rule(2, "golden delta > cyno on the gate"),                                // another line of the same rule
            Rule(3, "golden delta > cyno up"),                                         // the first line again, later: a row of its own
            Rule(4, "x"), Rule(5, "x", system: "Jita"), Rule(6, "x", system: "Jita"),  // the character moved
            Rule(7, "x", system: "Jita", outcome: AlertOutcome.Muted),                 // the same alert, but muted then
            Rule(8, "x", system: "Jita", outcome: AlertOutcome.Muted),
            Rule(9, "X", system: "Jita", outcome: AlertOutcome.Muted),                 // text is compared as it stands
        };
        var rows = AlertHistoryView.Collapse(entries);
        Assert.Equal(new[] { 2, 1, 1, 1, 2, 2, 1 }, rows.Select(r => r.Count));
        Assert.Equal(new[] { "golden delta > cyno up", "golden delta > cyno on the gate", "golden delta > cyno up", "x", "x", "x", "X" },
            rows.Select(r => r.Newest.Text));
        Assert.Equal(new[] { "HED-GP", "HED-GP", "HED-GP", "HED-GP", "Jita", "Jita", "Jita" }, rows.Select(r => r.Newest.SolarSystem));
        Assert.Equal(AlertOutcome.Muted, rows[5].Newest.Outcome);
        Assert.Equal(entries.Length, rows.Sum(r => r.Count));
    }

    /// <summary>A2-2: a run is what a row can show, and of an alert's outcome a row shows a note only when nothing of
    /// the alert reached the player ("Muted", "No client window"). An alert that had its toast and one that had none
    /// (the hub is off, or the client was in front) look the same in the list: they are one run. Told apart by the
    /// outcome as it is kept, they were two rows that differed in nothing a player could see.</summary>
    [Fact]
    public void ARun_FoldsAlertsWhoseRowsShowTheSameNote_WhateverTheirOutcome()
    {
        var entries = new[]
        {
            Rule(0, "x", outcome: AlertOutcome.Shown), Rule(1, "x", outcome: AlertOutcome.NoToast), Rule(2, "x", outcome: AlertOutcome.Shown),   // no note
            Rule(3, "x", outcome: AlertOutcome.Muted), Rule(4, "x", outcome: AlertOutcome.Muted),              // "Muted"
            Rule(5, "x", outcome: AlertOutcome.NoWindow),                                                      // "No client window"
            Rule(6, "x", outcome: AlertOutcome.Muted),
            Rule(7, "x", outcome: AlertOutcome.NoToast), Rule(8, "x", outcome: AlertOutcome.NoToast), Rule(9, "x", outcome: AlertOutcome.Shown),
        };
        var rows = AlertHistoryView.Collapse(entries);
        Assert.Equal(new[] { 3, 2, 1, 1, 3 }, rows.Select(r => r.Count));
        Assert.Equal(new[] { AlertOutcome.Shown, AlertOutcome.Muted, AlertOutcome.NoWindow, AlertOutcome.Muted, AlertOutcome.NoToast }, rows.Select(r => r.Newest.Outcome));
        Assert.Equal(entries.Length, rows.Sum(r => r.Count));

        // The window finds its selected run again the same way.
        Assert.True(AlertHistoryView.Holds(rows[0], Rule(1, "x", outcome: AlertOutcome.NoToast)));
        Assert.True(AlertHistoryView.Holds(rows[0], Rule(1, "x", outcome: AlertOutcome.Shown)));
        Assert.False(AlertHistoryView.Holds(rows[0], Rule(1, "x", outcome: AlertOutcome.Muted)));
        Assert.False(AlertHistoryView.Holds(rows[0], Rule(1, "x", outcome: AlertOutcome.NoWindow)));
        Assert.True(AlertHistoryView.Holds(rows[1], Rule(3.5, "x", outcome: AlertOutcome.Muted)));
        Assert.False(AlertHistoryView.Holds(rows[1], Rule(3.5, "x", outcome: AlertOutcome.NoWindow)));
        Assert.False(AlertHistoryView.Holds(rows[1], Rule(3.5, "x", outcome: AlertOutcome.Shown)));
    }

    /// <summary>T3-2: two alerts more than ten minutes apart are not one run, however alike. The ten minutes are between
    /// neighbours, so an alert that keeps coming stays one row.</summary>
    [Fact]
    public void ARun_EndsWhereTheAlertStayedAwayLongerThanTenMinutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(10), AlertHistoryView.RunGap);
        var entries = new[]
        {
            Alert(0), Alert(10), Alert(20),                                   // ten minutes apart each: still one run
            Alert(30.02),                                                     // a second more than ten: the next run
            Alert(31),
            Alert(60 * 24),                                                   // the same alert, yesterday
        };
        var rows = AlertHistoryView.Collapse(entries);
        Assert.Equal(new[] { 3, 2, 1 }, rows.Select(r => r.Count));
        Assert.Equal((Noon, Noon.AddMinutes(-20)), (rows[0].Newest.TimeUtc, rows[0].OldestUtc));
        Assert.Equal(Noon.AddMinutes(-31), rows[1].OldestUtc);
    }

    /// <summary>T3-3: which row an alert belongs to, so the window can keep its selection when a re-read gives new
    /// objects and the selected run has grown.</summary>
    [Fact]
    public void ARow_HoldsTheAlertsOfItsRun_AndNoOthers()
    {
        var rows = AlertHistoryView.Collapse(new[] { Alert(0), Alert(1), Alert(2), Alert(3, "Fixture Bravo Two"), Alert(30) });
        var run = rows[0];
        Assert.Equal(3, run.Count);
        Assert.True(AlertHistoryView.Holds(run, Alert(0)));
        Assert.True(AlertHistoryView.Holds(run, Alert(1)));                 // not only its newest
        Assert.True(AlertHistoryView.Holds(run, Alert(2)));
        Assert.True(AlertHistoryView.Holds(run, Alert(1.5)));               // any moment of the run
        Assert.False(AlertHistoryView.Holds(run, Alert(-1)));               // newer than the run
        Assert.False(AlertHistoryView.Holds(run, Alert(30)));               // older: the row further down
        Assert.False(AlertHistoryView.Holds(run, Alert(1, "Fixture Bravo Two")));
        Assert.False(AlertHistoryView.Holds(run, Alert(1, type: "decloak")));
        Assert.False(AlertHistoryView.Holds(run, Alert(1, system: "Perimeter")));
        Assert.False(AlertHistoryView.Holds(run, Alert(1, text: "other")));
        Assert.True(AlertHistoryView.Holds(rows[2], Alert(30)));
    }

    [Fact]
    public void Filters_NarrowByCharacterAlertSeverityAndText()
    {
        var entries = new[]
        {
            Alert(0),
            Alert(1, "Fixture Bravo Two", "mine_cargo_full", "warning", "Perimeter"),
            Alert(2, "golden delta", "custom:ab12cd34", "info", "HED-GP", "Cyno watch", "Fox-Trot Golden > CYNO up"),
            Alert(3, "Fixture Alpha", "decloak"),
        };
        int[] Kept(HistoryFilter f) => AlertHistoryView.Filter(entries, f, Name).Select(e => (int)(Noon - e.TimeUtc).TotalMinutes).ToArray();

        Assert.Equal(new[] { 0, 1, 2, 3 }, Kept(new HistoryFilter()));
        Assert.Equal(new[] { 0, 3 }, Kept(new HistoryFilter(Character: "fixture alpha")));
        Assert.Equal(new[] { 3 }, Kept(new HistoryFilter(Character: "Fixture Alpha", EventKey: "decloak")));
        Assert.Equal(new[] { 1 }, Kept(new HistoryFilter(Severity: "warning")));
        Assert.Equal(new[] { 2 }, Kept(new HistoryFilter(Search: "fox-trot")));       // the matched text alone has it, whatever its case
        Assert.Equal(new[] { 2 }, Kept(new HistoryFilter(Search: " watch ")));        // the rule's name alone has it
        Assert.Equal(new[] { 1 }, Kept(new HistoryFilter(Search: "perim")));          // the system
        Assert.Equal(new[] { 1 }, Kept(new HistoryFilter(Search: "bravo")));          // the character
        Assert.Equal(new[] { 3 }, Kept(new HistoryFilter(Search: "name of decloak"))); // the alert's name
        Assert.Empty(Kept(new HistoryFilter(Character: "Fixture Alpha", Severity: "info")));
    }

    [Fact]
    public void TheFilterLists_HoldWhatTheAlertsHold_EachOnce_ByName()
    {
        var entries = new[]
        {
            Alert(0, "golden delta"), Alert(1, "Fixture Alpha", "decloak"), Alert(2, "fixture alpha"),
            Alert(3, "Echo O'Fixture", "custom:ab12cd34", source: "A rule"),
        };
        Assert.Equal(new[] { "Echo O'Fixture", "Fixture Alpha", "golden delta" }, AlertHistoryView.Characters(entries));
        Assert.Equal(new[] { ("custom:ab12cd34", "A rule"), ("attack", "name of attack"), ("decloak", "name of decloak") },
            AlertHistoryView.Events(entries, Name));
    }

    /// <summary>A custom rule's alert is named after the rule as it was called when the alert fired.</summary>
    [Fact]
    public void AnAlertsName_IsTheRulesNameForACustomAlert_AndTheToastsNameOtherwise() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        Assert.Equal("Under attack", AlertHistoryView.EventName(Alert(0)));
        Assert.Equal("Cyno watch", AlertHistoryView.EventName(Alert(0, type: "custom:ab12cd34", source: "Cyno watch")));
    });

    [Theory]
    [InlineData(-30, "now")]            // a clock that was set back
    [InlineData(0, "now")]
    [InlineData(9, "now")]
    [InlineData(10, "10 s")]
    [InlineData(47, "40 s")]
    [InlineData(59, "50 s")]
    [InlineData(60, "1 min")]
    [InlineData(150, "2 min")]
    [InlineData(3599, "59 min")]
    [InlineData(3600, "1 h")]
    [InlineData(86399, "23 h")]
    [InlineData(86400, "1 d")]
    [InlineData(864000, "10 d")]
    public void AnAge_IsAFewWords(int seconds, string text) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        Assert.Equal(text, AlertAge.Text(TimeSpan.FromSeconds(seconds)));
    });

    [Fact]
    public void TheTime_IsShownOnThisPcsClock_WithTheDateWhenItIsNotToday()
    {
        var nowLocal = Noon.ToLocalTime();
        Assert.Equal(nowLocal.ToString("T"), AlertHistoryView.TimeText(Noon, nowLocal));
        var earlier = Noon.AddDays(-3);
        Assert.Equal(earlier.ToLocalTime().ToString("g"), AlertHistoryView.TimeText(earlier, nowLocal));
    }
}
