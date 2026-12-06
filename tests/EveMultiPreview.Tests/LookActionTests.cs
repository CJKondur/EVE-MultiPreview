using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using Color = System.Windows.Media.Color;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>The Neon review (plan S5): only the base draws the card of action buttons; a look that draws a destructive
/// button its own way redefines one part, Look.Action, which keeps the base's margin, padding, command and label. Neon's
/// destructive button is the size of a plain one, and its red edge still reads on the card while pressed.</summary>
public class LookActionTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    [Fact]
    public void OnlyTheBase_DrawsTheActionsCard_AndEveryLookAction_KeepsTheBasesButton() => Sta.Run(() =>
    {
        foreach (var style in UiStyles.All)
            Assert.False(style.Dictionary.Contains("Fx.Card.Actions"), $"`{style.Id}` has its own Fx.Card.Actions: redefine Look.Action instead");
        Assert.True(UiStyles.Neon.Dictionary.Contains("Look.Action"), "Neon draws its destructive buttons through Look.Action");
        W.Button Load(object template) => Assert.IsType<W.Button>(((DataTemplate)template).LoadContent());
        var basic = Load(UiStyles.Base["Look.Action"]);
        foreach (var style in UiStyles.All.Where(s => s.Dictionary.Contains("Look.Action")))
        {
            var own = Load(style.Dictionary["Look.Action"]);
            Assert.Equal(basic.Margin, own.Margin);
            Assert.Equal(basic.Padding, own.Padding);
            Assert.Equal("Command", BindingOperations.GetBinding(own, W.Primitives.ButtonBase.CommandProperty)!.Path.Path);
            var label = Assert.IsType<W.AccessText>(own.Content);
            Assert.Equal("LabelKey", BindingOperations.GetBinding(label, Loc.KeyProperty)!.Path.Path);
        }
    });

    [Fact]
    public void Neon_ADestructiveButton_IsTheSizeOfAPlainOne() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Neon);
        var window = TestStyles.Window(UiStyles.Current);
        foreach (var kv in ShellHarness.English()) window.Resources[kv.Key] = kv.Value;
        window.Resources["L.S.Act.test.delete"] = "Delete";
        window.Resources["L.S.Act.test.reset"] = "Delete";   // the same word: only the edge differs
        var row = new ActionRowVM(new ActionRow("test.row", new[]
        {
            new ActionDef("test.delete", _ => { }) { Destructive = true },
            new ActionDef("test.reset", _ => { }),
        }), _t.Ctx);
        var host = new W.ContentControl { Content = row, ContentTemplate = (DataTemplate)window.FindResource("Fx.Card.Actions") };
        window.Content = host;
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.Show();
        try
        {
            host.UpdateLayout();
            var buttons = SurfaceHarness.Descendants(host).OfType<W.Button>().ToList();
            var destructive = buttons.Single(b => ((ActionVM)b.DataContext).IsDestructive);
            var plain = buttons.Single(b => !((ActionVM)b.DataContext).IsDestructive);
            Assert.Equal(2.0, destructive.BorderThickness.Top);   // the red edge is still 2 px
            Assert.Equal(plain.ActualWidth, destructive.ActualWidth, 2);
            Assert.Equal(plain.ActualHeight, destructive.ActualHeight, 2);
        }
        finally { window.Close(); }
    });

    private static double Luminance(Color c)
    {
        static double Lin(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    private static double Ratio(Color a, Color b)
    {
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <summary>Pressed, the kit's button fades (its IsPressed opacity): the red edge over Neon's card must still be 3 to 1
    /// (WCAG 1.4.11). Switched off is exempt (inactive controls) and stays at the kit's 0.5.</summary>
    [Fact]
    public void Neon_APressedDestructiveButtonsEdge_StaysThreeToOneOnTheCard() => Sta.Run(() =>
    {
        var d = UiStyles.Neon.Dictionary;
        double opacity = 1;
        for (var s = (Style?)d["Neon.Destructive"]; s != null; s = s.BasedOn)
            if (s.Setters.OfType<Setter>().FirstOrDefault(x => x.Property == W.Control.TemplateProperty)?.Value is W.ControlTemplate t)
            {
                opacity = t.Triggers.OfType<Trigger>().Where(x => x.Property == W.Primitives.ButtonBase.IsPressedProperty)
                    .SelectMany(x => x.Setters.OfType<Setter>()).Where(x => x.Property == UIElement.OpacityProperty)
                    .Select(x => (double)x.Value).DefaultIfEmpty(1).Min();
                break;
            }
        Assert.True(opacity < 1, "no pressed state found in Neon's destructive button");
        var critical = (Color)d["Fx.Critical"];
        var card = (Color)d["Fx.CardColor"];
        byte Mix(byte a, byte b) => (byte)Math.Round(a * opacity + b * (1 - opacity));
        var pressed = Color.FromRgb(Mix(critical.R, card.R), Mix(critical.G, card.G), Mix(critical.B, card.B));
        Assert.True(Ratio(pressed, card) >= 3.0, $"the pressed edge is {Ratio(pressed, card):F2} to 1 on the card");
    });
}
