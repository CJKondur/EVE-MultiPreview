using System.Linq;
using System.Windows.Controls;
using EveMultiPreview.SettingsUi;
using Button = System.Windows.Controls.Button;

namespace EveMultiPreview.Tests;

/// <summary>Plan 38 Task 6, a desk check: App › General's "Commands for buttons" card is on the page whether commands are on or
/// off, with "Make Stream Deck buttons" on it; only the list under it waits for the switch. Saves snapshots/ pictures of the
/// page both ways. Nothing is clicked: the real folder writer and Explorer are never reached.</summary>
public class ShellRenderCommandCardTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    [Theory]
    [InlineData(false, "command-card-commands-off")]
    [InlineData(true, "command-card-commands-on")]
    public void TheCard_ShowsItsButton_AndTheListOnlyWhileCommandsAreOn(bool commandsOn, string snapshot) => Sta.Run(() =>
    {
        _t.Service.Settings.AcceptCommands = commandsOn;
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open("app.general", pumpMs: 150);
        var editor = SurfaceHarness.Descendants(h.Root).OfType<CommandButtonsEditor>().Single();
        Assert.True(editor.IsVisible);
        var buttons = SurfaceHarness.Descendants(editor).OfType<Button>().Where(b => b.IsVisible).ToList();
        Assert.Contains(buttons, b => AccessKeys.Strip(b.Content is AccessText a ? a.Text : "").Contains("Stream Deck"));
        Assert.Equal(commandsOn, buttons.Any(b => b.Content is AccessText a && AccessKeys.Strip(a.Text).StartsWith("Copy")));
        Assert.Equal(commandsOn, editor.ListIsShown);
        h.SaveFullPage(snapshot);
    });
}
