using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #35: focus mode's key (unbound), its group ("" = the group of the client you are in) and its alerts
/// switch (on), on Clients › Groups › Focus mode.</summary>
public class FocusModeKeysTests
{
    [Fact]
    public void TheThreeKeys_HaveTheirDefaults_TheirCards_AndAnOlderFileLoadsThem()
    {
        var s = new AppSettings();
        Assert.Equal(("", "", true), (s.FocusModeHotkey, s.FocusModeGroup, s.FocusModeShowAlerts));
        foreach (var (id, kind, bind) in new[]
                 {
                     ("clients.groups.focusKey", SettingKind.Hotkey, "AppSettings.FocusModeHotkey"),
                     ("clients.groups.focusAlerts", SettingKind.Toggle, "AppSettings.FocusModeShowAlerts"),
                 })
        {
            var card = SettingsRegistry.Settings.Single(d => d.Id == id);
            Assert.Equal((kind, bind), (card.Kind, card.Binds.Single()));
        }
        var editor = SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == FocusGroupEditor.ItemId);
        Assert.Equal(new[] { "AppSettings.FocusModeGroup" }, editor.Binds);
        foreach (var id in new[] { "clients.groups.focusKey", FocusGroupEditor.ItemId, "clients.groups.focusAlerts" })
        {
            Assert.Equal(ClientsPages.GroupsId, SettingsRegistry.PageOf(id)!.Id);
            var topic = HelpTopics.ForSetting(id)!;
            Assert.Equal((ClientsPages.GroupsId, "focus"), (topic.PageId, topic.Id));
        }
        NewKeys.OlderFileLoads("FocusModeHotkey", x => x.FocusModeHotkey, "", x => x.FocusModeHotkey = "^F11", "^F11");
        NewKeys.OlderFileLoads("FocusModeGroup", x => x.FocusModeGroup, "", x => x.FocusModeGroup = "Logi", "Logi");
        NewKeys.OlderFileLoads("FocusModeShowAlerts", x => x.FocusModeShowAlerts, true, x => x.FocusModeShowAlerts = false, false);
    }

    [Fact]
    public void TheGroupPicker_ListsTheGroups_AndWritesOnlyItsKey() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Miners", Members = { "Fixture Alpha" } });
        s.HotkeyGroups["Logi"] = new HotkeyGroup { Characters = { "Fixture Charlie" } };
        var editor = new FocusGroupEditor(t.Ctx);
        Assert.Equal(new[] { "Miners", "Logi" }, editor.Names);
        Assert.Equal(0, editor.List.SelectedIndex);                                       // the group of the client you are in
        Assert.Equal(SettingsContext.Str("L.S.Opt.FocusActiveGroup"), editor.List.Items[0]);
        Assert.False(t.Timer.Armed);                                                       // building it writes nothing
        editor.Choose(2);
        Assert.Equal("Logi", s.FocusModeGroup);
        t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, t.Calls);
        s.HotkeyGroups.Remove("Logi");
        editor.Refresh();
        Assert.Equal(new[] { "Miners", "Logi" }, editor.Names);                            // a name no group has any more stays in view
        Assert.Equal(2, editor.List.SelectedIndex);
        editor.Choose(0);
        Assert.Equal("", s.FocusModeGroup);
    });

    [Fact]
    public void TheKey_IsRegisteredWithTheOthers_SwitchesNoClient_AndTheOldWindowKnowsIt()
    {
        var code = File.ReadAllText(RepoPaths.File("Services", "HotkeyService.cs")).Replace("\r\n", "\n");
        Assert.Contains("StoreAhkHotkey(settings.FocusModeHotkey, () =>\n        {\n            if (_suspended) return;\n            FocusModeToggled?.Invoke();\n        });", code);
        Assert.DoesNotContain("RegisterCycleKeyIgnore(settings.FocusModeHotkey)", code);
        Assert.Contains("public event Action? FocusModeToggled;", code);
        var old = SourceText.Code("Views", "SettingsWindow.Panels2.cs");
        var en = TestStrings.English();
        Assert.Contains($"Add(EveMultiPreview.Services.LocalizationService.Str(\"L.S.clients.groups.focusKey\", \"{en["L.S.clients.groups.focusKey"]}\"), S.FocusModeHotkey);", old);
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.S.Sec.clients.groups.focus", "L.S.clients.groups.focusKey", "L.S.clients.groups.focusKey.Desc",
        "L.S.clients.groups.focusGroup", "L.S.clients.groups.focusGroup.Desc", "L.S.Opt.FocusActiveGroup",
        "L.S.clients.groups.focusAlerts", "L.S.clients.groups.focusAlerts.Desc",
        "L.Help.clients.groups.focus.Title", "L.Help.clients.groups.focus.Body");
}
