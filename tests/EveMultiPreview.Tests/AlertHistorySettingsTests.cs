using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #1: the alert history's two settings, on Alerts › Alert hub. New keys: on and 30 days in every file
/// that doesn't have them.</summary>
public class AlertHistorySettingsTests
{
    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);

    [Fact]
    public void TheHistory_IsOnByDefault_AndKeeps30Days()
    {
        var s = new AppSettings();
        Assert.True(s.AlertHistoryEnabled);
        Assert.Equal(30, s.AlertHistoryDays);
        Assert.Equal(30, AlertHistory.DefaultKeepDays);
    }

    [Fact]
    public void TheCards_AreOnTheAlertHubPage_WhetherTheHubIsOnOrNot()
    {
        var keep = Find("alerts.hub.keepHistory");
        Assert.Equal(new[] { "AppSettings.AlertHistoryEnabled" }, keep.Binds);
        Assert.Equal(ApplyScope.Save, keep.Apply);                           // App passes it on at Applied
        Assert.Null(keep.ShowIf);                                            // also while the hub is off: alerts are kept either way
        Assert.Equal(AlertsPages.HubId, SettingsRegistry.PageOf("alerts.hub.keepHistory")!.Id);

        var days = Find("alerts.hub.historyDays");
        Assert.Equal(new[] { "AppSettings.AlertHistoryDays" }, days.Binds);
        Assert.Equal((1.0, 365.0, "L.S.Unit.Days"), (days.Min, days.Max, days.UnitKey));
        Assert.Equal(Setting.ErrRange, days.Validate!(0.0));
        Assert.Equal(Setting.ErrRange, days.Validate!(366.0));
        Assert.Null(days.Validate!(1.0));
        Assert.True(days.ShowIf!(new AppSettings()));
        Assert.False(days.ShowIf!(new AppSettings { AlertHistoryEnabled = false }));
    }

    /// <summary>Fix round A (T2-9): both cards only save, so the running history hears of a change through the Applied
    /// event alone. Switching the card saves and raises it; App listens (AppWiringTests) and sets the history's switch
    /// and keep time. Without this the switch would do nothing until the next start.</summary>
    [Fact]
    public void SwitchingACard_SavesAndRaisesApplied_WhichIsWhatAppFollows()
    {
        using var t = new TestSettings();
        var keep = new SettingVM(Find("alerts.hub.keepHistory"), t.Ctx);
        keep.IsOn = false;
        Assert.False(t.Service.Settings.AlertHistoryEnabled);
        Assert.True(t.Timer.Armed);
        t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, t.Calls);

        t.Calls.Clear();
        var days = new SettingVM(Find("alerts.hub.historyDays"), t.Ctx);
        days.Text = "90";
        Assert.Equal(90, t.Service.Settings.AlertHistoryDays);
        t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, t.Calls);
    }

    [Fact]
    public void ThePage_SaysWhereTheHistoryIs()
    {
        Assert.Equal(Path.Combine(AppPaths.ConfigDir, "History"), AppPaths.HistoryDir);
        var info = SettingsRegistry.Items.OfType<InfoItem>().Single(i => i.Id == "alerts.hub.historyFolder");
        Assert.Equal(new object[] { AppPaths.HistoryDir }, info.Args!(null!));
        Assert.Contains("{0}", TestStrings.English()[info.TextKey]);
        var topic = HelpTopics.ForSetting("alerts.hub.keepHistory");
        Assert.Equal((AlertsPages.HubId, "history"), (topic!.PageId, topic.Id));
    }
}
