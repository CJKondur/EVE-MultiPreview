using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Markup;

namespace EveMultiPreview.Tests;

/// <summary>The old settings window's look (UI styles spec §7.1, Classic's source): App.xaml's colours and the styles of
/// Views/SettingsWindow.xaml, read from the two files as they are in the repo. The old window itself is never made (it
/// needs App's resources and its services); its controls are drawn under this dictionary instead.</summary>
public static class OldWindow
{
    public static ResourceDictionary Resources()
    {
        var colours = File.ReadAllLines(RepoPaths.File("App.xaml")).Select(l => l.Trim())
            .Where(l => l.StartsWith("<Color x:Key=", StringComparison.Ordinal) || l.StartsWith("<SolidColorBrush x:Key=", StringComparison.Ordinal));
        var window = File.ReadAllText(RepoPaths.File("Views", "SettingsWindow.xaml"));
        int from = window.IndexOf("<Window.Resources>", StringComparison.Ordinal) + "<Window.Resources>".Length;
        int to = window.IndexOf("</Window.Resources>", StringComparison.Ordinal);
        var xaml = "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n"
                   + string.Join("\n", colours) + "\n" + window[from..to] + "\n</ResourceDictionary>";
        return (ResourceDictionary)XamlReader.Parse(xaml);
    }
}
