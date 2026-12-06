using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Button = System.Windows.Controls.Button;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;

namespace EveMultiPreview.Tests;

/// <summary>Plan 39 Rulings 3, 5 and 7: the Allow/Deny window's text (the program's file name, its folder only without
/// streamer mode, the elevated body), the window itself (Deny is the default; Enter, Esc and the X deny; Allow counts only
/// from a window in front), and the settings path Allow goes through (Recently changed + Undo).</summary>
public class PairingPromptTests
{
    private const string Image = @"C:\Fixture Programs\Elgato\StreamDeck\StreamDeck.exe";
    private static readonly IReadOnlyDictionary<string, string> En = TestStrings.English();

    private static string English(string key, string english) => english;

    [Fact]
    public void Text_UsesFileNameOnly_AndFromLineOnlyWithoutStreamer()
    {
        var shown = PairingPrompt.Text(Image, elevatedBoth: false, streamer: false, English);
        Assert.Equal(En["L.Pair.Title"], shown.Title);
        Assert.Equal(string.Format(En["L.Pair.Body"], "StreamDeck.exe"), shown.Body);
        Assert.DoesNotContain(@"C:\", shown.Body);
        Assert.Equal(string.Format(En["L.Pair.From"], @"C:\Fixture Programs\Elgato\StreamDeck"), shown.From);

        var streamed = PairingPrompt.Text(Image, elevatedBoth: false, streamer: true, English);
        Assert.Null(streamed.From);                                       // a path can hold the Windows user name
        Assert.Equal(shown.Body, streamed.Body);
        Assert.DoesNotContain("Fixture Programs", streamed.Title + streamed.Body);

        // The program's name is an argument, never the format: braces in a file name are shown as they are.
        var braces = PairingPrompt.Text(@"C:\x\{0}{1}.exe", false, false, English);
        Assert.Equal(string.Format(En["L.Pair.Body"], "{0}{1}.exe"), braces.Body);
    }

    [Fact]
    public void Text_NoImage_IsAProgram()
    {
        foreach (var none in new[] { null, "", @"C:\Folder\" })
        {
            var shown = PairingPrompt.Text(none, false, streamer: false, English);
            Assert.Equal(string.Format(En["L.Pair.Body"], En["L.Pair.UnknownProgram"]), shown.Body);
            Assert.Null(shown.From);
        }
    }

    [Fact]
    public void Text_ElevatedBoth_UsesElevatedBody()
    {
        var both = PairingPrompt.Text(Image, elevatedBoth: true, streamer: false, English);
        Assert.Equal(string.Format(En["L.Pair.BodyElevated"], "StreamDeck.exe"), both.Body);
        Assert.NotEqual(PairingPrompt.Text(Image, false, false, English).Body, both.Body);
        Assert.StartsWith(string.Format(En["L.Pair.Body"], "StreamDeck.exe"), both.Body);   // the same words, and then the administrator's
    }

    /// <summary>Code passes the catalog's English as its fallback (each key once), and every key is in nine languages.</summary>
    [Fact]
    public void TheEnglishInCode_IsTheCatalogs_AndTheKeysAreInNineLanguages()
    {
        var seen = new Dictionary<string, string>();
        string Record(string key, string english)
        {
            if (seen.TryGetValue(key, out var before)) Assert.Equal(before, english);
            seen[key] = english;
            return english;
        }
        PairingPrompt.Text(Image, false, false, Record);
        PairingPrompt.Text(Image, true, false, Record);
        PairingPrompt.Text(null, false, true, Record);
        foreach (var (key, english) in seen) Assert.Equal(En[key], english);
        var app = SourceText.Code("App.xaml.cs");
        foreach (var key in new[] { "L.Pair.Allow", "L.Pair.Deny", "L.Pair.Allowed" })
            Assert.Contains($"LocalizationService.Str(\"{key}\", \"{En[key]}\")", app);
        NewKeys.InNineLanguages("L.Pair.Title", "L.Pair.Body", "L.Pair.BodyElevated", "L.Pair.From", "L.Pair.UnknownProgram",
            "L.Pair.Allow", "L.Pair.Deny", "L.Pair.Allowed");
        Assert.Equal(5, seen.Count);   // every text key but the buttons' and the note's came through the prompt
    }

    /// <summary>The prompt's three texts are string.Format formats with the program (or folder) as <c>{0}</c>: in every language
    /// each carries it exactly once (a translation that drops it names no program; one that doubles or renumbers it throws
    /// or repeats), and none of the other pairing texts has a placeholder. A format that throws would leave the player with no
    /// window and the program waiting.</summary>
    [Fact]
    public void ThePromptTexts_HaveTheirPlaceholderExactlyOnce_InEveryLanguage()
    {
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            foreach (var key in new[] { "L.Pair.Body", "L.Pair.BodyElevated", "L.Pair.From" })
            {
                var text = strings[key];
                Assert.True(text.Split("{0}").Length == 2, $"{language}: {key} has {text.Split("{0}").Length - 1} of {{0}}");
                Assert.DoesNotContain("{1}", text);
                Assert.Contains("y", string.Format(text, "y"));   // and it formats without throwing
            }
            foreach (var key in new[] { "L.Pair.Title", "L.Pair.UnknownProgram", "L.Pair.Allow", "L.Pair.Deny", "L.Pair.Allowed" })
                Assert.DoesNotContain("{", strings[key]);
        }
    }

    [Fact]
    public void AllowDeny_DenyIsDefaultFocused_AndEscIsNotAllow() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(ShellHarness.English());
        var dialog = h.Show(ChoiceDialog.AllowDeny("Fixture title", "Fixture body", "Allow it", "Deny it"));
        var (allow, no, deny) = Buttons(dialog);
        Assert.Equal(new[] { "Allow it", "Deny it" }, new[] { allow, no, deny }.Where(b => b.Visibility == Visibility.Visible).Select(b => b.Content as string));
        Assert.Equal(Visibility.Collapsed, no.Visibility);
        Assert.True(deny.IsDefault);
        Assert.True(deny.IsCancel);
        Assert.False(allow.IsDefault);
        Assert.Same(deny, FocusManager.GetFocusedElement(dialog));
        Press(dialog, Key.Escape, "\u001b");
        Assert.NotEqual(true, dialog.Result);
        Assert.False(dialog.IsVisible);

        var enter = h.Show(ChoiceDialog.AllowDeny("T", "B", "Allow it", "Deny it"));
        Press(enter, Key.Enter, "\r");
        Assert.NotEqual(true, enter.Result);
        Assert.False(enter.IsVisible);

        var closed = h.Show(ChoiceDialog.AllowDeny("T", "B", "Allow it", "Deny it"));
        closed.Close();                                   // the X, or the 120 s timer
        Assert.NotEqual(true, closed.Result);

        var denied = h.Show(ChoiceDialog.AllowDeny("T", "B", "Allow it", "Deny it"));
        Buttons(denied).Deny.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.NotEqual(true, denied.Result);
        Assert.False(denied.IsVisible);
    });

