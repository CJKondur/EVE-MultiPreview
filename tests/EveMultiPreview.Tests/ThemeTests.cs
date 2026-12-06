using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;

namespace EveMultiPreview.Tests;

public class ThemeTests
{
    [Fact]
    public void Theme_DefinesTheSpecTokens() => Sta.Run(() =>
    {
        var t = UiStyles.Windows11.Dictionary;
        Assert.Equal(Color.FromRgb(0x20, 0x20, 0x20), (Color)t["Fx.Bg"]);
        Assert.Equal(Color.FromRgb(0x2B, 0x2B, 0x2B), (Color)t["Fx.CardColor"]);
        Assert.Equal(Color.FromRgb(0x32, 0x32, 0x32), (Color)t["Fx.CardHover"]);
        Assert.Equal(Color.FromRgb(0x38, 0x38, 0x38), (Color)t["Fx.Control"]);
        Assert.Equal(Color.FromRgb(0x3A, 0x3A, 0x3A), (Color)t["Fx.Border"]);
        Assert.Equal(Color.FromRgb(0xAB, 0xAB, 0xAB), (Color)t["Fx.TextSecondary"]);
        Assert.Equal(Color.FromRgb(0x4C, 0xC2, 0xFF), (Color)t["Fx.Accent"]);
        Assert.Equal(Color.FromRgb(0xFF, 0x99, 0xA4), (Color)t["Fx.Critical"]);
        Assert.Equal(Color.FromRgb(0xFC, 0xE1, 0x00), (Color)t["Fx.Warning"]);
        Assert.Equal(Color.FromRgb(0x60, 0xCD, 0xFF), (Color)t["Fx.InfoColor"]);   // Fx.Info is the info line's template (ruling 19)
        Assert.Equal(new CornerRadius(6), (CornerRadius)t["Fx.Radius"]);
    });

    [Fact]
    public void Loc_FollowsResourceChanges() => Sta.Run(() =>
    {
        var text = new TextBlock();
        var host = new StackPanel { Children = { text } };
        host.Resources["L.Test.Hello"] = "Hello";
        Loc.SetKey(text, "L.Test.Hello");
        Assert.Equal("Hello", text.Text);
        host.Resources["L.Test.Hello"] = "Hallo";       // what a language switch does to the merged dictionaries
        Assert.Equal("Hallo", text.Text);
        Loc.SetKey(text, null);
        Assert.Equal("", text.Text);
    });

    [Theory]
    [InlineData("ja", "Yu Gothic UI")]
    [InlineData("ko", "Malgun Gothic")]
    [InlineData("zh", "Microsoft YaHei UI")]
    [InlineData("de", "Segoe UI Variable Text, Segoe UI")]
    [InlineData("en", "Segoe UI Variable Text, Segoe UI")]
    public void UiFont_PicksCjkFamilies(string lang, string family) =>
        Assert.Equal(family, UiFont.For(lang).Source);

    /// <summary>Spec §14: a window attached in Windows 11 draws Fluent's dark button, with no ThemeMode anywhere (the
    /// applier merges Fluent's dictionary by hand; LookScanTests.NoThemeModeAnywhere holds the rest).</summary>
    [Fact]
    public void AWindowAttachedInWindows11_DrawsFluentsDarkButton() => Sta.Run(() =>
    {
        var button = new Button { Content = "Fluent", Width = 140, Height = 32, HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        var toggle = new System.Windows.Controls.Primitives.ToggleButton { Content = "On", IsChecked = true, Width = 140, Height = 32, HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        var panel = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), Children = { button, toggle } };
        var window = TestStyles.Window(UiStyles.Windows11);
        window.Width = 220;
        window.Height = 120;
        window.Content = panel;
        window.Show();
        try
        {
            panel.UpdateLayout();
            Snapshot.Save(panel, "theme-window-attached");
            // Without a theme, WPF's Aero2 paints a light-grey button (#DDDDDD, luminance ~0.87).
            var px = Snapshot.PixelAt(panel, button, offsetX: 6);
            Assert.True(Snapshot.Luminance(px) < 0.35, $"Button paints {px}: the applier did not give the window Fluent dark.");
        }
        finally { window.Close(); }
    });
}
