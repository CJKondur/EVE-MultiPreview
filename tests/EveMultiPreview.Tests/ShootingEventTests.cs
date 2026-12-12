using System;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>Wiring and registry checks for the "Stopped shooting" derived combat event.</summary>
public class ShootingEventTests
{
    [Fact]
    public void TheEvent_AndItsGracePeriod_AreOffUntilSwitchedOn()
    {
        var e = AlertEvents.Find(ShootingWatch.EventKey);
        Assert.Equal(new AlertEventDef("stopped_shooting", "warning", "combat"), e);
        Assert.Contains(e, AlertEvents.Derived);
        Assert.False(AlertEvents.IsOptIn(ShootingWatch.EventKey));

        var s = new AppSettings();
        Assert.False(ShootingWatch.IsOn(s) || AlertFields.IsOn(s, "stopped_shooting"));
        AlertFields.SetOn(s, "stopped_shooting", true);
        Assert.True(ShootingWatch.IsOn(s) && AlertFields.IsOn(s, "stopped_shooting"));
        Assert.Equal("Stopped shooting", AlertHub.EventDisplayName("stopped_shooting"));
        Assert.Contains("(\"stopped_shooting\",\"Stopped Shooting\",\"warning\",", SourceText.Code("Views", "SettingsWindow.Panels2.cs"));
        Assert.Contains("stopped_shooting", LiveState.EventKeys);

        var card = SettingsRegistry.Settings.Single(d => d.Id == "alerts.events.stoppedShootingSeconds");
        Assert.Equal((SettingKind.Number, "AppSettings.StoppedShootingSeconds"), (card.Kind, card.Binds.Single()));
        Assert.Equal(AlertsPages.EventsId, SettingsRegistry.PageOf(card.Id)!.Id);
        Assert.Equal("stoppedShooting", HelpTopics.ForSetting(card.Id)!.Id);
        Assert.Equal(15, s.StoppedShootingSeconds);
        NewKeys.OlderFileLoads("StoppedShootingSeconds", x => x.StoppedShootingSeconds, 15, x => x.StoppedShootingSeconds = 30, 30);
    }

    [Fact]
    public void App_FeedsAndAsksShooting_OnlyWhileItIsOn()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("_shootingWatch.Shot(dmg.CharacterName, DateTime.UtcNow);", app);
        Assert.Contains("_logMonitor.OutgoingMiss += (charName) => _shootingWatch.Shot(charName, DateTime.UtcNow);", app);
        Assert.Contains("_logMonitor.TravelStarted += (charName) => _shootingWatch.Disarm(charName);", app);
        Assert.Contains("_shootingWatch.Disarm(charName);", app);

        int timer = app.IndexOf("hotkeyToggleTimer.Tick += (_, _) =>", StringComparison.Ordinal);
        Assert.Contains("FollowShooting();", app[timer..app.IndexOf("hotkeyToggleTimer.Start();", timer, StringComparison.Ordinal)]);

        int follow = app.IndexOf("private void FollowShooting()", StringComparison.Ordinal);
        var body = app[follow..app.IndexOf("\n    }", follow, StringComparison.Ordinal)];
        int on = body.IndexOf("if (!ShootingOn(s))", StringComparison.Ordinal);
        int check = body.IndexOf("_shootingWatch.Check(", StringComparison.Ordinal);
        Assert.True(on > 0 && check > on, "the switch is asked before anything is read");
        Assert.Contains("_stragglerAlerts.Raise(now, alert.Character, ShootingWatch.EventKey, ShootingWatch.Severity, alert.Text)", body);
    }

    [Fact]
    public void Linux_WiresShootingWatch_AndIncludesItsSource()
    {
        Assert.Contains(@"Include=""..\Services\ShootingWatch.cs""", SourceText.Code("Linux", "SharedSources.props"));

        var alerts = SourceText.Code("Linux", "Alerts.cs");
        Assert.Contains("_shootingWatch.Shot(d.CharacterName, DateTime.UtcNow);", alerts);
        Assert.Contains("_monitor.OutgoingMiss += character => _shootingWatch.Shot(character, DateTime.UtcNow);", alerts);
        Assert.Contains("_monitor.TravelStarted += character => _shootingWatch.Disarm(character);", alerts);
        Assert.Contains("_shootingWatch.Disarm(character);", alerts);

        int look = alerts.IndexOf("public void LookDerived(", StringComparison.Ordinal);
        var body = alerts[look..alerts.IndexOf("\n    }", look, StringComparison.Ordinal)];
        int idle = body.IndexOf("EventOn(IdleWatch.EventKey)", StringComparison.Ordinal);
        int shooting = body.IndexOf("EventOn(ShootingWatch.EventKey)", StringComparison.Ordinal);
        Assert.True(idle > 0 && shooting > idle);
        Assert.DoesNotContain("return;", body[idle..shooting]);
        Assert.Contains("_shootingWatch.Check(utcNow, loggedIn, ShootingWatch.Seconds(S))", body[shooting..]);
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.AlertEvt.stopped_shooting", "L.S.alerts.events.stoppedShootingSeconds", "L.S.alerts.events.stoppedShootingSeconds.Desc",
        "L.Help.alerts.events.stoppedShooting.Title", "L.Help.alerts.events.stoppedShooting.Body");
}
