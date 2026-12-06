using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using Color = System.Windows.Media.Color;
using W = System.Windows.Controls;

namespace EveMultiPreview.Tests;

/// <summary>UI styles spec §9.2: the gallery's cost (the saved look's card with the page, the others at idle, a placeholder
/// until then), its keyboard (arrows move, Space or Enter picks, Tab comes in on the checked card) and what a screen
/// reader hears.</summary>
public class LookGalleryTests
{
    private static Window Shown(LookGallery gallery)
    {
        var window = TestStyles.Window(UiStyles.Current);
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.Content = new W.StackPanel { Children = { new W.Button { Content = "before" }, gallery, new W.Button { Content = "after" } } };
        ShellHarness.LiftScreenCap(window);   // the cards stay one row on a screen narrower than they are
        window.Show();
        gallery.UpdateLayout();
        return window;
    }

    /// <summary>A key on the element with the keyboard focus, without the real keyboard's state (TestKeyboard: a modifier
    /// held on this PC while the suite runs must not turn Right into Ctrl+Right). A radio button picks on Space's release.</summary>
    private static void Key(Window w, Key key) => TestKeyboard.Press(key);

    private static void TakeKeyboard(UIElement element)
    {
        element.Focus();
        Assert.True(element.IsKeyboardFocused, "This test needs keyboard focus in its own off-screen window, and this session gave it none " +
            "(is the session locked, or without a desktop?). Nothing could be checked.");
    }

    [Fact]
    public void TheSavedLooksCard_IsBuiltWithThePage_TheOthersOncePerIdleMoment() => Sta.Run(() =>
    {
        var saved = UiStyles.Windows11;
        var gallery = new LookGallery(() => saved.Id, _ => { });
        Assert.True(gallery.IsBuilt(saved));
        foreach (var other in UiStyles.All.Where(s => s != saved))
        {
            Assert.False(gallery.IsBuilt(other));
            // Until then: the look's page colour, with the look's name in its text colour.
            var card = gallery.CardOf(other);
            var placeholder = (W.Border)((W.Border)((W.StackPanel)card.Content).Children[0]).Child;
            Assert.Equal((Color)other.Dictionary["Fx.Bg"], ((SolidColorBrush)placeholder.Background).Color);
            var name = (W.TextBlock)placeholder.Child;
            Assert.Equal("L.S.Style." + other.Id, Loc.GetKey(name));
            Assert.Equal((Color)other.Dictionary["Fx.Text"], ((SolidColorBrush)name.Foreground).Color);
        }
        ShellHarness.Pump(200);
        Assert.False(gallery.IsBuilt(UiStyles.Classic), "a gallery that never showed built its other cards");
        var window = Shown(gallery);
        try
        {
            ShellHarness.Pump(400);
            for (int i = 0; i < 40 && !UiStyles.All.All(gallery.IsBuilt); i++) ShellHarness.Pump(100);   // one card per idle moment
            Assert.All(UiStyles.All, s => Assert.True(gallery.IsBuilt(s), s.Id + " is still a placeholder"));
        }
        finally { window.Close(); }
    });

