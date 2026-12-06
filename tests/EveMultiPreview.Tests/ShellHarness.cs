using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using ComboBox = System.Windows.Controls.ComboBox;
using Control = System.Windows.Controls.Control;
using ListBox = System.Windows.Controls.ListBox;
using Size = System.Windows.Size;
using Slider = System.Windows.Controls.Slider;
using TextBox = System.Windows.Controls.TextBox;

namespace EveMultiPreview.Tests;

/// <summary>The real settings window, off-screen, with a string catalog in its resources and the same catalog behind
/// text built in code (SettingsContext.Str, info lines, table cells), so a snapshot shows what a player reads (Plan 3d).
/// Create and dispose it inside Sta.Run.</summary>
public sealed class ShellHarness : IDisposable
{
    private readonly Func<string, string?>? _previousStrings;
    private static readonly Regex RawKey = new(@"\bL\.[A-Z][A-Za-z]*\.");

    /// <param name="services">What the running app hands the window (what is snoozed right now, …). Null: none, as in
    /// a window opened without the app.</param>
    /// <param name="style">The look to open the window in (the current look until the harness is disposed); null:
    /// Windows 11, the look of every test before plan S1.</param>
    /// <param name="pages">The pages to show; null: the app's own. A test that needs a page's editor on a model of its own gives one.</param>
    public ShellHarness(SettingsService service, IReadOnlyDictionary<string, string> strings, FakeTimer? timer = null,
        double width = 1240, bool helpOpen = false, string? fontLanguage = null, AppServices? services = null, UiStyle? style = null,
        IReadOnlyList<PageDef>? pages = null)
    {
        if (style != null) _style = TestStyles.Use(style);
        _previousStrings = LocalizationService.DetachedStrings;
        LocalizationService.DetachedStrings = key => strings.TryGetValue(key, out var text) ? text : null;
        try
        {
            Timer = timer ?? new FakeTimer();
            Shell = new SettingsShell(service, services ?? new AppServices(), Timer, pages ?? SettingsRegistry.Pages)
            {
                // Manual: the shell's XAML says CenterScreen, which would move it from -10000 onto a real monitor.
                Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual,
                ShowActivated = false, ShowInTaskbar = false,
            };
            var catalog = new ResourceDictionary();
            foreach (var (key, text) in strings) catalog[key] = text;
            Shell.Resources.MergedDictionaries.Add(catalog);
            LiftScreenCap(Shell);
            Shell.Show();
            if (helpOpen) Shell.Vm.HelpOpen = true;   // only when asked: setting it requests a save
            Shell.Width = width;
            Shell.Height = 800;
            UiStyles.UseLanguage(fontLanguage ?? "en");   // the look's title and key fonts, as App's language makes them
            if (fontLanguage != null) Shell.FontFamily = UiFont.For(fontLanguage);
            Root.UpdateLayout();
            // The window's own minimum (it grows with the settings' text size) may make it wider than asked; the screen
            // must never make it narrower.
            double wantWidth = Math.Max(width, Shell.MinWidth), wantHeight = Math.Max(800, Shell.MinHeight);
            if (Math.Abs(Shell.ActualWidth - wantWidth) > 1 || Math.Abs(Shell.ActualHeight - wantHeight) > 1)
                throw new InvalidOperationException($"the harness window is {Shell.ActualWidth:F0} x {Shell.ActualHeight:F0}, not {wantWidth:F0} x {wantHeight:F0}");
        }
        catch
        {
            LocalizationService.DetachedStrings = _previousStrings;
            _style?.Dispose();
            throw;
        }
    }

    private readonly IDisposable? _style;

