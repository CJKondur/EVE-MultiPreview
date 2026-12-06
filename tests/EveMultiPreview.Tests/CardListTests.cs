using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Spec §5.4: a card re-templates by itself when its look changes. The selector of before looked a card's
/// template up once, when the card was made, so a page had to be rebuilt to follow a switch.</summary>
public class CardListTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static PageDef OneToggle() => new("test", NavGroup.App, new[]
    {
        new SectionDef("test.cards", new PageItem[] { new SettingItem(Setting.Toggle("test.toggle", s => s.ShowSessionTimer)) }),
    });

    [Fact]
    public void ACard_FollowsItsTemplatesResource_WithoutBeingRebuilt() => Sta.Run(() =>
    {
        var page = new PageVM(OneToggle(), _t.Ctx);
        var list = new CardList { ItemsSource = page.Sections.Single().Items };
        var window = TestStyles.Window(UiStyles.Current);
        window.Content = list;
        window.Show();
        try
        {
            list.UpdateLayout();
            var presenter = (ContentPresenter)list.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.Same(UiStyles.Base["Fx.Card.Toggle"], presenter.ContentTemplate);
            // A look that draws the toggle card differently: merged after the others, as a switch would.
            var marked = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(Border)) };
            var other = new ResourceDictionary { ["Fx.Card.Toggle"] = marked };
            window.Resources.MergedDictionaries.Add(other);
            list.UpdateLayout();
            Assert.Same(presenter, (ContentPresenter)list.ItemContainerGenerator.ContainerFromIndex(0));   // the same card
            Assert.Same(marked, presenter.ContentTemplate);
            window.Resources.MergedDictionaries.Remove(other);
            Assert.Same(UiStyles.Base["Fx.Card.Toggle"], presenter.ContentTemplate);
        }
        finally { window.Close(); }
    });

    /// <summary>A card list moved to another parent (a look whose section template differs re-hosts it) keeps its cards'
    /// content: the text box in a card is the same one, with what was typed in it.</summary>
    [Fact]
    public void AMovedList_KeepsItsCardsContent() => Sta.Run(() =>
    {
        var page = new PageVM(new PageDef("test", NavGroup.App, new[]
        {
            new SectionDef("test.cards", new PageItem[] { new SettingItem(Setting.Text("test.text", s => s.QuietHoursFrom)) }),
        }), _t.Ctx);
        var list = new CardList { ItemsSource = page.Sections.Single().Items };
        var here = new ContentControl { Content = list };
        var there = new ContentControl();
        var window = TestStyles.Window(UiStyles.Current);
        window.Content = new StackPanel { Children = { here, there } };
        window.Show();
        try
        {
            list.UpdateLayout();
            System.Windows.Controls.TextBox Box() => SurfaceHarness.Descendants(list).OfType<System.Windows.Controls.TextBox>().First();
            var box = Box();
            box.Text = "typed";
            here.Content = null;
            there.Content = list;
            window.UpdateLayout();
            Assert.Same(box, Box());
            Assert.Equal("typed", box.Text);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void EveryItemKind_HasATemplateKey() => Sta.Run(() =>
    {
        var page = new PageVM(new PageDef("test", NavGroup.App, new[]
        {
            new SectionDef("test.kinds", new PageItem[]
            {
                new SettingItem(Setting.Toggle("test.toggle", s => s.ShowSessionTimer)),
                new ActionRow("test.actions", new[] { new ActionDef("test.go", _ => { }) }),
                new InfoItem("test.info", InfoSeverity.Info),
                new EditorItem("test.editor"),
            }),
        }), _t.Ctx);
        Assert.Equal(new[] { "Fx.Card.Toggle", "Fx.Card.Actions", "Fx.Info", "Fx.Editor" }, page.Items.Select(CardList.TemplateKeyFor));
    });
}
