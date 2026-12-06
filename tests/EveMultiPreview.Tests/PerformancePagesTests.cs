using System.Collections.Generic;
using System.Linq;
using System.Windows;
using ComboBox = System.Windows.Controls.ComboBox;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class PerformancePagesTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;
    private Profile P => CharacterDirectory.Current(S);

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);
    private static EditorItem Editor(string id) => SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == id);

    [Fact]
    public void Performance_HasThreePages() =>
        Assert.Equal(new[] { PerformancePages.CpuId, PerformancePages.GpuId, PerformancePages.FpsId },
            SettingsRegistry.Pages.Where(p => p.Group == NavGroup.Performance).Select(p => p.Id));

    [Fact]
    public void Cpu_RowsFollowTheManageSwitch()
    {
        Assert.Equal(new[] { "AppSettings.ManageAffinity" }, Find("perf.cpu.manage").Binds);
        Assert.Equal(ApplyScope.Save, Find("perf.cpu.manage").Apply);                // the affinity pass reads it every tick
        var off = new AppSettings();                                                  // ManageAffinity is off by default
        Assert.False(Find("perf.cpu.autoBalance").ShowIf!(off));
        var table = Editor("perf.cpu.coreTable");
        Assert.False(table.ShowIf!(off));
        Assert.Equal(new[] { "AppSettings.PerClientCores" }, table.Binds);
        Assert.Contains("LvPerClientCores", table.Replaces);
    }

    [Fact]
    public void CoreTable_ListsEveryKnownCharacter_AndWritesOnPick() => Sta.Run(() =>
    {
        P.Hotkeys["Logi"] = new HotkeyBinding();
        P.PerClientCores["Offline"] = 0;          // pinned and not running: the old table hid it
        var editor = new CoreTableEditor(_t.Ctx);
        Assert.Equal(new[] { "Logi", "Offline" }, editor.Names);
        Assert.False(_t.Timer.Armed);
        editor.SetCore("Logi", 0);
        Assert.Equal(0, P.PerClientCores["Logi"]);
        editor.SetCore("Offline", CharacterFields.AutoCore);
        Assert.False(P.PerClientCores.ContainsKey("Offline"));
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, _t.Calls);
    });

    [Fact]
    public void LowGpuSetup_TurnsOnItsTwoSettings_AndRereadsTheCards()
    {
        var row = SettingsRegistry.Items.OfType<ActionRow>().Single(r => r.Id == "perf.gpu.presetRow");
        Assert.Contains("BtnLowGpuPreset", row.Actions.Single().Replaces);
        row.Actions.Single().Run(_t.Ctx);
        Assert.True(S.MinimizeInactiveClients);
        Assert.True(S.SuspendThumbnailsWhenBackground);
        Assert.False(S.StaticThumbnails);                    // left alone, as before
        Assert.Equal(1, _t.Host.Reloads);
        Assert.Single(_t.Host.Toasts);
        Assert.True(_t.Timer.Armed);
    }

    [Fact]
    public void FpsLimit_OffersTheOldChoices()
    {
        Assert.Equal(new object[] { 5, 10, 15, 30, 60 }, Find("perf.fps.background").Options.Select(o => o.Value));
        Assert.Equal(15, PerformanceActions.FpsFor(new AppSettings { RtssFpsLimit = 20 }));   // not a choice: the old default
        Assert.Equal(30, PerformanceActions.FpsFor(new AppSettings { RtssFpsLimit = 30 }));
    }

    [Fact]
    public void FpsCounter_RowsFollowTheSwitch_AndReapply()
    {
        foreach (var id in new[] { "perf.fps.insetX", "perf.fps.insetY", "perf.fps.size" })
        {
            Assert.False(Find(id).ShowIf!(new AppSettings { ShowRtssFps = false }), id);
            Assert.Equal(ApplyScope.Thumbnails, Find(id).Apply);
        }
        Assert.Null(Find("perf.fps.insetX").Validate!(-1.0));                 // -1 = the standard place
        Assert.Equal(Setting.ErrRange, Find("perf.fps.insetX").Validate!(-2.0));
        Assert.Equal(ApplyScope.Save, Find("perf.fps.show").Apply);
    }

    [Fact]
    public void RtssLines_ShowExactlyOne()
    {
        var lines = SettingsRegistry.Items.OfType<InfoItem>().Where(i => i.Id is "perf.fps.rtssMissing" or "perf.fps.rtssFound").ToList();
        Assert.Equal(2, lines.Count);
        Assert.Equal(1, lines.Count(i => i.ShowIf!(new AppSettings())));
    }

    [Fact]
    public void CoreTable_ClearsAPinThisPcCantUse() => Sta.Run(() =>
    {
        P.PerClientCores["Logi"] = 9999;                     // hand-edited, or from another PC
        var editor = new CoreTableEditor(_t.Ctx);
        var box = Logical<ComboBox>(editor).Single();
        var shown = Assert.IsType<System.Windows.Controls.ComboBoxItem>(box.SelectedItem);
        Assert.Equal("stale", shown.Tag);                    // "Core 9999 (not on this PC)" in the app; a raw key in tests
        Assert.False(_t.Timer.Armed);                        // building the row wrote nothing
        box.SelectedIndex = 0;                               // Automatic
        Assert.False(P.PerClientCores.ContainsKey("Logi"));
        Assert.True(_t.Timer.Armed);
    });

    private static IEnumerable<T> Logical<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T hit) yield return hit;
            foreach (var deeper in Logical<T>(child)) yield return deeper;
        }
    }
}
