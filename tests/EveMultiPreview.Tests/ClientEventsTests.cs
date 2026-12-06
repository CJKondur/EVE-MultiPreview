using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #22: "Client not responding" and "Client closed unexpectedly" are events like "Client memory high": worked
/// out by MultiPreview, off until switched on, listed wherever events are.</summary>
public class ClientEventsTests
{
    private const string A = "Fixture Alpha";

    [Fact]
    public void TheTwoEvents_AreOffUntilSwitchedOn_InTheClientsGroup()
    {
        var s = new AppSettings();
        foreach (var (key, name) in new[] { ("client_hung", "Client not responding"), ("client_closed", "Client closed unexpectedly") })
        {
            var e = AlertEvents.Find(key);
            Assert.Equal(new AlertEventDef(key, "critical", "client"), e);
            Assert.Contains(e, AlertEvents.Derived);
            Assert.False(AlertEvents.IsOptIn(key));
            Assert.False(AlertFields.IsOn(s, key));                               // a missing key is off
            AlertFields.SetOn(s, key, true);
            Assert.True(AlertFields.IsOn(s, key) && ClientWatch.IsOn(s, key));
            Assert.Equal(name, AlertHub.EventDisplayName(key));
        }
        Assert.Contains("(\"client_hung\",\"Client Not Responding\",\"critical\",", SourceText.Code("Views", "SettingsWindow.Panels2.cs"));
        Assert.Contains("(\"client_closed\",\"Client Closed Unexpectedly\",\"critical\",", SourceText.Code("Views", "SettingsWindow.Panels2.cs"));
        Assert.Equal("clientStops", HelpTopics.ForSetting("alerts.events.clientNote")!.Id);
    }

    /// <summary>Review Focus 3: the window of a crashed client is gone before its end is seen, and the dispatcher drops an
    /// alert for a character without a window. While its alert is raised, and only then, the character counts.</summary>
    [Fact]
    public void TheClosedAlert_GetsPastTheNoWindowGate_OnlyWhileItIsRaised()
    {
        string? closing = null;
        var targets = new AlertTargets { ActiveCharacters = () => ClientExits.WithClosing(Array.Empty<string>(), closing) };
        Assert.Equal(AlertOutcome.NoWindow, AlertDispatcher.Dispatch(new AppSettings(), targets, A, "client_closed", "critical"));
        closing = A;
        Assert.NotEqual(AlertOutcome.NoWindow, AlertDispatcher.Dispatch(new AppSettings(), targets, A, "client_closed", "critical"));

        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("ActiveCharacters = () => ClientExits.WithClosing(_thumbnailManager.GetActiveCharacterNames(), _closingCharacter),", app);
        Assert.Contains("private volatile string? _closingCharacter;", app);
        int raise = app.IndexOf("private void RaiseClosed(", StringComparison.Ordinal);
        var body = app[raise..app.IndexOf("\n    }", raise, StringComparison.Ordinal)];
        Assert.True(body.IndexOf("_closingCharacter = exit.Character;", StringComparison.Ordinal) < body.IndexOf("_stragglerAlerts!.Raise(", StringComparison.Ordinal));
        Assert.Contains("finally { _closingCharacter = null; }", body);
    }

    [Fact]
    public void App_RaisesThem_FromItsLook_AndHoldsNoProcessWhileClosedIsOff()
    {
        var app = SourceText.Code("App.xaml.cs");
        int probe = app.IndexOf("private void ProbeClients()", StringComparison.Ordinal);
        var p = app[probe..app.IndexOf("\n    }", probe, StringComparison.Ordinal)];
        Assert.Contains("foreach (var client in samples) _clientExits.Track(client.Pid, client.Character);", p);
        Assert.Contains("else _clientExits.Forget();", p);
        Assert.Contains("if (Interlocked.Exchange(ref _probing, 1) == 1) return;", p);  // one probe at a time: an overlapping one would prune a pid that never left
        Assert.Contains("finally { Volatile.Write(ref _probing, 0); }", p);
        int look = app.IndexOf("private void LookAtClients(", StringComparison.Ordinal);
        var l = app[look..app.IndexOf("\n    }", look, StringComparison.Ordinal)];
        Assert.Contains("_clientProbeWants = options.Wants(closedOn);", l);
        Assert.Contains("_stragglerAlerts.Raise(now, alert.Character, alert.EventKey, alert.Severity, alert.Text)", l);
        Assert.Contains("if (exit.Unexpected && exit.Character.Length > 0) RaiseClosed(now, exit);", l);
        Assert.Contains("private bool ClientEventOn(EveMultiPreview.Models.AppSettings s, string key) =>", app);
        Assert.Contains("_thumbnailManager.EndingClient += pid => _clientExits.EndedByMultiPreview(pid);", app);
        int exit = app.IndexOf("protected override void OnExit(", StringComparison.Ordinal);
        Assert.Contains("_clientExits.Forget();", app[exit..app.IndexOf("\n    }", exit, StringComparison.Ordinal)]);
    }

    /// <summary>IDEAS P117: the one wiring line gives the error log the pid and the Windows code only.</summary>
    [Fact]
    public void App_TellsTheErrorLog_OfAClientItCannotWatch_WithOnlyThePidAndTheCode()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("new(WindowsClientProcess.Open, (pid, error) => LogError(new InvalidOperationException(ClientExits.NotWatchableText(pid, error))));", app);
        Assert.Equal(1, app.Split("NotWatchableText(").Length - 1);
    }

    [Fact]
    public void CloseClient_TellsWhoEndedIt_BeforeTheEnd()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        int kill = manager.IndexOf("private void KillClient(IntPtr hwnd)", StringComparison.Ordinal);
        Assert.True(kill > 0, "KillClient is an instance method now");
        var body = manager[kill..manager.IndexOf("\n    }", kill, StringComparison.Ordinal)];
        Assert.True(body.IndexOf("EndingClient?.Invoke((int)pid);", StringComparison.Ordinal) < body.IndexOf("p.Kill();", StringComparison.Ordinal));
        // Task 5 review: an end Windows refused is taken back, so a later crash of that client is still told.
        int refused = body.IndexOf("if (ending) ClientEndRefused?.Invoke((int)pid);", StringComparison.Ordinal);
        Assert.True(refused > body.IndexOf("catch (Exception ex)", StringComparison.Ordinal), "the undo is in the catch");
        Assert.Contains("_thumbnailManager.ClientEndRefused += pid => _clientExits.NotEndedByMultiPreview(pid);", SourceText.Code("App.xaml.cs"));
    }

    /// <summary>IDEAS P117: the help says the error log is where an unwatchable client's process number goes, in the
    /// language's own name for that log (the title of the Error log card).</summary>
    [Fact]
    public void TheHelp_SaysWhereAnUnwatchableClientIsWritten()
    {
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            Assert.Contains(strings["L.S.app.diagnostics.errorLog"], strings["L.Help.alerts.events.clientStops.Body"],
                StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.AlertEvt.client_hung", "L.AlertEvt.client_closed", "L.S.alerts.events.clientNote",
        "L.Help.alerts.events.clientStops.Title", "L.Help.alerts.events.clientStops.Body");
}
