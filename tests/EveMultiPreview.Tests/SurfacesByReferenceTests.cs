using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EveMultiPreview.Models;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Color = System.Windows.Media.Color;

namespace EveMultiPreview.Tests;

/// <summary>Spec §8.2: the surfaces drawn in code follow a change of look while they are shown, because their parts take
/// the look's colours by resource reference (before, each part copied a brush once).</summary>
public class SurfacesByReferenceTests
{
    private static readonly Color Marked = Color.FromRgb(0x12, 0x34, 0x56);

    /// <summary>A dictionary that gives one brush another colour, merged last, as a change of look would.</summary>
    private static ResourceDictionary Marking(string brushKey)
    {
        var brush = new SolidColorBrush(Marked);
        brush.Freeze();
        return new ResourceDictionary { [brushKey] = brush };
    }

    [Fact]
    public void TheBell_TheToast_AndThePicker_FollowTheirBrushes() => Sta.Run(() =>
    {
        var hub = AlertHubVisuals.BuildHub();
        var toast = AlertHubVisuals.BuildToast("Fixture Alpha", "attack", Color.FromRgb(0xFF, 0x99, 0xA4), "Jita");
        var picker = AlertHubVisuals.BuildPickerButton(AlertHubVisuals.Glyphs.Up, current: false);
        var host = TestStyles.Apply(new StackPanel { Children = { hub.Root, toast, picker } });
        Assert.Equal(UiPalette.Current.Colour("Fx.Flyout"), ((SolidColorBrush)hub.Bell.Background).Color);
        host.Resources.MergedDictionaries.Add(Marking("Fx.FlyoutBrush"));
        Assert.Equal(Marked, ((SolidColorBrush)hub.Bell.Background).Color);
        Assert.Equal(Marked, ((SolidColorBrush)toast.Background).Color);
        Assert.Equal(Marked, ((SolidColorBrush)picker.Background).Color);
    });

    [Fact]
    public void TheHubsWindows_AreAttachedAsSurfaces() => Sta.Run(() =>
    {
        var hub = new AlertHub(new AppSettings());
        try
        {
            var window = Window.GetWindow(hub.Parts.Root)!;
            Assert.True(UiStyles.IsAttached(window));
            Assert.Null(TestStyles.FluentIn(window.Resources));
        }
        finally { hub.Dispose(); }
        var toast = new AlertToast("Fixture Alpha", "attack", Color.FromRgb(0xFF, 0x99, 0xA4), 6);
        try { Assert.True(UiStyles.IsAttached(toast.Window)); }
        finally { toast.Dispose(); }
    });

    [Fact]
    public void AWheelCard_FollowsItsBrush() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(ShellHarness.English());
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { "Fixture Alpha" }, _ => "Jita");
        var card = SurfaceHarness.Descendants(wheel).OfType<Border>().First(b => b.Width == QuickSwitchLayout.CardWidth);
        Assert.Equal(UiPalette.Current.Colour("Fx.CardColor"), ((SolidColorBrush)card.Background).Color);
        wheel.Resources.MergedDictionaries.Add(Marking("Fx.CardBrush"));
        Assert.Equal(Marked, ((SolidColorBrush)card.Background).Color);
    });
}
