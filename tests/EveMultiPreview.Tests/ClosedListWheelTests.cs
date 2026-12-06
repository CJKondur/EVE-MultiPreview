using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using ComboBox = System.Windows.Controls.ComboBox;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace EveMultiPreview.Tests;

/// <summary>T8-m11 (Plan 10, fix round E2). WPF's dropdown list takes the mouse wheel as "next choice" or "previous
/// choice" while it is closed and has the keyboard. In a settings window that scrolls, a player who has just used a
/// list and then turns the wheel to read on changes the setting under the pointer without seeing it. So the settings
/// window takes the wheel from every CLOSED list and gives it to what is around the list: the page scrolls. An open
/// list scrolls its items as before, and the arrow keys on a focused list still change the choice.
///
/// No pointer is moved and no key is pressed here. A test raises the two events WPF itself raises for one notch of
/// the wheel, on an element inside the list, in a window that is off the screen.</summary>
public class ClosedListWheelTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); }

    /// <summary>One notch of the wheel as WPF hands it out (MouseDevice.PostProcessInput): the tunnelling
    /// PreviewMouseWheel from the window down to the element under the pointer, and after it the bubbling MouseWheel
    /// from that element up, but only when nobody marked the first one handled. Returns whether somebody did.</summary>
    private static bool Wheel(UIElement under, int delta)
    {
        var down = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        under.RaiseEvent(down);
        if (down.Handled) return true;
        under.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = Mouse.MouseWheelEvent });
        return false;
    }

    /// <summary>What the pointer would rest on: the text a closed list shows, deep inside the list's own parts.</summary>
    private static UIElement Under(ComboBox list) => SurfaceHarness.Descendants(list).OfType<TextBlock>().FirstOrDefault() ?? (UIElement)list;

    /// <summary>Puts the keyboard on an element of a test's window. The window is off the screen and was never
    /// activated, so the focus is this thread's own: nothing on the real desktop loses the keyboard.</summary>
    private static void TakeKeyboard(UIElement element)
    {
        element.Focus();
        Assert.True(element.IsKeyboardFocusWithin, "This test needs keyboard focus in its own off-screen window, and this session gave it none " +
            "(is the session locked, or without a desktop?). Nothing could be checked.");
    }

    private const int Down = -120, Up = 120;       // one notch towards the player scrolls down

    private ShellHarness Window()
    {
        ShellHarness.ShowEverything(_t.Service.Settings, _eve.Path, _t.Service.ConfigDirectory);
        _t.Service.Settings.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Miners", Color = "#00FF00", Members = { "Fixture Alpha" } });
        return new ShellHarness(_t.Service, ShellHarness.English());
    }

    private static ScrollViewer PageOf(ShellHarness h) => h.Shell.PageScroller;

    /// <summary>Every closed list on every page of the settings window: one notch over it is taken by the window on
    /// its way down, the list keeps its choice, and the page scrolls. No keyboard focus is needed for this: it is the
    /// window's handler alone that is asked.</summary>
    [Fact]
    public void OverEveryClosedListOfTheWindow_TheWheelScrollsThePage_AndTheListKeepsItsChoice() => Sta.Run(() =>
    {
        using var h = Window();
        var page = PageOf(h);
        var seen = new List<string>();
        var kept = new List<string>();
        foreach (var id in SettingsRegistry.Pages.Select(p => p.Id).Append(CharacterPage.IdFor("Logi")))
        {
            h.Open(id);
            var lists = SurfaceHarness.Descendants(page).OfType<ComboBox>().Where(list => list.IsVisible && list.TemplatedParent is not System.Windows.Controls.Control).ToList();
            foreach (var list in lists)
            {
                page.ScrollToTop();
                h.Root.UpdateLayout();
                int choice = list.SelectedIndex;
                string settings = SettingsService.Canonical(_t.Service.Settings);
                bool taken = Wheel(Under(list), Down);
                h.Root.UpdateLayout();
                seen.Add(id);
                if (!taken) kept.Add(id + ": the window left the wheel to a closed list");
                if (list.SelectedIndex != choice) kept.Add(id + ": a list changed its choice");
                if (SettingsService.Canonical(_t.Service.Settings) != settings) kept.Add(id + ": a setting changed");
                if (list.IsDropDownOpen) kept.Add(id + ": a list opened");
                if (page.ScrollableHeight > 0 && page.VerticalOffset <= 0) kept.Add(id + ": the page did not scroll");
            }
        }
        Assert.True(kept.Count == 0, string.Join(" | ", kept.Distinct()));
        Assert.True(seen.Count >= 20 && seen.Distinct().Count() >= 5, $"only {seen.Count} lists on {seen.Distinct().Count()} pages were tried");
    });

    /// <summary>The wheel goes both ways, and an OPEN list is left alone: the window does not take the wheel from it,
    /// and what WPF does with it then (the list scrolls its items, or eats the notch) is WPF's, as before: the page
    /// behind it stays where it is. The list here has a template without a drop-down, so "open" shows nothing.</summary>
    [Fact]
    public void TheWheelScrollsBothWays_AndAnOpenListIsLeftAlone() => Sta.Run(() =>
    {
        using var h = Window();
        h.Open(AlertsPages.EventsId);
        var page = PageOf(h);
        var card = (GroupAlertsEditor)((EditorVM)h.Shell.Vm.Current!.Find(GroupAlertsEditor.ItemId)!).Element;
        var list = SurfaceHarness.Descendants(card).OfType<ComboBox>().First(box => box.Parent is Grid);
        Assert.True(page.ScrollableHeight > 500, "the page is too short to scroll");
        Assert.Equal(0, page.VerticalOffset);

        // Over what is no list the window takes nothing: the wheel is the page's by itself, as it always was.
        var label = ((Grid)list.Parent).Children.OfType<TextBlock>().First(text => text.IsVisible);        // a text of the card's own table, in no list
        Assert.False(Wheel(label, Down), "the window took the wheel from a text");
        h.Root.UpdateLayout();
        Assert.True(page.VerticalOffset > 0);
        page.ScrollToTop();
        h.Root.UpdateLayout();

        Assert.True(Wheel(Under(list), Down));
        h.Root.UpdateLayout();                                                      // the page takes its new place when it is laid out
        double oneDown = page.VerticalOffset;
        Assert.True(oneDown > 0);
        Assert.True(Wheel(Under(list), Down));
        h.Root.UpdateLayout();
        Assert.True(page.VerticalOffset > oneDown);
        Assert.True(Wheel(Under(list), Up));
        h.Root.UpdateLayout();
        Assert.Equal(oneDown, page.VerticalOffset);

        list.Template = new ControlTemplate(typeof(ComboBox));                      // no drop-down part: nothing is shown when it "opens"
        h.Root.UpdateLayout();
        double before = page.VerticalOffset;
        int choice = list.SelectedIndex;
        list.IsDropDownOpen = true;
        Assert.True(list.IsDropDownOpen);
        Assert.False(Wheel(list, Down), "the window took the wheel from an open list");
        h.Root.UpdateLayout();
        Assert.Equal(before, page.VerticalOffset);
        Assert.Equal(choice, list.SelectedIndex);
        list.IsDropDownOpen = false;
        Assert.True(Wheel(list, Down));                                             // closed again: the page's again
        h.Root.UpdateLayout();
        Assert.True(page.VerticalOffset > before);
    });

    /// <summary>The finding itself, which needs the keyboard on a list. First what WPF does by itself, in a plain
    /// window: a closed list that has the keyboard changes its choice on one notch, and the page behind it does not
    /// move. Then the settings window: the same notch scrolls the page, the choice and what is stored stay, and the
    /// keyboard stays on the list. And the arrow keys still change the choice there.</summary>
    [KeyboardFact]
    public void WithTheKeyboardOnAClosedList_TheWheelScrollsThePage_AndTheArrowKeysStillChangeTheChoice() => Sta.Run(() =>
    {
        var plain = new ComboBox { ItemsSource = new[] { "one", "two", "three" }, SelectedIndex = 0 };
        var around = new ScrollViewer { Content = new StackPanel { Children = { plain, new Border { Height = 2000 } } } };
        var window = new Window
        {
            Content = around, Width = 300, Height = 200, Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false, ShowInTaskbar = false,
        };
        window.Show();
        try
        {
            around.UpdateLayout();
            TakeKeyboard(plain);
            Assert.False(Wheel(Under(plain), Down));
            around.UpdateLayout();
            Assert.Equal(1, plain.SelectedIndex);                                   // WPF by itself: the next choice
            Assert.Equal(0, around.VerticalOffset);                                 // and the page stays

            // The same window with the settings window's handler: the next notch scrolls the page, and the choice stays.
            window.PreviewMouseWheel += SettingsShell.WheelPastClosedLists;
            Assert.True(Wheel(Under(plain), Down));
            around.UpdateLayout();
            Assert.Equal(1, plain.SelectedIndex);
            Assert.True(around.VerticalOffset > 0, "the page did not scroll");
            Assert.True(plain.IsKeyboardFocusWithin);
        }
        finally { window.Close(); }

        using var h = Window();
        var s = _t.Service.Settings;
        h.Open(AlertsPages.EventsId);
        var page = PageOf(h);
        var card = (GroupAlertsEditor)((EditorVM)h.Shell.Vm.Current!.Find(GroupAlertsEditor.ItemId)!).Element;
        card.Select("Miners");
        h.Root.UpdateLayout();
        var list = SurfaceHarness.Descendants(card).OfType<ComboBox>().First(box => box.Parent is Grid);       // "Under attack", for the miners
        string stored = s.GroupAlertProfiles;
        Assert.Equal(0, list.SelectedIndex);                                        // "As everyone"
        page.ScrollToTop();
        h.Root.UpdateLayout();

        TakeKeyboard(list);
        bool taken = Wheel(Under(list), Down);
        h.Root.UpdateLayout();
        Assert.Equal(0, list.SelectedIndex);                                        // not "On for this group"
        Assert.Equal(stored, s.GroupAlertProfiles);
        Assert.True(taken);
        Assert.True(page.VerticalOffset > 0, "the page did not scroll");
        Assert.True(list.IsKeyboardFocusWithin, "the keyboard left the list");

        var arrow = new KeyEventArgs(TestKeyboard.Device, PresentationSource.FromVisual(list)!, 0, Key.Down) { RoutedEvent = Keyboard.KeyDownEvent };
        list.RaiseEvent(arrow);
        Assert.Equal(1, list.SelectedIndex);                                        // the arrow key: "On for this group"
        Assert.True(GroupAlertChoices.Read(s.GroupAlertProfiles)["Miners"]["attack"]);
    });

    // ── RE2-m5: a list a player can type into ────────────────────────────────

    /// <summary>RE2-m5. The lists the tests above find are the visible ones of the pages, and none of them can be
    /// typed into; the one that can (the Channel box of a chat rule) sits on a card that is closed. An editable list
    /// has a text box inside it, and that is what the pointer rests on: the wheel over it is taken by the window
    /// too, the page scrolls, and the list keeps its text and its choice.</summary>
    [Fact]
    public void OverAClosedListThatCanBeTypedInto_TheWheelScrollsThePage_AndItsTextStays() => Sta.Run(() =>
    {
        var typed = new ComboBox { IsEditable = true, ItemsSource = new[] { "Local", "Fleet", "Corp" }, Text = "Intel" };
        var around = new ScrollViewer { Content = new StackPanel { Children = { typed, new Border { Height = 2000 } } } };
        var window = new Window
        {
            Content = around, Width = 300, Height = 200, Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false, ShowInTaskbar = false,
        };
        window.Show();
        try
        {
            around.UpdateLayout();
            var box = SurfaceHarness.Descendants(typed).OfType<System.Windows.Controls.TextBox>().Single();        // the part a player types into
            Assert.False(Wheel(box, Down), "nobody takes the wheel in a window without the handler");
            around.UpdateLayout();
            around.ScrollToTop();
            around.UpdateLayout();

            window.PreviewMouseWheel += SettingsShell.WheelPastClosedLists;
            Assert.True(Wheel(box, Down), "the window left the wheel to a closed list that can be typed into");
            around.UpdateLayout();
            Assert.True(around.VerticalOffset > 0, "the page did not scroll");
            Assert.Equal(("Intel", -1, false), (typed.Text, typed.SelectedIndex, typed.IsDropDownOpen));
        }
        finally { window.Close(); }
    });

    // ── RE2-m4: the other windows that have dropdown lists ───────────────────

    private static readonly DateTime Noon = new(2026, 10, 12, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>One notch each way over every visible closed list of a window: the window takes it on its way down,
    /// and the list keeps its choice and stays closed. Returns how many lists were tried.</summary>
    private static int TakesTheWheelFromItsClosedLists(Window window, string what)
    {
        var lists = SurfaceHarness.Descendants(window).OfType<ComboBox>().Where(list => list.IsVisible && list.TemplatedParent is not System.Windows.Controls.Control).ToList();
        foreach (var list in lists)
        {
            int choice = list.SelectedIndex;
            foreach (int notch in new[] { Down, Up })
            {
                Assert.True(Wheel(Under(list), notch), what + ": the window left the wheel to a closed list");
                Assert.Equal(choice, list.SelectedIndex);
                Assert.False(list.IsDropDownOpen);
            }
        }
        return lists.Count;
    }

    /// <summary>RE2-m4. The settings window was not the only one with dropdown lists: the alert history has four
    /// filters, and a filter that changes under the wheel changes what the list below it shows.</summary>
    [Fact]
    public void TheAlertHistoryWindow_TakesTheWheelFromItsFourClosedFilters() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        using var store = new AlertHistory(dir.File("History"), new ErrorLog(() => dir.File("errors.txt")), () => Noon);
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var window = h.Show(new EveMultiPreview.Views.AlertHistoryWindow(store, new AppSettings(), new EveMultiPreview.Views.AlertHistoryActions
        {
            SwitchTo = _ => false, PickSaveFile = _ => null, Confirm = (_, _) => false, UtcNow = () => Noon,
            ListSeparator = () => ",", HistoryOn = () => true, Synchronous = true,
        }));
        window.UpdateLayout();
        Assert.Equal(4, TakesTheWheelFromItsClosedLists(window, "the alert history"));
    });

    /// <summary>RE2-m4: the Copy layout dialog, whose two lists say which profile is copied FROM and which is
    /// written over. Shown here without a mode and off the screen; never as a dialog.</summary>
    [Fact]
    public void TheCopyLayoutDialog_TakesTheWheelFromItsTwoClosedLists() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var dialog = h.Show(new EveMultiPreview.Views.CopyLayoutDialog(new[] { "Default", "Roam" }, "Default"));
        dialog.UpdateLayout();
        Assert.Equal(2, TakesTheWheelFromItsClosedLists(dialog, "Copy layout"));
    });

    /// <summary>RE2-m4: the setup wizard, on every one of its steps (its language list is on one of them).</summary>
    [Fact]
    public void TheSetupWizard_TakesTheWheelFromItsClosedList() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new EveMultiPreview.Views.SetupWizard(_t.Service));
        int lists = 0;
        for (int step = 1; step <= 5; step++)
        {
            wizard.ShowStep(step);
            wizard.UpdateLayout();
            lists += TakesTheWheelFromItsClosedLists(wizard, "the setup wizard, step " + step);
        }
        Assert.True(lists >= 1, "the wizard shows no list on any of its steps");
    });

    /// <summary>FX-m6: the dialog that maps a layout's slots to characters, whose closed lists stand in a scroll
    /// viewer. Shown here without a mode and off the screen, with no owner; never as a dialog.</summary>
    [Fact]
    public void TheLayoutRemapDialog_TakesTheWheelFromItsClosedLists() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var slots = new[] { new LayoutSlot { Character = "Fixture Alpha" }, new LayoutSlot { Character = "Fixture Bravo" }, new LayoutSlot() };
        var dialog = h.Show(new EveMultiPreview.Views.LayoutRemapDialog(null!, slots, new[] { "Fixture Alpha", "Fixture Bravo" }));
        dialog.UpdateLayout();
        Assert.Equal(3, TakesTheWheelFromItsClosedLists(dialog, "Map preset slots"));
    });

    /// <summary>RE2-m4, read: the same one handler is attached in each of the five windows, once, right where the
    /// window is put together, and on a line of its own with no condition on the line above it (FX-m9). The old
    /// settings window (the fallback when the new one fails) can't be built in a test: its line is held by this
    /// alone. Read without the lines that are only a comment: a line that is commented out is no line.</summary>
    [Fact]
    public void TheOtherWindowsWithLists_AttachTheSameHandler()
    {
        foreach (var file in new[] { "AlertHistoryWindow.xaml.cs", "CopyLayoutDialog.xaml.cs", "SetupWizard.xaml.cs", "SettingsWindow.xaml.cs", "LayoutRemapDialog.cs" })
        {
            var code = SourceText.Code("Views", file);
            const string line = "        PreviewMouseWheel += EveMultiPreview.SettingsUi.SettingsShell.WheelPastClosedLists;\n";
            Assert.True(code.Split(line).Length - 1 == 1, file + ": the handler is not attached once, in a line of its own");
            int at = code.IndexOf(line, StringComparison.Ordinal);
            Assert.True(at > code.IndexOf("InitializeComponent();", StringComparison.Ordinal), file + ": attached before the window is put together");
            Assert.True(SourceText.StandsAlone(code, at + 8), file + ": the handler stands behind the line above it");
            Assert.Equal(1, code.Split("MouseWheel +=").Length - 1);
        }
    }

    /// <summary>One handler, at the settings window's own level, for every list in it: the window takes the wheel on
    /// its way down, before a list sees it.</summary>
    [Fact]
    public void TheSettingsWindow_HasTheOneHandler()
    {
        var code = System.IO.File.ReadAllText(RepoPaths.File("SettingsUi", "SettingsShell.xaml.cs"));
        Assert.Contains("        PreviewMouseWheel += WheelPastClosedLists;", code);
        Assert.Equal(1, code.Split("MouseWheel +=").Length - 1);
    }
}
