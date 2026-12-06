using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P13: "Drones returning" is raised for the English recall line of a (notify) entry, and only once the
/// player has switched it on. It is the fifth event of AlertEvents.OptIn, after Reps stopped.</summary>
public class DronesReturningTests
{
    private const string Raised = "alert:drones_returning:info";

    private static string RecallLine => LogFixtures.English.First(l => l.Shape == "notify.drones.back").Line;

    private static IEnumerable<string> Alerts(IEnumerable<string> raised) => raised.Where(t => t.StartsWith("alert:", StringComparison.Ordinal));

    private static GoldenLog Log(Dictionary<string, bool>? on, bool pveMode = false)
    {
        var golden = new GoldenLog(pveMode);
        if (on != null) golden.Monitor.SetEnabledAlertTypes(on);
        return golden;
    }

    [Fact]
    public void TheEvent_IsOffUntilSwitchedOn_AndAFalseOrForeignKeyKeepsItOff()
    {
        foreach (var on in new Dictionary<string, bool>?[] { null, new(), new() { ["attack"] = true }, new() { [LogMonitorService.DronesReturning] = false } })
        {
            using var golden = Log(on);
            Assert.Empty(Alerts(golden.Game(RecallLine)));
        }
        Assert.False(AlertFields.IsOn(new AppSettings(), LogMonitorService.DronesReturning));
        var s = new AppSettings();
        AlertFields.SetOn(s, LogMonitorService.DronesReturning, true);
        Assert.True(AlertFields.IsOn(s, LogMonitorService.DronesReturning) && AlertEscalation.EventOn(s, LogMonitorService.DronesReturning));
    }

    [Fact]
    public void SwitchedOn_TheRecallLineRaisesIt_AlsoInPvEMode_AndSwitchedOffAgainRaisesNothing()
    {
        foreach (bool pveMode in new[] { false, true })
        {
            using var golden = Log(new() { [LogMonitorService.DronesReturning] = true }, pveMode);
            Assert.Equal(new[] { Raised }, Alerts(golden.Game(RecallLine)));
            golden.Monitor.SetEnabledAlertTypes(new() { [LogMonitorService.DronesReturning] = false });
            Assert.Empty(Alerts(golden.Game(RecallLine)));
        }
    }

    [Fact]
    public void OnlyTheNotifyEntry_AndOnlyTheEnglishSentence_RaiseIt()
    {
        var on = new Dictionary<string, bool> { [LogMonitorService.DronesReturning] = true };
        using (var golden = Log(on))
            Assert.Empty(Alerts(golden.Game(RecallLine.Replace("(notify)", "(combat)"))));
        using (var golden = Log(on))
            Assert.Empty(Alerts(golden.Game(RecallLine.Replace("(notify)", "(None)"))));
        using (var golden = Log(on))
            Assert.Empty(Alerts(golden.Game(RecallLine.Replace("All drones returning to drone bay", "All drones returning"))));
    }

    [Fact]
    public void TheEvent_IsTheFifthOptIn_ListedAfterRepsStopped_WithItsNameInNineLanguages()
    {
        Assert.Equal(12, AlertEvents.All.Count);
        Assert.Equal(new AlertEventDef("drones_returning", "info", "combat"), AlertEvents.OptIn[4]);   // P109 added the sixth, Logi idle, behind it
        Assert.True(AlertEvents.IsOptIn("drones_returning"));
        var listed = AlertEvents.Listed.Select(e => e.Key).ToList();
        Assert.Equal(listed.IndexOf("reps_stopped") + 1, listed.IndexOf("drones_returning"));
        Assert.Equal("Drones returning", AlertHub.EventDisplayName("drones_returning"));
        NewKeys.InNineLanguages("L.AlertEvt.drones_returning");
        Assert.Equal("Drones returning", TestStrings.English()["L.AlertEvt.drones_returning"]);
        // The help of the event table names it by the name each language gives it, and says the English line is what is read.
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            Assert.Contains("**" + strings["L.AlertEvt.drones_returning"] + "**", strings["L.Help.alerts.events.table.Body"]);
        }
    }

    [Fact]
    public void WhileItIsOff_ALineCostsOneReadOfOneField()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "LogMonitorService.cs")).Replace("\r\n", "\n");
        Assert.Contains("    private volatile bool _dronesOn;\n", code);
        Assert.Contains("        _dronesOn = _enabledAlertTypes.TryGetValue(DronesReturning, out var dronesChosen) && dronesChosen;\n", code);
        Assert.Contains("if (_dronesOn && notify && line.Contains(DronesReturningLine, StringComparison.Ordinal))", code);
        Assert.Equal(3, code.Split("_dronesOn").Length - 1);                          // the field, where it is set, the read
    }
}
