using System.Collections.Generic;
using System.Linq;
using System.Windows.Automation.Peers;
using EveMultiPreview.SettingsUi;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>Plan S5: what a screen reader is given. A table's column heading is a header (IDEAS P104); the avatar's
/// initial is decoration, not a word read before the profile's name (S3 m18).</summary>
public class ScreenReaderTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    public static IEnumerable<object[]> Looks => UiStyles.All.Select(s => new object[] { s.Id });

    /// <summary>A shown heading is a header item named by its text; a hidden one (a collapsed table) is not given to a reader
    /// (S5 final review M-1: the peer had made every heading a control element, shown or not).</summary>
    [Fact]
    public void AColumnsHeading_IsAHeaderItem_NamedByItsText() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(ShellHarness.English());
        var head = EditorTable.Head("L.S.Characters.ColCharacter");
        head.Text = "Character";
        h.Show(new System.Windows.Window { Width = 300, Height = 200, Content = new W.StackPanel { Children = { head } } });
        var peer = UIElementAutomationPeer.CreatePeerForElement(head)!;
        Assert.Equal(AutomationControlType.HeaderItem, peer.GetAutomationControlType());
        Assert.True(peer.IsControlElement());
        Assert.Equal("Character", peer.GetName());
        head.Visibility = System.Windows.Visibility.Collapsed;
        head.UpdateLayout();
        Assert.False(peer.IsControlElement(), "a hidden column heading is given to a reader");
    });

    /// <summary>The three tables a player meets build their headings with EditorTable.Head (Task 6 review, info 4): each
    /// first column's heading is heard as a header.</summary>
    [Theory]
    [InlineData("alerts.events", "L.S.Events.ColEvent")]
    [InlineData("alerts.look", "L.S.Severity.ColSeverity")]
    [InlineData("alerts.sounds", "L.S.Sounds.ColEvent")]
    public void EachTablesHeadings_AreHeaderItems(string page, string key) => Sta.Run(() =>
    {
        using var eve = new TempDir();
        ShellHarness.ShowEverything(_t.Service.Settings, eve.Path, _t.Service.ConfigDirectory);
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open(page, pumpMs: 200);
        var heads = SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>().Where(t => Loc.GetKey(t) == key && t.IsVisible).ToList();
        Assert.NotEmpty(heads);
        Assert.All(heads, t => Assert.Equal(AutomationControlType.HeaderItem, UIElementAutomationPeer.CreatePeerForElement(t)!.GetAutomationControlType()));
    });

    /// <summary>The looks whose profile button draws the avatar's initial (the other six show none).</summary>
    private static readonly HashSet<string> ShowAnInitial = new() { "windows11", "carbon", "compact", "daylight", "dusk", "neon" };

    [Theory]
    [MemberData(nameof(Looks))]
    public void TheProfilesInitial_IsNotReadAloud(string id) => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), style: UiStyles.Find(id));
        h.Open("home", pumpMs: 200);
        var initial = h.Shell.Vm.ProfileInitial;
        var read = SurfaceHarness.Descendants(h.Root).OfType<W.TextBlock>()
            .Where(t => t.Text == initial && t.IsVisible && t is not DecorativeText).ToList();
        Assert.True(read.Count == 0, $"{id}: the initial \"{initial}\" is read aloud {read.Count} time(s)");
        // Not vacuous (Task 6 review, 2): where the look draws the initial, it is there, as decoration.
        if (ShowAnInitial.Contains(id))
            Assert.Contains(SurfaceHarness.Descendants(h.Root).OfType<DecorativeText>(), t => t.Text == initial && t.IsVisible);
    });
}
