using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class CharactersPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;
    private Profile P => CharacterDirectory.Current(S);

    [Fact]
    public void SetHotkey_CreatesForAKey_ClearingKeepsTheEntry()
    {
        CharacterStores.SetHotkey(S, "Logi", "");
        Assert.False(P.Hotkeys.ContainsKey("Logi"));          // clearing never creates
        CharacterStores.SetHotkey(S, "Logi", "F1");
        Assert.Equal("F1", P.Hotkeys["Logi"].Key);
        CharacterStores.SetHotkey(S, "Logi", "");
        Assert.Equal("", P.Hotkeys["Logi"].Key);              // still listed, no key
        Assert.Equal("", CharacterStores.HotkeyOf(S, "Nobody"));
    }

    [Fact]
    public void CaptureHotkey_UsesTheCharactersUseId_AndOnlySaves()
    {
        _t.Host.HotkeyAnswer = "^F2";
        Assert.True(CharacterStores.CaptureHotkey(_t.Ctx, "Logi"));
        Assert.Equal(new[] { HotkeyUses.CharacterId("Logi") }, _t.Host.Captures);
        Assert.Equal("^F2", P.Hotkeys["Logi"].Key);
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, _t.Calls);   // App re-registers hotkeys on Applied
    }

    [Fact]
    public void Shown_StoresZeroOrOne_AndOnlySaves()
    {
        Assert.True(CharacterStores.IsShown(S, "Logi"));      // missing = shown
        CharacterStores.SetShown(_t.Ctx, "Logi", false);
        Assert.Equal(1, S.ThumbnailVisibility["Logi"]);
        CharacterStores.SetShown(_t.Ctx, "Logi", true);
        Assert.Equal(0, S.ThumbnailVisibility["Logi"]);
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, _t.Calls);   // never "thumbnails": no full re-apply (#50, #51)
    }

    [Fact]
    public void AddRunning_AddsAnEmptyKeyOncePerCharacter()
    {
        P.Hotkeys["logi"] = new HotkeyBinding { Key = "F1" };
        Assert.Equal(1, CharacterStores.AddRunning(S, new[] { "Logi", "Scout" }));
        Assert.Equal("", P.Hotkeys["Scout"].Key);
        Assert.Equal("F1", P.Hotkeys["logi"].Key);
        Assert.Equal(0, CharacterStores.AddRunning(S, new[] { "Scout" }));
        Assert.True(CharacterStores.Add(S, " Hauler "));
        Assert.True(P.Hotkeys.ContainsKey("Hauler"));
        Assert.False(CharacterStores.Add(S, "HAULER"));
    }

    [Fact]
    public void Cycle_IsUnknownWithoutAThumbnailManager() => Assert.Null(CharacterStores.IsInCycle(_t.Ctx, "Logi"));

    [Fact]
    public void GroupsOf_ListsTheMergedGroupsWithTheCharacter()
    {
        S.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Logi wing", Members = { "logi" } });
        S.HotkeyGroups["Fleet"] = new HotkeyGroup { Characters = { "Logi" } };
        Assert.Equal(new[] { "Logi wing", "Fleet" }, CharacterStores.GroupsOf(S, "Logi"));
    }

    [Fact]
    public void CharacterKeys_AreHotkeyUses_AndSharedKeysClash()
    {
        P.Hotkeys["Logi"] = new HotkeyBinding { Key = "F1" };
        P.Hotkeys["Scout"] = new HotkeyBinding { Key = "f1" };
        var clashes = HotkeyUses.Clashes(S, SettingsRegistry.Settings, "F1", HotkeyUses.CharacterId("Logi"));
        Assert.Equal(new[] { HotkeyUses.CharacterId("Scout") }, clashes.Select(c => c.Id));   // listed, "they will share the key"
    }

    [Fact]
    public void SearchEntries_OpenTheCharacterPage()
    {
        var strings = new Dictionary<string, string> { ["L.S.Nav.Clients"] = "Clients", ["L.S.Page.clients.characters"] = "Characters" };
        var entry = CharacterStores.SearchEntries(new[] { "Logi" }, k => strings.GetValueOrDefault(k, "")).Single();
        Assert.Equal((SearchKind.Character, "Logi", "Clients › Characters", "character/Logi"), (entry.Kind, entry.Text, entry.Path, entry.PageId));
        var index = SearchIndex.Build(new PageDef[0], new HelpTopic[0], _ => "", _ => "", new[] { entry });
        Assert.Equal("character/Logi", SearchIndex.Query(index, "log").Single().PageId);
    }

    [Fact]
    public void Table_ListsKnownCharacters() => Sta.Run(() =>
    {
        P.Hotkeys["Logi"] = new HotkeyBinding { Key = "F1" };
        S.ThumbnailVisibility["Scout"] = 1;
        var editor = new CharactersEditor(_t.Ctx);
        Assert.Equal(new[] { "Logi", "Scout" }, editor.Names);
        Assert.False(_t.Timer.Armed);                          // building the table writes nothing
    });

    [Fact]
    public void Poll_RedrawsWhenARowChangesBehindTheEditorsBack() => Sta.Run(() =>
    {
        P.Hotkeys["Logi"] = new HotkeyBinding { Key = "F1" };
        var editor = new CharactersEditor(_t.Ctx);
        Assert.False(editor.RefreshIfChanged());                   // nothing changed: no redraw
        CharacterStores.SetShown(_t.Ctx, "Logi", false);           // e.g. Shift+click on the thumbnail
        Assert.True(editor.RefreshIfChanged());
        Assert.False(editor.RefreshIfChanged());
        P.Hotkeys["Logi"].Key = "F2";                              // a hotkey edited elsewhere
        Assert.True(editor.RefreshIfChanged());
        S.HotkeyGroups["Fleet"] = new HotkeyGroup { Characters = { "Logi" } };
        Assert.True(editor.RefreshIfChanged());                    // group membership changed
    });

    [Fact]
    public void ClickChoices_AreTheThreeOldActions()
    {
        var d = SettingsRegistry.Settings.Single(s => s.Id == "clients.characters.ctrlClick");
        Assert.Equal(new object[] { 0, 1, 2 }, d.Options.Select(o => o.Value));
        Assert.Equal(new[] { "AppSettings.CtrlClickAction" }, d.Binds);
    }
}
