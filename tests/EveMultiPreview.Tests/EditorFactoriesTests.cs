using System.Linq;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>An EditorItem names its editor by id; the Windows-only EditorFactories builds it. The page definitions stay
/// plain data (the Linux build compiles them), so the map and the pages must agree.</summary>
public class EditorFactoriesTests : IDisposable
{
    private const string Pilot = "Fixture Pilot";
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static string[] EditorIds() =>
        SettingsRegistry.Items.OfType<EditorItem>()
            .Concat(CharacterPage.Build(Pilot).Sections.SelectMany(s => s.Items).OfType<EditorItem>())
            .Select(e => e.Id).Distinct().ToArray();

    [Fact]
    public void EveryEditorItemHasAFactory()
    {
        var missing = EditorIds().Except(EditorFactories.Ids).ToList();
        Assert.True(missing.Count == 0, "no factory for: " + string.Join(", ", missing));
    }

    [Fact]
    public void EveryFactoryHasAnEditorItem()
    {
        var dead = EditorFactories.Ids.Except(EditorIds()).ToList();
        Assert.True(dead.Count == 0, "no page uses: " + string.Join(", ", dead));
    }

    [Fact]
    public void CharacterEditorsCarryTheirName()
    {
        var items = CharacterPage.Build(Pilot).Sections.SelectMany(s => s.Items).OfType<EditorItem>().ToDictionary(e => e.Id);
        foreach (var id in new[] { "character.cycle", "character.size", "character.statsPicker" })
            Assert.Equal(Pilot, items[id].Arg);
        Assert.All(SettingsRegistry.Pages.SelectMany(p => p.Sections).SelectMany(s => s.Items).OfType<EditorItem>(), e => Assert.Null(e.Arg));
    }

    [Fact]
    public void UnknownIdThrowsNamingIt()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => EditorFactories.Create(new EditorItem("no.such.editor"), _t.Ctx));
        Assert.Contains("no.such.editor", ex.Message);
    }

    [Fact]
    public void AnOverride_BuildsTheIdUntilDisposed_AndIsNotAnId() => Sta.Run(() =>
    {
        var item = new EditorItem("test.override");
        using (EditorFactories.Override("test.override", _ => new System.Windows.Controls.TextBlock { Text = "made" }))
        {
            Assert.Equal("made", ((System.Windows.Controls.TextBlock)EditorFactories.Create(item, _t.Ctx)).Text);
            Assert.DoesNotContain("test.override", EditorFactories.Ids);
        }
        Assert.Throws<InvalidOperationException>(() => EditorFactories.Create(item, _t.Ctx));
    });
}
