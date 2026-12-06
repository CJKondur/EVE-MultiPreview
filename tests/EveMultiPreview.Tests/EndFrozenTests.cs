using System.Collections.Generic;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #22: End this frozen client… is offered only on a frozen client, asks first, and ends only that process.</summary>
public class EndFrozenTests
{
    private static readonly DateTime Now = new(2026, 10, 22, 12, 0, 0);

    [Fact]
    public void TheItem_ShowsOnlyOnAFrozenClient_AndRaisesItsOwnAction() => Sta.Run(() =>
    {
        var calls = new List<string>();
        using var menu = new ThumbnailMenu(() => { }, _ => { }, _ => { }, () => { }, () => calls.Add("close"), endFrozen: () => calls.Add("end"));
        menu.Refresh(new ThumbnailMenuState("Fixture Alpha", null, null, 80, Now));
        Assert.False(menu.Find(ThumbnailCommands.EndFrozen).Available);
        menu.Refresh(new ThumbnailMenuState("Fixture Alpha", null, null, 80, Now) { Frozen = true });
        Assert.True(menu.Find(ThumbnailCommands.EndFrozen).Available);
        Assert.True(FluentMenu.IsDestructive(menu.Find(ThumbnailCommands.EndFrozen)));
        Assert.Equal(TestStrings.English()["L.Ctx.EndFrozen"], menu.Find(ThumbnailCommands.EndFrozen).Text);
        menu.Find(ThumbnailCommands.EndFrozen).PerformClick();
        menu.Find(ThumbnailCommands.CloseClient).PerformClick();
        Assert.Equal(new[] { "end", "close" }, calls);
    });

    [Fact]
    public void TheThumbnail_TellsItsMenuItsMark_AndTheManagerPassesTheWindowOn()
    {
        var window = SourceText.Code("Views", "ThumbnailWindow.cs");
        Assert.Contains("endFrozen: () => EndFrozenRequested?.Invoke(this)", window);
        Assert.Contains("Frozen = Mark == ClientMark.NotResponding", window);
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        Assert.Contains("EndFrozenClientRequested?.Invoke(thumb.EveHwnd, thumb.CharacterName)", manager);
        Assert.Contains("thumb.EndFrozenRequested += OnEndFrozenRequested;", manager);
        Assert.Contains("thumb.EndFrozenRequested -= OnEndFrozenRequested;", manager);
    }

