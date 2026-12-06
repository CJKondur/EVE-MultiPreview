using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Owner bug: Home › Switching showed only the all-clients keys, so a profile switching
/// through hotkey groups read "Not set". It now lists the current profile's group keys.</summary>
public class HomeGroupKeysTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    private static HotkeyGroup Group(string next, string previous, int members) => new()
    {
        ForwardsHotkey = next,
        BackwardsHotkey = previous,
        Characters = Enumerable.Range(1, members).Select(i => $"Pilot {i}").ToList(),
    };

    private void TwoGroups()
    {
        S.HotkeyGroups["Mining"] = Group("Down", "Up", 6);
        S.HotkeyGroups["Hauling"] = Group("Right", "Left", 15);
    }

    [Fact]
    public void ShowsOneRowPerGroup_WithItsKeysAndMemberCount_InGroupsPageOrder() => Sta.Run(() =>
    {
        TwoGroups();
        using var h = new ShellHarness(_t.Service, ShellHarness.English());   // loads the English strings, windows off-screen
        var editor = new HomeGroupKeysEditor(_t.Ctx);
        Assert.Equal(MergedGroups.Build(S).Select(g => g.Name), editor.Groups.Select(g => g.Name));
        Assert.Equal(new[] { ("Mining", "Down", "Up", 6), ("Hauling", "Right", "Left", 15) },
            editor.Groups.Select(g => (g.Name, g.NextKey, g.PreviousKey, g.Members.Count)));
        var texts = new System.Collections.Generic.List<string>();
        Collect(editor, texts);
        Assert.Contains("Mining · 6 clients", texts);
        Assert.Contains("Hauling · 15 clients", texts);
    });

    private static void Collect(System.Windows.DependencyObject d, System.Collections.Generic.List<string> texts)
    {
        if (d is System.Windows.Controls.TextBlock tb) texts.Add(tb.Text);
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(d).OfType<System.Windows.DependencyObject>()) Collect(child, texts);
    }

    [Fact]
    public void CapturingANextKey_WritesOnlyThatGroupsForwardsHotkey_AndSaves() => Sta.Run(() =>
    {
        TwoGroups();
        S.GlobalCycleForwardHotkey = "F5";
        S.GlobalCycleBackwardHotkey = "F6";
        var editor = new HomeGroupKeysEditor(_t.Ctx);
        _t.Host.HotkeyAnswer = "^F9";
        editor.Capture(editor.Groups[0], next: true);
        Assert.Equal(("^F9", "Up"), (S.HotkeyGroups["Mining"].ForwardsHotkey, S.HotkeyGroups["Mining"].BackwardsHotkey));
        Assert.Equal(("Right", "Left"), (S.HotkeyGroups["Hauling"].ForwardsHotkey, S.HotkeyGroups["Hauling"].BackwardsHotkey));
        Assert.Equal(("F5", "F6"), (S.GlobalCycleForwardHotkey, S.GlobalCycleBackwardHotkey));
        Assert.Equal(new[] { HotkeyUses.GroupNextId("Mining") }, _t.Host.Captures);
        Assert.True(_t.Timer.Armed);
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, _t.Calls);   // ApplyScope.Save only: no thumbnail re-apply
        Assert.Equal("^F9", editor.Groups[0].NextKey);          // redrawn
    });

    [Fact]
    public void CancellingTheCapture_ChangesNothing() => Sta.Run(() =>
    {
        TwoGroups();
        var editor = new HomeGroupKeysEditor(_t.Ctx);
        _t.Host.HotkeyAnswer = null;
        editor.Capture(editor.Groups[1], next: false);
        Assert.Equal("Left", S.HotkeyGroups["Hauling"].BackwardsHotkey);
        Assert.False(_t.Timer.Armed);
    });

    [Fact]
    public void SwitchingProfile_ShowsThatProfilesGroups() => Sta.Run(() =>
    {
        TwoGroups();
        S.Profiles["Pvp"] = new Profile { HotkeyGroups = { ["Gankers"] = Group("F1", "F2", 3) } };
        var editor = new HomeGroupKeysEditor(_t.Ctx);
        Assert.Equal(2, editor.Groups.Count);
        S.LastUsedProfile = "Pvp";
        editor.Refresh();
        Assert.Equal(new[] { ("Gankers", "F1", "F2", 3) }, editor.Groups.Select(g => (g.Name, g.NextKey, g.PreviousKey, g.Members.Count)));
    });

    [Fact]
    public void AProfileWithoutHotkeyGroups_HidesTheEditor()
    {
        var item = SettingsRegistry.Pages[0].Sections.SelectMany(s => s.Items).OfType<EditorItem>().Single(e => e.Id == "home.groupKeys");
        Assert.False(item.ShowIf!(S));
        TwoGroups();
        Assert.True(item.ShowIf!(S));
        Assert.Contains("Profile.HotkeyGroups", item.Binds);
    }

    [Fact]
    public void TheGroupKeysComeFirst_ThenTheAllClientsPair()
    {
        var switching = SettingsRegistry.Pages[0].Sections.Single(s => s.Id == "home.switching");
        Assert.Equal(new[] { "home.groupKeys", "home.next", "home.previous", "home.cycleOrder" }, switching.Items.Select(i => i.Id));
    }

    [Fact]
    public void OpeningTheEditor_WritesNothing() => Sta.Run(() =>
    {
        TwoGroups();
        _t.Service.Save();
        var before = File.ReadAllBytes(_t.Service.SettingsPath);
        var editor = new HomeGroupKeysEditor(_t.Ctx);
        editor.Refresh();
        Assert.False(_t.Timer.Armed);
        _t.Service.Save();
        Assert.Equal(before, File.ReadAllBytes(_t.Service.SettingsPath));
    });
}
