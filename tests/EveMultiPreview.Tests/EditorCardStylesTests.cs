using System.Linq;
using System.Windows;
using System.Windows.Controls;
using EveMultiPreview.SettingsUi;
using Button = System.Windows.Controls.Button;

namespace EveMultiPreview.Tests;

/// <summary>Spec §5.4: the hand-built editors follow a look through EditorCard, which gives each part a keyed style. The
/// keyed buttons of Windows 11 are Fluent's button with other metrics (plan S1, ruling 5).</summary>
public class EditorCardStylesTests
{
    [Fact]
    public void EachPart_HasItsKeyedStyle() => Sta.Run(() =>
    {
        var window = TestStyles.Window(UiStyles.Current);
        var value = EditorCard.Value("Fixture Alpha");
        var secondary = EditorCard.Value("Jita", secondary: true);
        var key = EditorCard.HotkeyButton("^F1", () => { });
        var swatch = EditorCard.Swatch("#FF0000", () => { });
        var chip = EditorCard.Chip("Fixture Alpha", () => { });
        var open = EditorCard.Open("Open Fixture Alpha", () => { });
        window.Content = new StackPanel { Children = { value, secondary, key, swatch, chip, open } };
        window.Show();
        try
        {
            Assert.Same(window.FindResource("Fx.Value"), value.Style);
            Assert.Same(window.FindResource("Fx.ValueSecondary"), secondary.Style);
            Assert.Same(window.FindResource("Fx.KeyCap"), key.Style);
            Assert.Same(window.FindResource("Fx.Swatch"), swatch.Style);
            Assert.Same(window.FindResource("Fx.Chip"), chip.Style);
            Assert.Same(window.FindResource("Fx.IconButton"), open.Style);
            // The applier's Fluent dictionary: WPF puts its own copy of it into a shown window, so the window's may differ.
            var fluentButton = UiStyles.Current.Controls![typeof(Button)];
            foreach (var name in new[] { "Fx.KeyCap", "Fx.Swatch", "Fx.IconButton" })
                Assert.Same(fluentButton, ((Style)window.FindResource(name)).BasedOn);
            Assert.Equal((14.0, 12.0), (value.FontSize, secondary.FontSize));   // Fx.Size.Body and Fx.Size.Desc of Windows 11
        }
        finally { window.Close(); }
    });
}
