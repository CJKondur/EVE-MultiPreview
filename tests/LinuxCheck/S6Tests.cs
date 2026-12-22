using EveMultiPreview.Linux;
using EveMultiPreview.Models;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.LinuxChecks;

/// <summary>S6: the pure parts of what was ported (fixed slots first).</summary>
public sealed class S6Tests
{
    private static Dictionary<string, SettingDescriptor> Shown() =>
        LinuxSupport.Pages.SelectMany(p => p.Sections).SelectMany(x => x.Items).OfType<SettingItem>().ToDictionary(x => x.Id, x => x.Setting);

    [Fact]
    public void FixedSlotsAreOfferedAsOnWindows()
    {
        var items = Shown();
        var mode = items["clients.windows.positionMode"];
        Assert.Contains(mode.Options, o => o.Value is 3);
        var s = new AppSettings { ClientPositionMode = 3 };
        Assert.Equal(3, mode.Get(s));
        Assert.False(items["clients.windows.alwaysMaximize"].ShowIf!(s));   // the slot owns the rect, as the Windows page says
        Assert.True(items["clients.windows.slotsResize"].ShowIf!(s));
        Assert.Contains("clients.windows.slotEditor", LinuxEditors.Ids);
        Assert.Equal("L.Help.clients.windows.position.Body", LinuxSupport.Key("L.Help.clients.windows.position.Body"));   // the Windows help, slots line included
    }

    private static ClientSlot Slot(string device, int w, int h) => new() { MonitorDeviceName = device, MonitorWidth = w, MonitorHeight = h };

    [Fact]
    public void ASlotFindsItsMonitorByNameThenBySize()
    {
        var monitors = new List<(string, int, int)> { ("DP-1", 2560, 1440), ("HDMI-1", 1920, 1080), ("DP-2", 1920, 1080) };
        Assert.Equal(2, Previews.FindSlotMonitor(Slot("DP-2", 1920, 1080), monitors));
        Assert.Equal(1, Previews.FindSlotMonitor(Slot(@"\\.\DISPLAY2", 1920, 1080), monitors));   // made on Windows: the first of its size
        Assert.Equal(-1, Previews.FindSlotMonitor(Slot("DP-1", 3840, 2160), monitors));           // never a monitor of another size
        Assert.Equal(-1, Previews.FindSlotMonitor(Slot("DP-9", 0, 0), monitors));
        Assert.Equal(0, Previews.FindSlotMonitor(Slot("DP-1", 0, 0), monitors));
    }

