using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using Button = System.Windows.Controls.Button;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;

namespace EveMultiPreview.Tests;

/// <summary>Review Focus 4: a three-way question whose buttons say what they do.</summary>
public class ChoiceDialogTests
{
    [Fact]
    public void ChoiceDialog_ReturnsTheButtonPressed() => Sta.Run(() =>
    {
        foreach (var (label, expected) in new[] { ("Delete everywhere", (bool?)true), ("Only this profile's keys", false), ("Cancel", null) })
        {
            var dialog = new ChoiceDialog("Delete group", "Delete the group 'Fleet'?", "Delete everywhere", "Only this profile's keys")
            {
                Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
            };
            dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { ["L.S.Shell.Cancel"] = "Cancel" });
            dialog.Show();
            var buttons = Descendants(dialog).OfType<Button>().ToList();
            Assert.Equal(new[] { "Delete everywhere", "Only this profile's keys", "Cancel" }, buttons.Select(b => b.Content as string));
            buttons.Single(b => (string?)b.Content == label).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(expected, dialog.Result);
            Assert.False(dialog.IsVisible);
        }
    });

    [Fact]
    public void ChoiceDialog_ClosedWithoutAnswer_IsCancel() => Sta.Run(() =>
    {
        var dialog = new ChoiceDialog("T", "B", "Yes thing", "No thing")
        {
            Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
        };
        dialog.Show();
        dialog.Close();                                   // the X
        Assert.Null(dialog.Result);
    });

    // ── IDEAS P92: every question has a safe default (the answer that keeps things as they are) ──────────────────────

    /// <summary>The OK/Cancel question: Cancel keeps, so Cancel is the default button, has the focus and is the first Tab
    /// stop; OK is none of the three. A freshly opened question never confirms on Enter.</summary>
    [Fact]
    public void TheConfirmation_CancelIsFocusedDefaultAndFirstTabStop_WhenItOpens() => Sta.Run(() =>
    {
        var dialog = Confirmation();
        try
        {
            var buttons = Descendants(dialog).OfType<Button>().ToList();
            var ok = buttons.Single(b => (string?)b.Content == "OK");
            var cancel = buttons.Single(b => (string?)b.Content == "Cancel");
            Assert.True(cancel.IsDefault);
            Assert.False(ok.IsDefault);
            Assert.Same(cancel, FocusManager.GetFocusedElement(dialog));
            Assert.Same(cancel, FirstTabStop(buttons));
        }
        finally { dialog.Close(); }
    });

    /// <summary>A question whose OK only continues (the detect wizard's): OK is the default button, has the focus and is the
    /// first Tab stop; Enter answers OK, Esc still cancels.</summary>
    [Fact]
    public void TheContinueQuestion_OkIsFocusedDefaultAndFirstTabStop_AndEnterIsOk() => Sta.Run(() =>
    {
        var dialog = Confirmation(SafeAnswer.First);
        try
        {
            var buttons = Descendants(dialog).OfType<Button>().ToList();
            var ok = buttons.Single(b => (string?)b.Content == "OK");
            var cancel = buttons.Single(b => (string?)b.Content == "Cancel");
            Assert.True(ok.IsDefault);
            Assert.False(cancel.IsDefault);
            Assert.Same(ok, FocusManager.GetFocusedElement(dialog));
            Assert.Same(ok, FirstTabStop(buttons));
            Press(dialog, Key.Enter, "\r");
            Assert.True(dialog.Result);
        }
        finally { dialog.Close(); }
        var second = Confirmation(SafeAnswer.First);
        Press(second, Key.Escape, "\u001b");
        Assert.Null(second.Result);
    });

    /// <summary>Only First means OK here; there is no second option, so Second is Cancel.</summary>
    [Fact]
    public void TheContinueQuestion_WithNoSecondOption_FallsBackToCancel() => Sta.Run(() =>
    {
        var dialog = Confirmation(SafeAnswer.Second);
        try { Assert.True(Descendants(dialog).OfType<Button>().Single(b => (string?)b.Content == "Cancel").IsDefault); }
        finally { dialog.Close(); }
    });

    [Fact]
    public void TheConfirmation_Enter_KeepsThingsAsTheyAre() => Sta.Run(() =>
    {
        var dialog = Confirmation();
        Press(dialog, Key.Enter, "\r");
        Assert.Null(dialog.Result);
        Assert.False(dialog.IsVisible);
    });

    /// <summary>OK is still one click (or its Tab stop) away.</summary>
    [Fact]
    public void TheConfirmation_OkStillAnswersTrue() => Sta.Run(() =>
    {
        var dialog = Confirmation();
        Descendants(dialog).OfType<Button>().Single(b => (string?)b.Content == "OK").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.True(dialog.Result);
    });

    /// <summary>Two answers that both change something (delete everywhere / only this profile's keys): Cancel keeps.</summary>
    [Fact]
    public void TheThreeWayQuestion_WhereBothAnswersChange_DefaultsToCancel() => Sta.Run(() =>
    {
        var dialog = Question(SafeAnswer.Cancel, "Delete everywhere", "Only this profile's keys");
        try
        {
            var buttons = Descendants(dialog).OfType<Button>().ToList();
            AssertSafe(dialog, buttons, "Cancel");
            Press(dialog, Key.Enter, "\r");
            Assert.Null(dialog.Result);
        }
        finally { dialog.Close(); }
    });

    /// <summary>Take it / Keep mine (and Clear the choices / Keep the choices): the second button is the one that keeps.</summary>
    [Fact]
    public void TheKeepOrChangeQuestion_DefaultsToTheButtonThatKeeps() => Sta.Run(() =>
    {
        var dialog = Question(SafeAnswer.Second, "Take it", "Keep mine");
        try
        {
            var buttons = Descendants(dialog).OfType<Button>().ToList();
            AssertSafe(dialog, buttons, "Keep mine");
            Press(dialog, Key.Enter, "\r");
            Assert.False(dialog.Result);                       // "keep" answers false, not Cancel's null
        }
        finally { dialog.Close(); }
    });

    /// <summary>A question whose answers are not keep versus change: the first listed option.</summary>
    [Fact]
    public void TheQuestionThatIsAPureChoice_DefaultsToTheFirstOption() => Sta.Run(() =>
    {
        var dialog = Question(SafeAnswer.First, "Use the new one", "Use the old one");
        try
        {
            var buttons = Descendants(dialog).OfType<Button>().ToList();
            AssertSafe(dialog, buttons, "Use the new one");
            Press(dialog, Key.Enter, "\r");
            Assert.True(dialog.Result);
        }
        finally { dialog.Close(); }
    });

    /// <summary>Esc keeps in every kind of question.</summary>
    [Theory]
    [InlineData(SafeAnswer.Cancel)]
    [InlineData(SafeAnswer.First)]
    [InlineData(SafeAnswer.Second)]
    public void EveryQuestion_Escape_IsCancel(SafeAnswer safe) => Sta.Run(() =>
    {
        var dialog = Question(safe, "Yes thing", "No thing");
        Press(dialog, Key.Escape, "\u001b");
        Assert.Null(dialog.Result);
        Assert.False(dialog.IsVisible);
    });

    private static ChoiceDialog Question(SafeAnswer safe, string yes, string no)
    {
        var dialog = new ChoiceDialog("Question", "Body", yes, no, safe)
        {
            Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
        };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { ["L.S.Shell.Cancel"] = "Cancel" });
        dialog.Show();
        return dialog;
    }

    /// <summary>The button with this label is the only default button, has the focus and is the first Tab stop.</summary>
    private static void AssertSafe(Window dialog, List<Button> buttons, string label)
    {
        var safe = buttons.Single(b => (string?)b.Content == label);
        Assert.Equal(new[] { safe }, buttons.Where(b => b.IsDefault));
        Assert.Same(safe, FocusManager.GetFocusedElement(dialog));
        Assert.Same(safe, FirstTabStop(buttons));
    }

    private static Button FirstTabStop(IEnumerable<Button> buttons) =>
        buttons.Where(b => b.IsVisible).OrderBy(b => KeyboardNavigation.GetTabIndex(b)).First();

    [Fact]
    public void TheConfirmation_Escape_IsCancel() => Sta.Run(() =>
    {
        var dialog = Confirmation();
        Press(dialog, Key.Escape, "\u001b");
        Assert.Null(dialog.Result);
        Assert.False(dialog.IsVisible);
    });

    [Fact]
    public void TheConfirmation_ClosedByTheX_IsCancel() => Sta.Run(() =>
    {
        var dialog = Confirmation();
        dialog.Close();
        Assert.Null(dialog.Result);
    });

    private static ChoiceDialog Confirmation(SafeAnswer? safe = null)
    {
        var dialog = safe is { } s ? new ChoiceDialog("Detect", "Is it in?", "OK", s) : new ChoiceDialog("Delete group", "Delete the group 'Fleet'?", "OK")
        {
            Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
        };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { ["L.S.Shell.Cancel"] = "Cancel" });
        dialog.Show();
        return dialog;
    }

    /// <summary>A key as the window receives it: the key events, then the character the message loop would make of it
    /// (the default and the cancel button answer to that character).</summary>
    private static void Press(Window window, Key key, string text)
    {
        var source = PresentationSource.FromVisual(window);
        var keyboard = TestKeyboard.Device;   // a keyboard that holds no modifier, whatever this PC's holds
        InputManager.Current.ProcessInput(new System.Windows.Input.KeyEventArgs(keyboard, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        var composition = new TextComposition(InputManager.Current, window, text);
        InputManager.Current.ProcessInput(new TextCompositionEventArgs(keyboard, composition) { RoutedEvent = TextCompositionManager.PreviewTextInputEvent });
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}
