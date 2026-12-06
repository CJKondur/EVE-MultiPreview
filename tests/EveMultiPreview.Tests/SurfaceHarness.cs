using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Bitmap = System.Drawing.Bitmap;
using Rectangle = System.Drawing.Rectangle;
using Size = System.Windows.Size;

namespace EveMultiPreview.Tests;

/// <summary>Plan 4: the surfaces around the settings window (alert hub, quick-switch wheel, setup wizard, update dialog)
/// rendered off-screen with a string catalog, as ShellHarness does for the settings window. The catalog is merged into
/// each window's resources ({DynamicResource L.*}) and stands behind LocalizationService.Str (text built in code). Create
/// and dispose it inside Sta.Run.</summary>
public sealed class SurfaceHarness : IDisposable
{
    private static readonly Regex RawKey = new(@"\bL\.[A-Z][A-Za-z]*\.");
    private readonly Func<string, string?>? _previous;
    private readonly List<Window> _windows = new();

    /// <param name="style">The look to show the surfaces in until the harness is disposed; null: Windows 11.</param>
    public SurfaceHarness(IReadOnlyDictionary<string, string> strings, string? fontLanguage = null, UiStyle? style = null)
    {
        if (style != null) _style = TestStyles.Use(style);
        Strings = strings;
        FontLanguage = fontLanguage;
        _previous = LocalizationService.DetachedStrings;
        LocalizationService.DetachedStrings = key => strings.TryGetValue(key, out var text) ? text : null;
    }

    public IReadOnlyDictionary<string, string> Strings { get; }
    public string? FontLanguage { get; }

    /// <summary>Shows <paramref name="window"/> off-screen, not activated, not in the taskbar, with the catalog in its
    /// resources (and the CJK font when asked). Closed on Dispose.</summary>
    public T Show<T>(T window) where T : Window
    {
        window.Left = -10000;
        window.Top = -10000;
        window.WindowStartupLocation = WindowStartupLocation.Manual;   // CenterScreen would move it onto a real monitor
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Resources.MergedDictionaries.Add(Catalog());
        UiStyles.UseLanguage(FontLanguage ?? "en");
        if (FontLanguage != null) window.FontFamily = UiFont.For(FontLanguage);
        _windows.Add(window);
        window.Show();
        ((FrameworkElement)window.Content).UpdateLayout();
        return window;
    }

    /// <summary>Lays a code-built element (a toast, the hub) out at its own size, ready to render. It is never shown.</summary>
    public T Lay<T>(T element) where T : FrameworkElement
    {
        element.Resources.MergedDictionaries.Add(TestStyles.Resources());   // what the hub's and a toast's window give it
        element.Resources.MergedDictionaries.Add(Catalog());
        if (FontLanguage != null) element.SetValue(TextElement.FontFamilyProperty, UiFont.For(FontLanguage));
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        element.Arrange(new Rect(element.DesiredSize));
        element.UpdateLayout();
        return element;
    }

    private ResourceDictionary Catalog()
    {
        var catalog = new ResourceDictionary();
        foreach (var (key, text) in Strings) catalog[key] = text;
        return catalog;
    }

    public void Dispose()
    {
        foreach (var w in _windows)
        {
            try { w.Close(); } catch (InvalidOperationException) { }
        }
        LocalizationService.DetachedStrings = _previous;
        _style?.Dispose();
    }

    private readonly IDisposable? _style;

    /// <summary>English, the +40 % pseudo-locale, or a language merged over English, as the app merges them.</summary>
    public static Dictionary<string, string> Catalog(string lang) => lang switch
    {
        "en" => ShellHarness.English(),
        "pseudo" => PseudoLocale.Catalog(),
        _ => ShellHarness.Language(lang),
    };

    /// <summary>Visible text that still reads like a resource key.</summary>
    public static IReadOnlyList<string> RawKeys(DependencyObject root) =>
        Texts(root).Where(t => RawKey.IsMatch(t.Text)).Select(t => t.Text).Distinct().ToList();

