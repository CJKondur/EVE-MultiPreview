using System.Linq;
using System.Collections.Concurrent;
using System.Reflection;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

public class StatPickerTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;
    private Profile P => CharacterDirectory.Current(S);

    [Fact]
    public void TurningOffTheLastNumberClosesTheLiveOverlayAndRestoresItsPlaceWhenReenabled() => Sta.Run(() =>
    {
        const string name = "Scout";
        S.StatOverlayEnabled = true;
        S.GlobalStatMetrics = StatMetrics.DpsOut | StatMetrics.IncludeNpc;
        S.StatWindowPositions[name] = new ThumbnailRect { X = -10000, Y = -10000, Width = 300, Height = 150 };
        using var manager = new ThumbnailManager(new WindowDiscoveryService(), _t.Service);
        manager.SetStatTracker(new StatTrackerService());
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var windows = (ConcurrentDictionary<string, StatOverlayWindow>)typeof(ThumbnailManager)
            .GetField("_statWindows", flags)!.GetValue(manager)!;
        void Apply() => typeof(ThumbnailManager).GetMethod("CreateStatWindowsForCharacter", flags)!
            .Invoke(manager, new object[] { name, IntPtr.Zero });

        try
        {
            Apply(); // A selected number still gets a window before any log data arrives.
            var first = windows[name];
            first.Left = -9000;
            StatsFields.SetOverride(S, name, StatMetrics.DpsOut, false);
            Apply();
            Assert.Empty(windows);
            Assert.False(first.IsVisible);
            Assert.Equal(-9000, S.StatWindowPositions[name].X);
            Apply();
            Assert.Empty(windows);

            StatsFields.ClearOverrides(S, name);
            Apply();
            Assert.NotSame(first, windows[name]);
            Assert.Equal(-9000, windows[name].Left);
        }
        finally { foreach (var window in windows.Values) window.Close(); }
    });

    /// <summary>Review Focus 4.</summary>
    [Fact]
    public void Picker_WritesOneBit_AndForgetsAnEmptyEntry() => Sta.Run(() =>
    {
        var editor = new StatPickerEditor(_t.Ctx, "Logi");
        Assert.False(_t.Timer.Armed);
        editor.IsOpen = true;
        editor.Set(StatMetrics.DpsOut, 1);
        Assert.Equal((StatMetrics.DpsOut, StatMetrics.None), (S.PerCharacterStats["Logi"].ForcedOn, S.PerCharacterStats["Logi"].ForcedOff));
        Assert.Equal(1, editor.StateOf(StatMetrics.DpsOut));
        editor.Set(StatMetrics.DpsOut, 0);
        Assert.False(S.PerCharacterStats.ContainsKey("Logi"));   // nothing forced: no entry, as the group switches leave it
        Assert.Equal(2, _t.Host.Reloads);                         // the group switches above re-read
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "thumbnails", "applied" }, _t.Calls);
    });

    /// <summary>Review Focus 4: the old editor rebuilt the entry from its boxes and dropped the breakdown.</summary>
    [Fact]
    public void Picker_KeepsBitsItDoesNotList() => Sta.Run(() =>
    {
        S.PerCharacterStats["Logi"] = new CharacterStatSettings { ForcedOn = StatMetrics.IncludeNpc };
        var editor = new StatPickerEditor(_t.Ctx, "Logi");
        editor.Set(StatMetrics.Tdi, 2);
        Assert.Equal((StatMetrics.IncludeNpc, StatMetrics.Tdi), (S.PerCharacterStats["Logi"].ForcedOn, S.PerCharacterStats["Logi"].ForcedOff));
        editor.Set(StatMetrics.DpsInByType, 1);
        Assert.True(S.PerCharacterStats["Logi"].ForcedOn.HasFlag(StatMetrics.DpsInByType));
        Assert.Equal(2, editor.StateOf(StatMetrics.Tdi));
        Assert.Equal(0, editor.StateOf(StatMetrics.Tips));
    });

    [Fact]
    public void Picker_Reset_RemovesTheEntry() => Sta.Run(() =>
    {
        S.PerCharacterStats["Logi"] = new CharacterStatSettings { ForcedOn = StatMetrics.Tiph, ForcedOff = StatMetrics.DpsOut };
        var editor = new StatPickerEditor(_t.Ctx, "Logi");
        editor.Reset();
        Assert.False(S.PerCharacterStats.ContainsKey("Logi"));
        Assert.True(_t.Timer.Armed);
        Assert.Equal(new[] { "L.S.StatsPicker.Reset" }, _t.Host.Confirms);
    });

    [Fact]
    public void Picker_Reset_AsksFirst_DeclineKeepsTheOverrides() => Sta.Run(() =>
    {
        S.PerCharacterStats["Logi"] = new CharacterStatSettings { ForcedOn = StatMetrics.Tiph };
        var editor = new StatPickerEditor(_t.Ctx, "Logi");
        _t.Host.ConfirmAnswer = false;
        editor.Reset();
        Assert.Equal(StatMetrics.Tiph, S.PerCharacterStats["Logi"].ForcedOn);
        Assert.False(_t.Timer.Armed);
        Assert.Equal(0, _t.Host.Reloads);
        Assert.Equal(new[] { "L.S.StatsPicker.ResetConfirm" }, _t.Host.ConfirmBodies);
    });

    [Fact]
    public void Picker_Reset_WithNothingToClear_DoesNotAsk() => Sta.Run(() =>
    {
        new StatPickerEditor(_t.Ctx, "Logi").Reset();
        Assert.Empty(_t.Host.Confirms);
    });

    [Fact]
    public void Picker_IsOnTheCharacterPage_UnderTheGroupSwitches()
    {
        var items = CharacterPage.Template.Sections.Single(s => s.Id == "character.stats").Items;
        var picker = Assert.IsType<EditorItem>(items.Last());
        Assert.Equal("character.statsPicker", picker.Id);
        Assert.Equal(new[] { "AppSettings.PerCharacterStats" }, picker.Binds);
        Assert.Contains("OnStatCharEditClick", picker.Replaces);
        Assert.Contains(HelpTopics.All, t => t.SettingIds.Contains("character.statsPicker"));
    }

    [Fact]
    public void CharacterTable_ListsKnownCharacters_AndOpensThePicker() => Sta.Run(() =>
    {
        P.Hotkeys["Logi"] = new HotkeyBinding();
        S.PerCharacterStats["Scout"] = new CharacterStatSettings
        {
            ForcedOn = StatMetrics.Tiph | StatMetrics.IncludeNpc,         // the unlisted bit isn't counted
            ForcedOff = StatMetrics.DpsOut | StatMetrics.DpsIn,
        };
        var editor = new StatCharactersEditor(_t.Ctx);
        Assert.Equal(new[] { "Logi", "Scout" }, editor.Names);
        Assert.Equal(SettingsContext.Str("L.S.StatsTable.Default"), editor.Summary("Logi"));
        Assert.Equal(string.Format(SettingsContext.Str("L.S.StatsTable.Summary"), 1, 2), editor.Summary("Scout"));
        editor.Open("Scout");
        Assert.Equal(("character/Scout", (string?)"character.statsPicker"), _t.Host.Navigations.Single());
        Assert.False(_t.Timer.Armed);
        var item = SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == "tools.stats.characterTable");
        Assert.Equal(new[] { "BtnRefreshStatChars", "LvStatCharacters" }, item.Replaces.OrderBy(r => r));
    });
}
