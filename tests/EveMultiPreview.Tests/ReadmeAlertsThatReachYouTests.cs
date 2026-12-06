using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS batch 6: the app-side facts this batch's cards and ways stand on: the page the settings window has
/// each card on, the defaults of a new install, how many clients a spoken alert names, and the one-second wait before a
/// change is applied. Each is taken from the app itself.</summary>
public class ReadmeAlertsThatReachYouTests
{
    private static readonly IReadOnlyDictionary<string, string> En = TestStrings.LabelsEnglish();

    private const string Ewar = "L.Help.alerts.events.ewar.Title";

    /// <summary>Where a card is, as a place: "Alerts › Sounds". Asked of the settings registry (the page that has the
    /// card, and the group that page is in).</summary>
    private static string PlaceOf(string card)
    {
        var page = SettingsRegistry.PageOf(card);
        Assert.True(page != null, $"no page of the settings window has the card {card}");
        return En["L.S.Nav." + page!.Group] + " › " + En[page.TitleKey];
    }

    /// <summary>T10-I3: each card is on the page of the Alerts group that the settings window really has it on.</summary>
    [Theory]
    [InlineData("alerts.sounds.speak", "L.S.Page.alerts.sounds")]
    [InlineData("alerts.hub.notify", "L.S.Page.alerts.hub")]
    [InlineData("alerts.look.enlarge", "L.S.Page.alerts.look")]
    [InlineData(GroupAlertsEditor.ItemId, "L.S.Page.alerts.events")]
    public void EachCard_IsOnThePageOfTheAlertsGroupTheSettingsWindowHasItOn(string card, string pageTitleKey)
    {
        var page = SettingsRegistry.PageOf(card);
        Assert.True(page != null, $"no page of the settings window has the card {card}");
        Assert.Equal(pageTitleKey, page!.TitleKey);
        Assert.Equal(NavGroup.Alerts, page.Group);
    }

    /// <summary>A new install: every new way is off, the three that choose by severity are for critical alerts only, no
    /// group has a choice, the two new events are off, and do-not-disturb lets critical alerts through.</summary>
    [Fact]
    public void ANewInstall_HasEveryNewWayOff_AndDoNotDisturbLetsCriticalThrough()
    {
        var s = new AppSettings();
        Assert.False(s.SpeakAlerts);
        Assert.False(s.WindowsNotifications);
        Assert.False(s.EnlargeOnAlert);
        Assert.Equal((0, 0, 0), (s.SpeakAlertsFrom, s.WindowsNotificationsFrom, s.EnlargeOnAlertFrom));       // 0 = critical only
        Assert.Equal("", s.GroupAlertProfiles);                                                                // every group is "as everyone"
        Assert.False(AlertFields.IsOn(s, EwarLines.Neutralized) || AlertFields.IsOn(s, EwarLines.Jammed));
        Assert.True(s.DoNotDisturbCriticalPlays);
        Assert.False(s.EnableAlertSounds);
    }

    /// <summary>A spoken alert names one or two clients, and counts them from the third: the most the app names before
    /// it counts them, for short names.</summary>
    [Fact]
    public void ASpokenAlert_NamesAtMostTwoClients_BeforeItCountsThem()
    {
        string Said(params string[] characters) => SpokenAlerts.Text(
            new Utterance("attack", "critical", characters, new DateTime(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc)),
            key => En["L.AlertEvt." + key], (key, english) => En[key]);

        string attack = En["L.AlertEvt.attack"];
        int most = 0;
        for (int n = 1; n <= 6; n++)
        {
            var some = Enumerable.Range(1, n).Select(i => "F" + i).ToArray();
            if (Said(some) == string.Join(", ", some) + ", " + attack) most = n;
        }
        Assert.Equal(2, most);
    }

    /// <summary>The Windows-notification test card is on the page of the notification switch, and the settings window
    /// waits about a second before it applies a change.</summary>
    [Fact]
    public void TheNotificationTestCard_IsOnTheSwitchsPage_AndTheSettingsWindowWaitsASecond()
    {
        Assert.Equal(PlaceOf("alerts.hub.notify"), PlaceOf(NotificationCheckEditor.ItemId));
        Assert.Contains("\n        : this(service, services, new DispatcherDebounceTimer(TimeSpan.FromSeconds(1)), SettingsRegistry.Pages) { }\n",
            SourceText.Code("SettingsUi", "SettingsShell.xaml.cs"));
    }

    /// <summary>The help title of the two new events names both; they have different severities.</summary>
    [Fact]
    public void TheEwarHelpTitle_NamesBothEvents_AndTheyHaveDifferentSeverities()
    {
        Assert.Contains(En["L.AlertEvt.neutralized"], En[Ewar]);
        Assert.Contains(En["L.AlertEvt.jammed"], En[Ewar]);
        Assert.NotEqual(EwarLines.NeutralizedSeverity, EwarLines.JammedSeverity);
    }
}
