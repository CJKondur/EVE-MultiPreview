using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Spec §11.4: pairing, display order, edit write-through, rename, both delete scopes,
/// and opening the page writes nothing.</summary>
public class MergedGroupsTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    private void Colour(string name, string color, params string[] members) =>
        S.ThumbnailGroups.Add(new ThumbnailGroup { Name = name, Color = color, Members = members.ToList() });

    private void Keys(string name, string next, params string[] characters) =>
        S.HotkeyGroups[name] = new HotkeyGroup { ForwardsHotkey = next, Characters = characters.ToList() };

    [Fact]
    public void Pairing_BySameName_EitherHalfMayBeMissing()
    {
        Colour("Logi", "#00FF00", "A");
        Colour("Scouts", "#FF0000", "S");
        Keys("Logi", "F1", "A");
        Keys("Miners", "F2", "M");
        var groups = MergedGroups.Build(S);
        Assert.Equal(new[] { "Logi", "Scouts", "Miners" }, groups.Select(g => g.Name));   // colour order, then key-only
        Assert.NotNull(groups[0].Colour); Assert.NotNull(groups[0].Keys);
        Assert.NotNull(groups[1].Colour); Assert.Null(groups[1].Keys);
        Assert.Null(groups[2].Colour); Assert.NotNull(groups[2].Keys);
        Assert.Equal("F1", groups[0].NextKey);
    }

    [Fact]
    public void Pairing_IsExact_AndOnlyTheFirstOfTwoColourGroupsPairs()
    {
        Colour("Logi", "#00FF00");
        Colour("Logi", "#0000FF");
        Keys("logi", "F1");
        var groups = MergedGroups.Build(S);
        Assert.Equal(3, groups.Count);
        Assert.Null(groups[0].Keys);                        // "logi" differs in case: not the same group
        Assert.Null(groups[1].Keys);
        Assert.Equal("logi", groups[2].Name);
        Keys("Logi", "F3");
        var paired = MergedGroups.Build(S);
        Assert.NotNull(paired[0].Keys);
        Assert.Null(paired[1].Keys);                        // the second "Logi" stays colour-only
        Assert.False(MergedGroups.SetKey(S, paired[1], next: true, "F4"));   // and can't take the first one's keys
        Assert.Equal("F3", S.HotkeyGroups["Logi"].ForwardsHotkey);
    }

    [Fact]
    public void Members_CycleOrderFirst_ThenColourOnlyMembers()
    {
        Colour("Fleet", "#FFFFFF", "Cee", "Bee", "ay");
        Keys("Fleet", "F1", "Bee", "Ay");
        Assert.Equal(new[] { "Bee", "Ay", "Cee" }, MergedGroups.Build(S)[0].Members);   // "ay" = "Ay" ignoring case
    }

    [Fact]
    public void SetColor_CreatesTheColourHalfWithTheShownMembers()
    {
        Keys("Miners", "F2", "M1", "M2");
        var g = MergedGroups.Build(S).Single();
        MergedGroups.SetColor(S, g, "#123456");
        var colour = S.ThumbnailGroups.Single();
        Assert.Equal(("Miners", "#123456"), (colour.Name, colour.Color));
        Assert.Equal(new[] { "M1", "M2" }, colour.Members);
        MergedGroups.SetColor(S, g, "#654321");
        Assert.Equal("#654321", S.ThumbnailGroups.Single().Color);
    }

    [Fact]
    public void SetKey_CreatesTheKeyHalfInThisProfileOnly()
    {
        S.Profiles["PvP"] = new Profile();
        Colour("Scouts", "#FF0000", "S1", "S2");
        var g = MergedGroups.Build(S).Single();
        Assert.True(MergedGroups.SetKey(S, g, next: false, "F9"));
        var keys = CharacterDirectory.Current(S).HotkeyGroups["Scouts"];
        Assert.Equal(("", "F9"), (keys.ForwardsHotkey, keys.BackwardsHotkey));
        Assert.Equal(new[] { "S1", "S2" }, keys.Characters);
        Assert.Empty(S.Profiles["PvP"].HotkeyGroups);
    }

    [Fact]
    public void SetMembers_WritesTheSameListToBothHalves()
    {
        Colour("Fleet", "#FFFFFF", "A", "B");
        Keys("Fleet", "F1", "A", "B");
        var g = MergedGroups.Build(S).Single();
        MergedGroups.MoveMember(g, "B", "A");
        Assert.Equal(new[] { "B", "A" }, S.HotkeyGroups["Fleet"].Characters);
        Assert.Equal(new[] { "B", "A" }, S.ThumbnailGroups[0].Members);
        Assert.True(MergedGroups.AddMember(g, "C"));
        Assert.False(MergedGroups.AddMember(g, "c"));
        MergedGroups.RemoveMember(g, "a");
        Assert.Equal(new[] { "B", "C" }, S.HotkeyGroups["Fleet"].Characters);
        Assert.Equal(new[] { "B", "C" }, S.ThumbnailGroups[0].Members);
    }

    [Fact]
    public void MoveMember_ToTheEndWhenDroppedOnNoName()
    {
        Keys("Fleet", "F1", "A", "B", "C");
        var g = MergedGroups.Build(S).Single();
        MergedGroups.MoveMember(g, "A", null);
        Assert.Equal(new[] { "B", "C", "A" }, S.HotkeyGroups["Fleet"].Characters);
    }

    [Fact]
    public void Rename_RenamesBothHalves_AndRefusesTakenNames()
    {
        Colour("Fleet", "#FFFFFF", "A");
        Keys("Fleet", "F1", "A");
        Keys("Other", "F2");
        var g = MergedGroups.Build(S)[0];
        Assert.False(MergedGroups.Rename(S, g, "Other"));
        Assert.False(MergedGroups.Rename(S, g, "  "));
        Assert.True(MergedGroups.Rename(S, g, " Main fleet "));
        Assert.Equal("Main fleet", S.ThumbnailGroups[0].Name);
        Assert.True(S.HotkeyGroups.ContainsKey("Main fleet"));
        Assert.False(S.HotkeyGroups.ContainsKey("Fleet"));
        Assert.Equal("F1", S.HotkeyGroups["Main fleet"].ForwardsHotkey);
    }

    [Fact]
    public void Rename_RenamesTheKeyHalfInEveryProfile()
    {
        Colour("Fleet", "#FFFFFF", "A");
        Keys("Fleet", "F1", "A");
        S.Profiles["PvP"] = new Profile { HotkeyGroups = { ["Fleet"] = new HotkeyGroup { ForwardsHotkey = "F5" } } };
        S.Profiles["Idle"] = new Profile();
        Assert.True(MergedGroups.Rename(S, MergedGroups.Build(S)[0], "Main"));
        Assert.Equal("F1", S.HotkeyGroups["Main"].ForwardsHotkey);
        Assert.Equal("F5", S.Profiles["PvP"].HotkeyGroups["Main"].ForwardsHotkey);
        Assert.False(S.Profiles["PvP"].HotkeyGroups.ContainsKey("Fleet"));
        Assert.Empty(S.Profiles["Idle"].HotkeyGroups);
    }

    [Fact]
    public void Rename_RefusesANameUsedOnlyInAnotherProfile_AndChangesNothing()
    {
        Colour("Fleet", "#FFFFFF", "A");
        Keys("Fleet", "F1", "A");
        S.Profiles["PvP"] = new Profile { HotkeyGroups = { ["Taken"] = new HotkeyGroup() } };
        Assert.False(MergedGroups.Rename(S, MergedGroups.Build(S)[0], "Taken"));
        Assert.Equal("Fleet", S.ThumbnailGroups[0].Name);
        Assert.True(S.HotkeyGroups.ContainsKey("Fleet"));
        Assert.False(S.HotkeyGroups.ContainsKey("Taken"));
        Assert.True(S.Profiles["PvP"].HotkeyGroups.ContainsKey("Taken"));
    }

    [Fact]
    public void SetKey_ClearingOnAColourOnlyGroup_CreatesNoKeyHalf()
    {
        Colour("Fleet", "#FFFFFF", "A");
        var g = MergedGroups.Build(S).Single();
        Assert.True(MergedGroups.SetKey(S, g, next: true, ""));
        Assert.Null(g.Keys);
        Assert.Empty(S.HotkeyGroups);
    }

    [Fact]
    public void Delete_Everywhere_RemovesTheColourAndThisProfilesKeys()
    {
        S.Profiles["PvP"] = new Profile { HotkeyGroups = { ["Fleet"] = new HotkeyGroup { ForwardsHotkey = "F5" } } };
        Colour("Fleet", "#FFFFFF", "A");
        Keys("Fleet", "F1", "A");
        MergedGroups.Delete(S, MergedGroups.Build(S).Single(), everywhere: true);
        Assert.Empty(S.ThumbnailGroups);
        Assert.False(S.HotkeyGroups.ContainsKey("Fleet"));
        Assert.Equal("F5", S.Profiles["PvP"].HotkeyGroups["Fleet"].ForwardsHotkey);   // other profiles keep their keys
    }

    [Fact]
    public void Delete_KeysOnly_KeepsTheColourGroup()
    {
        Colour("Fleet", "#FFFFFF", "A");
        Keys("Fleet", "F1", "A");
        MergedGroups.Delete(S, MergedGroups.Build(S).Single(), everywhere: false);
        Assert.Single(S.ThumbnailGroups);
        Assert.Empty(S.HotkeyGroups);
    }

    [Fact]
    public void New_MakesOnlyThisProfilesKeyHalf()
    {
        Assert.NotNull(MergedGroups.New(S, "Haulers"));
        Assert.True(S.HotkeyGroups.ContainsKey("Haulers"));
        Assert.Empty(S.ThumbnailGroups);
        Assert.Null(MergedGroups.New(S, "Haulers"));
        Assert.Null(MergedGroups.New(S, ""));
    }

    [Fact]
    public void GroupsEditor_OpeningWritesNothing() => Sta.Run(() =>
    {
        Colour("Logi", "#00FF00", "A", "B");
        Colour("Logi", "#0000FF");                         // a duplicate name
        Keys("Logi", "F1", "B");                           // members in another order
        Keys("Miners", "F2", "M");                         // key-only
        Colour("Scouts", "#FF0000", "S");                  // colour-only
        _t.Service.Save();
        var before = File.ReadAllBytes(_t.Service.SettingsPath);
        var editor = new GroupsEditor(_t.Ctx);
        editor.Refresh();
        Assert.Equal(4, editor.Groups.Count);
        Assert.False(_t.Timer.Armed);                      // nothing asked to save
        _t.Service.Save();
        Assert.Equal(before, File.ReadAllBytes(_t.Service.SettingsPath));
    });
}
