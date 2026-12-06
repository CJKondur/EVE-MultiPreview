using System.IO;
using System.Linq;
using System.Windows;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Spec §5.2 and §5.3: a window's resources are slot 0 (Fluent or the kit), the base and the style, merged by one
/// applier, and nothing else of the look.</summary>
public class UiStylesTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static Window OffScreen() => new()
    {
        Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
    };

    [Fact]
    public void Attach_MergesSlotZero_TheBase_AndTheStyle_First_InThatOrder() => Sta.Run(() =>
    {
        var window = OffScreen();
        var own = new ResourceDictionary();
        window.Resources.MergedDictionaries.Add(own);   // a catalog the window had before: it stays, after the three
        UiStyles.Attach(window);
        var merged = window.Resources.MergedDictionaries;
        Assert.Same(UiStyles.Current.Controls, merged[0]);
        Assert.NotNull(TestStyles.FluentIn(window.Resources));
        Assert.Same(UiStyles.Base, merged[1]);
        Assert.Same(UiStyles.Current.Dictionary, merged[2]);
        Assert.Same(UiStyles.Current.Keyed, merged[3]);
        Assert.Same(own, merged[4]);
        Assert.Equal(new[] { merged[0], merged[1], merged[2], merged[3] }, UiStyles.SlotsOf(window));
        Assert.True(UiStyles.IsAttached(window));
    });

    /// <summary>A Changing handler that throws still gets Changed raised, so a window that kept its place gives it back
    /// (Task 7 review, Minor 5).</summary>
    [Fact]
    public void AThrowingChangingHandler_StillGetsChangedRaised() => Sta.Run(() =>
    {
        int changed = 0;
        Action thrower = () => throw new InvalidOperationException("s2fe Changing");
        Action count = () => changed++;
        UiStyles.Changing += thrower;
        UiStyles.Changed += count;
        try
        {
            Assert.Throws<InvalidOperationException>(() => UiStyles.Set(UiStyles.Classic));
            Assert.Equal(1, changed);
        }
        finally
        {
            UiStyles.Changing -= thrower;
            UiStyles.Changed -= count;
            UiStyles.Set(UiStyles.Windows11);
        }
    });

    [Fact]
    public void Attach_Twice_IsOnce() => Sta.Run(() =>
    {
        var window = OffScreen();
        UiStyles.Attach(window);
        UiStyles.Attach(window);
        Assert.Equal(UiStyles.SlotsOf(window).Count, window.Resources.MergedDictionaries.Count);
    });

    /// <summary>WPF finds Fluent only by the Source of a top-level merged dictionary; only then does a shown window of a
    /// Fluent look get ThemeMode Dark, a dark caption and Mica (Task 8 review, Important 1, measured).</summary>
    [Fact]
    public void AFluentWindow_IsDark_WithItsBackdrop() => Sta.Run(() =>
    {
        var window = OffScreen();
        UiStyles.Attach(window);
        window.Show();
        try
        {
            Assert.Contains(window.Resources.MergedDictionaries, d => d.Source?.OriginalString == UiStyles.FluentSource);
#pragma warning disable WPF0001
            Assert.Equal("Dark", window.ThemeMode.Value);
#pragma warning restore WPF0001
            var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            Assert.Equal(0, DwmGetWindowAttribute(hwnd, 20, out int dark, 4));
            Assert.Equal(1, dark);
            if (Environment.OSVersion.Version.Build >= 22621)   // the system backdrop (attribute 38): Windows 11 22H2 on (S3F-I4)
            {
                Assert.Equal(0, DwmGetWindowAttribute(hwnd, 38, out int backdrop, 4));
                Assert.Equal(2, backdrop);
            }
        }
        finally { window.Close(); }
    });

    /// <summary>Windows 11's title bar is the system's own (Task 16 review, Minor 2): the corners read back as they do on
    /// a window nobody styled. The edge, caption and text colours cannot be read back (DWM answers E_INVALIDARG for
    /// attributes 34 to 36 even after they were set, measured), so DialogsTests pins the values that are written.</summary>
    [Fact]
    public void AWindows11Window_KeepsTheSystemsOwnCorners() => Sta.Run(() =>
    {
        var plain = OffScreen();
        plain.Show();
        var styled = OffScreen();
        UiStyles.Attach(styled);
        styled.Show();
        try
        {
            var p = new System.Windows.Interop.WindowInteropHelper(plain).Handle;
            var h = new System.Windows.Interop.WindowInteropHelper(styled).Handle;
            Assert.Equal(0, DwmGetWindowAttribute(p, TitleBar.CornerPreference, out int plainCorner, 4));
            Assert.Equal(0, DwmGetWindowAttribute(h, TitleBar.CornerPreference, out int corner, 4));
            Assert.Equal(plainCorner, corner);
        }
        finally { plain.Close(); styled.Close(); }
    });

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int val, int size);

    /// <summary>Plan S1, ruling 7: the hub, its picker, a toast and the wheel never take Fluent.</summary>
    [Fact]
    public void ASurface_NeverTakesFluent() => Sta.Run(() =>
    {
        var window = OffScreen();
        UiStyles.Attach(window, StyledAs.Surface);
        Assert.Null(TestStyles.FluentIn(window.Resources));
        Assert.Same(UiStyles.Base, window.Resources.MergedDictionaries[1]);
    });

    /// <summary>Spec §5.2, rule 3: the window keeps no keyed resource of its own (today it kept two, which no look could
    /// override), and its XAML neither names the theme nor merges anything.</summary>
    [Fact]
    public void TheSettingsWindow_HasNoResourcesOfItsOwn() => Sta.Run(() =>
    {
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        Assert.True(UiStyles.IsAttached(h.Shell));
        Assert.Empty(h.Shell.Resources.Keys.Cast<object>());
        var xaml = File.ReadAllText(RepoPaths.File("SettingsUi", "SettingsShell.xaml"));
        Assert.DoesNotContain("Window.Resources", xaml);
        Assert.DoesNotContain("ThemeMode", xaml);
    });

    /// <summary>Review Focus 4 (plan S1, ruling 8): the applier does not touch a window's font, so Chinese, Japanese and
    /// Korean keep the family UiFont gives them, before and after the XAML is read.</summary>
    [Theory]
    [InlineData("ja", "Yu Gothic UI")]
    [InlineData("ko", "Malgun Gothic")]
    [InlineData("zh", "Microsoft YaHei UI")]
    public void Attach_LeavesTheWindowsFont_AsTheLanguageSetIt(string lang, string family) => Sta.Run(() =>
    {
        var window = OffScreen();
        window.FontFamily = UiFont.For(lang);
        UiStyles.Attach(window);
        Assert.Equal(family, window.FontFamily.Source);
        using var h = new ShellHarness(_t.Service, ShellHarness.English(), fontLanguage: lang);
        Assert.Equal(family, h.Shell.FontFamily.Source);
    });

    /// <summary>Spec §5.1: the base holds every template once and no token: a token there would win over nothing and
    /// hide a style that forgot it.</summary>
    [Fact]
    public void TheBase_HoldsNoToken() => Sta.Run(() =>
    {
        var tokens = new BaseTheme().Keys.OfType<string>()
            .Where(k => StyleContract.IsToken(k) || StyleContract.Colours.Any(c => StyleContract.BrushKey(c) == k)).ToList();
        Assert.True(tokens.Count == 0, "tokens in the base: " + string.Join(", ", tokens));
    });

    /// <summary>S3F-m7: a switch into a Fluent look takes away only the look's own text colour reference; a surface that
    /// binds its text colour keeps the binding (a binding is an expression too, and was taken).</summary>
    [Fact]
    public void ASurfacesOwnBoundTextColour_StaysThroughASwitchIntoAFluentLook() => Sta.Run(() =>
    {
        var other = ProbeStyle.Like("t-fluent-bound", usesFluent: true, _ => { });
        var colour = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.Orange);
        var window = OffScreen();
        window.SetBinding(System.Windows.Controls.Control.ForegroundProperty, new System.Windows.Data.Binding { Source = colour });
        UiStyles.Attach(window, StyledAs.Surface);
        window.Show();
        try
        {
            UiStyles.Set(other);
            Assert.NotNull(System.Windows.Data.BindingOperations.GetBindingExpression(window, System.Windows.Controls.Control.ForegroundProperty));
            Assert.Same(colour, window.Foreground);
        }
        finally { UiStyles.Set(UiStyles.Windows11); window.Close(); }
    });

    /// <summary>S1F-m6: a Fluent look needs the Fluent dictionary to merge; without it the look would silently get none.</summary>
    [Fact]
    public void AFluentLookWithoutControls_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => new UiStyle("t-no-controls", usesFluent: true, () => new ResourceDictionary()));
        _ = new UiStyle("t-kit", usesFluent: false, () => new ResourceDictionary());   // a look without Fluent needs none
    }
}
