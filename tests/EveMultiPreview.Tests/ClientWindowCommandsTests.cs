using System.Linq;
using EveMultiPreview.Interop;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Plan 38, --minimize-clients and --restore-clients: which show command each EVE client gets. Neither command
/// may activate a window or bring anything to the front, so a button that minimises or restores every client leaves the
/// player's foreground window where it was; and neither sends input (ShowWindowAsync only). Nothing here touches a real window.</summary>
public class ClientWindowCommandsTests
{
    private static readonly IntPtr A = new(0x1001), B = new(0x1002), C = new(0x1003), D = new(0x1004);

    private static string Body(string code, string signature)
    {
        int at = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, signature);
        return code[at..code.IndexOf("\n    }", at, StringComparison.Ordinal)];
    }

    [Fact]
    public void ClientWindowCommands_MinimiseSkipsIconic_RestoreTouchesOnlyIconic_AndNeverActivates()
    {
        var clients = new[] { (A, false), (B, true), (C, false), (D, true) };

        var minimise = ThumbnailManager.ClientWindowCommands(clients, minimize: true);
        Assert.Equal(new[] { (A, User32.SW_FORCEMINIMIZE), (C, User32.SW_FORCEMINIMIZE) }, minimise);

        var restore = ThumbnailManager.ClientWindowCommands(clients, minimize: false);
        Assert.Equal(new[] { (B, User32.SW_SHOWNOACTIVATE), (D, User32.SW_SHOWNOACTIVATE) }, restore);

        // nothing that activates a window or changes its size appears: no SW_RESTORE, SW_SHOW, SW_MAXIMIZE, SW_SHOWNORMAL, SW_MINIMIZE
        var all = minimise.Concat(restore).Select(c => c.Show).ToHashSet();
        Assert.Equal(new HashSet<int> { User32.SW_FORCEMINIMIZE, User32.SW_SHOWNOACTIVATE }, all);
        Assert.DoesNotContain(User32.SW_RESTORE, all);
        Assert.DoesNotContain(User32.SW_SHOW, all);
        Assert.DoesNotContain(User32.SW_MAXIMIZE, all);
    }

    [Fact]
    public void ClientWindowCommands_NoClients_OrAllAlreadyThere_IsNothing()
    {
        Assert.Empty(ThumbnailManager.ClientWindowCommands(Array.Empty<(IntPtr, bool)>(), minimize: true));
        Assert.Empty(ThumbnailManager.ClientWindowCommands(Array.Empty<(IntPtr, bool)>(), minimize: false));
        Assert.Empty(ThumbnailManager.ClientWindowCommands(new[] { (A, true), (B, true) }, minimize: true));      // all minimised already
        Assert.Empty(ThumbnailManager.ClientWindowCommands(new[] { (A, false), (B, false) }, minimize: false));   // none to restore
    }

    /// <summary>A minimise leaves alone a login-screen / character-less window ("" or "EVE") and a character on the profile's
    /// don't-minimize list (case ignored): the rule of "minimise the other clients", shared.</summary>
    [Fact]
    public void MinimizableClient_LeavesLoginScreensAndNeverMinimiseCharactersAlone()
    {
        var never = new[] { "Fixture Alpha" };
        Assert.False(ThumbnailManager.MinimizableClient("Fixture Alpha", never));
        Assert.False(ThumbnailManager.MinimizableClient("fixture ALPHA", never));        // case ignored
        Assert.True(ThumbnailManager.MinimizableClient("Fixture Bravo Two", never));
        Assert.True(ThumbnailManager.MinimizableClient("Fixture Alpha", Array.Empty<string>()));
        Assert.False(ThumbnailManager.MinimizableClient("", Array.Empty<string>()));      // character select
        Assert.False(ThumbnailManager.MinimizableClient(null, Array.Empty<string>()));
        Assert.False(ThumbnailManager.MinimizableClient("EVE", Array.Empty<string>()));   // the login window's title
    }

    /// <summary>The one body both public methods go through: it filters a minimise with MinimizableClient on the profile's
    /// DontMinimizeClients (a restore is not filtered), hands the list to ClientWindowCommands, and touches windows through
    /// ShowWindowAsync only. "Minimise the other clients" uses the same predicate, so the two cannot drift.</summary>
    [Fact]
    public void BothMethods_GoThroughOneBody_ThatFiltersAMinimise_AndUsesShowWindowAsyncOnly()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        Assert.Contains("public void MinimizeAllClients() => ApplyClientWindowCommands(minimize: true);", manager);
        Assert.Contains("public void RestoreAllClients() => ApplyClientWindowCommands(minimize: false);", manager);
        var body = Body(manager, "private void ApplyClientWindowCommands(bool minimize)");
        Assert.Contains("_settings.CurrentProfile.DontMinimizeClients", body);
        Assert.Contains("!minimize || MinimizableClient(kv.Value.CharacterName, dontMinimize)", body);
        Assert.Contains("ClientWindowCommands(clients, minimize)", body);
        Assert.Contains("Interop.User32.IsIconic(", body);
        Assert.Contains("Interop.User32.ShowWindowAsync(", body);
        foreach (var banned in new[] { "ActivateWindow", "SetForegroundWindow", "SetWindowPos", "BringWindowToTop", "SetFocus", "SW_RESTORE", "SW_SHOW)", "SW_MAXIMIZE", "InjectVirtualKey", "PostMessage" })
            Assert.DoesNotContain(banned, body);
        // the older sweep reads the same predicate instead of a copy of it
        Assert.Contains("if (!MinimizableClient(thumb.CharacterName, dontMinimize)) continue;", Body(manager, "private void MinimizeInactiveClients(IntPtr activeHwnd)"));
    }

    [Fact]
    public void RunCommand_HandsTheTwoMethodsToTheRunner()
    {
        var app = SourceText.Code("App.xaml.cs");
        var run = Body(app, "private RemoteOutcome RunCommand(RemoteCommand command)");
        Assert.Contains("MinimizeClients = thumbnails.MinimizeAllClients,", run);
        Assert.Contains("RestoreClients = thumbnails.RestoreAllClients,", run);
    }
}
