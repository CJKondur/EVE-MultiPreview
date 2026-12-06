using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class ItemVMTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    [Fact]
    public void Toggle_StoresRequestsItsScopeAndRunsOnChanged()
    {
        var ran = 0;
        var d = Setting.Toggle("test.timer", s => s.ShowSessionTimer, ApplyScope.Thumbnails) with { OnChanged = _ => ran++ };
        var vm = new SettingVM(d, _t.Ctx);
        vm.IsOn = true;
        Assert.True(_t.Service.Settings.ShowSessionTimer);
        Assert.Equal(1, ran);
        Assert.True(_t.Timer.Armed);
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "thumbnails", "applied" }, _t.Calls);
    }

    [Fact]
    public void InvalidNumber_ShowsErrorAndDoesNotStore()
    {
        var before = _t.Service.Settings.CycleDelayMs;
        var vm = new SettingVM(Setting.Number("test.delay", s => s.CycleDelayMs, 25, 2000), _t.Ctx);
        vm.Text = "fast";
        Assert.True(vm.HasError);
        Assert.Equal("fast", vm.Text);                  // the entry stays visible beside its error
        Assert.Equal(before, _t.Service.Settings.CycleDelayMs);
        Assert.False(_t.Timer.Armed);                  // nothing saved
    }

    [Fact]
    public void OutOfRange_ShowsErrorAndDoesNotStore()
    {
        var before = _t.Service.Settings.CycleDelayMs;
        var vm = new SettingVM(Setting.Number("test.delay", s => s.CycleDelayMs, 25, 2000), _t.Ctx);
        vm.Text = "5000";
        Assert.True(vm.HasError);
        Assert.Equal(before, _t.Service.Settings.CycleDelayMs);
        Assert.False(_t.Timer.Armed);
    }

    [Fact]
    public void ValidNumber_StoresAndClearsTheError()
    {
        var vm = new SettingVM(Setting.Number("test.delay", s => s.CycleDelayMs, 25, 2000), _t.Ctx);
        vm.Text = "fast";
        vm.Text = "150";
        Assert.False(vm.HasError);
        Assert.Equal(150, _t.Service.Settings.CycleDelayMs);
        Assert.Equal("150", vm.Text);
    }

    [Fact]
    public void UnchangedValue_DoesNotSave()
    {
        var vm = new SettingVM(Setting.Number("test.delay", s => s.CycleDelayMs, 25, 2000), _t.Ctx);
        vm.Text = _t.Service.Settings.CycleDelayMs.ToString();
        Assert.False(_t.Timer.Armed);
    }

    [Fact]
    public void Choice_SelectedFollowsTheStoredValue()
    {
        var options = new[] { new ChoiceOption(0, "L.S.Opt.A"), new ChoiceOption(1, "L.S.Opt.B"), new ChoiceOption(2, "L.S.Opt.C") };
        var vm = new SettingVM(Setting.Choice("test.ctrl", s => s.CtrlClickAction, options), _t.Ctx);
        Assert.Equal(1, vm.Selected!.Value);             // CtrlClickAction defaults to 1
        vm.Selected = options[2];
        Assert.Equal(2, _t.Service.Settings.CtrlClickAction);
    }

    [Fact]
    public void ShowIf_FollowsTheParentToggle()
    {
        var parent = Setting.Toggle("test.parent", s => s.CycleWhileHeld);
        var child = Setting.Number("test.child", s => s.CycleDelayMs, 25, 2000) with { ShowIf = s => s.CycleWhileHeld };
        var page = new PageVM(new PageDef("test", NavGroup.App, new[]
        {
            new SectionDef("test.sec", new PageItem[] { new SettingItem(parent), new SettingItem(child) }),
        }), _t.Ctx);
        var childVm = page.Find("test.child")!;
        Assert.True(childVm.IsVisible);
        var raised = new List<string?>();
        childVm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        ((SettingVM)page.Find("test.parent")!).IsOn = false;
        Assert.False(childVm.IsVisible);
        Assert.Contains(nameof(ItemVM.IsVisible), raised);
    }

    [Fact]
    public void Action_WithConfirm_RunsOnlyWhenConfirmed()
    {
        var runs = 0;
        var row = new ActionRow("test.row", new[] { new ActionDef("test.reset", _ => runs++) { Confirm = true, Destructive = true } });
        var vm = new ActionRowVM(row, _t.Ctx);
        _t.Host.ConfirmAnswer = false;
        vm.Buttons[0].Run();
        Assert.Equal(0, runs);
        _t.Host.ConfirmAnswer = true;
        vm.Buttons[0].Run();
        Assert.Equal(1, runs);
        Assert.Equal(2, _t.Host.Confirms.Count);
    }

    [Fact]
    public void Hotkey_CaptureStoresTheResult_CancelChangesNothing()
    {
        var vm = new SettingVM(Setting.Hotkey("test.suspend", s => s.SuspendHotkey), _t.Ctx);
        _t.Host.HotkeyAnswer = null;                    // cancelled
        vm.CaptureHotkeyCommand.Execute(null);
        Assert.Equal("", _t.Service.Settings.SuspendHotkey);
        _t.Host.HotkeyAnswer = "^F5";
        vm.CaptureHotkeyCommand.Execute(null);
        Assert.Equal("^F5", _t.Service.Settings.SuspendHotkey);
        Assert.Equal("Ctrl + F5", vm.HotkeyDisplay);
        vm.ClearCommand.Execute(null);
        Assert.Equal("", _t.Service.Settings.SuspendHotkey);
    }

    [Fact]
    public void Folder_BrowseStoresThePick()
    {
        var vm = new SettingVM(Setting.Folder("test.dir", s => s.ChatLogDirectory), _t.Ctx);
        _t.Host.FolderAnswer = @"C:\EVE\Chat";
        vm.BrowseCommand.Execute(null);
        Assert.Equal(@"C:\EVE\Chat", _t.Service.Settings.ChatLogDirectory);
    }

    [Fact]
    public void Refresh_DropsARejectedEntry()
    {
        var vm = new SettingVM(Setting.Number("test.delay", s => s.CycleDelayMs, 25, 2000), _t.Ctx);
        vm.Text = "fast";
        vm.Refresh();
        Assert.False(vm.HasError);
        Assert.Equal(_t.Service.Settings.CycleDelayMs.ToString(), vm.Text);
    }

    /// <summary>Review Focus 3: numbers typed the way the player's Windows writes them.</summary>
    [Fact]
    public void NumberBoxes_ReadThePlayersNumberFormat()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var vm = new SettingVM(Setting.Number("test.delay", s => s.CycleDelayMs, 25, 2000), _t.Ctx);
            vm.Text = "1.500";                                    // German for 1500: it used to be read as 1.5 and refused
            Assert.False(vm.HasError);
            Assert.Equal(1500, _t.Service.Settings.CycleDelayMs);
            Assert.True(ThumbnailFields.TryWhole("1.500", out var whole) && whole == 1500);
            Assert.False(ThumbnailFields.TryWhole("1,5", out _));   // a fraction is not a whole number
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            Assert.True(ThumbnailFields.TryWhole("1,500", out whole) && whole == 1500);
            vm.Text = "250";
            Assert.Equal(250, _t.Service.Settings.CycleDelayMs);

            // A group separator counts only before groups of exactly three digits ("1.5" is not 15).
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.False(ThumbnailFields.TryWhole("1.5", out _));
            Assert.False(ThumbnailFields.TryWhole("1,5", out _));
            Assert.False(ThumbnailFields.TryWhole("1.5000", out _));
            // a double box falls back to the invariant 1.5
            Assert.Equal(1.5, Number("1.5"));
            Assert.Equal(1.5, Number("1,5"));
            Assert.Equal(1500, Number("1.500"));
            Assert.Equal(1500.5, Number("1.500,5"));
            // A comma is a decimal point in this language, never invariant grouping: "1,500" is 1.5, not 1500.
            Assert.False(ThumbnailFields.TryWhole("1,500", out _));
            Assert.Equal(1.5, Number("1,500"));
            Assert.True(ThumbnailFields.TryWhole("1.500", out var germanWhole) && germanWhole == 1500);
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            Assert.False(ThumbnailFields.TryWhole("1,5", out _));
            Assert.False(double.IsFinite(Number("1,5")));
            Assert.Equal(1500, Number("1,500"));
            var fr = new CultureInfo("fr-FR");
            CultureInfo.CurrentCulture = fr;
            Assert.True(ThumbnailFields.TryWhole("1" + fr.NumberFormat.NumberGroupSeparator + "500", out whole) && whole == 1500);
            Assert.Equal(1500, Number("1" + fr.NumberFormat.NumberGroupSeparator + "500"));
            // Players type a plain or non-breaking space where the language groups with spaces.
            Assert.True(ThumbnailFields.TryWhole("1 500", out whole) && whole == 1500);
            Assert.True(ThumbnailFields.TryWhole("1 500", out whole) && whole == 1500);
            Assert.Equal(1500, Number("1 500"));
            Assert.False(ThumbnailFields.TryWhole("1 5", out _));
            CultureInfo.CurrentCulture = new CultureInfo("ru-RU");
            Assert.True(ThumbnailFields.TryWhole("1 500", out whole) && whole == 1500);
            Assert.Equal(1500, Number("1 500"));
        }
        finally { CultureInfo.CurrentCulture = saved; }
    }

    /// <summary>The number a double box would store for this text, NaN if it refuses it.</summary>
    private double Number(string text)
    {
        var vm = new SettingVM(Setting.Number("test.ratio", s => s.HoverScale, -100000, 100000), _t.Ctx);
        _t.Service.Settings.HoverScale = -7;
        vm.Text = text;
        return vm.HasError ? double.NaN : _t.Service.Settings.HoverScale;
    }

    [Fact]
    public void ColourCard_SameColourWithSpaces_WritesNothing()
    {
        _t.Service.Settings.ThumbnailBackgroundColor = "0x112233";
        var vm = new SettingVM(SettingsRegistry.Settings.Single(s => s.Id == "thumbs.appearance.background"), _t.Ctx);
        vm.Text = " 0x112233 ";
        Assert.False(_t.Timer.Armed);                             // the same colour: nothing to save
        Assert.Equal("0x112233", _t.Service.Settings.ThumbnailBackgroundColor);
        Assert.Equal("0x112233", vm.Text);
    }
}