    /// <summary>Visible text the layout arranged smaller than it needs. Text that trims on purpose (a long character name
    /// on a toast or a wheel card ends in "…") doesn't count.</summary>
    public static IReadOnlyList<string> CutOff(DependencyObject root) =>
        Texts(root)
            .Where(t => t.TextTrimming == TextTrimming.None)
            .Where(t => LayoutInformation.GetLayoutClip(t) is { } clip
                        && (clip.Bounds.Width + 0.5 < t.ActualWidth || clip.Bounds.Height + 0.5 < t.ActualHeight))
            .Select(t => t.Text).Distinct().ToList();

    /// <summary>TextBlocks with text that are laid out and not collapsed (works for elements that were never shown).</summary>
    public static IEnumerable<TextBlock> Texts(DependencyObject root)
    {
        ExposeLabels(root);
        return Descendants(root).OfType<TextBlock>().Where(t => t.ActualWidth > 0 && !string.IsNullOrWhiteSpace(t.Text) && Shown(t, root));
    }

    /// <summary>A button's label is an AccessText (IDEAS #51), which keeps its words in the inlines of the TextBlock inside it
    /// and leaves that TextBlock's Text empty. A test that reads the words, or measures whether they fit, reads them from
    /// the TextBlock: give it the label without its marker (the underline of the key is not looked at by any test).</summary>
    public static void ExposeLabels(DependencyObject root)
    {
        foreach (var label in Descendants(root).OfType<AccessText>())
            if (VisualTreeHelper.GetChildrenCount(label) > 0 && VisualTreeHelper.GetChild(label, 0) is TextBlock inner
                && string.IsNullOrEmpty(inner.Text) && label.Text.Length > 0)
                inner.Text = EveMultiPreview.SettingsUi.AccessKeys.Strip(label.Text);
    }

    public static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    private static bool Shown(DependencyObject e, DependencyObject root)
    {
        for (var n = e; n != null; n = VisualTreeHelper.GetParent(n))
        {
            if (n is UIElement { Visibility: not Visibility.Visible }) return false;
            if (n == root) return true;
        }
        return true;
    }

    /// <summary>Plan 4 took the emoji and arrows out of the text of the restyled surfaces (the reference draws icons as
    /// glyphs, or none): "lang:key" for every key under <paramref name="prefix"/> that still has one, in any of the 9
    /// languages.</summary>
    public static IReadOnlyList<string> SymbolsIn(string prefix, params string[] except)
    {
        var found = new List<string>();
        foreach (var lang in new[] { "en", "zh", "ru", "de", "fr", "es", "ja", "ko", "it" })
            foreach (var (key, text) in TestStrings.Load(lang))
                if (key.StartsWith(prefix, StringComparison.Ordinal) && !except.Contains(key) && HasSymbol(text))
                    found.Add($"{lang}:{key}");
        return found;
    }

    private static bool HasSymbol(string text)
    {
        foreach (var ch in text)
        {
            if (char.IsSurrogate(ch) || ch == (char)0xFE0F) return true;                          // 📋 🚪 🔔 …, emoji style
            if (char.GetUnicodeCategory(ch) == UnicodeCategory.OtherSymbol) return true;       // ⚙ ✏ ❌ ⏸ ⬆ ✅ ⏳ …
            if (ch is >= (char)0x2190 and <= (char)0x21FF) return true;                                 // ← → ↗
        }
        return false;
    }
}

/// <summary>Draws a WinForms menu that was never shown into a bitmap (its window handle is created, nothing appears on
/// screen) and saves snapshots/&lt;name&gt;.png for a person to compare with the reference. Saving is best-effort.</summary>
public static class MenuSnapshot
{
    public static Bitmap Render(System.Windows.Forms.ToolStripDropDown menu, string? name = null)
    {
        menu.PerformLayout();
        menu.Size = menu.GetPreferredSize(System.Drawing.Size.Empty);
        _ = menu.Handle;
        var bmp = new Bitmap(menu.Width, menu.Height);
        menu.DrawToBitmap(bmp, new Rectangle(0, 0, menu.Width, menu.Height));
        if (name != null)
        {
            try
            {
                var dir = Path.Combine(AppContext.BaseDirectory, "snapshots");
                Directory.CreateDirectory(dir);
                bmp.Save(Path.Combine(dir, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException) { }
        }
        return bmp;
    }
}