    /// <summary>Review Focus 2: asked first, Keep by default, over a full-screen client; then only the process the freeze was
    /// seen on, and only while its window is still its and still frozen. No Process class. IDEAS P116: the question is the
    /// look's own window (ChoiceDialog), not the system box; only the first button (End) ends the client.</summary>
    [Fact]
    public void App_AsksFirst_ThenEndsOnlyThatProcess_WhileItIsStillFrozen()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("_thumbnailManager.EndFrozenClientRequested += EndFrozenClient;", app);
        int at = app.IndexOf("private void EndFrozenClient(IntPtr window, string character)", StringComparison.Ordinal);
        var body = app[at..app.IndexOf("\n    }", at, StringComparison.Ordinal)];
        int pid = body.IndexOf("_clientWatch.PidOf(window) is not int pid", StringComparison.Ordinal);
        int ask = body.IndexOf("new ChoiceDialog(", StringComparison.Ordinal);
        int show = body.IndexOf("dialog.ShowDialog();", StringComparison.Ordinal);
        int yes = body.IndexOf("if (dialog.Result != true) return;", StringComparison.Ordinal);
        int end = body.IndexOf("_clientExits.End(pid, () => ClientProbe.PidOf(window) == pid && ClientProbe.IsHung(window))", StringComparison.Ordinal);
        Assert.True(pid > 0 && ask > pid && show > ask && yes > show && end > yes, "pid, ask, show, only-true, end: in that order");
        // The first button answers true (ends the client), the second false (keeps it): the labels must sit in that order, then
        // SafeAnswer.Second makes the second (Keep) the default. Swapped, End would be the default and Keep would end the client.
        int labelYes = body.IndexOf("LocalizationService.Str(\"L.Msg.EndFrozenYes\"", ask, StringComparison.Ordinal);
        int labelNo = body.IndexOf("LocalizationService.Str(\"L.Msg.EndFrozenNo\"", ask, StringComparison.Ordinal);
        int safe = body.IndexOf("SafeAnswer.Second", ask, StringComparison.Ordinal);
        Assert.True(ask < labelYes && labelYes < labelNo && labelNo < safe && safe < show, "labels: End first, Keep second, then SafeAnswer.Second");
        Assert.Contains("Topmost = true", body);                          // over a full-screen client: the one z-band call
        Assert.DoesNotContain("SetWindowPos", body);
        Assert.DoesNotContain("MessageBox", body);
        Assert.DoesNotContain("Process.", body);
    }

    /// <summary>IDEAS P116: Keep is the safe answer. Enter on a fresh question, Esc and the X all leave the client running
    /// (Result is not true); the End button is not the default one.</summary>
    [Fact]
    public void TheDialog_DefaultsToKeep_AndEscKeeps() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(ShellHarness.English());
        var en = TestStrings.English();
        ChoiceDialog Open() => h.Show(new ChoiceDialog("EVE MultiPreview", "Fixture Alpha's client is not responding.", en["L.Msg.EndFrozenYes"], en["L.Msg.EndFrozenNo"], SafeAnswer.Second));

        var fresh = Open();
        var buttons = SurfaceHarness.Descendants(fresh).OfType<System.Windows.Controls.Button>().ToList();
        var end = buttons.Single(b => (string?)b.Content == en["L.Msg.EndFrozenYes"]);
        var keep = buttons.Single(b => (string?)b.Content == en["L.Msg.EndFrozenNo"]);
        Assert.True(keep.IsDefault);
        Assert.False(end.IsDefault);
        Assert.Same(keep, System.Windows.Input.FocusManager.GetFocusedElement(fresh));
        Press(fresh, System.Windows.Input.Key.Enter, "\r");
        Assert.Equal(false, fresh.Result);

        var escaped = Open();
        Press(escaped, System.Windows.Input.Key.Escape, "\u001b");
        Assert.Null(escaped.Result);

        var closed = Open();
        closed.Close();
        Assert.Null(closed.Result);

        // Only the End button answers true, which is the only answer that ends the client.
        var ending = Open();
        SurfaceHarness.Descendants(ending).OfType<System.Windows.Controls.Button>().Single(b => (string?)b.Content == en["L.Msg.EndFrozenYes"])
            .RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(true, ending.Result);
    });

    /// <summary>The two labels carry no mnemonic: a bare Y or K must not end the client by accident.</summary>
    [Fact]
    public void TheTwoLabels_HaveNoMnemonic_InAnyLanguage()
    {
        foreach (var lang in new[] { "en", "de", "fr", "es", "it", "ru", "zh", "ja", "ko" })
        {
            var strings = TestStrings.Load(lang);
            Assert.DoesNotContain("_", strings["L.Msg.EndFrozenYes"]);
            Assert.DoesNotContain("_", strings["L.Msg.EndFrozenNo"]);
        }
    }

    /// <summary>A key as the window receives it: the key events, then the character the message loop would make of it.</summary>
    private static void Press(System.Windows.Window window, System.Windows.Input.Key key, string text)
    {
        var source = System.Windows.PresentationSource.FromVisual(window);
        var keyboard = TestKeyboard.Device;
        System.Windows.Input.InputManager.Current.ProcessInput(new System.Windows.Input.KeyEventArgs(keyboard, source, 0, key) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
        var composition = new System.Windows.Input.TextComposition(System.Windows.Input.InputManager.Current, window, text);
        System.Windows.Input.InputManager.Current.ProcessInput(new System.Windows.Input.TextCompositionEventArgs(keyboard, composition) { RoutedEvent = System.Windows.Input.TextCompositionManager.PreviewTextInputEvent });
    }

    [Fact]
    public void EachEnd_IsToldInTheCatalogsWords()
    {
        var en = TestStrings.English();
        foreach (var result in Enum.GetValues<EndResult>())
        {
            var (key, english) = ClientExits.Feedback(result);
            Assert.Equal(en[key], english);
            Assert.Contains("{0}", english);
        }
        Assert.Contains("{0}", en["L.Msg.EndFrozenConfirm"]);
    }

    [Fact]
    public void TheWords_AreInNineLanguages() => NewKeys.InNineLanguages(
        "L.Ctx.EndFrozen", "L.Msg.EndFrozenConfirm", "L.Msg.EndFrozenDone", "L.Msg.EndFrozenRecovered", "L.Msg.EndFrozenGone",
        "L.Msg.EndFrozenRefused", "L.Help.thumbs.text.clientState.Body", "L.Msg.EndFrozenYes", "L.Msg.EndFrozenNo");

    /// <summary>Ruling F9: the help body that was there before this task is in nine languages already, so the test above
    /// can't see it change; this one asks that every language's body names the item by that language's own menu text.</summary>
    [Fact]
    public void TheClientStateHelp_NamesTheItem_InEachLanguage()
    {
        foreach (var lang in new[] { "en", "de", "fr", "es", "it", "ru", "zh", "ja", "ko" })
        {
            var strings = TestStrings.Load(lang);
            var item = strings["L.Ctx.EndFrozen"];
            Assert.Contains(item, strings["L.Help.thumbs.text.clientState.Body"]);
        }
    }
}
