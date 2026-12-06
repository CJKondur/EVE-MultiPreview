using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using WinForms = System.Windows.Forms;

namespace EveMultiPreview.Tests;

public class WindowsAudioPagesTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;
    private Profile P => CharacterDirectory.Current(S);

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);
    private static EditorItem Editor(string id) => SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == id);

    [Fact]
    public void SlotAdd_FirstBecomesTheDefault_AndFillsTheMonitor()
    {
        var first = SlotEditing.Add(P, @"\\.\DISPLAY1", 2560, 1440);
        var second = SlotEditing.Add(P, @"\\.\DISPLAY1", 2560, 1440);
        Assert.Equal(first.Id, P.DefaultClientSlotId);
        Assert.Equal(("Slot 1", "Slot 2"), (first.Name, second.Name));
        Assert.Equal((0, 0, 2560, 1440), (first.X, first.Y, first.Width, first.Height));
    }

    [Fact]
    public void SlotAssign_MovesTheCharacterOutOfEveryOtherPlace()
    {
        var a = SlotEditing.Add(P, "D", 1920, 1080);
        var b = SlotEditing.Add(P, "D", 1920, 1080);
        SlotEditing.Assign(P, a, "Logi");
        SlotEditing.Exclude(P, "logi");
        Assert.Empty(a.Characters);
        Assert.Equal(new[] { "logi" }, P.ClientSlotExcluded);
        SlotEditing.Assign(P, b, "LOGI");
        Assert.Empty(P.ClientSlotExcluded);
        Assert.Equal(new[] { "LOGI" }, b.Characters);
    }

    [Fact]
    public void SlotDelete_ClearsTheDefault()
    {
        var a = SlotEditing.Add(P, "D", 1920, 1080);
        SlotEditing.Delete(P, a);
        Assert.Empty(P.ClientSlots);
        Assert.Equal("", P.DefaultClientSlotId);
    }

    [Theory]
    [InlineData(0, 0, 1920, 1080, true, null)]
    [InlineData(0, 0, 600, 1080, true, "L.S.Slot.TooSmall")]
    [InlineData(100, 0, 1920, 1080, true, "L.S.Slot.NoFit")]
    [InlineData(-1, 0, 1280, 720, true, "L.S.Slot.NoFit")]
    [InlineData(0, 0, 1920, 1080, false, "L.S.Slot.NoMonitor")]
    public void SlotProblem_FollowsTheRuntimeFitRules(int x, int y, int w, int h, bool connected, string? expected) =>
        Assert.Equal(expected, SlotEditing.Problem(new ClientSlot { X = x, Y = y, Width = w, Height = h }, connected ? (1920, 1080) : null));

    [Fact]
    public void PositionCards_FollowTheMode()
    {
        var custom = new AppSettings { ClientPositionMode = 2 };
        var slots = new AppSettings { ClientPositionMode = 3 };
        Assert.True(Find("clients.windows.positionX").ShowIf!(custom));
        Assert.False(Find("clients.windows.positionX").ShowIf!(slots));
        Assert.False(Find("clients.windows.alwaysMaximize").ShowIf!(slots));
        Assert.True(Find("clients.windows.alwaysMaximize").ShowIf!(custom));
        Assert.True(Editor("clients.windows.slotEditor").ShowIf!(slots));
        Assert.False(Editor("clients.windows.slotEditor").ShowIf!(custom));
        Assert.True(Find("clients.windows.slotsResize").ShowIf!(slots));
        Assert.Null(Find("clients.windows.coverTaskbar").ShowIf);
    }

    [Fact]
    public void CharSelectKeys_CountOnlyWhileTheSwitchIsOn()
    {
        S.CharSelectForwardHotkey = "F8";
        Assert.DoesNotContain(HotkeyUses.All(S, SettingsRegistry.Settings), u => u.Id == "AppSettings.CharSelectForwardHotkey");
        S.CharSelectCyclingEnabled = true;
        Assert.Contains(HotkeyUses.All(S, SettingsRegistry.Settings), u => u.Id == "AppSettings.CharSelectForwardHotkey");
    }

    [Fact]
    public void AutoSoloOff_UnmutesWithoutAFullReapply()
    {
        var d = Find("clients.audio.autoSolo");
        Assert.Equal(ApplyScope.Save, d.Apply);
        Assert.NotNull(d.OnChanged);
        Assert.True(Find("clients.audio.muteNoneActive").ShowIf!(new AppSettings { AutoSoloClientAudio = true }));
    }

    [Fact]
    public void MinimizeDelay_IsValidated() =>
        Assert.Equal(Setting.ErrRange, Find("clients.windows.minimizeDelay").Validate!(-5.0));

    [Fact]
    public void NeverMinimizeEditor_AddsANameOnce() => Sta.Run(() =>
    {
        var editor = new NeverMinimizeEditor(_t.Ctx);
        _t.Host.CharacterAnswer = "Logi";
        editor.Add();
        _t.Host.CharacterAnswer = "LOGI";
        editor.Add();
        Assert.Equal(new[] { "LOGI" }, P.DontMinimizeClients);
        Assert.True(_t.Timer.Armed);
    });

    [Fact]
    public void SlotsEditor_BuildsOneCardPerSlot_AndWritesNothing() => Sta.Run(() =>
    {
        S.ClientPositionMode = 3;
        SlotEditing.Add(P, @"\\.\DISPLAY1", 1920, 1080);
        var editor = new SlotsEditor(_t.Ctx);
        Assert.Equal(1, editor.SlotCount);
        Assert.False(_t.Timer.Armed);
    });

    [Fact]
    public void VolumeEditor_IsEmptyWithoutClients() => Sta.Run(() => Assert.Empty(new VolumeEditor(_t.Ctx).Names));

    [Fact]
    public void Monitor_ThePrimaryNeverDiffers() =>
        Assert.False(MonitorInfo.ScalingDiffersFromPrimary(WinForms.Screen.PrimaryScreen!));
}
