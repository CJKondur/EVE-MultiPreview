using System.Collections.Generic;
using System.Linq;
using System.Windows;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class HomePageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    private static SettingDescriptor Find(string id) => SettingsRegistry.Settings.Single(s => s.Id == id);

    [Fact]
    public void Home_ComesFirst_AndOnlyItsCardsAreSimple()
    {
        Assert.Equal((HomePage.Id, NavGroup.Home), (SettingsRegistry.Pages[0].Id, SettingsRegistry.Pages[0].Group));
        var home = SettingsRegistry.Pages[0].Sections.SelectMany(s => s.Items).OfType<SettingItem>().Select(i => i.Setting).ToList();
        Assert.All(home, d => Assert.True(d.Simple, d.Id));
        Assert.DoesNotContain(SettingsRegistry.Settings.Except(home), d => d.Simple);
    }

    [Fact]
    public void Size_KeepsSixteenByNine()
    {
        var d = Find("home.size");
        d.Set(S, 320.0);
        Assert.Equal((320.0, 180.0), (S.ThumbnailStartLocation.Width, S.ThumbnailStartLocation.Height));
        Assert.Equal(320.0, d.Get(S));
        Assert.Contains("OnApplySizeToAll", d.Replaces);
    }

    [Fact]
    public void SizeApply_RunsOncePerGesture_WithTheLastSize()
    {
        var timer = new FakeTimer();
        var applied = new List<(int, int)>();
        foreach (var w in new[] { 200.0, 300.0, 400.0 })
        {
            ThumbnailSize16x9.Store(S, w);
            ThumbnailSize16x9.Schedule(timer, () => ((int)S.ThumbnailStartLocation.Width, (int)S.ThumbnailStartLocation.Height), (a, b) => applied.Add((a, b)));
        }
        Assert.Empty(applied);
        timer.Elapse();
        Assert.Equal(new[] { (400, 225) }, applied);
    }

    [Fact]
    public void Opacity_ShowsAPercentage_AndStoresTheByte()
    {
        var d = Find("home.opacity");
        d.Set(S, 50.0);
        Assert.Equal(128, S.ThumbnailOpacity);
        Assert.Equal(50, d.Get(S));
        Assert.Equal(ApplyScope.Opacity, d.Apply);
    }

    [Theory]
    [InlineData("home.alertAttack", "attack")]
    [InlineData("home.alertScram", "warp_scramble")]
    [InlineData("home.alertDecloak", "decloak")]
    [InlineData("home.alertFleet", "fleet_invite")]
    public void AlertSwitches_UseTheRealAlertKeys(string id, string key)
    {
        var d = Find(id);
        S.EnabledAlertTypes.Remove(key);
        Assert.Equal(true, d.Get(S));                 // missing = on, as the alert list reads it
        d.Set(S, false);
        Assert.False(S.EnabledAlertTypes[key]);
    }

    [Fact]
    public void ShowAll_OpensTheFirstClientsPage()
    {
        var row = SettingsRegistry.Pages[0].Sections.SelectMany(s => s.Items).OfType<ActionRow>().Single(r => r.Id == "home.showAllRow");
        Assert.True(row.ShowIf!(new AppSettings { SimpleMode = true }));
        Assert.False(row.ShowIf!(new AppSettings { SimpleMode = false }));
        row.Actions.Single().Run(_t.Ctx);
        Assert.Equal((ClientsPages.CharactersId, (string?)null), _t.Host.Navigations.Single());
    }

    [Fact]
    public void Shell_StartsOnHome()
    {
        using var vm = new ShellVM(_t.Ctx, SettingsRegistry.Pages, a => a(), SettingsRegistry.Dynamic);
        Assert.Equal(HomePage.Id, vm.Current!.Page.Id);
        vm.Navigate(ClientsPages.CharactersId);
        vm.IsSimple = true;
        Assert.Equal(HomePage.Id, vm.Current!.Page.Id);
    }

    [Fact]
    public void MonitorPicker_StoresOneBased_AndRepaints() => Sta.Run(() =>
    {
        S.PreferredMonitor = 0;                       // none chosen yet
        var editor = new MonitorPickerEditor(_t.Ctx, "home.monitor");
        Assert.Equal(-1, editor.List.SelectedIndex);
        editor.List.SelectedIndex = 0;
        Assert.Equal(1, S.PreferredMonitor);
        _t.Timer.Elapse();
        Assert.Contains("thumbnails", _t.Calls);
    });

    [Fact]
    public void QuickActions_AreGreyedOutWithoutTheServices() => Sta.Run(() =>
    {
        var editor = new QuickActionsEditor(_t.Ctx);
        Assert.Equal(4, editor.Switches.Count);
        Assert.All(editor.Switches, s => Assert.False(s.IsEnabled));
    });

    [Fact]
    public void Tiles_AreEmptyWithoutClients() => Sta.Run(() => Assert.Empty(new HomeTilesEditor(_t.Ctx).Names));

    [Fact]
    public void OpeningHome_ChangesNothing() => Sta.Run(() =>
    {
        S.ThumbnailStartLocation.Width = 333;         // not on a 16:9 height
        S.ThumbnailStartLocation.Height = 200;
        S.ThumbnailOpacity = 77;
        S.HotkeyGroups["Mining"] = new HotkeyGroup { ForwardsHotkey = "Down", BackwardsHotkey = "Up" };   // the group-keys editor builds too
        var timer = new FakeTimer();
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), timer);
        h.SaveFullPage("page-home-open");
        Assert.Equal(HomePage.Id, h.Shell.Vm.Current!.Page.Id);
        Assert.False(timer.Armed);
        Assert.Equal((333.0, 200.0, 77), (S.ThumbnailStartLocation.Width, S.ThumbnailStartLocation.Height, S.ThumbnailOpacity));
    });
}
