using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using CheckBox = System.Windows.Controls.CheckBox;
using Point = System.Windows.Point;
using TextBox = System.Windows.Controls.TextBox;

namespace EveMultiPreview.Tests;

/// <summary>Plan 3d: every control has a screen-reader name, search outlines whatever it lands on, info lines say
/// their severity by shape, and switch-column headers sit over their switches.</summary>
public class AccessibilityTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    [Fact]
    public void EveryControl_HasAScreenReaderName() => Sta.Run(() =>
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        var unnamed = new List<string>();
        foreach (var id in SettingsRegistry.Pages.Select(p => p.Id).Append(CharacterPage.IdFor("Logi")))
        {
            h.Open(id);
            unnamed.AddRange(h.UnnamedControls().Select(u => id + " → " + u));
        }
        Assert.True(unnamed.Count == 0, "No screen-reader name: " + string.Join(" | ", unnamed));
    });

    [Fact]
    public void SearchHighlight_ShowsOnInfoLinesAndEditors() => Sta.Run(() =>
    {
        using var _ = EditorFactories.Override("test.editor", _ => new System.Windows.Controls.TextBlock());
        var vm = new PageVM(SamplePage(InfoSeverity.Warning), _t.Ctx);
        var body = new ItemsControl { ItemsSource = vm.Sections, ItemTemplate = (DataTemplate)new BaseTheme()["Fx.Section"] };
        var window = Show(body);
        try
        {
            foreach (var item in vm.Items)
            {
                var outline = Named<Border>(body, item, "Highlight");
                Assert.Equal(Visibility.Collapsed, outline.Visibility);
                item.IsHighlighted = true;
                body.UpdateLayout();
                Assert.Equal(Visibility.Visible, outline.Visibility);
            }
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(InfoSeverity.Info, "\uE946", "Note")]
    [InlineData(InfoSeverity.Warning, "\uE7BA", "Warning")]
    [InlineData(InfoSeverity.Error, "\uEA39", "Problem")]
    public void InfoLines_ShowTheirSeverityAsAShape(InfoSeverity severity, string glyph, string name) => Sta.Run(() =>
    {
        using var _ = EditorFactories.Override("test.editor", _ => new System.Windows.Controls.TextBlock());
        var vm = new PageVM(SamplePage(severity), _t.Ctx);
        var body = new ItemsControl { ItemsSource = vm.Sections, ItemTemplate = (DataTemplate)new BaseTheme()["Fx.Section"] };
        var window = Show(body);
        try
        {
            var mark = Named<TextBlock>(body, vm.Items.OfType<InfoVM>().Single(), "Glyph");
            Assert.Equal(glyph, mark.Text);
            Assert.Equal(name, AutomationProperties.GetName(mark));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void SwitchColumns_CentreTheirHeaderOverTheSwitch() => Sta.Run(() =>
    {
        var events = new EventTableEditor(_t.Ctx);
        var severity = new SeverityTableEditor(_t.Ctx);
        var panel = new StackPanel { Children = { events, severity } };
        var window = Show(panel);
        try
        {
            foreach (var (editor, columns) in new (FrameworkElement, int[])[] { (events, new[] { 4, 5, 6 }), (severity, new[] { 3 }) })
            {
                var table = Logical<Grid>(editor).First(g => g.Children.OfType<CheckBox>().Any());
                foreach (var column in columns)
                {
                    var header = table.Children.OfType<TextBlock>().First(t => Grid.GetRow(t) == 0 && Grid.GetColumn(t) == column);
                    var cell = table.Children.OfType<CheckBox>().First(c => Grid.GetColumn(c) == column);
                    Assert.InRange(CentreX(header, table) - CentreX(cell, table), -1.5, 1.5);
                }
            }
        }
        finally { window.Close(); }
    });

    [Fact]
    public void CharacterSizeBoxes_NameThemselvesByKey_SoTheyFollowALanguageSwitch() => Sta.Run(() =>
    {
        var editor = new CharacterSizeEditor(_t.Ctx, "Logi");
        var window = Show(editor);
        try
        {
            var boxes = Visual(editor).OfType<TextBox>().ToList();
            Assert.Equal(2, boxes.Count);
            Assert.Equal("L.S.Slot.W", Loc.GetNameKey(boxes[0]));
            Assert.Equal("L.S.Slot.H", Loc.GetNameKey(boxes[1]));
        }
        finally { window.Close(); }
    });

    private static PageDef SamplePage(InfoSeverity severity) => new("test", NavGroup.App, new[]
    {
        new SectionDef("test.section", new PageItem[]
        {
            new InfoItem("test.info", severity),
            new EditorItem("test.editor"),
        }),
    });

    private static Window Show(FrameworkElement content)
    {
        var resources = new ResourceDictionary();
        resources.MergedDictionaries.Add(TestStyles.Resources());
        foreach (var (k, v) in TestStrings.English()) resources[k] = v;
        var window = new Window
        {
            Resources = resources, Content = content, Width = 1100, Height = 900, Left = -10000, Top = -10000,
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
        };
        window.Show();
        content.UpdateLayout();
        return window;
    }

    /// <summary>The element called <paramref name="name"/> inside the item container that shows <paramref name="item"/>.</summary>
    private static T Named<T>(DependencyObject root, ItemVM item, string name) where T : FrameworkElement
    {
        var container = Visual(root).OfType<ContentPresenter>().First(p => p.Content == item);
        return Visual(container).OfType<T>().Single(e => e.Name == name);
    }

    private static double CentreX(FrameworkElement e, UIElement table) => e.TranslatePoint(new Point(e.ActualWidth / 2, 0), table).X;

    private static IEnumerable<DependencyObject> Visual(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            yield return child;
            foreach (var d in Visual(child)) yield return d;
        }
    }

    private static IEnumerable<T> Logical<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T hit) yield return hit;
            foreach (var deeper in Logical<T>(child)) yield return deeper;
        }
    }
}
