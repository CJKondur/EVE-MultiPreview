using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.Views;
using Button = System.Windows.Controls.Button;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using Color = System.Windows.Media.Color;
using ComboBox = System.Windows.Controls.ComboBox;
using Control = System.Windows.Controls.Control;
using TextBox = System.Windows.Controls.TextBox;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #51 (Plan 31): the setup wizard, the quick-switch wheel, the alert hub (bell, toast, direction picker)
/// give a screen reader a name for everything a player can click. The alert history window has its own walk
/// (<c>AlertHistoryWindowTests.EveryControl_HasAScreenReaderName_AndTakesTheKeyboard</c>). Windows are off-screen and
/// closed by the test; names come out of the string catalog, a character's name only where the control shows it.</summary>
public class ScreenReaderNamesTests : IDisposable
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private const string Alpha = "Fixture Alpha", Bravo = "Fixture Bravo Two", Charlie = "Fixture Charlie";

    private readonly TestSettings _t = new();
    public void Dispose() { StreamerMask.Reset(); _t.Dispose(); }

    private static AutomationPeer? PeerOf(UIElement e) => UIElementAutomationPeer.CreatePeerForElement(e);

    /// <summary>A name a person can use: not empty, and not only a symbol (the wizard's keyboard glyph reads as nothing).</summary>
    private static bool IsAName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Any(char.IsLetter);

    private static string Describe(UIElement e) => e.GetType().Name + (e is FrameworkElement { Name.Length: > 0 } f ? " " + f.Name : "");

    // ── The words ──

    private static readonly string[] FormatKeys = { "L.Wiz.CharBoxFmt", "L.Wiz.KeyBoxFmt", "L.Wiz.CaptureFmt" };
    private static readonly string[] PlainKeys =
    {
        "L.Wiz.CycleFwd", "L.Wiz.CycleBwd", "L.Hub.Bell", "L.Hub.StackUp", "L.Hub.StackRight", "L.Hub.StackDown", "L.Hub.StackLeft", "L.Hub.PickerClose",
    };

    [Fact]
    public void TheNames_AreInNineLanguages_AndTheNumberedOnesTakeTheirNumber()
    {
        NewKeys.InNineLanguages(FormatKeys.Concat(PlainKeys).ToArray());
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            Assert.All(FormatKeys, k => Assert.Contains("{0}", strings[k]));
            Assert.All(PlainKeys, k => Assert.DoesNotContain("{", strings[k]));
        }
    }

    // ── The setup wizard ──

    /// <summary>What a player can click or type in, as the settings walk counts it: template parts are the control's own,
    /// and a look card's miniature is a picture of a settings page, not a control.</summary>
    private static IEnumerable<Control> InteractiveControls(DependencyObject root) =>
        SurfaceHarness.Descendants(root).OfType<Control>()
            .Where(c => c is ButtonBase or ComboBox or TextBox && c.IsVisible && c.TemplatedParent is not Control && !InMiniature(c));

    private static bool InMiniature(DependencyObject e)
    {
        for (var n = e; n != null; n = System.Windows.Media.VisualTreeHelper.GetParent(n)) if (n is EveMultiPreview.SettingsUi.PreviewHost) return true;
        return false;
    }

    [Fact]
    public void TheWizard_NamesEveryControl_OnEveryStep() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service));
        var unnamed = new List<string>();
        var seen = 0;
        for (int step = 1; step <= SetupWizard.StepCount; step++)
        {
            wizard.ShowStep(step);
            wizard.UpdateLayout();
            if (step == 2) ShellHarness.WaitForEveryMiniature(wizard);   // the look cards are built one per idle moment
            foreach (var c in InteractiveControls(wizard))
            {
                seen++;
                var name = PeerOf(c)?.GetName();
                if (!IsAName(name)) unnamed.Add($"step {step}: {Describe(c)} ('{name}')");
            }
        }
        Assert.True(seen >= 20, $"only {seen} controls found");
        Assert.True(unnamed.Count == 0, "No screen-reader name: " + string.Join(" | ", unnamed));
    });

    /// <summary>The four rows of the hotkey step each have a character box, a hotkey box and a capture button; a reader
    /// must tell them apart, so no two controls of the wizard share a name (the three size cards and the two capture
    /// rows of the last steps included).</summary>
    [Fact]
    public void TheWizardsControls_AreToldApart_ByTheirNames() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service));
        var clash = new List<string>();
        foreach (var step in new[] { 3, 4, 5 })   // size, hotkeys, character select cycling: the steps with repeated controls
        {
            wizard.ShowStep(step);
            wizard.UpdateLayout();
            var names = InteractiveControls(wizard).Where(c => c is not ComboBox).Select(c => PeerOf(c)?.GetName() ?? "").ToList();
            clash.AddRange(names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => $"step {step}: '{g.Key}' x{g.Count()}"));
        }
        Assert.True(clash.Count == 0, "Controls with the same name: " + string.Join(" | ", clash));
    });

    /// <summary>A language picked in step 1 names the hotkey rows again: the names are built in code (the number goes into the
    /// words), so nothing else would translate them. In the app the switch changes the resources; here the catalog behind
    /// <c>LocalizationService.Str</c> is swapped (no Application), as the switch would.</summary>
    [Fact]
    public void TheWizardsHotkeyRows_AreNamedAgain_WhenTheLanguageIsSwitched() => Sta.Run(() =>
    {
        var en = SurfaceHarness.Catalog("en");
        var de = SurfaceHarness.Catalog("de");
        using var h = new SurfaceHarness(en);
        var wizard = h.Show(new SetupWizard(_t.Service));
        string NameOf(string control) => PeerOf((UIElement)wizard.FindName(control))!.GetName();
        Assert.Equal(string.Format(en["L.Wiz.CharBoxFmt"], 1), NameOf("TxtWizChar1"));
        Assert.Equal(string.Format(en["L.Wiz.CaptureFmt"], string.Format(en["L.Wiz.KeyBoxFmt"], 3)), NameOf("BtnWizCapKey3"));
        Assert.NotEqual(string.Format(en["L.Wiz.CharBoxFmt"], 1), string.Format(de["L.Wiz.CharBoxFmt"], 1));   // a German text, not the English

        EveMultiPreview.Services.LocalizationService.DetachedStrings = key => de.TryGetValue(key, out var text) ? text : null;   // the harness restores it
        var picker = (ComboBox)wizard.FindName("CmbLanguage");
        picker.SelectedItem = picker.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag == "de");

        Assert.Equal(string.Format(de["L.Wiz.CharBoxFmt"], 1), NameOf("TxtWizChar1"));
        Assert.Equal(string.Format(de["L.Wiz.KeyBoxFmt"], 2), NameOf("TxtWizKey2"));
        Assert.Equal(string.Format(de["L.Wiz.CaptureFmt"], string.Format(de["L.Wiz.KeyBoxFmt"], 3)), NameOf("BtnWizCapKey3"));
        Assert.Equal(string.Format(de["L.Wiz.CaptureFmt"], de["L.Wiz.CycleFwd"]), NameOf("BtnWizCapCycleFwd"));
    });

    /// <summary>The names come from the catalog, so they follow the language: a capture button is named for the box it
    /// fills, in the language the wizard is in (the switch itself is <c>TheWizardsHotkeyRows_AreNamedAgain_...</c>).</summary>
    [Fact]
    public void TheWizardsCaptureButtons_AreNamedInTheLanguage() => Sta.Run(() =>
    {
        var de = SurfaceHarness.Catalog("de");
        using var h = new SurfaceHarness(de);
        var wizard = h.Show(new SetupWizard(_t.Service));
        wizard.ShowStep(4);
        wizard.UpdateLayout();
        var captures = InteractiveControls(wizard).OfType<Button>().Where(b => b.Tag is string s && s.StartsWith("TxtWizKey", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, captures.Count);
        for (int i = 0; i < 3; i++)
            Assert.Equal(string.Format(de["L.Wiz.CaptureFmt"], string.Format(de["L.Wiz.KeyBoxFmt"], i + 1)), PeerOf(captures[i])!.GetName());
        Assert.NotEqual(SurfaceHarness.Catalog("en")["L.Wiz.CaptureFmt"], de["L.Wiz.CaptureFmt"]);   // a German text, not the English
    });

    // ── The quick-switch wheel ──

    private static List<Border> Cards(QuickSwitchWheel wheel) => ((Canvas)wheel.FindName("ButtonCanvas")).Children.OfType<Border>().ToList();

    [Fact]
    public void TheWheel_NamesEachCard_ByTheNameItShows_AndItsEditButton() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { Alpha, Bravo, Charlie }, _ => "Jita");
        var cards = Cards(wheel);
        Assert.Equal(3, cards.Count);
        for (int i = 0; i < cards.Count; i++)
        {
            var peer = PeerOf(cards[i]);
            Assert.True(peer != null, $"card {i}: no automation peer, so a screen reader never sees the card");
            Assert.Equal(AutomationControlType.Button, peer!.GetAutomationControlType());
            Assert.Equal(new[] { Alpha, Bravo, Charlie }[i], peer.GetName());
        }
        Assert.True(IsAName(PeerOf((Button)wheel.FindName("BtnEdit"))!.GetName()));
    });

    /// <summary>Streamer mode (IDEAS #19): the card draws the masked name, and a reader is told no more than the eye.</summary>
    [Fact]
    public void TheWheelsCardNames_FollowStreamerMode() => Sta.Run(() =>
    {
        StreamerMask.Reset();
        StreamerMask.Follow(() => true);
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { Alpha, Bravo });
        foreach (var card in Cards(wheel))
        {
            var name = PeerOf(card)!.GetName();
            Assert.True(IsAName(name));
            Assert.DoesNotContain("Fixture", name);
        }
    });

    /// <summary>A reader can click a card as a mouse does; while the cards are being reordered a click begins a drag, so
    /// it picks nobody.</summary>
    [Fact]
    public void ACardsPeer_PicksTheCharacter_ExceptWhileReordering() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wheel = h.Show(new QuickSwitchWheel());
        wheel.Populate(new List<string> { Alpha, Bravo });
        var picked = new List<string>();
        wheel.CharacterSelected += picked.Add;
        var invoke = (IInvokeProvider)PeerOf(Cards(wheel)[1])!.GetPattern(PatternInterface.Invoke)!;
        var edit = (Button)wheel.FindName("BtnEdit");
        edit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));   // reordering
        invoke.Invoke();
        ShellHarness.Pump(30);
        Assert.Empty(picked);
        edit.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));   // and back
        invoke.Invoke();
        ShellHarness.Pump(30);
        Assert.Equal(new[] { Bravo }, picked);
    });

    // ── The alert hub ──

    [Fact]
    public void TheHubsBell_AndAToast_AreNamed() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var hub = new AlertHub(new AppSettings());
        try
        {
            h.Lay(hub.Parts.Root);   // the catalog behind the bell's name, as the app's resources are
            var bell = PeerOf(hub.Parts.Bell);
            Assert.True(bell != null, "the bell has no automation peer");
            Assert.Equal(AutomationControlType.Button, bell!.GetAutomationControlType());
            Assert.True(IsAName(bell.GetName()), "the bell: '" + bell.GetName() + "'");
        }
        finally { hub.Dispose(); }

        var toast = AlertHubVisuals.BuildToast(Alpha, "attack", Color.FromRgb(200, 0, 0), "Jita", out _);
        var peer = PeerOf(toast);
        Assert.True(peer != null, "the toast has no automation peer");
        Assert.Equal(AutomationControlType.Button, peer!.GetAutomationControlType());
        Assert.Equal(AlertHubVisuals.ToastText(Alpha, "attack", "Jita").Title, peer.GetName());   // what its first line shows
    });

    /// <summary>A reader can click the bell and a toast as the mouse does: the bell dismisses the toasts, a toast switches to
    /// its client.</summary>
    [Fact]
    public void TheBell_AndAToast_CanBeClickedByAReader() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var hub = new AlertHub(new AppSettings());
        try
        {
            typeof(AlertHub).GetField("_unreadCount", Private)!.SetValue(hub, 4);
            Assert.Equal(4, hub.UnreadCount);
            ((IInvokeProvider)PeerOf(hub.Parts.Bell)!.GetPattern(PatternInterface.Invoke)!).Invoke();
            ShellHarness.Pump(30);
            Assert.Equal(0, hub.UnreadCount);
        }
        finally { hub.Dispose(); }

        var toast = new AlertToast(Alpha, "attack", Color.FromRgb(200, 0, 0), 6, "Jita");   // never shown
        var switched = new List<string>();
        toast.Clicked += () => switched.Add(toast.CharacterName);
        ((IInvokeProvider)PeerOf((UIElement)toast.Window.Content)!.GetPattern(PatternInterface.Invoke)!).Invoke();
        ShellHarness.Pump(30);
        Assert.Equal(new[] { Alpha }, switched);
        Assert.True(toast.IsClosed);
    });

    [Fact]
    public void TheToastsName_FollowsStreamerMode() => Sta.Run(() =>
    {
        StreamerMask.Reset();
        StreamerMask.Follow(() => true);
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var toast = AlertHubVisuals.BuildToast(Alpha, "attack", Color.FromRgb(200, 0, 0), "Jita");
        var name = PeerOf(toast)!.GetName();
        Assert.True(IsAName(name));
        Assert.DoesNotContain("Fixture", name);
    });

    /// <summary>The direction picker the bell's right-click opens: four arrows, close, Dismiss all, Alert history. The hub
    /// is placed far off-screen first, so its picker (centred on the hub) is too; the hub's Dispose closes it.</summary>
    [Fact]
    public void TheDirectionPickers_SevenButtons_AreNamed_AndToldApart() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var hub = new AlertHub(new AppSettings { AlertHubX = -10000, AlertHubY = -10000 });
        try
        {
            Assert.Equal(new System.Windows.Point(-10000, -10000), hub.HubPosition);   // the picker opens at the hub: off-screen
            typeof(AlertHub).GetMethod("ShowDirectionPicker", Private)!.Invoke(hub, null);
            var popup = (Window)typeof(AlertHub).GetField("_directionPicker", Private)!.GetValue(hub)!;
            var buttons = ((Canvas)popup.Content).Children.OfType<Border>().ToList();
            Assert.Equal(7, buttons.Count);
            var names = new List<string>();
            foreach (var b in buttons)
            {
                var peer = PeerOf(b);
                Assert.True(peer != null, "a picker button has no automation peer: " + ((TextBlock)b.Child).Text);
                Assert.Equal(AutomationControlType.Button, peer!.GetAutomationControlType());
                Assert.True(IsAName(peer.GetName()), "a picker button reads '" + peer.GetName() + "'");
                names.Add(peer.GetName());
            }
            Assert.Equal(7, names.Distinct().Count());
        }
        finally { hub.Dispose(); }
    });

    /// <summary>A reader can press the picker's buttons as the mouse does: every one offers Invoke; an arrow sets the toast
    /// direction (kept in the settings) and closes the picker, and the close button closes it with the direction as it was.</summary>
    [Fact]
    public void TheDirectionPickersButtons_CanBeInvokedByAReader() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var settings = new AppSettings { AlertHubX = -10000, AlertHubY = -10000 };
        var hub = new AlertHub(settings);
        try
        {
            Window Open()
            {
                typeof(AlertHub).GetMethod("ShowDirectionPicker", Private)!.Invoke(hub, null);
                return (Window)typeof(AlertHub).GetField("_directionPicker", Private)!.GetValue(hub)!;
            }
            IInvokeProvider Press(Window picker, int child)
            {
                var button = ((Canvas)picker.Content).Children.OfType<Border>().ElementAt(child);
                var pattern = PeerOf(button)!.GetPattern(PatternInterface.Invoke);
                Assert.True(pattern != null, "picker button " + child + " offers no Invoke: a reader's click does nothing");
                return (IInvokeProvider)pattern!;
            }

            var popup = Open();
            for (int child = 0; child < 7; child++) Press(popup, child);   // four arrows, close, Dismiss all, Alert history

            Assert.NotEqual(0, hub.ToastDirection);
            Press(popup, 0).Invoke();   // the up arrow
            ShellHarness.Pump(30);
            Assert.Equal(0, hub.ToastDirection);
            Assert.Equal(0, settings.AlertToastDirection);
            Assert.False(popup.IsVisible, "the arrow left the picker open");

            popup = Open();
            Press(popup, 4).Invoke();   // the close button
            ShellHarness.Pump(30);
            Assert.False(popup.IsVisible, "the close button left the picker open");
            Assert.Equal(0, hub.ToastDirection);
        }
        finally { hub.Dispose(); }
    });
}