    /// <summary>A program cannot approve itself: an Allow that reaches a window that is not in front (UI Automation's Invoke,
    /// a posted click) is ignored and the window stays; the same click on the window in front is Allow. Other questions
    /// are not touched by this.</summary>
    [Fact]
    public void AllowDeny_AllowCountsOnlyWhileTheWindowIsInFront() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(ShellHarness.English());
        bool front = false;
        var real = h.Show(ChoiceDialog.AllowDeny("T", "B", "Allow it", "Deny it"));
        Assert.False(real.IsActive);                      // the real check: shown without activation, so not in front
        Buttons(real).Allow.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Null(real.Result);                         // and so Allow does nothing
        Assert.True(real.IsVisible);
        var dialog = h.Show(ChoiceDialog.AllowDeny("T", "B", "Allow it", "Deny it", () => front));
        var allow = Buttons(dialog).Allow;
        allow.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Null(dialog.Result);
        Assert.True(dialog.IsVisible);
        front = true;
        allow.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.True(dialog.Result);
        Assert.False(dialog.IsVisible);

        var plain = h.Show(new ChoiceDialog("T", "B", "OK"));
        Assert.False(plain.IsActive);                      // not in front, yet OK works: only AllowDeny asks
        Buttons(plain).Allow.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.True(plain.Result);
    });

    [Fact]
    public void SettingSwitches_TurnOn_RecordsInRecentlyChanged_AndIsIdempotent()
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        Assert.True(SettingSwitches.TurnOn(t.Service, s, "app.general.acceptCommands"));
        Assert.True(s.AcceptCommands);
        Assert.False(SettingSwitches.TurnOn(t.Service, s, "app.general.acceptCommands"));   // already on: nothing listed twice
        Assert.True(SettingSwitches.TurnOn(t.Service, s, "app.general.acceptCommandsUnelevated"));
        var items = t.Service.Changes.Items;
        Assert.Equal(new[] { "app.general.acceptCommandsUnelevated", "app.general.acceptCommands" }, items.Select(c => c.Id));
        Assert.All(items, c => { Assert.Equal(false, c.OldValue); Assert.Equal(true, c.NewValue); });
        Assert.True(t.Service.Changes.Undo(items[0], t.Ctx));
        Assert.False(s.AcceptCommandsUnelevated);
        Assert.Throws<InvalidOperationException>(() => SettingSwitches.TurnOn(t.Service, s, "app.general.noSuchSwitch"));

        // The editor's consent goes through the same helper.
        var editor = SourceText.Code("SettingsUi", "Pages", "CommandButtonsEditor.cs");
        Assert.Contains("SettingSwitches.TurnOn(_ctx.Service, _ctx.S, settingId)", editor);
    }

    /// <summary>App turns the switches on without a settings context, so their cards must have nothing to run on a change.</summary>
    [Fact]
    public void CommandSwitches_HaveNoOnChanged()
    {
        foreach (var id in new[] { "app.general.acceptCommands", "app.general.acceptCommandsUnelevated" })
            Assert.Null(SettingsRegistry.Settings.Single(d => d.Id == id).OnChanged);
    }

    /// <summary>The program is named from the kernel's PID: this test host's own image, and nothing for a PID that is none.</summary>
    [Fact]
    public void ImageNameOf_ThisProcess_IsItsImage_AndNoProcessIsNull()
    {
        var mine = CommandPipe.ImageNameOf((uint)Environment.ProcessId);
        Assert.NotNull(mine);
        Assert.Equal(Path.GetFileName(Environment.ProcessPath), Path.GetFileName(mine), StringComparer.OrdinalIgnoreCase);
        Assert.Null(CommandPipe.ImageNameOf(0));
        Assert.Null(CommandPipe.ImageNameOf(uint.MaxValue - 2));
    }

    /// <summary>Runs only with EMP_PARITY_DIR set: the window in the default look, saved for the desk as surface-pair.png.</summary>
    [ParityFact]
    public void AllowDeny_Snapshot() => Sta.Run(() =>
    {
        var output = Environment.GetEnvironmentVariable("EMP_PARITY_DIR")!;
        Directory.CreateDirectory(output);
        using var h = new SurfaceHarness(ShellHarness.English());
        var shown = PairingPrompt.Text(Image, elevatedBoth: true, streamer: false, (key, english) => En[key]);
        var dialog = h.Show(ChoiceDialog.AllowDeny(shown.Title, shown.Body + "\n\n" + shown.From, En["L.Pair.Allow"], En["L.Pair.Deny"]));
        var frame = (FrameworkElement)dialog.Content;
        frame.UpdateLayout();
        var bitmap = Snapshot.Render(frame);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(output, "surface-pair.png"));
        encoder.Save(file);
    });

    /// <summary>The dialog's three buttons in the order they are drawn: the first (Allow), the second, and Cancel (Deny).</summary>
    private static (Button Allow, Button No, Button Deny) Buttons(Window dialog)
    {
        var all = Descendants(dialog).OfType<Button>().ToList();
        Assert.Equal(3, all.Count);
        return (all[0], all[1], all[2]);
    }

    private static void Press(Window window, Key key, string text)
    {
        var source = PresentationSource.FromVisual(window);
        var keyboard = TestKeyboard.Device;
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
