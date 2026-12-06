using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P28: per-severity quiet times. They are new keys, off in every existing file, so every alert keeps
/// waiting the one quiet time (AlertCooldown, 5 s) it always waited; the old SeverityCooldowns (5/15/30 in every file)
/// stays unread.</summary>
public class SeverityQuietTimeTests
{
    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);

    /// <summary>What every released file stores under the old key.</summary>
    private static readonly Dictionary<string, int> StoredOldKey = new() { ["critical"] = 5, ["warning"] = 15, ["info"] = 30 };

    /// <summary>Review Focus 1: an upgraded file waits 5 s for every alert, as before.</summary>
    [Theory]
    [InlineData("attack", "critical")]
    [InlineData("fleet_invite", "warning")]
    [InlineData("system_change", "info")]
    public void OlderFiles_KeepTheOneQuietTime(string alertType, string severity)
    {
        var s = new AppSettings();                                   // what a file without the new keys loads
        Assert.Null(LogMonitorService.SeverityWaits(s));
        Assert.Equal(5, LogMonitorService.CooldownFor(alertType, severity, LogMonitorService.SeverityWaits(s), StoredOldKey, s.AlertCooldown));
        Assert.Equal(12, LogMonitorService.CooldownFor(alertType, severity, null, StoredOldKey, 12));   // a changed quiet time still applies
    }

    [Fact]
    public void TurnedOn_EachSeverityWaitsItsOwn()
    {
        var s = new AppSettings { AlertCooldownBySeverity = true };
        Assert.Equal(new[] { 5, 5, 5 }, new[] { "critical", "warning", "info" }.Select(sev =>
            LogMonitorService.CooldownFor("x", sev, LogMonitorService.SeverityWaits(s), StoredOldKey, 9)));   // 5 s each: nothing changes yet
        s.AlertCooldownCritical = 2;
        s.AlertCooldownWarning = 20;
        s.AlertCooldownInfo = 60;
        var waits = LogMonitorService.SeverityWaits(s);
        Assert.Equal(2, LogMonitorService.CooldownFor("attack", "critical", waits, StoredOldKey, 9));
        Assert.Equal(20, LogMonitorService.CooldownFor("fleet_invite", "warning", waits, StoredOldKey, 9));
        Assert.Equal(60, LogMonitorService.CooldownFor("system_change", "info", waits, StoredOldKey, 9));
        Assert.Equal(9, LogMonitorService.CooldownFor("odd", "unknown", waits, StoredOldKey, 9));   // no such severity: the quiet time
    }

    [Fact]
    public void Cards_ShowTheTimesOnlyWhileTheSwitchIsOn()
    {
        Assert.Equal(new[] { "AppSettings.AlertCooldownBySeverity" }, Find("alerts.look.waitBySeverity").Binds);
        foreach (var (id, bind) in new[]
        {
            ("alerts.look.waitCritical", "AppSettings.AlertCooldownCritical"),
            ("alerts.look.waitWarning", "AppSettings.AlertCooldownWarning"),
            ("alerts.look.waitInfo", "AppSettings.AlertCooldownInfo"),
        })
        {
            var d = Find(id);
            Assert.Equal(new[] { bind }, d.Binds);
            Assert.Equal(ApplyScope.Save, d.Apply);                    // App passes them on at Applied
            Assert.False(d.ShowIf!(new AppSettings()));
            Assert.True(d.ShowIf!(new AppSettings { AlertCooldownBySeverity = true }));
            Assert.Equal(Setting.ErrRange, d.Validate!(-1.0));
        }
        Assert.Equal(AlertsPages.LookId, SettingsRegistry.PageOf("alerts.look.waitBySeverity")!.Id);
    }

    /// <summary>The Events page's one quiet time gives way to a note while the per-severity times are on.</summary>
    [Fact]
    public void EventsPage_PointsAtTheSeverityTimesWhileOn()
    {
        var on = new AppSettings { AlertCooldownBySeverity = true };
        Assert.False(Find("alerts.events.repeatWait").ShowIf!(on));
        Assert.True(Find("alerts.events.repeatWait").ShowIf!(new AppSettings()));
        var note = SettingsRegistry.Items.OfType<InfoItem>().Single(i => i.Id == "alerts.events.repeatBySeverity");
        Assert.True(note.ShowIf!(on));
        Assert.False(note.ShowIf!(new AppSettings()));
    }

    [Trait("Category", "LocalOnly")] // needs docs/superpowers/specs/2026-10-07-settings-ui-parity.json, which is local only (docs/ is not in git)
    [Fact]
    public void TheOldKey_StaysExcluded() =>
        Assert.True(ParityData.Load().Excluded.ContainsKey("AppSettings.SeverityCooldowns"));
}
