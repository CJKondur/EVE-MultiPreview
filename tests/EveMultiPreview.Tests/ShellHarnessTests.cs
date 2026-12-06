using System.Linq;
using System.Windows.Controls;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Button = System.Windows.Controls.Button;

namespace EveMultiPreview.Tests;

/// <summary>ShellHarness.ShowEverything is the settings that AccessibilityTests, LocalizedLayoutTests and the
/// snapshots open every page with. A card it leaves hidden is looked at by none of them: its screen-reader name and
/// its fit in nine languages are then nobody's test (T3-M9, T5-m11, T6-m9: the cards behind "Speak alerts", "Windows
/// notifications" and "Enlarge on alert" were hidden so).</summary>
public class ShellHarnessTests : IDisposable
{
    private readonly TempDir _eve = new();
    public void Dispose() => _eve.Dispose();

    private static Func<AppSettings, bool>? ShowIfOf(PageItem item) => item switch
    {
        SettingItem card => card.Setting.ShowIf,
        ActionRow row => row.ShowIf,
        InfoItem info => info.ShowIf,
        EditorItem editor => editor.ShowIf,
        _ => null,
    };

    [Fact]
    public void ShowEverything_LeavesNoCardOfTheAlertsPagesHidden()
    {
        var s = new AppSettings();
        ShellHarness.ShowEverything(s, _eve.Path);
        var hidden = AlertsPages.All.SelectMany(page => page.Sections).SelectMany(section => section.Items)
            .Where(item => ShowIfOf(item)?.Invoke(s) == false).Select(item => item.Id).ToArray();

        // One switch does not hide cards but swaps them: "Quiet time per severity" shows these four in place of the one
        // quiet time on the Events page. Both sides can't be shown at once; the harness shows the one-quiet-time side.
        Assert.Equal(new[] { "alerts.events.repeatBySeverity", "alerts.look.waitCritical", "alerts.look.waitWarning", "alerts.look.waitInfo" }, hidden);
    }

    /// <summary>T8-m2: the harness had a group, but no choice and no rule of the player's own, so the page tests never
    /// rendered the Clear button of the group-alerts card, its warning or a rule's row, and there was no group that
    /// has choices to note on Clients › Groups and under the event table. It has them now, and this holds that they
    /// are on the pages those tests open.</summary>
    [Fact]
    public void ShowEverything_ShowsTheGroupAlertsCardWithClearAWarningAndARulesRow_AndTheNoteOfAGroupWithChoices() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        ShellHarness.ShowEverything(t.Service.Settings, _eve.Path, t.Service.ConfigDirectory);
        using var h = new ShellHarness(t.Service, ShellHarness.English());
        h.Open(AlertsPages.EventsId);
        var card = (GroupAlertsEditor)((EditorVM)h.Shell.Vm.Current!.Find(GroupAlertsEditor.ItemId)!).Element;
        Assert.Equal("Mining crew", card.Selected);                                  // the group the card opens on
        Assert.Contains(SurfaceHarness.Descendants(card).OfType<Button>(), button => button.IsVisible && ButtonKeys.Of(button) == "L.S.GroupAlerts.Clear");
        Assert.NotEmpty(card.Overridden);
        Assert.Contains(SurfaceHarness.Texts(card), text => text.Text == card.WarningLine && text.IsVisible);
        Assert.Equal(ShellHarness.RuleOfTheHarness.AlertType, card.Keys.Single(CustomAlertTypes.IsCustom));     // the rule's row
        Assert.False(card.Choice(ShellHarness.RuleOfTheHarness.AlertType));
        var table = (EventTableEditor)((EditorVM)h.Shell.Vm.Current!.Find(AlertsPages.EventTableId)!).Element;
        Assert.NotEqual("", table.GroupsNote);
        Assert.Contains(SurfaceHarness.Texts(table), text => text.Text == table.GroupsNote && text.IsVisible);

        h.Open(ClientsPages.GroupsId);
        string note = GroupAlertsEditor.Note(t.Service.Settings, "Mining crew");
        Assert.NotEqual("", note);
        Assert.Contains(SurfaceHarness.Texts(h.Root), text => text.Text == note && text.IsVisible);
    });
}
