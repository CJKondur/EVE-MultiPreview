using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>The kit's controls in the states the rest-state pixel check (ClassicReferenceTests) does not compare:
/// the dropdown shows where the keyboard is, it answers the keys a dropdown answers, and every kit control looks
/// different when it is disabled (plan S2, Task 3, fix round A). Every window is off-screen and modeless.</summary>
public class KitStatesTests
{
    private static Window Open(params FrameworkElement[] controls)
    {
        var window = TestStyles.Window(UiStyles.Classic);
        var panel = new W.StackPanel { Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x2E)) };
        foreach (var c in controls) { c.HorizontalAlignment = HorizontalAlignment.Left; c.Margin = new Thickness(4); panel.Children.Add(c); }
        window.Content = panel;
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.Show();
        panel.UpdateLayout();
        ShellHarness.Pump(300);
        panel.UpdateLayout();
        return window;
    }

    private static W.ComboBox Combo()
    {
        var combo = new W.ComboBox { Width = 160 };
        foreach (var s in new[] { "Siren", "Bell", "Chime" }) combo.Items.Add(new W.ComboBoxItem { Content = s });
        combo.SelectedIndex = 0;
        return combo;
    }

    private static byte[] Look(Window w, FrameworkElement e) =>
        ClassicReferenceTests.Pixels((FrameworkElement)w.Content, e, out _, out _);

    private static int Differing(byte[] a, byte[] b) =>
        a.Length != b.Length ? int.MaxValue : Enumerable.Range(0, a.Length / 4).Count(i =>
            a[4 * i] != b[4 * i] || a[4 * i + 1] != b[4 * i + 1] || a[4 * i + 2] != b[4 * i + 2]);

    /// <summary>Review I1: the dropdown's toggle is not focusable, so the keyboard sat on the ComboBox with nothing to
    /// show for it. The box's edge takes the focus colour now, as the check box, radio, text box, button and slider do.
    /// This test needs the keyboard in its own off-screen window ([KeyboardFact] skips it, with the reason, in a
    /// session that gives none).</summary>
    [KeyboardFact]
    public void TheDropdown_ShowsWhereTheKeyboardIs() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Classic);
        var combo = Combo();
        var window = Open(combo);
        try
        {
            var before = Look(window, combo);
            combo.Focus();
            Assert.True(combo.IsKeyboardFocused, "This test needs keyboard focus in its own off-screen window, and this session gave it none.");
            window.UpdateLayout();
            var after = Look(window, combo);
            Assert.True(Differing(before, after) >= 10, $"the focused dropdown looks like the unfocused one ({Differing(before, after)} pixels differ)");
            // The edge takes the focus colour, nothing else moves: the box inside the edge is the same.
            int w = (int)Math.Ceiling(combo.ActualWidth);
            int mid = (int)Math.Ceiling(combo.ActualHeight) / 2;
            var edge = Fx("Fx.FocusBrush");
            Assert.Equal(edge, At(after, w, 0, mid));
            Assert.NotEqual(edge, At(before, w, 0, mid));
            Assert.Equal(At(before, w, w / 2, mid), At(after, w, w / 2, mid));
            // Off again when the keyboard leaves.
            Keyboard.ClearFocus();
            window.UpdateLayout();
            Assert.Equal(0, Differing(before, Look(window, combo)));
        }
        finally { window.Close(); }
    });

    private static Color Fx(string key) => ((SolidColorBrush)UiStyles.Current.Dictionary[key]).Color;

    private static Color At(byte[] px, int width, int x, int y)
    {
        int i = 4 * (y * width + x);
        return Color.FromRgb(px[i + 2], px[i + 1], px[i]);
    }

    /// <summary>A key pressed on <paramref name="target"/> as WPF hands it out: the tunnelling PreviewKeyDown, then the
    /// bubbling KeyDown, both raised on the element itself (so the key reaches it whatever happens to the keyboard focus
    /// meanwhile).</summary>
    private static void Key(KeyboardDevice keyboard, UIElement target, Key key)
    {
        var source = PresentationSource.FromVisual(target)!;
        var preview = new KeyEventArgs(keyboard, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(preview);
        target.RaiseEvent(new KeyEventArgs(keyboard, source, Environment.TickCount, key) { RoutedEvent = Keyboard.KeyDownEvent, Handled = preview.Handled });
        target.UpdateLayout();
        target.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    /// <summary>Review M2: the kit's template names its popup PART_Popup, which the old one did not, so the ComboBox
    /// now wires its own handling of it. The keys are checked through the kit's template. The popup itself is kept from
    /// opening: WPF moves a popup that would open at -10000 onto the nearest monitor, and a test shows nothing on the
    /// owner's screen. So the template's PART_Popup is found (the ComboBox's own handling needs it), its IsOpen binding is
    /// replaced by a closed value, and what is checked is the ComboBox's state (IsDropDownOpen, SelectedIndex).
    /// NOT checked here, by hand only: a click outside closing an open popup (needs the mouse and a real popup), and
    /// Alt+Down (the ComboBox reads Alt from the keyboard's real state, which a test cannot press: F4 is the same toggle).
    /// The keys are sent with a keyboard that holds no modifier (fix round G), so a key held on the real keyboard changes
    /// nothing here.</summary>
    [KeyboardFact]
    public void TheDropdown_AnswersTheKeysADropdownAnswers_ThroughTheKitTemplate() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Classic);
        var combo = Combo();
        var window = Open(combo);
        try
        {
            combo.ApplyTemplate();
            var popup = combo.Template.FindName("PART_Popup", combo) as Popup;
            Assert.NotNull(popup);
            popup!.IsOpen = false;   // a local value: the binding to IsDropDownOpen is gone, so no window is ever made
            combo.Focus();
            Assert.True(combo.IsKeyboardFocused, "This test needs keyboard focus in its own off-screen window, and this session gave it none.");
            // TestKeyboard.NoModifiers: a modifier held on the real keyboard (the owner plays while the suite runs) turned the
            // test's Down into Alt+Down, which opens the dropdown instead of choosing the next entry (fix round G).
            var keyboard = new TestKeyboard.NoModifiers();
            void Press(Key key) => Key(keyboard, combo, key);

            // Closed: the arrow keys change the selection.
            Assert.False(combo.IsDropDownOpen);
            Press(System.Windows.Input.Key.Down);
            Assert.Equal(1, combo.SelectedIndex);
            Press(System.Windows.Input.Key.Down);
            Assert.Equal(2, combo.SelectedIndex);
            Press(System.Windows.Input.Key.Up);
            Assert.Equal(1, combo.SelectedIndex);
            Assert.False(combo.IsDropDownOpen);

            // F4 opens; Esc closes.
            Press(System.Windows.Input.Key.F4);
            Assert.True(combo.IsDropDownOpen, "F4 did not open the dropdown");
            Press(System.Windows.Input.Key.Escape);
            Assert.False(combo.IsDropDownOpen, "Esc did not close the dropdown");

            // Open: the arrow keys still change the selection (the highlight follows in the list).
            Press(System.Windows.Input.Key.F4);
            Assert.True(combo.IsDropDownOpen);
            int open = combo.SelectedIndex;
            Press(System.Windows.Input.Key.Up);
            Assert.Equal(open - 1, combo.SelectedIndex);
            Press(System.Windows.Input.Key.Escape);
            Assert.False(combo.IsDropDownOpen);
        }
        finally { window.Close(); }
    });

    /// <summary>Review M3: a disabled kit control looks different from the enabled one. Without this a control that
    /// ignored IsEnabled would pass every other test.</summary>
    [Fact]
    public void EveryKitControl_LooksDifferentWhenDisabled() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Classic);
        var controls = new List<(string Name, Func<FrameworkElement> Make)>
        {
            ("check box", () => new W.CheckBox { Content = "Play alert sounds", IsChecked = true }),
            ("radio button", () => new W.RadioButton { Content = "Simple", IsChecked = true }),
            ("slider", () => new W.Slider { Width = 180, Maximum = 100, Value = 70 }),
            ("text box", () => new W.TextBox { Text = "5", Width = 35 }),
            ("dropdown", Combo),
            ("button", () => new W.Button { Content = "Apply" }),
        };
        var problems = new List<string>();
        foreach (var (name, make) in controls)
        {
            var on = make();
            var off = make();
            off.IsEnabled = false;
            var window = Open(on, off);
            try
            {
                int differ = Differing(Look(window, on), Look(window, off));
                if (differ < 10) problems.Add($"{name}: {differ} pixels differ");
            }
            finally { window.Close(); }
        }
        Assert.True(problems.Count == 0, "a disabled control looks like an enabled one: " + string.Join(" | ", problems));
    });

    private static (W.ListBox Box, Window Window) ListInClassic()
    {
        var list = new W.ListBox { Width = 160 };
        foreach (var s in new[] { "Off", "On", "Auto" }) list.Items.Add(s);
        return (list, Open(list));
    }

    private static (W.ListView Table, Window Window) TableInClassic()
    {
        var grid = new W.GridView();
        grid.Columns.Add(new W.GridViewColumn { Header = "Character", Width = 120 });
        var table = new W.ListView { View = grid, Width = 160, Height = 90 };
        foreach (var s in new[] { "Alpha", "Beta", "Gamma" }) table.Items.Add(s);
        return (table, Open(table));
    }

    /// <summary>Fix round B, I2: a list row and a table row show where the keyboard is, even when nothing is picked. The
    /// row's left edge takes the focus colour, as the kit's button and check box do.</summary>
    [KeyboardFact]
    public void AListRowAndATableRow_ShowWhereTheKeyboardIs() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Classic);
        var (list, lw) = ListInClassic();
        var (table, tw) = TableInClassic();
        try
        {
            foreach (var (name, window, host) in new (string, Window, W.ListBox)[] { ("list", lw, list), ("table", tw, table) })
            {
                var row = (W.ListBoxItem)host.ItemContainerGenerator.ContainerFromIndex(1);
                var other = (W.ListBoxItem)host.ItemContainerGenerator.ContainerFromIndex(2);
                Assert.False(row.IsSelected);
                var before = Look(window, row);
                row.Focus();
                Assert.True(row.IsKeyboardFocused, "This test needs keyboard focus in its own off-screen window, and this session gave it none.");
                window.UpdateLayout();
                var after = Look(window, row);
                Assert.True(Differing(before, after) >= 10, $"{name}: the focused row looks like the unfocused one ({Differing(before, after)} pixels differ)");
                int w = (int)Math.Ceiling(row.ActualWidth);
                int mid = (int)Math.Ceiling(row.ActualHeight) / 2;
                Assert.Equal(Fx("Fx.FocusBrush"), At(after, w, 0, mid));
                Assert.NotEqual(Fx("Fx.FocusBrush"), At(before, w, 0, mid));
                Assert.Equal(At(before, w, w / 2, mid), At(after, w, w / 2, mid));   // the row's inside is unmoved
                Assert.Equal(At(before, w, 0, mid), At(Look(window, other), w, 0, mid));   // a row the keyboard is not on has no edge
                Keyboard.ClearFocus();
                window.UpdateLayout();
                Assert.Equal(0, Differing(before, Look(window, row)));
            }
        }
        finally { lw.Close(); tw.Close(); }
    });

    /// <summary>Fix round B, I1: in Classic the hover and the soft accent are one colour (#303050). The old window drew a
    /// picked row (WPF's own, as it styled none) apart from a hovered one by a coloured edge; so does the kit now. The
    /// hover look is a fill only, so a row with the accent edge is a picked row, never a hovered one.</summary>
    [Fact]
    public void APickedRow_IsToldFromAHoveredOne_ByItsEdge() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Classic);
        var (list, lw) = ListInClassic();
        var (table, tw) = TableInClassic();
        try
        {
            foreach (var (_, window, host) in new (string, Window, W.ListBox)[] { ("list", lw, list), ("table", tw, table) })
            {
                host.SelectedIndex = 1;
                window.UpdateLayout();
                var picked = (W.ListBoxItem)host.ItemContainerGenerator.ContainerFromIndex(1);
                var plain = (W.ListBoxItem)host.ItemContainerGenerator.ContainerFromIndex(2);
                var a = Look(window, picked);
                var p = Look(window, plain);
                int w = (int)Math.Ceiling(picked.ActualWidth);
                int mid = (int)Math.Ceiling(picked.ActualHeight) / 2;
                Assert.Equal(Fx("Fx.AccentBrush"), At(a, w, 0, mid));                   // the picked row's edge
                Assert.NotEqual(Fx("Fx.AccentBrush"), At(p, w, 0, mid));                // an unpicked row has none
                Assert.Equal(Fx("Fx.AccentSoftBrush"), At(a, w, w / 2, mid));           // and the soft accent inside
            }
        }
        finally { lw.Close(); tw.Close(); }
    });

    /// <summary>Fix round B, M1: the kit's toggle button has a hand cursor; the dropdown's own toggle, a ToggleButton
    /// too, keeps the arrow the old window's dropdown had.</summary>
    [Fact]
    public void TheDropdownsInnerToggle_KeepsTheArrowCursor() => Sta.Run(() =>
    {
        using var look = TestStyles.Use(UiStyles.Classic);
        var combo = Combo();
        var plain = new ToggleButton { Content = "On" };
        var window = Open(combo, plain);
        try
        {
            var toggle = (ToggleButton)combo.Template.FindName("Toggle", combo);
            Assert.Equal(System.Windows.Input.Cursors.Hand, plain.Cursor);          // the kit's toggle button does have it
            Assert.NotEqual(System.Windows.Input.Cursors.Hand, toggle.Cursor);
            Assert.Null(toggle.Cursor);
        }
        finally { window.Close(); }
    });
}