    [Fact]
    [Trait("Category", "CiEnvironment")] // fails on GitHub's hosted runner only ("the arrow keys left the gallery"), also with its window kept one row wide; passes on a desktop PC. Keyboard focus in a non-interactive runner session; run it locally (scripts/pre-release-check.ps1)
    public void TheArrowKeys_MoveFromCardToCard_SpaceAndEnterPick() => Sta.Run(() =>
    {
        var picked = new List<UiStyle>();
        string saved = UiStyles.Classic.Id;
        var gallery = new LookGallery(() => saved, style => { picked.Add(style); saved = style.Id; });   // a pick is saved, as the page's
        var window = Shown(gallery);
        try
        {
            // The cards are one row here (the window takes their width): Right and Left move along it and wrap at its ends.
            var first = gallery.Cards[0];
            var second = gallery.Cards[1];
            var last = gallery.Cards[^1];
            TakeKeyboard(first);
            Key(window, System.Windows.Input.Key.Right);
            Assert.True(second.IsKeyboardFocused, "Right did not move to the next card");
            Assert.Empty(picked);   // an arrow moves, it does not pick
            Key(window, System.Windows.Input.Key.Left);
            Key(window, System.Windows.Input.Key.Left);
            Assert.True(last.IsKeyboardFocused, "the arrow keys left the gallery");
            Key(window, System.Windows.Input.Key.Right);
            Assert.True(first.IsKeyboardFocused);
            Key(window, System.Windows.Input.Key.Right);
            Assert.True(second.IsKeyboardFocused);
            // The pick is made through the card's automation peer (Space on a radio button reads the real Keyboard.Modifiers
            // and mouse state, which TestKeyboard cannot shield: ~3 of 5 runs failed). The key handlers are checked below.
            ((ISelectionItemProvider)new RadioButtonAutomationPeer(second).GetPattern(PatternInterface.SelectionItem)!).Select();
            Assert.Equal(new[] { (UiStyle)second.Tag }, picked);
            Assert.True(second.IsChecked);
            ((ISelectionItemProvider)new RadioButtonAutomationPeer(first).GetPattern(PatternInterface.SelectionItem)!).Select();
            Assert.Equal(new[] { (UiStyle)second.Tag, (UiStyle)first.Tag }, picked);
        }
        finally { window.Close(); }
    });

