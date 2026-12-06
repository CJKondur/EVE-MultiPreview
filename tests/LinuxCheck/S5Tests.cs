using Avalonia;
using EveMultiPreview.Linux;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.LinuxChecks;

/// <summary>S5: the old Linux settings window is gone, and the pure parts of what was ported after it.</summary>
public sealed class S5Tests
{
    [Fact]
    public void TheOldWindowIsGone_AndItsPagesWithIt()
    {
        var asm = typeof(SharedSettingsWindow).Assembly;
        Assert.Null(asm.GetType("EveMultiPreview.Linux.SettingsWindow"));
        Assert.Null(asm.GetType("EveMultiPreview.Linux.SettingsPages"));
        var editors = asm.GetType("EveMultiPreview.Linux.SettingsEditors")!;
        foreach (var page in new[] { "General", "Thumbnails", "Characters", "Groups", "Crops", "Hotkeys", "Alerts" })
            Assert.Null(editors.GetMethod(page, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, Type.EmptyTypes));
    }

    [Fact]
    public void TheNewEditorsAreMapped()
    {
        foreach (var id in new[] { EditorIds.CustomRulesEditor, EditorIds.GroupAlertsEditor, EditorIds.GroupSoundsEditor })
            Assert.Contains(id, LinuxEditors.Ids);
    }

    [Fact]
    public void TheHubWindowCardsAreWindowsOnly()
    {
        foreach (var id in new[] { "alerts.hub.direction", "alerts.hub.autoHide", "alerts.hub.autoHideAfter", "alerts.hub.positionRow" })
            Assert.Equal(LinuxSupport.Support.WindowsOnly, LinuxSupport.Items[id]);
    }

    [Theory]
    [InlineData(100, 104, 5, 104)]    // within range: snaps
    [InlineData(100, 106, 5, 100)]    // out of range: stays
    [InlineData(100, 98, 5, 98)]      // the nearer of two
    public void SnapAxisTakesTheNearestWithinRange(int current, int candidate, int range, int expected) =>
        Assert.Equal(expected, Previews.SnapAxis(current, new[] { candidate, current + 50 }, range));

    [Fact]
    public void AConfinedDragStaysInTheWorkArea()
    {
        var area = new PixelRect(0, 0, 1920, 1040);
        Assert.Equal(new PixelPoint(0, 0), ThumbnailWindow.Confined(new PixelPoint(-50, -10), area, 300, 200));
        Assert.Equal(new PixelPoint(1620, 840), ThumbnailWindow.Confined(new PixelPoint(1900, 1000), area, 300, 200));
        Assert.Equal(new PixelPoint(500, 400), ThumbnailWindow.Confined(new PixelPoint(500, 400), area, 300, 200));
        Assert.Equal(new PixelPoint(5000, -9), ThumbnailWindow.Confined(new PixelPoint(5000, -9), null, 300, 200));
    }

    /// <summary>The help topics Linux words its own way resolve in every language and differ from the Windows text.</summary>
    [Fact]
    public void LinuxHelpOverridesExistInNineLanguages()
    {
        var keys = new[] { "L.Help.alerts.hub.Intro", "L.Help.alerts.hub.hub.Body", "L.Help.character.clients.Body", "L.Help.thumbs.text.clientState.Body",
            "L.Help.alerts.sounds.speech.Body", "L.Help.app.general.keepAwake.Body", "L.Help.alerts.events.clientStops.Body", "L.Help.app.general.language.Body",
            "L.Help.app.general.Intro", "L.Help.app.general.startup.Title", "L.Help.app.general.startup.Body", "L.Help.alerts.look.severity.Body",
            "L.Help.clients.characters.clicks.Body" };
        foreach (var key in keys)
        {
            var linux = LinuxSupport.Key(key);
            Assert.NotEqual(key, linux);
            Assert.True(linux.StartsWith("L.Linux.", StringComparison.Ordinal) || linux.StartsWith("L.S.", StringComparison.Ordinal), linux);
            Assert.NotEqual(Services.LocalizationService.EnglishText(key), Services.LocalizationService.EnglishText(linux));
        }
    }

    /// <summary>A lock that ends at once is asked for once, not every tick; it is asked again after "wanted" went off and on.</summary>
    [Fact]
    public void KeepAwakeDoesNotRespawnALockThatEndsAtOnce()
    {
        int starts = 0;
        var quit = OperatingSystem.IsWindows() ? new[] { "/c", "exit", "0" } : new[] { "-c", "exit 0" };
        var awake = new LinuxKeepAwake(() =>
        {
            starts++;
            var info = new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsWindows() ? "cmd" : "/bin/sh") { UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in quit) info.ArgumentList.Add(a);
            return info;
        });
        awake.Follow(true);
        Assert.Equal(1, starts);
        for (int i = 0; i < 20; i++) { Thread.Sleep(100); awake.Follow(true); }
        Assert.Equal(1, starts);
        awake.Follow(false);
        awake.Follow(true);
        Assert.Equal(2, starts);
        awake.Dispose();
    }
}
