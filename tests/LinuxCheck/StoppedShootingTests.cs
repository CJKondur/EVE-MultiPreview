using EveMultiPreview.Linux;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.LinuxChecks;

/// <summary>Linux support and event-switch checks for the "Stopped shooting" alert.</summary>
public sealed class StoppedShootingTests
{
    [Fact]
    public void StoppedShootingGracePeriodCardIsSupported()
    {
        Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items["alerts.events.stoppedShootingSeconds"]);
    }

    [Fact]
    public void AlertsEventOn_FollowsAlertFieldsIsOn_ForOptInAndDefaultOnEvents()
    {
        var dir = Path.Combine(Path.GetTempPath(), "evemp-shooting-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var settings = new SettingsService(Path.Combine(dir, "settings.json"));
            using var alerts = new Alerts(
                settings,
                running: () => Array.Empty<string>(),
                windowOf: _ => 0u,
                inFront: () => 0u,
                flash: (_, _, _) => { },
                attention: new AlertAttention(),
                switchTo: _ => false,
                snooze: (_, _, _) => { });

            // Opt-in derived event is off until switched on
            Assert.False(alerts.EventOn(ShootingWatch.EventKey));
            AlertFields.SetOn(settings.Settings, ShootingWatch.EventKey, true);
            Assert.True(alerts.EventOn(ShootingWatch.EventKey));

            // Default-on event is on even when missing from EnabledAlertTypes
            Assert.True(alerts.EventOn("attack"));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
