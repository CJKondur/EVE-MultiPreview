using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS batch 13 (P12): "Client ready" is raised when a client's title goes from "EVE" to "EVE - Name".</summary>
public class ClientReadyEventTests
{
    [Theory]
    [InlineData("", "Fixture A", true, true)]                    // the name appears after the first pass
    [InlineData("", "Fixture A", false, false)]                  // ...but not during the first pass: no burst at start
    [InlineData("Fixture A", "Fixture B", true, false)]          // another character in the same window
    [InlineData("Fixture A", "Fixture A", true, false)]          // the same title again
    [InlineData("", "", true, false)]                            // still at character select
    [InlineData(null, "Fixture A", true, true)]
    [InlineData("", null, true, false)]
    [InlineData("Fixture A", "", true, false)]                   // a logout is not a login
    public void ShouldRaise_OnlyWhenTheNameAppearsAfterTheFirstPass(string? before, string? now, bool firstPassDone, bool expected) =>
        Assert.Equal(expected, ClientReady.ShouldRaise(before, now, firstPassDone));

    [Fact]
    public void TheEvent_IsDerived_AndOffUntilTicked()
    {
        var e = new AlertEventDef("client_ready", "info", "client");
        Assert.Equal(("client_ready", "info"), (ClientReady.EventKey, ClientReady.Severity));
        Assert.Contains(e, AlertEvents.Derived);
        Assert.Equal(e, AlertEvents.Find(ClientReady.EventKey));
        var s = new AppSettings();
        Assert.False(s.EnabledAlertTypes.ContainsKey("client_ready"));
        Assert.False(ClientReady.IsOn(s) || AlertFields.IsOn(s, "client_ready"));
        AlertFields.SetOn(s, "client_ready", true);
        Assert.True(ClientReady.IsOn(s) && AlertFields.IsOn(s, "client_ready"));
        Assert.Equal("Client ready", AlertHub.EventDisplayName("client_ready"));
        Assert.Equal("Client ready", TestStrings.English()["L.AlertEvt.client_ready"]);
        Assert.Contains("(\"client_ready\",\"Client Ready\",\"info\",", SourceText.Code("Views", "SettingsWindow.Panels2.cs"));
    }

    [Fact]
    public void TheTitleChange_IsWiredToTheRaise_AfterTheNameUpdate()
    {
        // The manager asks the rule where it knows both the old and the new name, and says so once per login.
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        int title = manager.IndexOf("private void OnWindowTitleChanged(", StringComparison.Ordinal);
        var body = manager[title..manager.IndexOf("\n    }", title, StringComparison.Ordinal)];
        Assert.Contains("string oldChar = CleanTitle(oldTitle);", body);   // the old name is the one the window had before this title
        Assert.True(body.IndexOf("string oldChar = CleanTitle(oldTitle);", StringComparison.Ordinal) < body.IndexOf("ClientReady.ShouldRaise(", StringComparison.Ordinal));
        Assert.Contains("if (ClientReady.ShouldRaise(oldChar, window.CharacterName, _discovery.FirstPassDone)) CharacterReady?.Invoke(window.CharacterName);", body);
        Assert.True(body.IndexOf("thumbWindow.UpdateCharacterName(", StringComparison.Ordinal) < body.IndexOf("CharacterReady?.Invoke(", StringComparison.Ordinal));

        // The first pass is over when the first poll has added its windows.
        var discovery = SourceText.Code("Services", "WindowDiscoveryService.cs");
        int poll = discovery.IndexOf("private void Poll()", StringComparison.Ordinal);
        var pollBody = discovery[poll..discovery.IndexOf("\n    }", poll, StringComparison.Ordinal)];
        Assert.Contains("_firstPassDone = true;", pollBody);
        Assert.True(pollBody.IndexOf("WindowFound?.Invoke(", StringComparison.Ordinal) < pollBody.IndexOf("_firstPassDone = true;", StringComparison.Ordinal));

        // App raises it through the route the other derived events use, which asks the event's switch for that character.
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("_thumbnailManager.CharacterReady += RaiseClientReady;", app);
        int raise = app.IndexOf("private void RaiseClientReady(string character)", StringComparison.Ordinal);
        var raiseBody = app[raise..app.IndexOf("\n    }", raise, StringComparison.Ordinal)];
        Assert.Contains("_stragglerAlerts?.Raise(DateTime.UtcNow, character, ClientReady.EventKey, ClientReady.Severity);", raiseBody);
        Assert.Contains("catch (Exception ex) { LogError(ex); }", raiseBody);
    }

    [Fact]
    public void TheWordsAreInNineLanguages() => NewKeys.InNineLanguages(
        "L.AlertEvt.client_ready", "L.Help.alerts.events.clientReady.Title", "L.Help.alerts.events.clientReady.Body");

    [Fact]
    public void TheEvent_HasAHelpTopic_OnTheEventsPage() =>
        Assert.Contains(HelpTopics.ForPage(AlertsPages.EventsId), t => t.Id == "clientReady");
}
