using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class DynamicPageTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static IReadOnlyList<PageDef> Pages() => new[]
    {
        new PageDef("clients.characters", NavGroup.Clients, new[]
        {
            new SectionDef("clients.characters.main", new PageItem[] { new SettingItem(Setting.Toggle("clients.characters.x", s => s.ShowSessionTimer)) }),
        }),
        new PageDef("clients.other", NavGroup.Clients, new[]
        {
            new SectionDef("clients.other.main", new PageItem[] { new SettingItem(Setting.Toggle("clients.other.x", s => s.ShowSystemName)) }),
        }),
    };

    /// <summary>A stand-in for the character page (Task 5): "person/&lt;name&gt;".</summary>
    private static PageDef? Resolve(string id) => id.StartsWith("person/")
        ? new PageDef(id, NavGroup.Clients, new[]
          {
              new SectionDef("person.main", new PageItem[] { new SettingItem(Setting.Toggle("person.flag", s => s.ShowSessionTimer)) }),
          }) { Title = id["person/".Length..], ParentId = "clients.characters", Template = "person" }
        : null;

    [Fact]
    public void Template_SharesKeysAndHelp()
    {
        var page = Resolve("person/Logi")!;
        Assert.Equal("L.S.Page.person", page.TitleKey);
        Assert.Equal("L.S.Page.person.Desc", page.DescKey);
        Assert.Equal("person", page.HelpId);
        Assert.Equal("clients.characters", new PageDef("clients.characters", NavGroup.Clients, new SectionDef[0]).HelpId);
    }

    [Fact]
    public void DynamicPage_OpensWithItsParentSelected()
    {
        using var vm = new ShellVM(_t.Ctx, Pages(), a => a(), Resolve);
        vm.Navigate("person/Logi");
        Assert.Equal("Logi", vm.Current!.Page.Title);
        Assert.Equal("L.S.Page.clients.characters", vm.GroupTitleKey);       // breadcrumb "Characters › Logi"
        Assert.Equal("clients.characters", vm.BreadcrumbTargetId);
        var clients = vm.Groups.Single(g => g.Group == NavGroup.Clients);
        Assert.True(clients.IsExpanded);
        Assert.True(clients.Pages.Single(p => p.Page.Id == "clients.characters").IsSelected);
        Assert.Same(vm.Current, Reopen(vm, "person/Logi"));                  // built once, then reused
    }

    private static PageVM Reopen(ShellVM vm, string id) { vm.Navigate("clients.other"); vm.Navigate(id); return vm.Current!; }

    [Fact]
    public void UnknownPage_IsIgnored()
    {
        using var vm = new ShellVM(_t.Ctx, Pages(), a => a(), Resolve);
        vm.Navigate("nowhere/at all");
        Assert.Equal("clients.characters", vm.Current!.Page.Id);
    }

    [Fact]
    public void BreadcrumbOfAStaticPage_OpensItsGroupsFirstPage()
    {
        using var vm = new ShellVM(_t.Ctx, Pages(), a => a(), Resolve);
        vm.Navigate("clients.other");
        Assert.Equal("L.S.Nav.Clients", vm.GroupTitleKey);
        Assert.Equal("clients.characters", vm.BreadcrumbTargetId);
    }

    [Fact]
    public void EditorShowIf_FollowsSettings()
    {
        var page = new PageVM(new PageDef("test", NavGroup.App, new[]
        {
            new SectionDef("test.sec", new PageItem[]
            {
                new SettingItem(Setting.Toggle("test.parent", s => s.MinimizeInactiveClients)),
                new EditorItem("test.editor") { ShowIf = s => s.MinimizeInactiveClients },
            }),
        }), _t.Ctx);
        var editor = page.Find("test.editor")!;
        Assert.False(editor.IsVisible);
        ((SettingVM)page.Find("test.parent")!).IsOn = true;
        Assert.True(editor.IsVisible);
    }

    [Fact]
    public void Known_ListsRunningFirstThenStoredNames_OnceEach()
    {
        var s = _t.Service.Settings;
        var p = CharacterDirectory.Current(s);
        p.Hotkeys["Zed"] = new HotkeyBinding { Key = "F1" };
        p.ThumbnailVisibility["alpha"] = 1;
        p.DontMinimizeClients.Add("ZED");                       // same character, other case: listed once
        s.ThumbnailAnnotations["Bravo"] = "Scout";
        s.Profiles["Other"] = new Profile { Hotkeys = { ["Elsewhere"] = new HotkeyBinding() } };
        Assert.Equal(new[] { "Running", "alpha", "Bravo", "Zed" }, CharacterDirectory.Known(s, new[] { "Running" }));
        Assert.Contains("Elsewhere", CharacterDirectory.AllKnown(s, new string[0]));
        Assert.DoesNotContain("Elsewhere", CharacterDirectory.Known(s, new string[0]));
    }

    [Fact]
    public void Running_IsEmptyWithoutAThumbnailManager() => Assert.Empty(CharacterDirectory.Running(_t.Ctx));

    [Fact]
    public void Shell_ShowsALiteralTitle() => Sta.Run(() =>
    {
        var shell = new SettingsShell(_t.Service, new AppServices(), new FakeTimer(), Pages(), Resolve)
        {
            Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false, ShowInTaskbar = false,
        };
        var strings = new ResourceDictionary();
        foreach (var (k, v) in TestStrings.English()) strings[k] = v;
        strings["L.S.Page.clients.characters"] = "Characters";
        strings["L.S.Page.person"] = "Person";
        shell.Resources.MergedDictionaries.Add(strings);
        shell.Show();
        try
        {
            shell.Navigate("person/Logi");
            ((FrameworkElement)shell.Content).UpdateLayout();
            Snapshot.Save((FrameworkElement)shell.Content, "shell-dynamic-page");
            var texts = Descendants(shell).OfType<TextBlock>().Select(t => t.Text).ToList();
            Assert.Contains("Logi", texts);          // the literal title, not "Person"
            Assert.Contains("Characters", texts);    // the parent in the breadcrumb
            Assert.DoesNotContain("Person", texts);
        }
        finally { shell.Close(); }
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}
