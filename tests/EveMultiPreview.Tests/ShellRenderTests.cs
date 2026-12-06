using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class ShellRenderTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static IReadOnlyList<PageDef> Pages() => new[]
    {
        new PageDef("app.general", NavGroup.App, new[]
        {
            new SectionDef("app.general.main", new PageItem[]
            {
                new SettingItem(Setting.Toggle("app.general.timer", s => s.ShowSessionTimer)),
                new SettingItem(Setting.Slider("app.general.opacity", s => s.ThumbnailOpacity, 0, 100)),
            }),
        }),
        new PageDef("thumbs.look", NavGroup.Thumbnails, new[]
        {
            new SectionDef("thumbs.look.main", new PageItem[] { new SettingItem(Setting.Toggle("thumbs.look.top", s => s.ShowThumbnailsAlwaysOnTop)) }),
        }),
        new PageDef("thumbs.editor", NavGroup.Thumbnails, new[]
        {
            new SectionDef("thumbs.editor.main", new PageItem[]
            {
                new EditorItem("x.editor"),
            }),
        }),
    };

    [Fact]
    public void Shell_RendersOffScreen_AndClosingSaves() => Sta.Run(() =>
    {
        // The shell builds its own applier; give it its own fake timer and watch the service's saves.
        var shell = new SettingsShell(_t.Service, new AppServices(), new FakeTimer(), Pages())
        {
            Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false, ShowInTaskbar = false,
        };
        var strings = new ResourceDictionary();
        foreach (var (k, v) in TestStrings.English()) strings[k] = v;
        // The sample ids have no catalog strings; an unresolved Loc.Key renders blank.
        strings["L.S.Page.app.general"] = "General";
        strings["L.S.Page.app.general.Desc"] = "Everything about the app itself.";
        strings["L.S.Page.thumbs.look"] = "Look";
        strings["L.S.Sec.app.general.main"] = "Basics";
        strings["L.S.app.general.timer"] = "Show session timer";
        strings["L.S.app.general.timer.Desc"] = "Adds the elapsed time to each thumbnail.";
        strings["L.S.app.general.opacity"] = "Thumbnail opacity";
        shell.Resources.MergedDictionaries.Add(strings);
        var saves = new List<SaveStatus>();
        _t.Service.SaveCompleted += saves.Add;
        shell.Show();
        try
        {
            ((FrameworkElement)shell.Content).UpdateLayout();
            shell.Toast("Backup saved: test.json");
            ((FrameworkElement)shell.Content).UpdateLayout();
            Snapshot.Save((FrameworkElement)shell.Content, "shell-app-general");
            Assert.Contains("EVE", shell.Title);
            Assert.Equal("app.general", shell.Vm.Current!.Page.Id);
            // Each card container holds its template by a resource reference: the cards must really be in the tree.
            var cards = Descendants(shell).OfType<System.Windows.Controls.ContentPresenter>()
                .Count(p => p.Content is SettingVM && p.ActualHeight > 20 && VisualTreeHelper.GetChildrenCount(p) > 0);
            Assert.Equal(2, cards);
            Assert.True(shell.ToastShown);
        }
        finally { shell.Close(); }
        Assert.Contains(SaveStatus.Saved, saves);    // closing applied and saved (D5)
    });

    // An EditorVM caches its element; coming back to a page must not re-parent it ("element already has a logical parent").
    [Fact]
    public void Revisiting_APageWithAnEditor_DoesNotThrow() => Sta.Run(() =>
    {
        using var sample = EditorFactories.Override("x.editor", _ => new System.Windows.Controls.TextBlock { Text = "editor" });
        var shell = new SettingsShell(_t.Service, new AppServices(), new FakeTimer(), Pages())
        {
            Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false, ShowInTaskbar = false,
        };
        shell.Show();
        try
        {
            var root = (FrameworkElement)shell.Content;
            shell.Navigate("thumbs.editor");
            root.UpdateLayout();
            shell.Navigate("app.general");
            root.UpdateLayout();
            shell.Navigate("thumbs.editor");
            root.UpdateLayout();
            Assert.Equal("thumbs.editor", shell.Vm.Current!.Page.Id);
        }
        finally { shell.Close(); }
    });

    /// <summary>Ruling: the old and new windows share SettingsWindowWidth/Height. Each opens at the size the other saved,
    /// and the new one treats the untouched 1080×1080 default as "never resized". This pins today's behaviour.</summary>
    [Fact]
    public void Shell_OpensAtTheSizeEitherWindowSaved() => Sta.Run(() =>
    {
        var s = _t.Service.Settings;
        var area = SystemParameters.WorkArea;
        s.SettingsWindowWidth = 1100;                          // saved by the old window
        s.SettingsWindowHeight = 700;
        var shell = new SettingsShell(_t.Service, new AppServices(), new FakeTimer(), Pages())
        {
            Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false, ShowInTaskbar = false,
        };
        Assert.Equal((Math.Min(1100, area.Width), Math.Min(700, area.Height)), (shell.Width, shell.Height));
        shell.Show();
        shell.Width = 1300;
        shell.Close();
        Assert.Equal(1300, s.SettingsWindowWidth);             // the old window reads the same setting
        var defaults = new AppSettings();
        s.SettingsWindowWidth = defaults.SettingsWindowWidth;
        s.SettingsWindowHeight = defaults.SettingsWindowHeight;
        var fresh = new SettingsShell(_t.Service, new AppServices(), new FakeTimer(), Pages());
        Assert.Equal((Math.Min(1240, area.Width), Math.Min(800, area.Height)), (fresh.Width, fresh.Height));
        fresh.Close();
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