    [Fact]
    public void TheSlotIsTheVisibleFrame()
    {
        Assert.Equal((100, 50, 1280, 720), Previews.SlotClientArea(100, 50, 1280, 720, (0, 0, 0, 0)));
        Assert.Equal((104, 80, 1272, 686), Previews.SlotClientArea(100, 50, 1280, 720, (4, 4, 30, 4)));
    }
    [Fact]
    public void TheLayoutCardsAreMapped_AndTheirKeysBound()
    {
        foreach (var id in new[] { "home.monitor", "thumbs.layout.monitor", "thumbs.layout.presets", "thumbs.layout.align", "thumbs.layout.history" })
        {
            Assert.Contains(id, LinuxEditors.Ids);
            Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items[id]);
        }
        Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items["clients.hotkeys.undo"]);
        Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items["thumbs.layout.autoOnMonitorChange"]);
        // "Undo it under Layout & screens" is true on Linux now: the Windows description is kept.
        Assert.Equal("L.S.thumbs.appearance.resizeAll.Desc", LinuxSupport.Key("L.S.thumbs.appearance.resizeAll.Desc"));
    }

    [Theory]
    [InlineData(0, 10, 20)]       // the start place
    [InlineData(2, 10, 20 + 2 * 110)]   // down the column (100 high + 10 gap)
    [InlineData(4, 10 + 210, 20)]   // the column is full at 4 (bottom 460): the next column, 200 wide + 10 gap
    public void FlowSlotWrapsAtTheBottomOfTheWorkArea(int index, int x, int y) =>
        Assert.Equal((x, y), Previews.FlowSlot(index, 10, 20, 200, 100, 10, 460));

    [Fact]
    public void DefaultSlotGoesAcrossWhenHorizontal()
    {
        var s = new EveMultiPreview.Models.AppSettings { ThumbnailStartHorizontal = true };
        var wa = new System.Drawing.Rectangle(1920, 100, 1000, 700);
        Assert.Equal((1940 + 288, 120), Previews.DefaultSlot(s, 1, wa, 280, 180));
        Assert.Equal((1940, 120 + 188), Previews.DefaultSlot(s, 3, wa, 280, 180));
        s.ThumbnailStartHorizontal = false;
        Assert.Equal((1940, 120 + 188), Previews.DefaultSlot(s, 1, wa, 280, 180));
    }

    [Fact]
    public void LoginScreenCardsAreSupported()
    {
        foreach (var id in new[] { "clients.windows.charSelectCycle", "clients.windows.charSelectNext", "clients.windows.charSelectPrevious",
                     "clients.hotkeys.includeLogins", "thumbs.visibility.notLoggedIn", "thumbs.visibility.notLoggedInColor" })
            Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items[id]);
        Assert.Contains(LinuxSupport.Topics, t => t.SettingIds.Contains("clients.windows.charSelectCycle"));
    }
    [Fact]
    public void WildcardGrabsEveryOtherModifierMix()
    {
        var mixes = GlobalHotkeys.ExtraModifiers(4).ToList();   // Ctrl named: Shift, Alt (Mod1), Super (Mod4) are free
        Assert.Equal(8, mixes.Count);
        Assert.Contains((ushort)0, mixes);
        Assert.DoesNotContain(mixes, m => (m & 4) != 0);
        Assert.Equal(16, GlobalHotkeys.ExtraModifiers(0).Count());
    }

    [Fact]
    public void APressFindsItsOwnKeyFirst_ThenWithTheWildcardTheMostSpecific()
    {
        Action plain = () => { }, ctrl = () => { };
        var bound = new Dictionary<(byte Key, ushort Mods), (Action Run, bool Repeatable)> { [(10, 0)] = (plain, false), [(10, 4)] = (ctrl, true) };
        Assert.Same(ctrl, GlobalHotkeys.Find(bound, 10, 4, wildcard: false)!.Value.Run);
        Assert.Null(GlobalHotkeys.Find(bound, 10, 1, wildcard: false));                 // Shift+key: off, nothing
        Assert.Same(plain, GlobalHotkeys.Find(bound, 10, 1, wildcard: true)!.Value.Run);  // on: the plain key
        Assert.Same(ctrl, GlobalHotkeys.Find(bound, 10, 5, wildcard: true)!.Value.Run);   // Ctrl+Shift: the Ctrl one
        Assert.Null(GlobalHotkeys.Find(bound, 11, 0, wildcard: true));
    }

    [Theory]
    [InlineData(1000u, null, null, false)]     // a first press
    [InlineData(1000u, null, 970u, true)]      // still down from 30 ms before (detectable repeat)
    [InlineData(5000u, null, 1000u, false)]    // "down" since long ago: a release was missed, this is a press
    [InlineData(1000u, 1000u, null, true)]     // let go at that very moment (X's repeat pair)
    [InlineData(1200u, 1000u, null, false)]    // let go 200 ms before: a new press
    public void AHeldKeyIsToldFromAPress(uint at, uint? released, uint? down, bool repeat) =>
        Assert.Equal(repeat, GlobalHotkeys.IsRepeat(at, released, down));

    [Theory]
    [InlineData(1, 1)]          // the card's minimum (be858fb): no 25 ms floor left on Linux
    [InlineData(0, 1)]
    [InlineData(100, 100)]
    [InlineData(5000, 2000)]
    public void AHeldKeyStepsAtTheCycleDelay(int setting, int step) =>
        Assert.Equal(step, GlobalHotkeys.HoldStepMs(setting));

    [Fact]
    public void AHeldKeyStartsRepeatingAtTheWindowsDelay() => Assert.Equal(250, GlobalHotkeys.HoldStartMs);

    [Fact]
    public void TheHotkeyCardsAreSupported()
    {
        foreach (var id in new[] { "clients.hotkeys.wildcard", "clients.hotkeys.cycleWhileHeld", "clients.hotkeys.cycleDelay", "clients.hotkeys.sheet", "clients.hotkeys.conflicts" })
            Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items[id]);
        Assert.Contains("clients.hotkeys.conflicts", LinuxEditors.Ids);
    }
    [Fact]
    public void ProcessStatsAndUnderFireAreSupported_AndTheStatsLineIsWindows()
    {
        foreach (var id in new[] { "thumbs.text.showStats", "thumbs.text.statsSize", "alerts.events.underFire", "alerts.events.underFireTime",
                     "perf.gpu.static", "perf.gpu.suspend", "perf.gpu.presetRow" })
            Assert.Equal(LinuxSupport.Support.Supported, LinuxSupport.Items[id]);
        foreach (var id in new[] { "perf.cpu.manage", "perf.cpu.autoBalance", "perf.cpu.coreTable", "character.core", "character.coreStale" })
            Assert.Equal(LinuxSupport.Support.WindowsOnly, LinuxSupport.Items[id]);
        Assert.Equal("CPU: 12%" + (char)10 + "RAM: 3456MB", Previews.FormatStats(12, 3456));   // ProcessMonitorService.FormatStats without VRAM
    }
}
