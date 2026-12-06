using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Spec §5.4: upper case is a property a text style sets from a token, and it follows the language; the
/// numbers a look shows come from the view models.</summary>
public class LocCaseTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    [Fact]
    public void Upper_WritesTheKeysText_InCapitals_AndFollowsALanguageSwitch() => Sta.Run(() =>
    {
        var text = new TextBlock();
        var host = new StackPanel { Children = { text } };
        host.Resources["L.Test.Sounds"] = "Звуки";
        Loc.SetCase(text, TextCase.Upper);
        Loc.SetKey(text, "L.Test.Sounds");
        Assert.Equal("ЗВУКИ", text.Text);
        host.Resources["L.Test.Sounds"] = "Оповещения";   // what a language switch does
        Assert.Equal("ОПОВЕЩЕНИЯ", text.Text);
        Loc.SetCase(text, TextCase.Normal);
        Assert.Equal("Оповещения", text.Text);
        host.Resources["L.Test.Sounds"] = "Звуки";
        Assert.Equal("Звуки", text.Text);
    });

    /// <summary>Plan S1, ruling 16: text that Loc did not put in (a character's name) is never upper-cased.</summary>
    [Fact]
    public void ACaseChange_NeverTouchesTextLocDidNotPutIn() => Sta.Run(() =>
    {
        var text = new TextBlock { Text = "Fixture Alpha" };
        Loc.SetCase(text, TextCase.Upper);
        Assert.Equal("Fixture Alpha", text.Text);
    });

    [Fact]
    public void ATextStyle_SetsTheCase_FromItsToken() => Sta.Run(() =>
    {
        var window = TestStyles.Window(UiStyles.Current);
        window.Resources["L.Test.Section"] = "Sounds";
        var text = new TextBlock();
        text.SetResourceReference(FrameworkElement.StyleProperty, "Fx.SectionTitle");
        Loc.SetKey(text, "L.Test.Section");
        window.Content = text;
        window.Show();
        try
        {
            Assert.Equal("Sounds", text.Text);
            var upper = new ResourceDictionary { ["Fx.Case.Section"] = TextCase.Upper };
            window.Resources.MergedDictionaries.Add(upper);
            Assert.Equal("SOUNDS", text.Text);
            window.Resources.MergedDictionaries.Remove(upper);
            Assert.Equal("Sounds", text.Text);
        }
        finally { window.Close(); }
    });

    [Fact]
    public void TheNavigation_AndAPagesSections_AreNumberedFromOne() => Sta.Run(() =>
    {
        var vm = new ShellVM(_t.Ctx, SettingsRegistry.Pages, a => a());
        try
        {
            Assert.Equal(1, vm.HomeOrdinal);
            Assert.Equal(Enumerable.Range(2, vm.Groups.Count), vm.Groups.Select(g => g.Ordinal));
            foreach (var group in vm.Groups)
            {
                Assert.Equal(Enumerable.Range(1, group.Pages.Count), group.Pages.Select(p => p.Ordinal));
                Assert.All(group.Pages, p => Assert.Equal(group.Ordinal, p.GroupOrdinal));
            }
            // The sections shown are numbered 1, 2, 3 in order; one hidden by Simple mode or a card's ShowIf keeps 0 (fix round C).
            // A page with a hidden section AND shown ones (final review M-6: the first page with three sections had none
            // hidden, so the hidden half checked nothing).
            var page = SettingsRegistry.Pages.Select(p => new PageVM(p, _t.Ctx))
                .FirstOrDefault(p => p.Sections.Count(s => s.IsVisible) >= 2 && p.Sections.Any(s => !s.IsVisible));
            Assert.True(page != null, "no page has a hidden section beside shown ones: the hidden half would check nothing");
            var shown = page!.Sections.Where(s => s.IsVisible).Select(s => s.Ordinal).ToList();
            Assert.Equal(Enumerable.Range(1, shown.Count), shown);
            var hidden = page.Sections.Where(s => !s.IsVisible).ToList();
            Assert.NotEmpty(hidden);
            Assert.All(hidden, s => Assert.Equal(0, s.Ordinal));
        }
        finally { vm.Dispose(); }
    });

    /// <summary>The S1 carry, settled with Compact, the first look that writes in capitals (UI styles spec §5.4): German
    /// "ß" is written "SS", and a screen reader reads the words as written, not a word in capitals it would spell.</summary>
    [Theory]
    [InlineData("Größe", "GRÖSSE")]
    [InlineData("Alert sounds", "ALERT SOUNDS")]
    [InlineData("", "")]
    public void Upper_WritesCapitals_AndSharpSAsSS(string text, string upper) => Assert.Equal(upper, Loc.Upper(text));

    [Fact]
    public void AnUpperCaseText_IsReadAsWritten_AndLosesThatNameWhenItsCaseGoesBack() => Sta.Run(() =>
    {
        var text = new TextBlock();
        text.Resources["L.T.Heading"] = "Do not disturb";
        Loc.SetCase(text, TextCase.Upper);
        Loc.SetKey(text, "L.T.Heading");
        Assert.Equal("DO NOT DISTURB", text.Text);
        Assert.Equal("Do not disturb", AutomationProperties.GetName(text));
        Loc.SetCase(text, TextCase.Normal);
        Assert.Equal("Do not disturb", text.Text);
        Assert.Equal(DependencyProperty.UnsetValue, text.ReadLocalValue(AutomationProperties.NameProperty));
    });

    /// <summary>A name the text was given by its own NameKey is left alone by the case.</summary>
    [Fact]
    public void ANameOfItsOwn_IsKept() => Sta.Run(() =>
    {
        var text = new TextBlock();
        text.Resources["L.T.Heading"] = "Do not disturb";
        text.Resources["L.T.Name"] = "Quiet";
        Loc.SetNameKey(text, "L.T.Name");
        Loc.SetCase(text, TextCase.Upper);
        Loc.SetKey(text, "L.T.Heading");
        Assert.Equal("DO NOT DISTURB", text.Text);
        Assert.Equal("Quiet", AutomationProperties.GetName(text));
    });
}
