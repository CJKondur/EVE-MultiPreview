using System.Linq;
using System.Windows;
using System.Windows.Controls;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Spec §5.4: a hand-built editor's table has a header, rows and cells a look can reach, and its cells stay where
/// the editors and their tests find them (plan S1, ruling 10).</summary>
public class EditorTableTests
{
    [Fact]
    public void Cells_StayDirectChildrenOfTheGrid_OverTheirRowAndCellBorders() => Sta.Run(() =>
    {
        var table = new EditorTable();
        table.Reset(GridLength.Auto, new GridLength(1, GridUnitType.Star));
        int head = table.AddRow(header: true);
        var heading = EditorTable.Head("L.S.Characters.ColCharacter");
        table.Place(heading, head, 0);
        int row = table.AddRow();
        var name = new TextBlock { Text = "Fixture Alpha" };
        var wide = new TextBlock { Text = "Fixture Bravo Two" };
        table.Place(name, row, 0);
        table.Place(wide, table.AddRow(), 0, span: 2);
        var window = TestStyles.Window(UiStyles.Current);
        window.Content = new StackPanel { Children = { table } };
        window.Show();
        try
        {
            Assert.Same(table.Body, name.Parent);
            Assert.Equal((row, 0), (Grid.GetRow(name), Grid.GetColumn(name)));
            Assert.Equal(2, Grid.GetColumnSpan(wide));
            var borders = table.Body.Children.OfType<Border>().ToList();
            Assert.Equal(3 + 3, borders.Count);   // a border behind each of the 3 rows and each of the 3 cells
            Assert.All(borders, b => Assert.False(b.IsHitTestVisible));
            var rowBorder = borders.First(b => Grid.GetRow(b) == row && Grid.GetColumnSpan(b) == 2);
            Assert.True(table.Body.Children.IndexOf(rowBorder) < table.Body.Children.IndexOf(name));
            Assert.Equal("L.S.Characters.ColCharacter", Loc.GetKey(heading));
            Assert.Same(window.FindResource("Fx.Caption"), heading.Style);
            Assert.Same(window.FindResource("Fx.Table.Header"), borders.First(b => Grid.GetRow(b) == head && Grid.GetColumnSpan(b) == 2).Style);
            Assert.Same(window.FindResource("Fx.Table.Row"), rowBorder.Style);
            Assert.Same(window.FindResource("Fx.Table.Cell"), borders.First(b => Grid.GetRow(b) == row && Grid.GetColumnSpan(b) == 1).Style);
            Assert.Same(window.FindResource("Fx.Table"), table.Style);
        }
        finally { window.Close(); }

        table.Reset(GridLength.Auto);
        Assert.Empty(table.Body.Children);
        Assert.Empty(table.Body.RowDefinitions);
        Assert.Single(table.Body.ColumnDefinitions);
    });

    /// <summary>The S1 carry: a row whose cells are all collapsed collapses its row border and its cell borders too, so a
    /// look whose rows have a line or a height (here a row 24 high with a line) leaves no empty row behind.</summary>
    [Fact]
    public void ARowWhoseCellsAreAllCollapsed_IsGoneWhole() => Sta.Run(() =>
    {
        var table = new EditorTable();
        table.Resources["Fx.Table.Row"] = new Style(typeof(Border))
        {
            Setters = { new Setter(FrameworkElement.MinHeightProperty, 24.0), new Setter(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1)) },
        };
        table.Reset(GridLength.Auto, GridLength.Auto);
        int first = table.AddRow();
        table.Place(new TextBlock { Text = "Name" }, first, 0);
        int chat = table.AddRow();
        var label = new TextBlock { Text = "Channel" };
        var box = new System.Windows.Controls.TextBox();
        table.Place(label, chat, 0);
        table.Place(box, chat, 1);
        var window = TestStyles.Window(UiStyles.Current);
        window.Content = new StackPanel { Children = { table } };
        window.Show();
        try
        {
            var backs = table.Body.Children.OfType<Border>().Where(b => Grid.GetRow(b) == chat).ToList();
            Assert.Equal(3, backs.Count);   // the row's border and its two cells'
            label.Visibility = Visibility.Collapsed;
            table.UpdateLayout();
            Assert.All(backs, b => Assert.Equal(Visibility.Visible, b.Visibility));   // one cell is still shown
            box.Visibility = Visibility.Collapsed;
            table.UpdateLayout();
            Assert.All(backs, b => Assert.Equal(Visibility.Collapsed, b.Visibility));
            Assert.Equal(0, table.Body.RowDefinitions[chat].ActualHeight);
            box.Visibility = Visibility.Visible;
            table.UpdateLayout();
            Assert.All(backs, b => Assert.Equal(Visibility.Visible, b.Visibility));
            Assert.True(table.Body.RowDefinitions[chat].ActualHeight >= 24);
        }
        finally { window.Close(); }
    });
}
