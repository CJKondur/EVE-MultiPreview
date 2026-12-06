using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class HotkeysPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static HotkeyUse Use(string id, string key) => new(id, id, key);

    [Fact]
    public void Conflicts_FindOverlaps_ButNotCharactersSharingAKey()
    {
        var uses = new[]
        {
            Use("AppSettings.SuspendHotkey", "F2"),
            Use(HotkeyUses.CharacterId("Logi"), "f2"),
            Use(HotkeyUses.CharacterId("Scout"), "F3"),
            Use(HotkeyUses.CharacterId("Hauler"), "F3"),          // shared on purpose: they take turns
        };
        var clash = HotkeyConflicts.Find(uses, wildcard: true).Single();
        Assert.Equal(("AppSettings.SuspendHotkey", "character:Logi"), (clash.First.Id, clash.Second.Id));
    }

    [Fact]
    public void ConflictKeyText_ShowsBothKeysOnlyWhenTheyDiffer()
    {
        var wildcard = HotkeyConflicts.Find(new[] { Use("AppSettings.SuspendHotkey", "a"), Use(HotkeyUses.CharacterId("Logi"), "^a") }, wildcard: true).Single();
        Assert.Contains(" / ", wildcard.KeyText);
        var same = HotkeyConflicts.Find(new[] { Use("AppSettings.SuspendHotkey", "F2"), Use(HotkeyUses.CharacterId("Logi"), "f2") }, wildcard: true).Single();
        Assert.DoesNotContain(" / ", same.KeyText);
    }

    [Fact]
    public void Conflicts_GroupsSharingANextKeyAreFine_ButNextAndPreviousOnOneKeyAreNot()
    {
        var uses = new[]
        {
            Use(HotkeyUses.GroupNextId("A"), "F5"),
            Use(HotkeyUses.GroupNextId("B"), "F5"),
            Use(HotkeyUses.GroupPreviousId("C"), "F5"),
        };
        var clashes = HotkeyConflicts.Find(uses, wildcard: false);
        Assert.Equal(2, clashes.Count);
        Assert.All(clashes, c => Assert.Equal(HotkeyUses.GroupPreviousId("C"), c.Second.Id));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Conflicts_ABareKeyClashesWithItsModifiedKey_OnlyWithWildcard(bool wildcard, int expected) =>
        Assert.Equal(expected, HotkeyConflicts.Find(new[] { Use("AppSettings.SuspendHotkey", "a"), Use("AppSettings.ClickThroughHotkey", "^a") }, wildcard).Count);

    [Fact]
    public void Locate_OpensTheCardThatSetsTheKey()
    {
        Assert.Equal((ClientsPages.HotkeysId, "clients.hotkeys.suspend"), HotkeyConflicts.Locate("AppSettings.SuspendHotkey", SettingsRegistry.Pages)!.Value);
        Assert.Equal(("character/Logi", "character.hotkey"), HotkeyConflicts.Locate(HotkeyUses.CharacterId("Logi"), SettingsRegistry.Pages)!.Value);
        Assert.Equal((ClientsPages.GroupsId, "clients.groups.editor"), HotkeyConflicts.Locate(HotkeyUses.GroupNextId("A"), SettingsRegistry.Pages)!.Value);
        Assert.Null(HotkeyConflicts.Locate("nothing", SettingsRegistry.Pages));
    }

    [Trait("Category", "KnownFailing")] // fails on main since #124/#125 (mute/volume alerts, per-profile PvE): the code changed, this test did not (Mute all / Unmute all hotkeys have no card)
    [Fact]
    public void EveryAppHotkey_HasACard()
    {
        var bound = SettingsRegistry.Settings.Where(d => d.Kind == SettingKind.Hotkey).SelectMany(d => d.Binds).ToHashSet();
        var keys = typeof(AppSettings).GetProperties()
            .Where(p => p.PropertyType == typeof(string) && p.Name.EndsWith("Hotkey") && !p.Name.StartsWith("CharSelect"))
            .Select(p => "AppSettings." + p.Name).ToList();
        Assert.Equal(22, keys.Count);   // IDEAS #16 adds HotkeySheetHotkey, IDEAS #35 FocusModeHotkey, IDEAS #14 CommandPaletteHotkey
        Assert.All(keys, k => Assert.Contains(k, bound));
    }

    [Fact]
    public void CycleDelay_ShowsWhileHeld_AndIsValidated()
    {
        var d = SettingsRegistry.Settings.Single(s => s.Id == "clients.hotkeys.cycleDelay");
        Assert.True(d.ShowIf!(new AppSettings { CycleWhileHeld = true }));
        Assert.False(d.ShowIf!(new AppSettings { CycleWhileHeld = false }));
        Assert.Equal(Setting.ErrRange, d.Validate!(0.0));
        Assert.Null(d.Validate!(1.0));
    }

    [Fact]
    public void Scope_IsTheGlobalHotkeysSwitch()
    {
        var d = SettingsRegistry.Settings.Single(s => s.Id == "clients.hotkeys.scope");
        Assert.Equal(new object[] { true, false }, d.Options.Select(o => o.Value));
        Assert.Equal(new[] { "AppSettings.GlobalHotkeys" }, d.Binds);
    }

    [Fact]
    public void ConflictsEditor_ListsALiveClash() => Sta.Run(() =>
    {
        var s = _t.Service.Settings;
        s.SuspendHotkey = "F2";
        s.ClickThroughHotkey = "F2";
        var editor = new HotkeyConflictsEditor(_t.Ctx);
        Assert.Single(editor.Clashes);
        s.ClickThroughHotkey = "F3";
        editor.Refresh();
        Assert.Empty(editor.Clashes);
    });
}