    /// <summary>The key handlers behind the pick test above, checked without the real keyboard: Enter on a card (a KeyDown
    /// raised on it) picks it, and a card is a radio button, whose Space is ButtonBase's own. A removed Enter handler or a
    /// card that is no radio button fails here.</summary>
    [Fact]
    public void ACard_PicksOnEnter_AndIsARadioButtonThatPicksOnSpace() => Sta.Run(() =>
    {
        var picked = new List<UiStyle>();
        string saved = UiStyles.Classic.Id;
        var gallery = new LookGallery(() => saved, style => { picked.Add(style); saved = style.Id; });
        var window = Shown(gallery);
        try
        {
            Assert.All(gallery.Cards, c => Assert.IsAssignableFrom<System.Windows.Controls.Primitives.ButtonBase>(c));
            var card = gallery.Cards[1];
            var enter = new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(card)!, 0, System.Windows.Input.Key.Enter)
            { RoutedEvent = Keyboard.KeyDownEvent };
            card.RaiseEvent(enter);
            Assert.True(enter.Handled, "the card did not take Enter");
            Assert.Equal(new[] { (UiStyle)card.Tag }, picked);
            Assert.True(card.IsChecked);
        }
        finally { window.Close(); }
    });

    /// <summary>The gallery is one tab stop, not one per look: Tab comes in on a card and goes on out of the gallery,
    /// past the other cards and every miniature.</summary>
    [Fact]
    public void Tab_StopsOnceInTheGallery() => Sta.Run(() =>
    {
        var gallery = new LookGallery(() => UiStyles.Classic.Id, _ => { });
        var window = Shown(gallery);
        try
        {
            ShellHarness.Pump(400);   // every card built, so every miniature is there to be passed over
            var buttons = SurfaceHarness.Descendants(window).OfType<W.Button>().Where(b => b.Content is "before" or "after").ToList();
            TakeKeyboard(buttons[0]);
            Key(window, System.Windows.Input.Key.Tab);
            Assert.True(gallery.Cards.Any(c => c.IsKeyboardFocused), "Tab did not come in on a card: " + Keyboard.FocusedElement);
            Key(window, System.Windows.Input.Key.Tab);
            Assert.True(buttons[1].IsKeyboardFocused, "Tab stopped on another card, or in a miniature: " + Keyboard.FocusedElement);
        }
        finally { window.Close(); }
    });

    /// <summary>IDEAS P101 (plan S5): Tab from outside comes in on the checked card (the look in use), not on the card the
    /// gallery last held: arrowing to another card and tabbing out used to leave the way back on that card. Coming in
    /// picks nothing.</summary>
    [Fact]
    public void Tab_ComesInOnTheCheckedCard_NotTheOneLastHeld() => Sta.Run(() =>
    {
        var gallery = new LookGallery(() => UiStyles.Classic.Id, _ => { });
        var window = Shown(gallery);
        try
        {
            ShellHarness.Pump(400);
            var buttons = SurfaceHarness.Descendants(window).OfType<W.Button>().Where(b => b.Content is "before" or "after").ToList();
            TakeKeyboard(gallery.CardOf(UiStyles.Ink));   // the gallery now holds Ink's card; Classic's is the checked one
            TakeKeyboard(buttons[0]);
            Key(window, System.Windows.Input.Key.Tab);
            Assert.True(gallery.CardOf(UiStyles.Classic).IsKeyboardFocused, "Tab came in on " + Keyboard.FocusedElement);
            Assert.True(gallery.CardOf(UiStyles.Classic).IsChecked == true && gallery.CardOf(UiStyles.Ink).IsChecked != true);
        }
        finally { window.Close(); }
    });

    /// <summary>Shift+Tab from below comes in on the checked card too, and does not skip the gallery (Task 8 review M1; WPF's
    /// backward move, as a Shift+Tab makes it, without the real Shift key).</summary>
    [Fact]
    public void ShiftTab_ComesInOnTheCheckedCard() => Sta.Run(() =>
    {
        var gallery = new LookGallery(() => UiStyles.Classic.Id, _ => { });
        var window = Shown(gallery);
        try
        {
            ShellHarness.Pump(400);
            var after = SurfaceHarness.Descendants(window).OfType<W.Button>().Single(b => b.Content is "after");
            TakeKeyboard(gallery.CardOf(UiStyles.Ink));
            TakeKeyboard(after);
            Back(after);
            Assert.True(gallery.CardOf(UiStyles.Classic).IsKeyboardFocused, "Shift+Tab came in on " + Keyboard.FocusedElement);
        }
        finally { window.Close(); }
    });

    /// <summary>A card clicked (picked), the keyboard taken away and brought back: it comes in on the card just picked
    /// (Task 8 review L1: the pick re-marks the checked card).</summary>
    [Fact]
    public void AClickedCard_IsTheOneTabComesBackTo() => Sta.Run(() =>
    {
        string saved = UiStyles.Classic.Id;
        var gallery = new LookGallery(() => saved, s => saved = s.Id);
        var window = Shown(gallery);
        try
        {
            ShellHarness.Pump(400);
            var buttons = SurfaceHarness.Descendants(window).OfType<W.Button>().Where(b => b.Content is "before" or "after").ToList();
            TakeKeyboard(gallery.CardOf(UiStyles.Ink));
            gallery.CardOf(UiStyles.Ink).IsChecked = true;   // what a click does
            Assert.Equal(UiStyles.Ink.Id, saved);
            Key(window, System.Windows.Input.Key.Tab);
            Assert.True(buttons[1].IsKeyboardFocused, "Tab did not leave the gallery: " + Keyboard.FocusedElement);
            Back(buttons[1]);
            Assert.True(gallery.CardOf(UiStyles.Ink).IsKeyboardFocused, "Shift+Tab came back on " + Keyboard.FocusedElement);
        }
        finally { window.Close(); }
    });

    /// <summary>The saved look changed while the keyboard was elsewhere (an import, a profile switch: Refresh, as the page
    /// does): Tab comes in on the new look's card (Task 8 review L1, the Mark path).</summary>
    [Fact]
    public void ARefreshWhileAway_MovesTheWayBackToTheNewlySavedLook() => Sta.Run(() =>
    {
        string saved = UiStyles.Classic.Id;
        var gallery = new LookGallery(() => saved, _ => { });
        var window = Shown(gallery);
        try
        {
            ShellHarness.Pump(400);
            var buttons = SurfaceHarness.Descendants(window).OfType<W.Button>().Where(b => b.Content is "before" or "after").ToList();
            TakeKeyboard(gallery.CardOf(UiStyles.Classic));
            TakeKeyboard(buttons[0]);
            saved = UiStyles.Ink.Id;
            gallery.Refresh();
            Key(window, System.Windows.Input.Key.Tab);
            Assert.True(gallery.CardOf(UiStyles.Ink).IsKeyboardFocused, "Tab came in on " + Keyboard.FocusedElement);
        }
        finally { window.Close(); }
    });

    /// <summary>The wizard's step 2 is the same gallery (Task 8 review L1): Tab comes into it on the saved look's card, not on
    /// the card last held.</summary>
    [Fact]
    public void TheWizardsGallery_TabComesInOnTheSavedLook() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.UiStyle = UiStyles.Classic.Id;
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new EveMultiPreview.Views.SetupWizard(t.Service));
        wizard.ShowStep(2);
        wizard.UpdateLayout();
        ShellHarness.Pump(400);
        var gallery = SurfaceHarness.Descendants(wizard).OfType<LookGallery>().Single();
        TakeKeyboard(gallery.CardOf(UiStyles.Ink));
        TakeKeyboard((UIElement)wizard.FindName("BtnNext"));
        for (int i = 0; i < 40 && !gallery.IsKeyboardFocusWithin; i++) Key(wizard, System.Windows.Input.Key.Tab);
        Assert.True(gallery.CardOf(UiStyles.Classic).IsKeyboardFocused, "Tab came into the wizard's gallery on " + Keyboard.FocusedElement);
    });

    /// <summary>Shift+Tab: WPF's backward move from the element with the keyboard (TestKeyboard has no Shift).</summary>
    private static void Back(UIElement from)
    {
        from.MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
        ShellHarness.Pump(30);
    }

    /// <summary>The slot P101 writes is WPF's, not public: if a later WPF renames it or changes its type, this fails (and the
    /// gallery quietly goes back to WPF's own way, the last-held card).</summary>
    [Fact]
    public void WpfStillHasTheTabOnceSlot_TheGalleryWrites() =>
        Assert.True(LookGallery.CanSetTabOnce, "KeyboardNavigation.TabOnceActiveElementProperty is gone or no longer a WeakReference: Tab into the Look gallery returns to the last-held card again (IDEAS P101)");

    /// <summary>The card draws its own focus border; Windows' dashed focus box over it is off.</summary>
    [Fact]
    public void ACard_HasNoDashedFocusBox() => Sta.Run(() =>
    {
        var gallery = new LookGallery(() => UiStyles.Classic.Id, _ => { });
        var window = Shown(gallery);
        try { Assert.All(gallery.Cards, c => Assert.Null(c.FocusVisualStyle)); }
        finally { window.Close(); }
    });

    [Fact]
    public void AScreenReader_HearsTheName_TheDescription_AndSelected() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.UiStyle = UiStyles.Classic.Id;
        using var h = new ShellHarness(t.Service, ShellHarness.English());
        h.Open(AppPages.LookId);
        var gallery = SurfaceHarness.Descendants(h.Shell.SectionList).OfType<LookGallery>().Single();
        var english = ShellHarness.English();
        foreach (var card in gallery.Cards)
        {
            var style = (UiStyle)card.Tag;
            var peer = UIElementAutomationPeer.CreatePeerForElement(card)!;
            Assert.Equal(AutomationControlType.RadioButton, peer.GetAutomationControlType());
            Assert.Equal(english["L.S.Style." + style.Id], peer.GetName());
            Assert.Equal(english["L.S.Style." + style.Id + ".Desc"], peer.GetHelpText());
            var item = (ISelectionItemProvider)peer.GetPattern(PatternInterface.SelectionItem);
            Assert.Equal(style == UiStyles.Classic, item.IsSelected);
        }
    });
}
