using System.Linq;
using System.Windows;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Resources and windows of a look, for tests (plan S1).</summary>
public static class TestStyles
{
    /// <summary>A window with the look of <paramref name="style"/> (the current look: a test that wants another sets it
    /// first), attached, off-screen, not shown. Close it when done.</summary>
    public static Window Window(UiStyle style)
    {
        if (style != UiStyles.Current) throw new InvalidOperationException($"`{style.Id}` is not the current look: set it first");
        var window = new Window
        {
            Left = -10000, Top = -10000, Width = 400, Height = 300, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None,
        };
        UiStyles.Attach(window);
        return window;
    }

    /// <summary>The look of the current style for an element built alone, outside a window (a help pane, a list of
    /// cards): what a window attached to the style gives its content (spec §5.2, rule 4). Merge it first.</summary>
    public static ResourceDictionary Resources()
    {
        var resources = new ResourceDictionary();
        resources.MergedDictionaries.Add(UiStyles.Base);
        resources.MergedDictionaries.Add(UiStyles.Current.Dictionary);
        return resources;
    }

    /// <summary>Gives <paramref name="element"/> the look of the current style, as its first merged dictionary.</summary>
    public static T Apply<T>(T element) where T : FrameworkElement
    {
        element.Resources.MergedDictionaries.Insert(0, Resources());
        return element;
    }

    /// <summary>Makes <paramref name="style"/> the current look until the result is disposed, then Windows 11's again
    /// (a test never leaves another look behind for the next).</summary>
    public static IDisposable Use(UiStyle style)
    {
        UiStyles.Set(style);
        return new BackToWindows11();
    }

    private sealed class BackToWindows11 : IDisposable
    {
        public void Dispose() => UiStyles.Set(UiStyles.Windows11);
    }

    /// <summary>The Fluent dictionary merged somewhere under <paramref name="resources"/>, or null.</summary>
    public static ResourceDictionary? FluentIn(ResourceDictionary resources)
    {
        foreach (var merged in resources.MergedDictionaries)
        {
            if (merged.Source?.OriginalString.Contains("PresentationFramework.Fluent", StringComparison.OrdinalIgnoreCase) == true) return merged;
            if (FluentIn(merged) is { } inner) return inner;
        }
        return null;
    }
}
