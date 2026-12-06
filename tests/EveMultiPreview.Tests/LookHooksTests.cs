using System.Linq;
using System.Windows;
using EveMultiPreview.SettingsUi;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles plan S4, Task 1: two parts a look can draw its own way without a contract name: a severity in an
/// editor's table (Look.Severity) and a cell of a table's header row (Look.Table.HeadCell). Windows 11 and Classic draw
/// them as before (the parity pass proves the pixels).</summary>
public class LookHooksTests
{
    private static Window Shown(FrameworkElement content)
    {
        var window = TestStyles.Window(UiStyles.Current);
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.Content = content;
        window.Show();
        content.UpdateLayout();
        return window;
    }

    [Theory]
    [InlineData("critical", "L.S.Sev.critical", "Fx.Critical")]
    [InlineData("warning", "L.S.Sev.warning", "Fx.Warning")]
    [InlineData("info", "L.S.Sev.info", "Fx.InfoColor")]
    public void ASeverity_IsItsWordInItsColour_InWindows11AndClassic(string severity, string key, string colour) => Sta.Run(() =>
    {
        foreach (var style in new[] { UiStyles.Windows11, UiStyles.Classic })
        {
            using var look = style == UiStyles.Current ? null : TestStyles.Use(style);
            var word = AlertEvents.SeverityText(severity);
            var window = Shown(new W.StackPanel { Children = { word } });
            try
            {
                var text = SurfaceHarness.Descendants(word).OfType<W.TextBlock>().Single();
                Assert.Equal(key, Loc.GetKey(text));
                Assert.Equal((Color)style.Dictionary[colour], ((SolidColorBrush)text.Foreground).Color);
                Assert.False(word.Focusable);
                Assert.Equal(VerticalAlignment.Center, word.VerticalAlignment);
            }
            finally { window.Close(); }
        }
    });

    /// <summary>A look that defines its own Look.Severity draws that instead of the word.</summary>
    [Fact]
    public void ALooksOwnSeverity_IsDrawnInsteadOfTheWord() => Sta.Run(() =>
    {
        var probe = ProbeStyle.Like("t-own-severity", usesFluent: false,
            d => d["Look.Severity"] = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse)) });
        using var look = TestStyles.Use(probe);
        var word = AlertEvents.SeverityText("critical");
        var window = Shown(new W.StackPanel { Children = { word } });
        try
        {
            Assert.Single(SurfaceHarness.Descendants(word).OfType<System.Windows.Shapes.Ellipse>());
            Assert.Empty(SurfaceHarness.Descendants(word).OfType<W.TextBlock>());
        }
        finally { window.Close(); }
    });

    /// <summary>The cells of a header row take Look.Table.HeadCell, every other row's Fx.Table.Cell; Reset forgets which
    /// rows were headers.</summary>
    [Fact]
    public void AHeaderRowsCells_TakeTheHeadCellStyle_OtherRowsTheCellStyle() => Sta.Run(() =>
    {
        var table = new EditorTable();
        table.Reset(GridLength.Auto, GridLength.Auto);
        int head = table.AddRow(header: true);
        table.Place(EditorTable.Head("L.S.Characters.ColCharacter"), head, 0);
        int row = table.AddRow();
        table.Place(new W.TextBlock { Text = "Fixture Alpha" }, row, 0);
        var window = Shown(table);
        try
        {
            W.Border CellOf(int r) => table.Body.Children.OfType<W.Border>().First(b => W.Grid.GetRow(b) == r && W.Grid.GetColumnSpan(b) == 1);
            Assert.Same(window.FindResource("Look.Table.HeadCell"), CellOf(head).Style);
            Assert.Same(window.FindResource("Fx.Table.Cell"), CellOf(row).Style);
            table.Reset(GridLength.Auto, GridLength.Auto);
            int again = table.AddRow();
            Assert.Equal(head, again);
            table.Place(new W.TextBlock { Text = "Fixture Bravo" }, again, 0);
            Assert.Same(window.FindResource("Fx.Table.Cell"), CellOf(again).Style);
        }
        finally { window.Close(); }
    });
}
