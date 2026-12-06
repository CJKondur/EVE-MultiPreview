using System.Windows;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace EveMultiPreview.Tests;

/// <summary>Keys for tests without the real keyboard's state (the S2 carry, fix round G): a modifier held on this PC's
/// keyboard while the suite runs (the owner plays) must not change what a test's key means.</summary>
public static class TestKeyboard
{
    /// <summary>A keyboard on which no modifier key is ever down. WPF's own keyboard reads Alt, Ctrl and Shift from this
    /// thread's key-state table, which Windows rewrites from the real keyboard at moments a test does not choose.</summary>
    public sealed class NoModifiers : KeyboardDevice
    {
        public NoModifiers() : base(InputManager.Current) { }
        protected override KeyStates GetKeyStatesFromSystem(Key key) => KeyStates.None;
    }

    /// <summary>A key on the element that has the keyboard focus. The arrow keys and Tab move the focus as WPF's keyboard
    /// navigation does (MoveFocus reads the containers' directional and tab navigation modes); any other key is raised on
    /// the element as WPF hands it out (<see cref="Raise"/>).</summary>
    public static void Press(Key key)
    {
        var target = Focused();
        FocusNavigationDirection? move = key switch
        {
            Key.Left => FocusNavigationDirection.Left,
            Key.Right => FocusNavigationDirection.Right,
            Key.Up => FocusNavigationDirection.Up,
            Key.Down => FocusNavigationDirection.Down,
            Key.Tab => FocusNavigationDirection.Next,
            _ => null,
        };
        if (move is { } direction)
        {
            target.MoveFocus(new TraversalRequest(direction));
            ShellHarness.Pump(30);
        }
        else Raise(target, key);
    }

    /// <summary>A key raised on <paramref name="on"/> itself as WPF hands it out (PreviewKeyDown, KeyDown, PreviewKeyUp,
    /// KeyUp, each handled if its preview was), from a keyboard that holds no modifier: the element's own key handling
    /// runs (a list's, a dropdown's, a button's), not keyboard navigation. Space and Enter wait for the real keyboard's
    /// modifiers, and Space for the real mouse's left button, to be up (a button reads those).</summary>
    public static void Raise(UIElement on, Key key)
    {
        if (key is Key.Space or Key.Enter) WhileNoRealModifierIsDown(mouseToo: key == Key.Space);
        var keyboard = new NoModifiers();
        var source = PresentationSource.FromVisual(on) ?? throw new Xunit.Sdk.XunitException("The element is in no window.");
        var down = new KeyEventArgs(keyboard, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        on.RaiseEvent(down);
        on.RaiseEvent(new KeyEventArgs(keyboard, source, Environment.TickCount, key) { RoutedEvent = Keyboard.KeyDownEvent, Handled = down.Handled });
        var up = new KeyEventArgs(keyboard, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyUpEvent };
        on.RaiseEvent(up);
        on.RaiseEvent(new KeyEventArgs(keyboard, source, Environment.TickCount, key) { RoutedEvent = Keyboard.KeyUpEvent, Handled = up.Handled });
        ShellHarness.Pump(30);
    }

    /// <summary>A key as the keyboard sends it: PreviewKeyDown down to the element that has the keyboard, then KeyDown up
    /// from whatever has the keyboard by then (a PreviewKeyDown handler may have moved it), from a keyboard that holds no
    /// modifier, once the real keyboard's modifiers are up (a list reads those for its arrow and page keys).</summary>
    public static void Send(Key key)
    {
        WhileNoRealModifierIsDown();
        var keyboard = new NoModifiers();
        var first = Focused();
        var source = PresentationSource.FromVisual(first) ?? throw new Xunit.Sdk.XunitException("The focused element is in no window.");
        var down = new KeyEventArgs(keyboard, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        first.RaiseEvent(down);
        Focused().RaiseEvent(new KeyEventArgs(keyboard, source, Environment.TickCount, key) { RoutedEvent = Keyboard.KeyDownEvent, Handled = down.Handled });
        ShellHarness.Pump(30);
    }

    /// <summary>A keyboard that holds no modifier, for an event a test raises itself.</summary>
    public static KeyboardDevice Device => new NoModifiers();

    /// <summary>Some of WPF's own controls read the real keyboard's modifiers (Keyboard.Modifiers), not the event's: a
    /// button's Space and Enter (ButtonBase), a list's arrow and page keys (ListBox, measured: a Ctrl in the thread's table
    /// moved the keyboard without choosing the row, whichever keyboard the event named). A button's Space also clicks only
    /// while the real mouse's left button is up. No keyboard a test passes reaches those, so such a key is raised only
    /// while they are up: up to 2 s for the owner to let go, else the test fails saying so (S3F-I1). Waiting is not
    /// retrying: the key is raised once. (A dropdown reads the event's keyboard, so its keys need no wait: TestKeyboardTests.)</summary>
    private static void WhileNoRealModifierIsDown(bool mouseToo = false)
    {
        var until = DateTime.UtcNow.AddSeconds(2);
        while (Keyboard.PrimaryDevice.Modifiers != ModifierKeys.None || (mouseToo && Mouse.PrimaryDevice.LeftButton == MouseButtonState.Pressed))
        {
            if (DateTime.UtcNow > until)
                throw new Xunit.Sdk.XunitException($"A real modifier key ({Keyboard.PrimaryDevice.Modifiers}) or the left mouse button is held on this PC "
                    + "for over 2 s; WPF's own controls read them for this key, so the test cannot raise the key without them. Run again with nothing held.");
            ShellHarness.Pump(20);
        }
    }

    private static UIElement Focused() => Keyboard.FocusedElement as UIElement
        ?? throw new Xunit.Sdk.XunitException("No element has the keyboard focus: this session gave the test window none.");
}
