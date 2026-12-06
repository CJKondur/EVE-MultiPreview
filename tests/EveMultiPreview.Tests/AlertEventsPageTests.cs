using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class AlertEventsPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);

    [Fact]
    public void Events_OpensTheAlertsGroup() =>
        Assert.Equal(AlertsPages.EventsId, SettingsRegistry.Pages.First(p => p.Group == NavGroup.Alerts).Id);

    [Fact]
    public void TwelveEvents_WithTheSeverityTheLogMonitorGivesThem()
    {
        Assert.Equal(new[]
        {
            "attack", "warp_scramble", "decloak", "fleet_invite", "convo_request", "follow_warp", "regroup",
            "system_change", "mine_cargo_full", "mine_asteroid_depleted", "mine_crystal_broken", "mine_module_stopped",
        }, AlertEvents.All.Select(e => e.Key));
        Assert.Equal(new[] { "attack", "warp_scramble", "decloak" },
            AlertEvents.All.Where(e => e.Severity == AlertEvents.Critical).Select(e => e.Key));
        Assert.Equal(new[] { "system_change", "mine_asteroid_depleted", "mine_module_stopped" },
            AlertEvents.All.Where(e => e.Severity == AlertEvents.Info).Select(e => e.Key));
        var en = TestStrings.English();
        Assert.All(AlertEvents.All, e => Assert.True(en.ContainsKey(e.LabelKey), e.LabelKey));
    }

    [Fact]
    public void Table_ReadsMissingKeysTheWayTheRuntimeDoes()
    {
        var s = new AppSettings();
        var regroup = AlertEvents.Find("regroup");
        Assert.True(AlertFields.IsOn(s, "regroup"));              // no default key: on, as LogMonitorService reads it
        Assert.False(AlertFields.IsOn(s, "mine_cargo_full"));     // off by default
        Assert.True(AlertFields.Badge(s, "attack"));              // missing = on
        Assert.False(AlertFields.Steady(s, regroup));
        Assert.True(AlertFields.Steady(s, AlertEvents.Find("system_change")));   // info is always painted steady
        s.AlertDurations["decloak"] = -1;
        Assert.Null(AlertFields.Lasts(s, "decloak"));             // a negative is the severity's time
        Assert.Equal("#FFA500", AlertFields.Colour(s, regroup));  // the warning colour
        s.AlertColors["regroup"] = "0x123456";
        Assert.Equal("0x123456", AlertFields.Colour(s, regroup));
    }

    [Theory]
    [InlineData("", null, null)]
    [InlineData("0", 0, null)]
    [InlineData(" 12 ", 12, null)]
    [InlineData("3600", 3600, null)]
    [InlineData("3601", null, "L.S.Events.LastsError")]
    [InlineData("-1", null, "L.S.Events.LastsError")]
    [InlineData("soon", null, "L.S.Events.LastsError")]
    public void Lasts_EmptyMeansTheSeveritysTime(string text, int? seconds, string? error)
    {
        Assert.Equal(error, AlertFields.CheckLasts(text, out var parsed));
        Assert.Equal(seconds, parsed);
    }

    [Fact]
    public void Editor_ListsEveryEvent_AndWritesNothing() => Sta.Run(() =>
    {
        var editor = new EventTableEditor(_t.Ctx);
        Assert.Equal(AlertEvents.Listed.Select(e => e.Key).OrderBy(k => k), editor.Keys.OrderBy(k => k));
        Assert.False(_t.Timer.Armed);
    });

    [Fact]
    public void Editor_Colour_IsStoredLikeTheOldPicker_AndGoesBack() => Sta.Run(() =>
    {
        var editor = new EventTableEditor(_t.Ctx);
        _t.Host.ColorAnswer = "#4CC2FF";
        editor.PickColour("attack");
        Assert.Equal("0x4cc2ff", S.AlertColors["attack"]);   // ThumbnailManager.ParseColor paints this form
        editor.ClearColour("attack");
        Assert.False(S.AlertColors.ContainsKey("attack"));   // back to the severity colour
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, _t.Calls);
    });

    [Fact]
    public void Editor_Lasts_StoresOnlyAValidEntry() => Sta.Run(() =>
    {
        var editor = new EventTableEditor(_t.Ctx);
        Assert.Equal("L.S.Events.LastsError", editor.CommitLasts("attack", "forever"));
        Assert.False(S.AlertDurations.ContainsKey("attack"));
        Assert.False(_t.Timer.Armed);
        Assert.Null(editor.CommitLasts("attack", "0"));
        Assert.Equal(0, S.AlertDurations["attack"]);            // until you switch to that client
        Assert.Null(editor.CommitLasts("attack", ""));
        Assert.False(S.AlertDurations.ContainsKey("attack"));   // the severity's time again
    });

    /// <summary>Log reading applies live now (IDEAS P30): no restart note.</summary>
    [Fact]
    public void LogCards_ApplyLive_AndFollowTheirSwitch()
    {
        Assert.DoesNotContain(SettingsRegistry.Items, i => i.Id == "alerts.events.restartNote");
        var folder = Find("alerts.events.chatFolder");
        Assert.Equal(new[] { "AppSettings.ChatLogDirectory" }, folder.Binds);
        Assert.False(folder.ShowIf!(new AppSettings { EnableChatLogMonitoring = false }));
        Assert.Equal(ApplyScope.Save, Find("alerts.events.chatLog").Apply);
        Assert.False(Find("alerts.events.underFireTime").ShowIf!(new AppSettings { EnableUnderFireIndicator = false }));
        Assert.Equal(new[] { "AppSettings.AlertCooldown" }, Find("alerts.events.repeatWait").Binds);
    }

    [Fact]
    public void Search_FindsEventsByName()
    {
        var en = TestStrings.English();
        var entries = AlertEvents.SearchEntries(k => en.GetValueOrDefault(k, ""), k => en.GetValueOrDefault(k, ""));
        var hit = SearchIndex.Query(entries, "scramb").Single();
        Assert.Equal((SearchKind.Event, "Warp scrambled", "Alerts › Events", AlertsPages.EventsId, (string?)AlertsPages.EventTableId),
            (hit.Kind, hit.Text, hit.Path, hit.PageId, hit.ItemId));
    }
}
