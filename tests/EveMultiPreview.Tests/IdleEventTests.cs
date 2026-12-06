using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #7: "Character idle" is an event like "Client memory high"; its minutes are a setting.</summary>
public class IdleEventTests
{
    [Fact]
    public void TheEvent_AndItsMinutes_AreOffUntilSwitchedOn()
    {
        var e = AlertEvents.Find(IdleWatch.EventKey);
        Assert.Equal(new AlertEventDef("char_idle", "warning", "client"), e);
        Assert.Contains(e, AlertEvents.Derived);
        var s = new AppSettings();
        Assert.False(IdleWatch.IsOn(s) || AlertFields.IsOn(s, "char_idle"));
        AlertFields.SetOn(s, "char_idle", true);
        Assert.True(IdleWatch.IsOn(s) && AlertFields.IsOn(s, "char_idle"));
        Assert.Equal("Character idle", AlertHub.EventDisplayName("char_idle"));
        Assert.Contains("(\"char_idle\",\"Character Idle\",\"warning\",", SourceText.Code("Views", "SettingsWindow.Panels2.cs"));

        var card = SettingsRegistry.Settings.Single(d => d.Id == "alerts.events.idleMinutes");
        Assert.Equal((SettingKind.Number, "AppSettings.IdleAlertMinutes"), (card.Kind, card.Binds.Single()));
        Assert.Equal(AlertsPages.EventsId, SettingsRegistry.PageOf(card.Id)!.Id);
        Assert.Equal("idle", HelpTopics.ForSetting(card.Id)!.Id);
        Assert.Equal(5, s.IdleAlertMinutes);
        NewKeys.OlderFileLoads("IdleAlertMinutes", x => x.IdleAlertMinutes, 5, x => x.IdleAlertMinutes = 15, 15);
    }

    [Fact]
    public void App_FeedsAndAsksIdle_OnlyWhileItIsOn()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Equal(5, app.Split("_idleWatch.Active(").Length - 1);             // dealt, received, mined, repaired, bounty
        Assert.Contains("_idleWatch.Moved(charName, DateTime.UtcNow);", app);
        Assert.Contains("_logMonitor.AlertTriggered += (charName, alertType, _) => { if (_alertProfiles.IsOn(charName, alertType)) _idleWatch.Alerted(charName, alertType, DateTime.UtcNow); };", app);
        int timer = app.IndexOf("hotkeyToggleTimer.Tick += (_, _) =>", StringComparison.Ordinal);
        Assert.Contains("FollowIdle();", app[timer..app.IndexOf("hotkeyToggleTimer.Start();", timer, StringComparison.Ordinal)]);
        int follow = app.IndexOf("private void FollowIdle()", StringComparison.Ordinal);
        var body = app[follow..app.IndexOf("\n    }", follow, StringComparison.Ordinal)];
        int on = body.IndexOf("if (!IdleOn(s))", StringComparison.Ordinal);
        int check = body.IndexOf("_idleWatch.Check(", StringComparison.Ordinal);
        Assert.True(on > 0 && check > on, "the switch is asked before anything is read");
        Assert.Contains("_stragglerAlerts.Raise(now, alert.Character, IdleWatch.EventKey, IdleWatch.Severity, alert.Text)", body);
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.AlertEvt.char_idle", "L.S.alerts.events.idleMinutes", "L.S.alerts.events.idleMinutes.Desc",
        "L.Help.alerts.events.idle.Title", "L.Help.alerts.events.idle.Body");
}
