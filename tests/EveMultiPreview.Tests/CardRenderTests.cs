#pragma warning disable WPF0001 // Window.ThemeMode is experimental; the test sets it like SettingsShell will.
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Color = System.Windows.Media.Color;

namespace EveMultiPreview.Tests;

public class CardRenderTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static PageDef SamplePage() => new("test", NavGroup.App, new[]
    {
        new SectionDef("test.cards", new PageItem[]
        {
            new SettingItem(Setting.Toggle("test.toggle", s => s.ShowSessionTimer)),
            new SettingItem(Setting.Choice("test.choice", s => s.CtrlClickAction, new[] { new ChoiceOption(0, "L.S.On"), new ChoiceOption(1, "L.S.Off") })),
            new SettingItem(Setting.Segmented("test.segmented", s => s.ShiftClickAction, new[] { new ChoiceOption(1, "L.S.On"), new ChoiceOption(2, "L.S.Off") })),
            new SettingItem(Setting.Slider("test.slider", s => s.ThumbnailOpacity, 0, 100, unitKey: "L.S.Unit.Percent")),
            new SettingItem(Setting.Number("test.number", s => s.CycleDelayMs, 25, 2000)),
            new SettingItem(Setting.Text("test.text", s => s.ThumbnailTextFont)),
            new SettingItem(Setting.Folder("test.folder", s => s.ChatLogDirectory)),
            new SettingItem(Setting.File("test.file", s => s.CycleWrapSoundFile)),
            new SettingItem(Setting.Color("test.color", s => s.ThumbnailBackgroundColor)),
            new SettingItem(Setting.Hotkey("test.hotkey", s => s.SuspendHotkey)),
            new ActionRow("test.actions", new[] { new ActionDef("test.go", _ => { }), new ActionDef("test.delete", _ => { }) { Destructive = true } }),
            new InfoItem("test.info", InfoSeverity.Warning),
        }),
    });

    [Fact]
    public void EveryItemKind_HasATemplate() => Sta.Run(() =>
    {
        var cards = new BaseTheme();
        var page = new PageVM(SamplePage(), _t.Ctx);
        foreach (var item in page.Items)
        {
            var key = CardList.TemplateKeyFor(item);
            Assert.True(key != null && cards.Contains(key), $"No template for {item.Id} ({key})");
        }
        foreach (SettingKind kind in Enum.GetValues(typeof(SettingKind)))
            Assert.True(cards.Contains("Fx.Card." + kind), "No card template for kind " + kind);
    });

    [Fact]
    public void SamplePage_RendersWithFluentDarkStyles() => Sta.Run(() =>
    {
        var page = new PageVM(SamplePage(), _t.Ctx);
        var cards = TestStyles.Resources();
        var resources = new ResourceDictionary();
        resources.MergedDictionaries.Add(cards);
        foreach (var (k, v) in TestStrings.English()) resources[k] = v;
        // Sample ids have no strings; an unresolved Loc.Key renders blank, so give each a label.
        resources["L.S.Sec.test.cards"] = "Sample section";
        foreach (var item in page.Items) resources["L.S." + item.Id] = "Card " + item.Id;
        resources["L.S.test.toggle.Desc"] = "A description under the label";
        resources["L.S.Act.test.go"] = "Run";
        resources["L.S.Act.test.delete"] = "Delete";
        resources["L.S.test.info"] = "Warning: this is an info line";
        var body = new ItemsControl { ItemsSource = page.Sections, ItemTemplate = (DataTemplate)cards["Fx.Section"], Width = 900 };
        var root = new Grid { Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), Children = { body } };
        var window = new Window
        {
            ThemeMode = ThemeMode.Dark, Resources = resources, Content = root,
            Width = 960, Height = 1100, Left = -10000, Top = -10000,
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
        };
        window.Show();
        try
        {
            root.UpdateLayout();
            var path = Snapshot.Save(root, "cards-sample-page");
            Assert.True(body.ActualHeight > 600, $"Cards did not lay out (height {body.ActualHeight}). See {path}");
        }
        finally { window.Close(); }
    });
}
