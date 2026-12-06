using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class ShellVMTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    /// <summary>Two groups, three pages; "thumbs.look" holds a per-profile setting.</summary>
    private static IReadOnlyList<PageDef> Pages() => new[]
    {
        new PageDef("thumbs.look", NavGroup.Thumbnails, new[]
        {
            new SectionDef("thumbs.look.main", new PageItem[] { new SettingItem(Setting.Slider("thumbs.look.opacity", s => s.ThumbnailOpacity, 0, 100, apply: ApplyScope.Opacity)) }),
        }),
        new PageDef("thumbs.text", NavGroup.Thumbnails, new[]
        {
            new SectionDef("thumbs.text.main", new PageItem[] { new SettingItem(Setting.Toggle("thumbs.text.timer", s => s.ShowSessionTimer)) }),
        }),
        new PageDef("app.general", NavGroup.App, new[]
        {
            new SectionDef("app.general.main", new PageItem[] { new SettingItem(Setting.Toggle("app.general.debug", s => s.EnableDebugLogging_Alerts)) }),
        }),
    };

    [Fact]
    public void LeavingSimpleMode_HidesTheHomeBannerAtOnce()
    {
        _t.Ctx.S.SimpleMode = true;
        var pages = new[]
        {
            new PageDef("home", NavGroup.Home, new[]
            {
                new SectionDef("home.main", new PageItem[] { new InfoItem("home.simpleBanner", InfoSeverity.Info) { ShowIf = s => s.SimpleMode } }),
            }),
        };
        using var vm = new ShellVM(_t.Ctx, pages, a => a());
        var banner = vm.Current!.Items.Single();
        var raised = new List<string?>();
        banner.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.True(banner.IsVisible);
        vm.IsSimple = false;
        Assert.False(banner.IsVisible);
        Assert.True(raised.Contains(nameof(ItemVM.IsVisible)) || raised.Contains(string.Empty));   // the view was told, without navigating
        Assert.Equal("home", vm.Current.Page.Id);
    }

    private sealed record BrokenItem() : PageItem("broken");

    /// <summary>A shell that fails to build (the app then opens the old window) must not stay subscribed to the service.</summary>
    [Fact]
    public void FailedConstruction_LeavesNoSubscription()
    {
        var calls = 0;
        var pages = new[] { new PageDef("home", NavGroup.Home, new[] { new SectionDef("home.main", new PageItem[] { new BrokenItem() }) }) };
        Assert.Throws<NotSupportedException>(() => new ShellVM(_t.Ctx, pages, a => { calls++; a(); }));
        _t.Service.Save();
        Assert.Equal(0, calls);
    }

    private ShellVM NewShell() => new(_t.Ctx, Pages(), a => a());

    [Fact]
    public void StartsOnTheFirstPage_WhenThereIsNoHome()
    {
        using var vm = NewShell();
        Assert.Equal("thumbs.look", vm.Current!.Page.Id);
        Assert.False(vm.HasHome);
        Assert.Equal(new[] { NavGroup.Thumbnails, NavGroup.App }, vm.Groups.Select(g => g.Group));
    }

    [Fact]
    public void Navigate_SelectsThePageAndExpandsOnlyItsGroup()
    {
        using var vm = NewShell();
        vm.Navigate("app.general");
        Assert.Equal("app.general", vm.Current!.Page.Id);
        Assert.Equal("L.S.Nav.App", vm.GroupTitleKey);
        Assert.True(vm.Groups.Single(g => g.Group == NavGroup.App).IsExpanded);
        Assert.False(vm.Groups.Single(g => g.Group == NavGroup.Thumbnails).IsExpanded);
        Assert.True(vm.Groups.Single(g => g.Group == NavGroup.App).Pages.Single().IsSelected);
    }

    [Fact]
    public void Navigate_WithAnItemHighlightsIt()
    {
        using var vm = NewShell();
        vm.Navigate("thumbs.text", "thumbs.text.timer");
        Assert.True(vm.HighlightedItem!.IsHighlighted);
        vm.ClearHighlight();
        Assert.Null(vm.HighlightedItem);
    }

    [Fact]
    public void Navigate_ToAnAdvancedPageLeavesSimpleMode()
    {
        _t.Service.Settings.SimpleMode = true;
        using var vm = NewShell();
        vm.Navigate("thumbs.text");
        Assert.False(vm.IsSimple);
        Assert.True(vm.ShowGroups);
    }

    /// <summary>App settings sit apart at the bottom left, above the Simple/Advanced switch, in both modes (owner,
    /// 2026-10-09), so the scrolling list never holds the App group. App pages stay in Simple mode (owner, 2026-10-08),
    /// and Advanced brings back every other group.</summary>
    [Fact]
    public void AppGroup_SitsApartInBothModes_AndItsPagesStaySimple()
    {
        _t.Service.Settings.SimpleMode = true;
        using var vm = NewShell();
        Assert.Equal(NavGroup.App, vm.AppGroup!.Group);
        Assert.Empty(vm.VisibleGroups);
        vm.Navigate("app.general");
        Assert.True(vm.IsSimple);
        Assert.Equal("app.general", vm.Current!.Page.Id);
        Assert.True(vm.AppGroup.IsExpanded);
        vm.IsAdvanced = true;
        Assert.Equal(new[] { NavGroup.Thumbnails }, vm.VisibleGroups.Select(g => g.Group));
        Assert.Equal(NavGroup.App, vm.AppGroup.Group);
    }

    [Fact]
    public void ModeSwitch_SavesSimpleMode()
    {
        using var vm = NewShell();
        vm.IsAdvanced = false;
        Assert.True(_t.Service.Settings.SimpleMode);
        Assert.False(vm.ShowGroups);
        Assert.True(_t.Timer.Armed);
    }

    [Fact]
    public void HelpOpen_IsRemembered()
    {
        using var vm = NewShell();
        vm.HelpOpen = true;
        Assert.True(_t.Service.Settings.SettingsHelpOpen);
        Assert.True(_t.Timer.Armed);
    }

    [Fact]
    public void ProfileSwitch_ReloadsEveryCard()
    {
        _t.Service.Settings.Profiles["PvP"] = new Profile { ThumbnailOpacity = 33 };
        using var vm = NewShell();
        var card = (SettingVM)vm.Current!.Find("thumbs.look.opacity")!;
        Assert.Equal(80, card.Number);                 // Default profile
        var reloaded = 0;
        vm.Reloaded += () => reloaded++;
        _t.Service.SwitchProfile("PvP");
        Assert.Equal(33, card.Number);
        Assert.Equal("PvP", vm.ProfileName);
        Assert.Equal(1, reloaded);
        card.Number = 40;                              // an edit now lands in PvP, not Default
        Assert.Equal(40, _t.Service.Settings.Profiles["PvP"].ThumbnailOpacity);
        Assert.Equal(80, _t.Service.Settings.Profiles["Default"].ThumbnailOpacity);
    }

    [Theory]
    [InlineData(SaveStatus.WriteFailed, "L.S.Shell.SaveFailed", true)]
    [InlineData(SaveStatus.BlockedAfterLoadError, "L.S.Shell.SaveBlocked", false)]
    public void SaveErrors_ShowTheBar(SaveStatus status, string key, bool canRetry)
    {
        using var vm = NewShell();
        vm.OnSaveCompleted(status);
        Assert.Equal(key, vm.SaveErrorKey);
        Assert.True(vm.HasSaveError);
        Assert.Equal(canRetry, vm.CanRetrySave);
        Assert.Null(vm.SaveErrorLine);                  // the settings loaded: there is no line of a broken file to name
        Assert.False(vm.HasSaveErrorLine);
        vm.OnSaveCompleted(SaveStatus.Saved);
        Assert.False(vm.HasSaveError);
    }

    /// <summary>IDEAS P91: the bar for a file that could not be read says on which line the first problem is, and
    /// nothing else from the file (not the character the bad value sits under, not the value, not the parser's path).
    /// A failed write, a file with no line (held by another program) and a later good save show none.</summary>
    [Fact]
    public void TheSaveBlockedBar_NamesTheLineOfTheFirstProblem_WhenItIsKnown()
    {
        var (text, line) = BrokenSettings.WrongKind();
        File.WriteAllText(_t.Service.SettingsPath, text);
        _t.Service.Load(recordFailure: false);
        using var vm = NewShell();

        vm.OnSaveCompleted(SaveStatus.BlockedAfterLoadError);
        Assert.Equal("L.S.Shell.SaveBlocked", vm.SaveErrorKey);                      // the bar's own text is unchanged
        Assert.Equal(BrokenSettings.Where(line), vm.SaveErrorLine);
        Assert.True(vm.HasSaveErrorLine);
        Assert.DoesNotContain("Fixture", vm.SaveErrorLine);
        Assert.DoesNotContain(BrokenSettings.BadValue, vm.SaveErrorLine);
        Assert.DoesNotContain("$.", vm.SaveErrorLine);

        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.OnSaveCompleted(SaveStatus.WriteFailed);                                  // another kind of failure: no line of the file
        Assert.Null(vm.SaveErrorLine);
        Assert.Contains(nameof(ShellVM.SaveErrorLine), raised);                      // and the view is told
        Assert.Contains(nameof(ShellVM.HasSaveErrorLine), raised);

        vm.OnSaveCompleted(SaveStatus.BlockedAfterLoadError);
        Assert.NotNull(vm.SaveErrorLine);
        vm.OnSaveCompleted(SaveStatus.Saved);
        Assert.Null(vm.SaveErrorLine);
        Assert.False(vm.HasSaveErrorLine);
    }

    [Fact]
    public void TheSaveBlockedBar_NamesNoLine_ForAFileAnotherProgramHeld()
    {
        _t.Service.Save();
        using (var held = new FileStream(_t.Service.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _t.Service.Load(recordFailure: false);
            Assert.IsAssignableFrom<IOException>(_t.Service.LastLoadError);
            using var vm = NewShell();
            vm.OnSaveCompleted(SaveStatus.BlockedAfterLoadError);
            Assert.True(vm.HasSaveError);
            Assert.Null(vm.SaveErrorLine);
        }
    }

    [Fact]
    public void Closing_AppliesPendingChange()
    {
        using var vm = NewShell();
        ((SettingVM)vm.Current!.Find("thumbs.look.opacity")!).Number = 50;
        Assert.True(_t.Timer.Armed);
        vm.OnClosing();
        Assert.False(_t.Applier.HasPending);
        Assert.Contains("save", _t.Calls);
        Assert.Contains("opacity", _t.Calls);
    }

    [Fact]
    public void SaveCompleted_FromTheServiceReachesTheBar()
    {
        using var vm = NewShell();
        _t.Service.Save();                             // a real save raises Saved
        Assert.False(vm.HasSaveError);
    }

    /// <summary>T5-1. The save bar's second line (P91) is in the bar's own template: the VM property alone put nothing on
    /// screen, and a misspelt binding or a deleted TextBlock left every other test green.</summary>
    [Fact]
    public void TheSaveBarTemplate_ShowsTheSecondLine_OnlyWhenThereIsOne()
    {
        var theme = File.ReadAllText(RepoPaths.File("SettingsUi", "Theme", "Base", "BaseTheme.xaml"));
        int start = theme.IndexOf("<DataTemplate x:Key=\"Fx.SaveError\">", StringComparison.Ordinal);
        Assert.True(start >= 0, "the save bar's template is in BaseTheme.xaml");
        var bar = theme[start..theme.IndexOf("</DataTemplate>", start, StringComparison.Ordinal)];
        int line = bar.IndexOf("Text=\"{Binding SaveErrorLine}\"", StringComparison.Ordinal);
        Assert.True(line > 0, "a TextBlock shows the line");
        Assert.True(bar.IndexOf("Visibility=\"{Binding HasSaveErrorLine,", line, StringComparison.Ordinal) > line, "and only when there is one");
    }
}
