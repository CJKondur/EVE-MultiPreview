using System.Collections.Generic;
using System.Linq;
using System.Windows.Automation.Peers;
using System.Windows.Data;
using EveMultiPreview.SettingsUi;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P105 (plan S5): a section folded while it holds an error says so to a screen reader (its fold's item
/// status) and shows it by a shape with words, not by a red square only (Capsule).</summary>
public class FoldedErrorTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    [Fact]
    public void AFoldWithAnError_SaysSoAsItsStatus() => Sta.Run(() =>
    {
        var fold = new FoldToggle();
        fold.Resources["L.S.Section.HasError"] = "Fixture: an error here";
        var peer = UIElementAutomationPeer.CreatePeerForElement(fold)!;
        Assert.Equal("", peer.GetItemStatus());
        fold.HasError = true;
        Assert.Equal("Fixture: an error here", peer.GetItemStatus());
        fold.HasError = false;
        Assert.Equal("", peer.GetItemStatus());
    });

    /// <summary>A sighted keyboard user on the fold gets the words too (its tool tip, while the error stands), and a change of
    /// language while the error stands is told as a change of status (Task 7 review).</summary>
    [Fact]
    public void AFoldsWords_AreItsToolTip_AndFollowALanguageSwitch() => Sta.Run(() =>
    {
        var fold = new FoldToggle();
        fold.Resources["L.S.Section.HasError"] = "Fixture: an error here";
        var peer = UIElementAutomationPeer.CreatePeerForElement(fold)!;
        var told = new List<(string, string)>();
        fold.StatusChanged += (was, now) => told.Add((was, now));
        Assert.Null(fold.ToolTip);
        fold.HasError = true;
        Assert.Equal("Fixture: an error here", fold.ToolTip);
        fold.Resources["L.S.Section.HasError"] = "Fixture: ein Fehler hier";   // the window's language changes
        Assert.Equal("Fixture: ein Fehler hier", peer.GetItemStatus());
        Assert.Equal("Fixture: ein Fehler hier", fold.ToolTip);
        Assert.Equal(new[] { ("", "Fixture: an error here"), ("Fixture: an error here", "Fixture: ein Fehler hier") }, told);
        fold.HasError = false;
        Assert.Null(fold.ToolTip);
        fold.Resources["L.S.Section.HasError"] = "Fixture: an error here";   // no error: nothing to tell
        Assert.Equal(3, told.Count);
    });

    [Fact]
    public void Capsule_TheErrorMark_IsASignWithWords_AndTheFoldFollowsItsSection() => Sta.Run(() =>
    {
        using var eve = new TempDir();
        ShellHarness.ShowEverything(_t.Service.Settings, eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Capsule);
        h.Open("alerts.events", pumpMs: 200);   // a page with a number box
        var fold = SurfaceHarness.Descendants(h.Root).OfType<FoldToggle>().First(f => f.IsVisible);
        Assert.Equal("HasError", BindingOperations.GetBinding(fold, FoldToggle.HasErrorProperty)?.Path.Path);
        var mark = Assert.IsAssignableFrom<W.TextBlock>(fold.Template.FindName("ErrorMark", fold));
        Assert.Equal("\uE7BA", mark.Text);
        Assert.IsType<DecorativeText>(mark);
        Assert.Equal(ShellHarness.English()["L.S.Section.HasError"], mark.ToolTip);
        Assert.NotEqual(System.Windows.Visibility.Visible, mark.Visibility);

        // With an error in a row (Task 7 review): the mark shows, on the folded section too, and the fold has the words.
        var section = h.Shell.Vm.Current!.Sections.First(s => s.IsVisible && s.Items.OfType<SettingVM>().Any(i => i.Kind == SettingKind.Number && i.IsVisible));
        var withError = SurfaceHarness.Descendants(h.Root).OfType<FoldToggle>().Single(f => f.DataContext == section);
        var row = section.Items.OfType<SettingVM>().First(i => i.Kind == SettingKind.Number && i.IsVisible);
        try
        {
            row.Text = "fast";
            section.IsOpen = false;
            h.Root.UpdateLayout();
            Assert.True(section.HasError);
            var shown = Assert.IsAssignableFrom<W.TextBlock>(withError.Template.FindName("ErrorMark", withError));
            Assert.Equal(System.Windows.Visibility.Visible, shown.Visibility);
            Assert.Equal(ShellHarness.English()["L.S.Section.HasError"], withError.ToolTip);
        }
        finally { row.Refresh(); }
    });
}
