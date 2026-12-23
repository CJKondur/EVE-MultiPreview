using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Button = System.Windows.Controls.Button;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace EveMultiPreview.SettingsUi;

/// <summary>Tools › Stats overlay › Numbers per character (old LvStatCharacters): every known character with a
/// summary of its own numbers, two in a row; a click anywhere on one opens its page at Choose numbers. Follows running clients by itself, so the old
/// Refresh button has no job. Reads only.</summary>
public sealed class StatCharactersEditor : System.Windows.Controls.UserControl, IRefreshable
{
    private readonly SettingsContext _ctx;
    private readonly StackPanel _list = new();
    private string _signature = "";

    public StatCharactersEditor(SettingsContext ctx)
    {
        _ctx = ctx;
        Content = EditorCard.Build("tools.stats.characterTable", null, _list);
        LiveRefresh.Attach(this, () => { if (Signature() != _signature) Refresh(); });
        Refresh();
    }

    /// <summary>The characters listed, in order.</summary>
    public IReadOnlyList<string> Names { get; private set; } = Array.Empty<string>();

    private IReadOnlyList<string> Current() => CharacterDirectory.Known(_ctx.S, CharacterDirectory.Running(_ctx));

    private string Signature() => string.Join("\n", Current().Select(n => n + "|" + Summary(n)));

    /// <summary>"Default", or how many numbers this character always and never shows.</summary>
    public string Summary(string name)
    {
        var (shown, hidden) = StatsFields.Counts(_ctx.S, name);
        return shown == 0 && hidden == 0
            ? SettingsContext.Str("L.S.StatsTable.Default")
            : string.Format(CultureInfo.CurrentCulture, SettingsContext.Str("L.S.StatsTable.Summary"), shown, hidden);
    }

    public void Refresh()
    {
        Names = Current();
        _signature = Signature();
        _list.Children.Clear();
        if (Names.Count == 0)
        {
            _list.Children.Add(EditorCard.Note("L.S.StatsTable.Empty"));
            return;
        }
        var tiles = new UniformGrid { Columns = 2, Margin = new Thickness(-4, 0, -4, 0) };   // the tiles' own 4 px margins
        foreach (var name in Names) tiles.Children.Add(Tile(name));
        _list.Children.Add(tiles);
    }

    /// <summary>One character: a button as wide as its column, the name over its summary and › at the right edge.</summary>
    private Button Tile(string name)
    {
        var title = EditorCard.Value(name, strong: true);
        var summary = EditorCard.Value(Summary(name), secondary: true);
        title.TextTrimming = summary.TextTrimming = TextTrimming.CharacterEllipsis;
        title.TextWrapping = summary.TextWrapping = TextWrapping.NoWrap;
        var text = new StackPanel { Children = { title, summary } };
        var arrow = new TextBlock { Text = "›", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        arrow.SetResourceReference(TextBlock.ForegroundProperty, "Fx.TextSecondaryBrush");
        DockPanel.SetDock(arrow, Dock.Right);
        var open = string.Format(SettingsContext.Str("L.S.Characters.Open"), name);
        var tile = new Button { Content = new DockPanel { Children = { arrow, text } }, Margin = new Thickness(4), ToolTip = open };
        tile.SetResourceReference(StyleProperty, "Look.Tile");
        AutomationProperties.SetName(tile, open);
        AutomationProperties.SetHelpText(tile, summary.Text);
        tile.Click += (_, _) => Open(name);
        return tile;
    }

    /// <summary>The character's page, at Choose numbers.</summary>
    public void Open(string name) => _ctx.Host.Navigate(CharacterPage.IdFor(name), "character.statsPicker");
}