    /// <summary>Windows caps a window at the screen's size, and a CI runner's screen is smaller than a player's: call
    /// before <see cref="Window.Show"/> so a test window gets the size it asks for (or sizes itself to) on any screen.</summary>
    public static void LiftScreenCap(Window window) =>
        System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle()).AddHook(NoScreenCap);

    /// <summary>WM_GETMINMAXINFO: raises the largest size Windows allows from the screen's size to 8192 px before WPF
    /// applies the window's own MaxWidth/MaxHeight, so the window has the size a test asks for on any screen.</summary>
    private static IntPtr NoScreenCap(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0024)
        {
            // MINMAXINFO is five POINTs; ptMaxTrackSize is the fifth (byte offset 32).
            System.Runtime.InteropServices.Marshal.WriteInt32(lParam, 32, 8192);
            System.Runtime.InteropServices.Marshal.WriteInt32(lParam, 36, 8192);
        }
        return IntPtr.Zero;
    }

    public SettingsShell Shell { get; } = null!;
    public FakeTimer Timer { get; } = null!;
    public FrameworkElement Root => (FrameworkElement)Shell.Content;
    private ScrollViewer Page => Shell.PageScroller;

    /// <summary>Shows a page and lets loaded handlers and delayed bindings run (slider cards bind with Delay=150).</summary>
    public void Open(string pageId, int pumpMs = 50)
    {
        Shell.Navigate(pageId);
        Root.UpdateLayout();
        Pump(pumpMs);
        WaitForEveryMiniature(Root);
        Root.UpdateLayout();
    }

    /// <summary>A gallery builds one card's miniature per idle moment, so a picture taken after a fixed pump can catch the
    /// last cards (Neon, Carbon) still as placeholders. Pumps (up to 50 x 100 ms) until every card of every
    /// <see cref="LookGallery"/> under <paramref name="root"/> is built; fails naming the cards that are not.</summary>
    public static void WaitForEveryMiniature(DependencyObject root)
    {
        var galleries = SurfaceHarness.Descendants(root).OfType<LookGallery>().ToList();
        List<string> Unbuilt() => galleries.SelectMany(g => UiStyles.All.Where(s => !g.IsBuilt(s)).Select(s => s.Id)).ToList();
        for (int i = 0; i < 50 && Unbuilt().Count > 0; i++) Pump(100);
        var left = Unbuilt();
        if (left.Count > 0) throw new Xunit.Sdk.XunitException("The Look page was pictured with placeholder cards: " + string.Join(", ", left));
    }

    /// <summary>Saves snapshots/&lt;name&gt;.png with the page at its full height (the window itself stops at the
    /// screen's height), then puts the window's layout back. Returns the height rendered.</summary>
    public double SaveFullPage(string name)
    {
        var root = Root;
        var width = root.ActualWidth;
        root.Measure(new Size(width, double.PositiveInfinity));
        root.Arrange(new Rect(0, 0, width, Math.Max(root.DesiredSize.Height, root.ActualHeight)));
        Snapshot.Save(root, name);
        var height = root.ActualHeight;
        root.InvalidateMeasure();
        root.UpdateLayout();
        return height;
    }

    /// <summary>Visible text that still reads like a resource key: a missing string, or text built in code that
    /// bypassed the catalog.</summary>
    public IReadOnlyList<string> RawKeys() =>
        Texts(Root).Where(t => RawKey.IsMatch(t.Text)).Select(t => $"[{Owner(t)}] {t.Text}").Distinct().ToList();

    /// <summary>Visible text the layout arranged smaller than it needs (cut off), and text or controls that reach past
    /// the right edge of the page.</summary>
    /// <remarks>"The page" is its content, the section list: the page's own scroll bar stands beside it, and a scroll bar
    /// that takes its own column (Classic's, WPF's own) is not "past the edge" (UI styles plan S2, Task 7).</remarks>
    public IReadOnlyList<string> LayoutProblems()
    {
        var problems = new List<string>();
        var page = Page;
        var content = Shell.SectionList;
        foreach (var t in Texts(Root))
        {
            var clip = LayoutInformation.GetLayoutClip(t);
            if (clip != null && (clip.Bounds.Width + 0.5 < t.ActualWidth || clip.Bounds.Height + 0.5 < t.ActualHeight))
                problems.Add($"cut off [{Owner(t)}] '{Short(t.Text)}' ({clip.Bounds.Width:F0} of {t.ActualWidth:F0} px shown)");
            if (IsUnder(t, content) && RightEdge(t, page) > page.ViewportWidth + 1)
                problems.Add($"past the edge [{Owner(t)}] '{Short(t.Text)}' (+{RightEdge(t, page) - page.ViewportWidth:F0} px)");
        }
        foreach (var c in Tree(content).OfType<Control>().Where(c => c.IsVisible && c.ActualWidth > 0 && IsInteractive(c)))
            if (RightEdge(c, page) > page.ViewportWidth + 1)
                problems.Add($"past the edge [{Owner(c)}] {c.GetType().Name} (+{RightEdge(c, page) - page.ViewportWidth:F0} px)");
        return problems.Distinct().ToList();
    }

    /// <summary>Boxes, lists, sliders and buttons on the page that a screen reader can't name (template parts such as a
    /// combo box's own toggle are skipped).</summary>
    public IReadOnlyList<string> UnnamedControls() =>
        Tree(Page).OfType<Control>()
            .Where(c => IsInteractive(c) && c.TemplatedParent is not Control && !IsInMiniature(c))
            .Where(c => string.IsNullOrWhiteSpace(UIElementAutomationPeer.CreatePeerForElement(c)?.GetName()))
            .Select(c => $"[{Owner(c)}] {c.GetType().Name}")
            .Distinct().ToList();

    public void Dispose()
    {
        try { Shell.Close(); }
        finally
        {
            LocalizationService.DetachedStrings = _previousStrings;
            _style?.Dispose();
        }
    }

    public static Dictionary<string, string> English() => TestStrings.Load("en").ToDictionary(kv => kv.Key, kv => kv.Value);

    /// <summary>English with one language on top, as the app merges them.</summary>
    public static Dictionary<string, string> Language(string lang)
    {
        var strings = English();
        foreach (var (key, text) in TestStrings.Load(lang)) strings[key] = text;
        return strings;
    }

    /// <summary>Turns on every switch that shows more cards, and gives two characters something on each page, so
    /// every card, table and editor renders. The EVE settings page reads <paramref name="eveFolder"/> (an existing
    /// temp folder), never the real one. With <paramref name="settingsFolder"/> (the folder of the test's own
    /// settings file) one alert rule of the player's own is written there, which the pages then show.</summary>
    public static void ShowEverything(AppSettings s, string eveFolder, string? settingsFolder = null)
    {
        var p = CharacterDirectory.Current(s);
        p.Hotkeys["Logi"] = new HotkeyBinding { Key = "F1" };
        p.Hotkeys["Bravo Long Name Pilot"] = new HotkeyBinding();
        p.ClientSlots.Add(new ClientSlot { Id = "slot0001", Name = "Left screen", Characters = new() { "Logi" } });
        p.SecondaryThumbnails["Logi"] = new SecondaryThumbnailSettings { Enabled = 1 };
        p.Crops["Logi"] = new() { new CropDefinition { Id = "crop0001", Name = "Overview" } };
        s.PerCharacterStats["Logi"] = new CharacterStatSettings();
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Mining crew", Color = "#5BA8F5", Members = { "Logi", "Bravo Long Name Pilot" } });
        s.HotkeyGroups["Mining crew"] = new HotkeyGroup { ForwardsHotkey = "F5", BackwardsHotkey = "F6", Characters = new() { "Logi" } };
        s.CycleWhileHeld = true;
        s.CycleWrapSoundEnabled = true;
        s.MinimizeInactiveClients = true;
        s.CharSelectCyclingEnabled = true;
        s.ClientPositionMode = 3;
        s.AutoSoloClientAudio = true;
        s.ResizeThumbnailsOnHover = true;
        s.ShowProcessStats = true;
        s.ShowClientHighlightBorder = true;
        s.ShowAllColoredBorders = true;
        s.NotLoggedInIndicator = "border";
        s.ThumbnailSnap = true;
        s.CropEnabled = true;
        s.EnableChatLogMonitoring = true;
        s.EnableGameLogMonitoring = true;
        s.EnableUnderFireIndicator = true;
        s.ShowAlertTextOnThumbnails = true;
        s.AlertHubEnabled = true;
        s.AlertHubAutoHide = true;
        // The switches on the Alerts pages that are off in a new settings file, each with cards behind it
        // (ShellHarnessTests holds that none of those cards stays hidden).
        s.QuietHoursEnabled = true;
        s.EscalationEnabled = true;
        s.SpeakAlerts = true;
        s.WindowsNotifications = true;
        s.PushAlerts = true;
        s.EnlargeOnAlert = true;
        s.ManageAffinity = true;
        s.ShowRtssFps = true;
        s.StatOverlayEnabled = true;
        s.StatLoggingEnabled = true;
        Directory.CreateDirectory(Path.Combine(eveFolder, "settings_Default"));
        s.EveSettingsDir = eveFolder;
        // Alerts per group (IDEAS #31). A second group, and choices: "Mining crew" switches "Under attack" and the
        // rule off, "Scouts" switches "Under attack" on, and Logi is in both. So the card on Alerts › Events shows
        // its Clear button, its warning (the groups disagree, and Logi gets "on") and, with the rule, a rule's row;
        // and a group's note that it has choices shows on Clients › Groups and under the event table
        // (ShellHarnessTests holds that they are all shown).
        s.HotkeyGroups["Scouts"] = new HotkeyGroup { Characters = new() { "Logi" } };
        foreach (var (group, alert, on) in new[] { ("Mining crew", "attack", false), ("Mining crew", RuleOfTheHarness.AlertType, false), ("Scouts", "attack", true) })
            s.GroupAlertProfiles = GroupAlertChoices.Set(s.GroupAlertProfiles, group, alert, on);
        if (settingsFolder != null) new CustomAlertStore(settingsFolder).Save(new[] { RuleOfTheHarness });
    }

    /// <summary>The alert rule of the player's own that <see cref="ShowEverything"/> writes into a settings folder.</summary>
    public static CustomAlertRule RuleOfTheHarness => new() { Id = "ab12cd34", Name = "Cyno watch", Enabled = true, Pattern = "cyno" };

    /// <summary>Runs the dispatcher for a while, so delayed bindings and timers fire.</summary>
    public static void Pump(int milliseconds)
    {
        if (milliseconds <= 0) return;
        var frame = new DispatcherFrame();
        var stop = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        stop.Tick += (_, _) => { stop.Stop(); frame.Continue = false; };
        stop.Start();
        Dispatcher.PushFrame(frame);
    }

    private static bool IsInteractive(Control c) => c is ButtonBase or ComboBox or TextBox or Slider or ListBox;

    private static bool IsInMiniature(DependencyObject e)
    {
        for (var n = e; n != null; n = VisualTreeHelper.GetParent(n)) if (n is EveMultiPreview.SettingsUi.PreviewHost) return true;
        return false;
    }

    private static IEnumerable<TextBlock> Texts(DependencyObject root)
    {
        SurfaceHarness.ExposeLabels(root);
        return Tree(root).OfType<TextBlock>().Where(t => t.IsVisible && t.ActualWidth > 0 && !string.IsNullOrWhiteSpace(t.Text));
    }

    private static double RightEdge(FrameworkElement e, Visual page) =>
        e.TransformToAncestor(page).TransformBounds(new Rect(e.RenderSize)).Right;

    private static bool IsUnder(DependencyObject e, DependencyObject ancestor)
    {
        for (var n = e; n != null; n = VisualTreeHelper.GetParent(n)) if (n == ancestor) return true;
        return false;
    }

    /// <summary>The card or editor an element belongs to, for messages.</summary>
    private static string Owner(DependencyObject e)
    {
        for (var n = e; n != null; n = VisualTreeHelper.GetParent(n))
            if (n is FrameworkElement { DataContext: ItemVM item }) return item.Id;
        return "window";
    }

    private static string Short(string s)
    {
        s = s.Replace('\n', ' ');
        return s.Length > 60 ? s[..60] + "…" : s;
    }

    private static IEnumerable<DependencyObject> Tree(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            yield return child;
            foreach (var d in Tree(child)) yield return d;
        }
    }
}
