using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #45: "Client memory high" is an event like "Left behind": MultiPreview works it out, it is off until
/// switched on, and it is listed wherever events are. Its three numbers are settings.</summary>
public class MemoryEventTests
{
    [Fact]
    public void TheEvent_IsOffUntilSwitchedOn_InItsOwnGroup()
    {
        var e = AlertEvents.Find(MemoryWatch.EventKey);
        Assert.Equal(new AlertEventDef("client_memory", "warning", "client"), e);
        Assert.Equal("client", AlertEvents.Groups.Last());
        Assert.Contains(e, AlertEvents.Derived);
        Assert.False(AlertEvents.IsOptIn(MemoryWatch.EventKey));            // not the log monitor's: it raises nothing of it

        var s = new AppSettings();
        Assert.False(MemoryWatch.IsOn(s));
        Assert.False(AlertFields.IsOn(s, MemoryWatch.EventKey));             // a missing key is off
        AlertFields.SetOn(s, MemoryWatch.EventKey, true);
        Assert.True(MemoryWatch.IsOn(s) && AlertFields.IsOn(s, MemoryWatch.EventKey));
        Assert.Equal("Client memory high", AlertHub.EventDisplayName(MemoryWatch.EventKey));
    }

    [Fact]
    public void TheThreeNumbers_HaveTheirDefaults_TheirCards_AndAnOlderFileLoadsThem()
    {
        var s = new AppSettings();
        Assert.Equal((6144, 1024, 120), (s.MemoryAlertMb, s.MemoryGrowthMb, s.MemoryGrowthMinutes));
        Assert.Equal(MemoryOptions.Default, MemoryOptions.Of(s));
        Assert.Equal(MemoryOptions.Default, MemoryOptions.Of(null));
        Assert.Equal(MemoryOptions.Held(1, 1, 1), MemoryOptions.Of(new AppSettings { MemoryAlertMb = 1, MemoryGrowthMb = 1, MemoryGrowthMinutes = 1 }));
        foreach (var (id, bind) in new[]
                 {
                     ("alerts.events.memoryLimit", "AppSettings.MemoryAlertMb"),
                     ("alerts.events.memoryGrowth", "AppSettings.MemoryGrowthMb"),
                     ("alerts.events.memoryMinutes", "AppSettings.MemoryGrowthMinutes"),
                 })
        {
            var card = SettingsRegistry.Settings.Single(d => d.Id == id);
            Assert.Equal((SettingKind.Number, bind), (card.Kind, card.Binds.Single()));
            Assert.Equal(AlertsPages.EventsId, SettingsRegistry.PageOf(id)!.Id);
            Assert.Equal("memory", HelpTopics.ForSetting(id)!.Id);
        }
        NewKeys.OlderFileLoads("MemoryAlertMb", x => x.MemoryAlertMb, 6144, x => x.MemoryAlertMb = 8000, 8000);
        NewKeys.OlderFileLoads("MemoryGrowthMb", x => x.MemoryGrowthMb, 1024, x => x.MemoryGrowthMb = 2048, 2048);
        NewKeys.OlderFileLoads("MemoryGrowthMinutes", x => x.MemoryGrowthMinutes, 120, x => x.MemoryGrowthMinutes = 60, 60);
    }

    /// <summary>App looks on each report of the process monitor, on the window's thread, only while the event is on for
    /// everyone or for some group, and raises through the one path for alerts MultiPreview works out itself. Read from
    /// the source.</summary>
    [Fact]
    public void App_LooksAtMemory_FromTheProcessMonitor_OnlyWhileTheEventIsOn()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("_processMonitor.StatsUpdated += () => Dispatcher.BeginInvoke(new Action(LookAtMemory), DispatcherPriority.Background);", app);
        int look = app.IndexOf("private void LookAtMemory()", StringComparison.Ordinal);
        var body = app[look..app.IndexOf("\n    }", look, StringComparison.Ordinal)];
        int on = body.IndexOf("if (!MemoryOn(s)) { _memoryWatch.Forget(); return; }", StringComparison.Ordinal);
        int check = body.IndexOf("_memoryWatch.Check(", StringComparison.Ordinal);
        Assert.True(on > 0 && check > on, "the switch is asked before anything is read");
        Assert.Contains("_stragglerAlerts.Raise(now, alert.Character, MemoryWatch.EventKey, MemoryWatch.Severity, alert.Text)", body);
        Assert.Contains("private bool MemoryOn(EveMultiPreview.Models.AppSettings s) =>", app);
    }

    [Fact]
    public void TheOldWindow_ListsTheEvent_InBothTables()
    {
        var old = SourceText.Code("Views", "SettingsWindow.Panels2.cs");
        Assert.Contains("(\"client_memory\",\"Client Memory High\",\"warning\",", old);
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.AlertEvt.client_memory", "L.S.Events.Group.client", "L.S.Unit.Mb", "L.S.Unit.Min",
        "L.S.alerts.events.memoryLimit", "L.S.alerts.events.memoryLimit.Desc", "L.S.alerts.events.memoryGrowth",
        "L.S.alerts.events.memoryGrowth.Desc", "L.S.alerts.events.memoryMinutes", "L.S.alerts.events.memoryMinutes.Desc",
        "L.Help.alerts.events.memory.Title", "L.Help.alerts.events.memory.Body");
}
