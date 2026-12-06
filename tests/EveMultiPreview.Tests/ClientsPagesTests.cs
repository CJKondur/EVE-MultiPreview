using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class ClientsPagesTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);

    [Fact]
    public void GroupBorders_ClaimBothOldSwitches_AndRepaint()
    {
        var d = Find("clients.groups.showBorders");
        Assert.Equal(new[] { "AppSettings.ShowAllColoredBorders" }, d.Binds);
        Assert.Equal(ApplyScope.Thumbnails, d.Apply);
        Assert.Contains("ChkShowGroupBorders", d.Replaces);
        Assert.Contains("ChkShowAllBorders", d.Replaces);
    }

    [Fact]
    public void GroupKeys_AreHotkeyUses()
    {
        var s = _t.Service.Settings;
        s.HotkeyGroups["Logi"] = new HotkeyGroup { ForwardsHotkey = "F1", BackwardsHotkey = "" };
        var uses = HotkeyUses.All(s, SettingsRegistry.Settings).ToList();
        Assert.Contains(uses, u => u.Id == HotkeyUses.GroupNextId("Logi") && u.Hotkey == "F1");
        Assert.DoesNotContain(uses, u => u.Id == HotkeyUses.GroupPreviousId("Logi"));   // no key, no use
    }

    [Fact]
    public void GroupsEditor_DeleteAsksWithLabelledButtons() => Sta.Run(() =>
    {
        var s = _t.Service.Settings;
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Fleet", Members = { "A" } });
        s.HotkeyGroups["Fleet"] = new HotkeyGroup { Characters = { "A" } };
        var editor = new GroupsEditor(_t.Ctx);
        _t.Host.ChoiceAnswer = null;                       // Cancel: nothing happens
        editor.Delete(editor.Groups.Single());
        Assert.Equal(("L.S.Groups.DeleteEverywhere", "L.S.Groups.DeleteKeysOnly"), _t.Host.ChoiceButtons.Single());   // keys: no Application in tests
        Assert.Equal(SafeAnswer.Cancel, _t.Host.ChoiceSafe.Single());                                                   // P92: both answers delete, so Cancel is the default
        Assert.DoesNotContain("Yes:", TestStrings.English()["L.S.Groups.DeleteBoth"]);                                  // the body names the buttons, not Yes/No
        Assert.Single(s.ThumbnailGroups);
        _t.Host.ChoiceAnswer = false;                      // No: only this profile's keys
        editor.Delete(editor.Groups.Single());
        Assert.Single(s.ThumbnailGroups);
        Assert.Empty(s.HotkeyGroups);
        Assert.True(_t.Timer.Armed);
    });
}
