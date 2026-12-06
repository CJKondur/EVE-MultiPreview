using System.Linq;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using EveMultiPreview.SettingsUi;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;

namespace EveMultiPreview.Tests;

/// <summary>A name the player or the game chose, shown on a button, a check box or a menu item, is shown as it is: most looks
/// read a string "Content" for "_" access-key markers, which ate the underscore of an EVE profile ("settings_Default" was
/// shown "settingsDefault") and took Alt+D for it.</summary>
public class ShellRenderVerbatimTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    [Theory]
    [InlineData("windows11")]
    [InlineData("classic")]
    [InlineData("terminal")]
    public void AnEveProfileCalledSettingsDefault_ShowsItsUnderscore_AndTakesNoAccessKey(string look) => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: look == "windows11" ? null : UiStyles.Find(look));
        h.Open("tools.eve", pumpMs: 150);
        var rows = SurfaceHarness.Descendants(h.Root).OfType<ToggleButton>()
            .Where(b => b.Content is TextBlock t && t.Text.StartsWith("settings_Default")).ToList();
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            Assert.Contains("settings_Default", ((TextBlock)row.Content).Text);
            Assert.Equal(((TextBlock)row.Content).Text, UIElementAutomationPeer.CreatePeerForElement(row)!.GetName());   // read aloud as it is shown
            Assert.Empty(SurfaceHarness.Descendants(row).OfType<AccessText>());   // nothing in it reads a "_" as a key
        }
        // What is shown is the whole name: no text on the page shows it without its underscore.
        Assert.DoesNotContain(SurfaceHarness.Texts(h.Root), t => t.Text.StartsWith("settingsDefault"));
    });
}
