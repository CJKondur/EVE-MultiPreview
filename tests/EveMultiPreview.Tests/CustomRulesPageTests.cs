using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #8: Alerts › Custom rules. The rules file is in the test's temp settings folder; the window, when
/// one is shown, is off the screen; no dialog opens (the host is a fake), no folder is listed and no sound is played
/// (both are handed in). Names are the invented ones of Fixtures/logs/pool.json.</summary>
public class CustomRulesPageTests : IDisposable
{
    private const string Stamp = "[ 2026.01.01 00:00:00 ] ";
    private readonly TestSettings _t = new();
    private readonly Func<string, string?>? _stringsBefore = LocalizationService.DetachedStrings;
    private static readonly IReadOnlyDictionary<string, string> En = TestStrings.English();

    public CustomRulesPageTests() => LocalizationService.DetachedStrings = key => En.TryGetValue(key, out var text) ? text : null;

    public void Dispose()
    {
        LocalizationService.DetachedStrings = _stringsBefore;
        _t.Dispose();
    }

    private string RulesFile => Path.Combine(_t.Dir.Path, CustomAlertStore.FileName);

    /// <summary>What a second start of MultiPreview would read.</summary>
    private IReadOnlyList<CustomAlertRule> OnDisk()
    {
        var store = new CustomAlertStore(_t.Dir.Path, new ErrorLog(() => _t.Dir.File("error_log.txt")));
        store.Load();
        return store.Rules;
    }

    /// <summary>An editor that lists no folder and plays no sound; what it would have played is in <paramref name="played"/>.
    /// What stands in for the listing of the chat log folder runs at once, on the test's own thread (the page's own
    /// runner would take another thread and answer later).</summary>
    private CustomRulesEditor Editor(out List<string> played, List<string>? channelsAsked = null)
    {
        var sounds = played = new List<string>();
        return new CustomRulesEditor(_t.Ctx)
        {
            ChannelNames = () => { channelsAsked?.Add("asked"); return new[] { "Corp", "Fleet", "Local" }; },
            RunListing = (list, done) => done(list()),
            PlaySound = (file, volume) => { sounds.Add($"{file}@{volume}"); return file != null; },
        };
    }

    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Logical(child)) yield return deeper;
        }
    }

    private static T Field<T>(CustomRulesEditor editor, string tag) where T : FrameworkElement =>
        Logical(editor).OfType<T>().Single(e => e.Tag as string == tag);

    private static List<string> Texts(DependencyObject root) =>
        Logical(root).OfType<TextBlock>().Where(t => t.Visibility == Visibility.Visible && t.Text.Length > 0).Select(t => t.Text).ToList();

    /// <summary>The resource keys of the texts shown: without a window around it, a text set by key has no words yet.</summary>
    private static List<string> Keys(DependencyObject root) =>
        Logical(root).OfType<TextBlock>().Where(t => t.Visibility == Visibility.Visible && Loc.GetKey(t) != null).Select(t => Loc.GetKey(t)!).ToList();

    /// <summary>The keyboard focus leaves a control.</summary>
    private static void Leave(UIElement control) =>
        control.RaiseEvent(new KeyboardFocusChangedEventArgs(TestKeyboard.Device, 0, control, null) { RoutedEvent = UIElement.LostKeyboardFocusEvent });

    /// <summary>Types into a box and leaves it, as a player does.</summary>
    private static void Type(TextBox box, string text)
    {
        box.Text = text;
        box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
    }

    private static void Pick(ComboBox combo, string value) =>
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().Single(i => i.Tag as string == value);

    // ── the page ──

    [Fact]
    public void ThePage_IsTheLastOfAlerts_WithItsEditorItsFileLineAndItsHelp()
    {
        var alerts = SettingsRegistry.Pages.Where(p => p.Group == NavGroup.Alerts).Select(p => p.Id).ToList();
        Assert.Equal(new[] { AlertsPages.EventsId, AlertsPages.LookId, AlertsPages.SoundsId, AlertsPages.HubId, AlertsPages.CustomId }, alerts);
        var page = SettingsRegistry.Page(AlertsPages.CustomId)!;
        Assert.Equal(new[] { CustomRulesEditor.ItemId, "alerts.custom.file" }, page.Sections.Single().Items.Select(i => i.Id));
        Assert.Empty(page.Sections.Single().Items.OfType<EditorItem>().Single().Binds);   // the rules are not in the settings file

        Assert.Equal(new[] { "rules", "match", "chat", "test", "file" }, HelpTopics.ForPage(AlertsPages.CustomId).Select(t => t.Id));
        Assert.Equal("rules", HelpTopics.ForSetting(CustomRulesEditor.ItemId)!.Id);
        Assert.Equal("file", HelpTopics.ForSetting("alerts.custom.file")!.Id);
        Assert.Contains("custom_alerts.json", En["L.Help.alerts.custom.file.Body"]);
        // The file line names the file this window works on.
        var info = page.Sections.Single().Items.OfType<InfoItem>().Single();
        Assert.Equal(RulesFile, info.Args!(_t.Ctx).Single());
    }

    // ── the list ──

    [Fact]
    public void ARuleIsAdded_Opened_FilledIn_AndSwitchedOn_AndEveryStepIsSaved() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        Assert.Contains("No rules yet.", Texts(editor));
        Assert.False(File.Exists(RulesFile));                                 // showing the page writes nothing

        string id = editor.Add()!.Id;
        Assert.Equal((id, "New rule", false), (editor.OpenId, OnDisk().Single().Name, OnDisk().Single().Enabled));
        Assert.DoesNotContain("No rules yet.", Texts(editor));
        Assert.Contains("Type the text or pattern to look for.", Texts(editor));
        Assert.False(Field<CheckBox>(editor, "on:" + id).IsEnabled);          // what can't run can't be switched on

        Type(Field<TextBox>(editor, "name"), "  Cyno watch  ");
        Assert.Equal("Cyno watch", Field<TextBox>(editor, "name").Text);      // the box shows what was saved
        Type(Field<TextBox>(editor, "pattern"), "cyno");
        Assert.Equal(("Cyno watch", "cyno"), (OnDisk().Single().Name, OnDisk().Single().Pattern));
        Assert.DoesNotContain("Type the text or pattern to look for.", Texts(editor));
        Assert.Contains("Game log · Text: cyno · Warning", Texts(editor));

        var on = Field<CheckBox>(editor, "on:" + id);
        Assert.True(on.IsEnabled);
        Assert.Equal("On: Cyno watch", AutomationProperties.GetName(on));
        on.IsChecked = true;
        Assert.True(OnDisk().Single().Enabled);

        Pick(Field<ComboBox>(editor, "severity"), "critical");
        Field<CheckBox>(editor, "case").IsChecked = true;
        Assert.Equal(("critical", true), (OnDisk().Single().Severity, OnDisk().Single().CaseSensitive));

        // Not one of these asked for the settings file to be saved: the rules have their own file.
        Assert.False(_t.Timer.Armed);
        Assert.Empty(_t.Calls);
    });

    [Fact]
    public void ARuleWhosePatternBreaks_GoesOff_SaysWhy_AndCantBeSwitchedOn() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        string id = editor.Add()!.Id;
        Type(Field<TextBox>(editor, "pattern"), "cyno");
        editor.SetOn(id, true);
        Assert.True(OnDisk().Single().Enabled);

        Pick(Field<ComboBox>(editor, "kind"), CustomRules.KindRegex);
        Type(Field<TextBox>(editor, "pattern"), "(unclosed");
        var on = Field<CheckBox>(editor, "on:" + id);
        Assert.Equal((false, false, false), (OnDisk().Single().Enabled, on.IsChecked == true, on.IsEnabled));
        Assert.Contains("This is not a regular expression that can be read. Check its brackets and backslashes.", Texts(editor));
        editor.SetOn(id, true);
        Assert.False(OnDisk().Single().Enabled);

        Type(Field<TextBox>(editor, "pattern"), "(closed)");
        Assert.True(on.IsEnabled);
        Assert.False(OnDisk().Single().Enabled);                              // mended, it waits for the player
    });

    [Fact]
    public void DuplicateAndDelete_AskAndSave() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        string id = editor.Add()!.Id;
        Type(Field<TextBox>(editor, "name"), "Cyno {0} <b>watch</b>");        // a name is text, whatever is in it
        Type(Field<TextBox>(editor, "pattern"), "cyno");

        var copy = editor.Duplicate(id)!;
        Assert.Equal(("Cyno {0} <b>watch</b> (copy)", false, copy.Id), (copy.Name, copy.Enabled, editor.OpenId));
        Assert.Equal(new[] { id, copy.Id }, OnDisk().Select(r => r.Id));

        _t.Host.ConfirmAnswer = false;
        editor.Delete(copy.Id);
        Assert.Equal(2, OnDisk().Count);
        Assert.Equal("Delete the rule “Cyno {0} <b>watch</b> (copy)”? The alerts it raised stay in the alert history.", _t.Host.ConfirmBodies.Single());
        _t.Host.ConfirmAnswer = true;
        editor.Delete(copy.Id);
        Assert.Equal(new[] { id }, OnDisk().Select(r => r.Id));
        Assert.Null(editor.OpenId);

        editor.Open(id);
        Assert.Equal(id, editor.OpenId);
        editor.Close();
        Assert.Null(editor.OpenId);
        Assert.Empty(Logical(editor).OfType<TextBox>());                     // no rule is open: no fields
    });

    /// <summary>The example rules are named after their buttons' labels: the name saved on disk has no access-key marker and, in
    /// Chinese, Japanese and Korean, none of the key in brackets that the button shows ("军团召集（_P）" is saved "军团召集").</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("zh")]
    [InlineData("ja")]
    [InlineData("ko")]
    public void TheExampleRules_AreSavedWithoutTheButtonsKey(string lang) => Sta.Run(() =>
    {
        var strings = TestStrings.Load(lang);
        LocalizationService.DetachedStrings = key => strings.TryGetValue(key, out var text) ? text : null;
        var editor = Editor(out _);
        editor.AddExample(CustomRuleExample.CynoInFleet);
        editor.AddExample(CustomRuleExample.CorpPing);
        var names = OnDisk().Select(r => r.Name).ToList();
        Assert.Equal(new[] { TestStrings.Label(strings["L.S.Rules.Ex.Cyno"]), TestStrings.Label(strings["L.S.Rules.Ex.Ping"]) }, names);
        Assert.All(names, n => Assert.DoesNotMatch(@"_|[(（][A-Za-z][)）]", n));
    });

    [Fact]
    public void TheThreeExamples_AddARuleThatIsOn_AndTheFirstAsksWhoseName() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        Assert.Empty(OnDisk());                                               // none is there until asked for

        _t.Host.CharacterAnswer = null;                                       // the picker was cancelled
        Assert.Null(editor.AddExample(CustomRuleExample.NameInFleet));
        Assert.Empty(OnDisk());

        _t.Host.CharacterAnswer = "Fixture Alpha";
        var name = editor.AddExample(CustomRuleExample.NameInFleet)!;
        var cyno = editor.AddExample(CustomRuleExample.CynoInFleet)!;
        var ping = editor.AddExample(CustomRuleExample.CorpPing)!;
        Assert.Equal(new[] { "Fixture Alpha in fleet chat", "Cyno in fleet chat", "Corp ping" }, OnDisk().Select(r => r.Name));
        Assert.All(OnDisk(), r => Assert.True(r.Enabled));
        Assert.Equal(ping.Id, editor.OpenId);
        Assert.Contains("Chat channel Fleet · Text: Fixture Alpha · Warning", Texts(editor));
        Assert.Contains("Chat channel Corp · Regular expression: " + CustomRulesModel.PingPattern + " · Info", Texts(editor));
        Assert.Equal((name.Characters.Single(), cyno.Channel), ("Fixture Alpha", "Fleet"));
    });

    [Fact]
    public void AtFiftyRules_NothingMoreCanBeAdded_AndThePageSaysSo() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        for (int i = 0; i < CustomRules.MaxRules; i++) editor.Model.Add("Rule " + i);
        editor.Refresh();
        Assert.Contains("You have 50 rules, the most there can be. Delete one to add another.", Texts(editor));
        var adders = Logical(editor).OfType<Button>().Where(b => ButtonKeys.Of(b) is "L.S.Rules.Add" or "L.S.Rules.Ex.Name" or "L.S.Rules.Ex.Cyno" or "L.S.Rules.Ex.Ping").ToList();
        Assert.Equal(4, adders.Count);
        Assert.All(adders, b => Assert.False(b.IsEnabled));
        Assert.Null(editor.Add());
    });

    [Fact]
    public void AChangeThatCantBeSaved_IsSaid_AndThePageShowsWhatTheFileHolds() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        string id = editor.Add()!.Id;
        Type(Field<TextBox>(editor, "pattern"), "ping");
        using (new FileStream(RulesFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Type(Field<TextBox>(editor, "pattern"), "pong");
            _t.Host.CharacterAnswer = "Fixture Alpha";
            editor.AddCharacter(id);                                          // a change made with a button says so too
        }
        Assert.Equal(2, _t.Host.Toasts.Count);
        Assert.All(_t.Host.Toasts, t => Assert.Equal("The rules could not be saved. error_log.txt in the logs folder may say why.", t));
        Assert.Equal("ping", Field<TextBox>(editor, "pattern").Text);
        Assert.Equal("ping", OnDisk().Single().Pattern);
        Assert.Empty(OnDisk().Single().Characters);
        Assert.Contains("L.S.Rules.AllCharacters", Keys(editor));              // and the page shows what the file holds
    });

    /// <summary>What the open rule's card shows, control by control: its switch, every field, the characters, the
    /// sound, and every text on the page (the card's name, its summary, what is wrong with it).</summary>
    private static string Shown(CustomRulesEditor editor)
    {
        string Picked(string tag) => (Field<ComboBox>(editor, tag).SelectedItem as ComboBoxItem)?.Tag as string ?? "(none)";
        string In(string tag) => string.Join(",", Texts(Field<WrapPanel>(editor, tag)).Concat(Keys(Field<WrapPanel>(editor, tag))));
        var channel = Field<ComboBox>(editor, "channel");
        return string.Join(" | ",
            "on " + Field<CheckBox>(editor, "on:" + editor.OpenId).IsChecked,
            "name " + Field<TextBox>(editor, "name").Text,
            "kind " + Picked("kind"),
            "pattern " + Field<TextBox>(editor, "pattern").Text,
            "case " + Field<CheckBox>(editor, "case").IsChecked,
            "source " + Picked("source"),
            "channel " + channel.Text + " " + channel.Visibility,
            "own " + Field<CheckBox>(editor, "ignoreOwn").IsChecked,
            "severity " + Picked("severity"),
            "quiet " + Field<TextBox>(editor, "quiet").Text,
            "once " + Field<CheckBox>(editor, "once").IsChecked,
            "characters " + In("characters"),
            "sound " + In("sound"),
            "texts " + string.Join(";", Texts(editor)));
    }

    /// <summary>T9-C1: after a change that could not be written, the open card shows what the rules file holds, for
    /// every control: a list, a switch, a text box, the characters and the sound alike. A card that kept showing the
    /// new value would tell the player the change was made. The player is told once, and the card works on.</summary>
    [Theory]
    [InlineData("kind")]
    [InlineData("source")]
    [InlineData("severity")]
    [InlineData("case")]
    [InlineData("ignoreOwn")]
    [InlineData("once")]
    [InlineData("on")]
    [InlineData("name")]
    [InlineData("pattern")]
    [InlineData("channel")]
    [InlineData("quiet")]
    [InlineData("addCharacter")]
    [InlineData("removeCharacter")]
    [InlineData("sound")]
    [InlineData("clearSound")]
    public void AfterAChangeThatCantBeSaved_EveryControlShowsWhatTheFileHolds(string control) => Sta.Run(() =>
    {
        var editor = Editor(out _);
        string id = editor.AddExample(CustomRuleExample.CynoInFleet)!.Id;
        // Nothing is left at the value a new card would show, so "back to what the file holds" can't be met by a default.
        editor.Model.Change(id, r =>
        {
            r.CaseSensitive = true; r.QuietSeconds = 30; r.Sound = @"C:\Sounds\cyno.wav"; r.Characters.Add("Fixture Alpha");
        });
        editor.Open(id);
        string before = Shown(editor);
        Assert.Contains("kind text | pattern cyno | case True | source chat | channel Fleet Visible | own True | severity critical | quiet 30", before);
        var held = OnDisk().Single();

        void Change()
        {
            switch (control)
            {
                case "kind": Pick(Field<ComboBox>(editor, "kind"), CustomRules.KindRegex); break;
                case "source": Pick(Field<ComboBox>(editor, "source"), CustomRules.SourceGame); break;
                case "severity": Pick(Field<ComboBox>(editor, "severity"), "info"); break;
                case "case": Field<CheckBox>(editor, "case").IsChecked = false; break;
                case "ignoreOwn": Field<CheckBox>(editor, "ignoreOwn").IsChecked = false; break;
                case "once": Field<CheckBox>(editor, "once").IsChecked = true; break;
                case "on": Field<CheckBox>(editor, "on:" + id).IsChecked = false; break;
                case "name": Type(Field<TextBox>(editor, "name"), "Another name"); break;
                case "pattern": Type(Field<TextBox>(editor, "pattern"), "pong"); break;
                case "channel":
                    Field<ComboBox>(editor, "channel").Text = "Corp";
                    Leave(Field<ComboBox>(editor, "channel"));
                    break;
                case "quiet": Type(Field<TextBox>(editor, "quiet"), "45"); break;
                case "addCharacter":
                    _t.Host.CharacterAnswer = "Fixture Bravo Two";
                    editor.AddCharacter(id);
                    break;
                case "removeCharacter": editor.RemoveCharacter(id, "Fixture Alpha"); break;
                case "sound":
                    _t.Host.FileAnswer = @"C:\Sounds\other.wav";
                    editor.ChangeSound(id);
                    break;
                default: editor.ClearSound(id); break;
            }
        }

        using (new FileStream(RulesFile, FileMode.Open, FileAccess.Read, FileShare.None)) Change();

        Assert.Equal("The rules could not be saved. error_log.txt in the logs folder may say why.", _t.Host.Toasts.Single());
        Assert.Equal(before, Shown(editor));
        var now = OnDisk().Single();
        Assert.Equal((held.Enabled, held.Name, held.Kind, held.Pattern, held.CaseSensitive, held.Source, held.Channel, held.IgnoreOwn, held.Once, held.Severity, held.QuietSeconds, held.Sound),
            (now.Enabled, now.Name, now.Kind, now.Pattern, now.CaseSensitive, now.Source, now.Channel, now.IgnoreOwn, now.Once, now.Severity, now.QuietSeconds, now.Sound));
        Assert.Equal(held.Characters, now.Characters);

        // The card works on: the same change, now that the file can be written, is made and shown.
        Change();
        Assert.Single(_t.Host.Toasts);
        Assert.NotEqual(before, Shown(editor));
    });

    /// <summary>The editor in a window of its own, off the screen and never activated. Its controls are on a screen
    /// of sorts, so they can take this thread's keyboard focus; nothing on the real desktop loses the keyboard.</summary>
    private static Window InAWindow(FrameworkElement content)
    {
        var window = new Window
        {
            Content = content, Width = 900, Height = 800, Left = -10000, Top = -10000,
            WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
        };
        window.Show();
        content.UpdateLayout();
        ShellHarness.Pump(50);                                                // what an add or an open asked for is done
        return window;
    }

    /// <summary>Puts the keyboard on a control of a test's own off-screen window. A session that gives a test no
    /// keyboard focus at all skips the tests that need it, with the reason ([KeyboardFact]); a test that runs still
    /// says so when it did not get the keyboard, instead of passing without having shown anything.</summary>
    private static void TakeKeyboard(UIElement element)
    {
        element.Focus();
        Assert.True(element.IsKeyboardFocusWithin, "This test needs keyboard focus in its own off-screen window, and this session gave it none " +
            "(is the session locked, or without a desktop?). Nothing could be checked.");
    }

    private static void PressEnter(UIElement on) =>
        on.RaiseEvent(new System.Windows.Input.KeyEventArgs(TestKeyboard.Device, PresentationSource.FromVisual(on)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });

    /// <summary>T9-C1, for a player on the keyboard: the cards are built anew after a change that could not be
    /// written, and the keyboard is put back on the control it was on. The control that was taken away loses the
    /// keyboard a moment later: it must not try to store its change a second time (one message, not two).</summary>
    [KeyboardFact]
    public void AfterAChangeThatCantBeSaved_TheKeyboardIsBackOnTheSameControl_AndThePlayerIsToldOnce() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        editor.AddExample(CustomRuleExample.CynoInFleet);
        var window = InAWindow(editor);
        try
        {
            var severity = Field<ComboBox>(editor, "severity");
            TakeKeyboard(severity);
            using (new FileStream(RulesFile, FileMode.Open, FileAccess.Read, FileShare.None)) Pick(severity, "info");
            ShellHarness.Pump(50);
            Assert.Single(_t.Host.Toasts);
            Assert.NotSame(severity, Field<ComboBox>(editor, "severity"));    // the cards were built anew
            Assert.True(Field<ComboBox>(editor, "severity").IsKeyboardFocusWithin, "the keyboard is not back on the Severity list");

            var pattern = Field<TextBox>(editor, "pattern");
            TakeKeyboard(pattern);
            pattern.Text = "pong";
            using (new FileStream(RulesFile, FileMode.Open, FileAccess.Read, FileShare.None)) PressEnter(pattern);
            ShellHarness.Pump(50);
            Assert.Equal(2, _t.Host.Toasts.Count);                            // one for each change that failed
            Assert.Equal("cyno", Field<TextBox>(editor, "pattern").Text);
            Assert.True(Field<TextBox>(editor, "pattern").IsKeyboardFocused, "the keyboard is not back in the pattern box");
            Assert.Equal(("cyno", "critical"), (OnDisk().Single().Pattern, OnDisk().Single().Severity));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void Refresh_ShowsWhatAnotherPageSaved() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        new CustomRulesModel(_t.Ctx.CustomAlerts).AddExample(CustomRuleExample.CynoInFleet, "Cyno in fleet chat");
        Assert.Contains("No rules yet.", Texts(editor));
        editor.Refresh();
        Assert.Contains("Cyno in fleet chat", Texts(editor));
    });

    // ── the fields of a chat rule ──

    [Fact]
    public void AChatRule_HasItsChannelItsOwnMessagesSwitch_AndItsCharacters() => Sta.Run(() =>
    {
        var asked = new List<string>();
        var editor = Editor(out _, asked);
        string id = editor.Add()!.Id;
        Type(Field<TextBox>(editor, "pattern"), "cyno");
        Assert.Equal(Visibility.Collapsed, Field<ComboBox>(editor, "channel").Visibility);   // a game rule has no channel
        Assert.Equal(Visibility.Collapsed, Field<CheckBox>(editor, "once").Visibility);      // and no "one alert per line" (P67)
        Assert.DoesNotContain("L.S.Rules.Once.Desc", Keys(editor));

        Pick(Field<ComboBox>(editor, "source"), CustomRules.SourceChat);
        var channel = Field<ComboBox>(editor, "channel");
        Assert.Equal(Visibility.Visible, channel.Visibility);
        Assert.True(channel.IsEditable);
        Assert.Contains("Name the chat channel to read.", Texts(editor));
        channel.Text = " Fleet ";
        Leave(channel);
        Assert.Equal(("chat", "Fleet", true), (OnDisk().Single().Source, OnDisk().Single().Channel, OnDisk().Single().IgnoreOwn));
        Assert.Equal("Fleet", channel.Text);
        Assert.Contains("Chat channel Fleet · Text: cyno · Warning", Texts(editor));

        Field<CheckBox>(editor, "ignoreOwn").IsChecked = false;
        Assert.False(OnDisk().Single().IgnoreOwn);

        // P67: "one alert per line" is on a chat rule's card, off until the player turns it on, with its note beside it.
        var once = Field<CheckBox>(editor, "once");
        Assert.Equal((Visibility.Visible, false, false), (once.Visibility, once.IsChecked == true, OnDisk().Single().Once));
        Assert.Contains("L.S.Rules.Once", Keys(editor));
        Assert.Contains("L.S.Rules.Once.Desc", Keys(editor));
        once.IsChecked = true;
        Assert.True(OnDisk().Single().Once);
        once.IsChecked = false;
        Assert.False(OnDisk().Single().Once);
        Pick(Field<ComboBox>(editor, "source"), CustomRules.SourceGame);     // back to a game rule: the switch goes with the channel
        Assert.Equal(Visibility.Collapsed, Field<CheckBox>(editor, "once").Visibility);
        Assert.DoesNotContain("L.S.Rules.Once.Desc", Keys(editor));
        Pick(Field<ComboBox>(editor, "source"), CustomRules.SourceChat);

        Assert.Contains("L.S.Rules.AllCharacters", Keys(editor));
        _t.Host.CharacterAnswer = "Fixture Alpha";
        editor.AddCharacter(id);
        editor.AddCharacter(id);                                              // the same again: once
        Assert.Equal(new[] { "Fixture Alpha" }, OnDisk().Single().Characters);
        Assert.DoesNotContain("L.S.Rules.AllCharacters", Keys(editor));
        Assert.Contains("Fixture Alpha", Texts(editor));
        editor.RemoveCharacter(id, "Fixture Alpha");
        Assert.Empty(OnDisk().Single().Characters);
        Assert.Contains("L.S.Rules.AllCharacters", Keys(editor));

        Assert.Empty(asked);                                                  // the chat log folder was never listed
    });

    /// <summary>P67: the switch, its note and the chat help that names it are in all nine catalogs; the help calls the
    /// switch by the same words the card shows (the catalog's, not a copy of them here).</summary>
    [Fact]
    public void TheOnceSwitchItsNoteAndItsHelp_AreInNineLanguages()
    {
        NewKeys.InNineLanguages("L.S.Rules.Once", "L.S.Rules.Once.Desc");
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            Assert.Contains("**" + strings["L.S.Rules.Once"] + "**", strings["L.Help.alerts.custom.chat.Body"]);
        }
    }

    [Fact]
    public void ARuleThatReadsALogThatIsNotBeingRead_SaysSo() => Sta.Run(() =>
    {
        _t.Service.Settings.EnableChatLogMonitoring = false;
        _t.Service.Settings.EnableGameLogMonitoring = true;
        var editor = Editor(out _);
        editor.Add();
        Assert.DoesNotContain(Texts(editor), t => t.Contains("not being read"));
        Pick(Field<ComboBox>(editor, "source"), CustomRules.SourceChat);
        Assert.Contains("Chat logs are not being read (Alerts › Events), so this rule finds nothing.", Texts(editor));
        Pick(Field<ComboBox>(editor, "source"), CustomRules.SourceGame);
        Assert.DoesNotContain(Texts(editor), t => t.Contains("not being read"));
    });

    // ── sound and quiet time ──

    /// <summary>Plan 27 final review F1: a rule's sound file named like a Windows device (con.wav) is refused with its
    /// own reason, not "pick a file on one of this PC's drives"; the rule keeps the sound it had.</summary>
    [Fact]
    public void ARulesSound_NamedLikeADevice_IsRefusedWithItsReason() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        string id = editor.Add()!.Id;
        _t.Host.FileAnswer = @"C:\Sounds\cyno.wav";
        editor.ChangeSound(id);
        _t.Host.FileAnswer = @"C:\Sounds\con.wav";
        editor.ChangeSound(id);
        Assert.Equal(new[] { En["L.S.Rules.SoundDeviceName"] }, _t.Host.Toasts);
        Assert.Equal(@"C:\Sounds\cyno.wav", OnDisk().Single().Sound);
    });

    [Fact]
    public void ARulesSound_IsPickedPlayedAndCleared_AndAFileOnAnotherComputerIsNotTaken() => Sta.Run(() =>
    {
        _t.Service.Settings.AlertSoundFile = @"C:\Sounds\default.wav";
        _t.Service.Settings.AlertSoundVolume = 40;
        var editor = Editor(out var played);
        string id = editor.Add()!.Id;
        Assert.Contains("L.S.Rules.DefaultSound", Keys(editor));

        Assert.True(editor.Play(id));
        _t.Host.FileAnswer = @"C:\Sounds\cyno.wav";
        editor.ChangeSound(id);
        Assert.Equal(@"C:\Sounds\cyno.wav", OnDisk().Single().Sound);
        Assert.Contains("cyno.wav", Texts(editor));
        Assert.True(editor.Play(id));
        Assert.Equal(new[] { @"C:\Sounds\default.wav@40", @"C:\Sounds\cyno.wav@40" }, played);

        _t.Host.FileAnswer = @"\\server\share\ping.wav";
        editor.ChangeSound(id);
        Assert.Equal("That file can't be used. Pick a sound file on one of this PC's drives.", _t.Host.Toasts.Single());
        Assert.Equal(@"C:\Sounds\cyno.wav", OnDisk().Single().Sound);
        // C-B2: the same is said, and is true, for a path on this PC that is no plain file name.
        _t.Host.FileAnswer = @"C:\Sounds\..\ping.wav";
        editor.ChangeSound(id);
        Assert.Equal(new[] { En["L.S.Rules.SoundNotLocal"], En["L.S.Rules.SoundNotLocal"] }, _t.Host.Toasts);
        Assert.Equal(@"C:\Sounds\cyno.wav", OnDisk().Single().Sound);
        _t.Host.Toasts.Clear();

        _t.Host.FileAnswer = null;                                            // the dialog was cancelled
        editor.ChangeSound(id);
        Assert.Equal(@"C:\Sounds\cyno.wav", OnDisk().Single().Sound);
        editor.ClearSound(id);
        Assert.Equal("", OnDisk().Single().Sound);

        _t.Service.Settings.AlertSoundFile = "";
        Assert.False(editor.Play(id));                                        // nothing to play: said, not played
        Assert.Equal(En["L.S.Sounds.Missing"], _t.Host.Toasts.Last());
    });

    [Fact]
    public void AQuietTimeOfItsOwn_IsANumberOrEmpty() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        string id = editor.Add()!.Id;
        var box = Field<TextBox>(editor, "quiet");
        Assert.Equal("", box.Text);
        Type(box, "45");
        Assert.Equal(45, OnDisk().Single().QuietSeconds);
        Type(box, "soon");
        Assert.Equal("45", box.Text);                                         // the old value comes back
        Assert.Contains("Type a whole number from 0 to 3600, or leave the box empty.", Texts(editor));
        Assert.Equal(45, OnDisk().Single().QuietSeconds);
        Type(box, "");
        Assert.Null(OnDisk().Single().QuietSeconds);
        Assert.Equal("L.S.Rules.QuietError", editor.CommitQuiet(id, "3601"));
    });

    // ── the Test box ──

    /// <summary>Review Focus: the Test box answers through the function the reader uses, and says what it saw.</summary>
    [Fact]
    public void TheTestBox_SaysMatchesOrNot_HowLongItTook_AndWhatTheRuleSaw() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        string id = editor.Add()!.Id;
        Type(Field<TextBox>(editor, "pattern"), "cloak deactivates");

        var hit = editor.RunTest(id, Stamp + "(notify) Your <b>cloak</b>  deactivates")!;
        Assert.Equal(CustomRuleTestOutcome.Matches, hit.Outcome);
        Assert.Matches(@"^Matches \(\d+([.,]\d+)? ms\)$", Field<TextBlock>(editor, "result").Text);
        Assert.Equal("The rule sees: (notify) Your cloak deactivates", Field<TextBlock>(editor, "seen").Text);
        Assert.Equal(CustomAlertEngine.Test(editor.Model.Find(id)!, Stamp + "(notify) Your <b>cloak</b>  deactivates").Seen, hit.Seen);

        editor.RunTest(id, "You are jammed");
        Assert.Matches(@"^No match \(\d+([.,]\d+)? ms\)$", Field<TextBlock>(editor, "result").Text);
        editor.RunTest(id, "   ");
        Assert.Equal("Paste a line first.", Field<TextBlock>(editor, "result").Text);
        Assert.Equal(Visibility.Collapsed, Field<TextBlock>(editor, "seen").Visibility);

        // The pasted line is text, whatever is in it.
        editor.RunTest(id, "{0} {x} <Run Text='y'/> cloak deactivates");
        Assert.StartsWith("Matches", Field<TextBlock>(editor, "result").Text);
        Assert.Equal("The rule sees: {0} {x} cloak deactivates", Field<TextBlock>(editor, "seen").Text);

        // The button and Enter in the box run the same test.
        Field<TextBox>(editor, "test").Text = "nothing of the kind";
        Field<Button>(editor, "testRun").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.StartsWith("No match", Field<TextBlock>(editor, "result").Text);

        // A chat rule wants "Name > message"; a broken rule says what is wrong with it; a slow one says so.
        Pick(Field<ComboBox>(editor, "source"), CustomRules.SourceChat);
        editor.Model.Change(id, r => r.Channel = "Fleet");
        editor.RunTest(id, "cloak deactivates");
        Assert.Equal("A chat line reads “Name > message”. This text has no name before a “>”.", Field<TextBlock>(editor, "result").Text);
        Assert.Equal(CustomRuleTestOutcome.Matches, editor.RunTest(id, "Fixture Alpha > my cloak deactivates")!.Outcome);

        editor.Model.Change(id, r => { r.Kind = CustomRules.KindRegex; r.Pattern = "(unclosed"; });
        editor.RunTest(id, "Fixture Alpha > anything");
        Assert.Equal("This is not a regular expression that can be read. Check its brackets and backslashes.", Field<TextBlock>(editor, "result").Text);

        editor.Model.Change(id, r => r.Pattern = @"(?<!x)^Fixture Alpha > (a+)+$");
        editor.RunTest(id, "Fixture Alpha > " + new string('a', 60) + "!");
        Assert.StartsWith("Too slow: the pattern needed more than 50 ms for this line.", Field<TextBlock>(editor, "result").Text);
    });

    // ── in the window: every language, a screen reader, the keyboard ──

    /// <summary>The page with what a player has after an afternoon: the three examples, one of them open, and a rule
    /// that can't run.</summary>
    private void WriteRules()
    {
        var model = new CustomRulesModel(_t.Ctx.CustomAlerts);
        model.AddExample(CustomRuleExample.NameInFleet, "Bravo Long Name Pilot in fleet chat", "Bravo Long Name Pilot");
        model.AddExample(CustomRuleExample.CynoInFleet, "Cyno in fleet chat");
        string ping = model.AddExample(CustomRuleExample.CorpPing, "Corp ping")!.Id;
        model.Change(ping, r => { r.Sound = @"C:\Sounds\a rather long file name for a ping.wav"; r.QuietSeconds = 30; r.Characters.Add("Logi"); r.Characters.Add("Bravo Long Name Pilot"); });
        string broken = model.Add("A rule with a long pattern that does not read")!.Id;
        model.Change(broken, r => { r.Kind = CustomRules.KindRegex; r.Pattern = "(" + new string('x', 300); });
    }

    private static CustomRulesEditor EditorOf(ShellHarness h) =>
        (CustomRulesEditor)((EditorVM)h.Shell.Vm.Current!.Find(CustomRulesEditor.ItemId)!).Element;

    // ── the smaller things of fix round C ──

    /// <summary>T8-2, on the page: the copy of a rule whose name is as long as a name can be is still named a copy.</summary>
    [Fact]
    public void ACopyOfARuleWithALongName_IsStillNamedACopy() => Sta.Run(() =>
    {
        const string forty = "Hostile capital ships on the Jita undock", copied = "Hostile capital ships on the Jita (copy)";
        var editor = Editor(out _);
        string id = editor.Add()!.Id;
        Type(Field<TextBox>(editor, "name"), forty);
        var copy = editor.Duplicate(id)!;
        Assert.Equal(copied, copy.Name);
        Assert.Equal(new[] { forty, copied }, OnDisk().Select(r => r.Name));
        Assert.Equal(copied, Field<TextBox>(editor, "name").Text);
        Assert.Contains(copied, Texts(editor));
    });

    /// <summary>T8-3 / T9-m6: an example comes switched on, but one whose channel would be the eleventh that rules
    /// read can't run. It comes back switched off, and its card says why at once, like any rule that can't run; so
    /// does the Test box.</summary>
    [Fact]
    public void AnExampleOnAnEleventhChannel_IsOff_AndItsCardSaysWhyAtOnce() => Sta.Run(() =>
    {
        var model = new CustomRulesModel(_t.Ctx.CustomAlerts);
        for (int i = 1; i <= CustomRules.MaxChannels; i++)
        {
            string id = model.Add("Intel " + i)!.Id;
            model.Change(id, r => { r.Pattern = "red"; r.Source = CustomRules.SourceChat; r.Channel = "Intel " + i; });
        }
        string why = string.Format(En["L.S.Rules.Err.TooManyChannels"], CustomRules.MaxChannels);   // the catalog's words (CustomAlertTextsTests holds that they say "besides Local")
        var editor = Editor(out _);
        Assert.DoesNotContain(why, Texts(editor));

        var cyno = editor.AddExample(CustomRuleExample.CynoInFleet)!;       // Fleet would be the eleventh
        Assert.False(cyno.Enabled);
        Assert.Equal(cyno.Id, editor.OpenId);
        var on = Field<CheckBox>(editor, "on:" + cyno.Id);
        Assert.Equal((false, false), (on.IsChecked == true, on.IsEnabled));  // off, and it can't be switched on
        Assert.Contains(why, Texts(on.Parent));                              // on its own card
        Assert.Single(Texts(editor), t => t == why);                         // and on no other
        Assert.False(OnDisk().Last().Enabled);
        Assert.Empty(_t.Host.Toasts);                                        // it was saved: nothing failed

        editor.RunTest(cyno.Id, "Fixture Alpha > cyno up");
        Assert.Equal(why, Field<TextBlock>(editor, "result").Text);

        // On a channel that is read already, the rule can run, and the card says nothing more.
        var channel = Field<ComboBox>(editor, "channel");
        channel.Text = "Intel 3";
        Leave(channel);
        on = Field<CheckBox>(editor, "on:" + cyno.Id);
        Assert.DoesNotContain(why, Texts(on.Parent));
        Assert.True(on.IsEnabled);
    });

    /// <summary>Ten rules that are switched on, each on a chat channel of its own ("Intel 1" to "Intel 10"), and an
    /// eleventh, also on, that reads the first rule's channel: ten channels in all, as many as rules can read.
    /// Returns the rules' ids in their order.</summary>
    private List<string> ElevenRulesOnTenChannels()
    {
        var model = new CustomRulesModel(_t.Ctx.CustomAlerts);
        var ids = new List<string>();
        for (int i = 1; i <= CustomRules.MaxChannels + 1; i++)
        {
            string id = model.Add("Intel " + i)!.Id;
            int channel = i > CustomRules.MaxChannels ? 1 : i;
            model.Change(id, r => { r.Pattern = "red"; r.Source = CustomRules.SourceChat; r.Channel = "Intel " + channel; });
            Assert.True(model.SetEnabled(id, true));
            ids.Add(id);
        }
        return ids;
    }

    /// <summary>F-2: a change to one rule can switch ANOTHER rule off, or make what another rule's card says stale.
    /// Rules read ten chat channels, counted in the rules' order. When the first rule moves to a channel of its own,
    /// the channel it shared with the last rule becomes the eleventh: the store switches the last rule off, and its
    /// card says so at once (it used to show its switch on, and no reason, until the page was shown again). And the
    /// reverse: when a rule gives its channel up, the rule that was one too many can run again, and its card no
    /// longer says that it can't.</summary>
    [Fact]
    public void AChangeToOneRule_ThatSwitchesAnotherOff_OrLetsItRunAgain_ShowsOnThatRulesCardToo() => Sta.Run(() =>
    {
        var ids = ElevenRulesOnTenChannels();
        string first = ids[0], last = ids[^1];
        string why = string.Format(En["L.S.Rules.Err.TooManyChannels"], CustomRules.MaxChannels);   // the catalog's words (CustomAlertTextsTests holds that they say "besides Local")
        var editor = Editor(out _);
        editor.Open(first);
        CheckBox Switch(string id) => Field<CheckBox>(editor, "on:" + id);
        Assert.DoesNotContain(why, Texts(editor));
        Assert.All(ids, id => Assert.True(Switch(id).IsChecked));

        // The first rule moves to a channel of its own: eleven channels now, and the last rule's is the one too many.
        var channel = Field<ComboBox>(editor, "channel");
        channel.Text = "Intel 0";
        Leave(channel);
        Assert.Equal((true, false), (OnDisk()[0].Enabled, OnDisk()[^1].Enabled));
        Assert.Equal((false, false), (Switch(last).IsChecked == true, Switch(last).IsEnabled));   // off, and it can't be switched on
        Assert.Contains(why, Texts(Switch(last).Parent));                    // on its own card
        Assert.Single(Texts(editor), t => t == why);                         // and on no other
        Assert.All(ids.Take(CustomRules.MaxChannels), id => Assert.True(Switch(id).IsChecked));
        Assert.Empty(_t.Host.Toasts);                                        // the change was saved: nothing failed

        // The first rule goes to the game log and gives its channel up: ten are left, the last rule's among them.
        Pick(Field<ComboBox>(editor, "source"), CustomRules.SourceGame);
        Assert.DoesNotContain(why, Texts(editor));
        Assert.Equal((false, true), (Switch(last).IsChecked == true, Switch(last).IsEnabled));    // it can run again; switching it on is the player's to do
        Assert.False(OnDisk()[^1].Enabled);
        Assert.Empty(_t.Host.Toasts);
    });

    /// <summary>T9-I1 (C-B4): the page asks every rule what keeps it from running whenever it builds its cards.
    /// With 50 regular expressions that would be 50 of them built anew each time; the patterns are kept
    /// (CustomRulePatterns), so only the first look builds them, and a changed pattern builds one.</summary>
    [Fact]
    public void BuildingTheCardsAgain_BuildsNoRegularExpression() => Sta.Run(() =>
    {
        string unique = Guid.NewGuid().ToString("N");                        // patterns no other test has asked for
        var rules = Enumerable.Range(0, CustomRules.MaxRules).Select(i => new CustomAlertRule
        {
            Id = $"rule{i:0000}", Name = "Rule " + i, Enabled = true, Kind = CustomRules.KindRegex, Pattern = $"cyno{i}_{unique}",
        }).ToList();
        Assert.True(_t.Ctx.CustomAlerts.Save(rules));
        Assert.True(CustomRules.MaxRules < CustomRulePatterns.MaxKept);      // or the kept patterns would be dropped half-way

        CustomRulePatterns.Clear();
        int before = CustomRulePatterns.Built;
        var editor = Editor(out _);                                           // the page is shown: each pattern is asked for
        Assert.Equal(CustomRules.MaxRules, editor.Model.Rules.Count);
        Assert.Equal(before + CustomRules.MaxRules, CustomRulePatterns.Built);

        editor.Refresh();                                                     // shown again
        editor.Open("rule0007");
        Type(Field<TextBox>(editor, "name"), "Renamed");                      // a save, and a card brought up to date
        editor.Close();
        editor.Open("rule0008");
        editor.RunTest("rule0008", "(notify) cyno8_" + unique);
        Assert.Equal(before + CustomRules.MaxRules, CustomRulePatterns.Built);

        Type(Field<TextBox>(editor, "pattern"), "covert_" + unique);          // one changed pattern is one more
        editor.Refresh();
        Assert.Equal(before + CustomRules.MaxRules + 1, CustomRulePatterns.Built);
    });

    /// <summary>T9-I2: the Test answer is a live region, and a screen reader is told after every test, also when
    /// the answer reads the same as the one before. (Setting LiveSetting alone announces nothing.) The event can't
    /// be seen from inside the process: the peer it is raised on can, and the call is pinned where it stands.</summary>
    [Fact]
    public void TheTestAnswer_IsAnnouncedAfterEveryTest() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        string id = editor.Add()!.Id;
        Type(Field<TextBox>(editor, "pattern"), "cyno");
        var answer = Field<TextBlock>(editor, "result");
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(answer));
        Assert.Null(UIElementAutomationPeer.FromElement(answer));             // in no window: nobody but the page can have asked for it
        editor.RunTest(id, "   ");
        Assert.NotNull(UIElementAutomationPeer.FromElement(answer));
        editor.RunTest(id, "   ");                                            // the same answer again
        Assert.Equal("Paste a line first.", answer.Text);

        var code = File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "Alerts", "CustomRulesEditor.cs")).Replace("\r\n", "\n");
        int from = code.IndexOf("    public void ShowTest(", StringComparison.Ordinal);
        var show = code[from..code.IndexOf("\n    }\n", from, StringComparison.Ordinal)];
        // Once, at the method's own level (no condition around it), after the answer is set and shown.
        Assert.Single(Regex.Matches(show, @"\n        Announce\.Changed\(_result\);\n"));
        Assert.True(show.IndexOf("Announce.Changed(_result);", StringComparison.Ordinal) > show.IndexOf("_result.Visibility = Visibility.Visible;", StringComparison.Ordinal));
        Assert.DoesNotMatch(@"_result\.Text\s*[!=]=", show);                   // nothing compares the answer with the one before
        int run = code.IndexOf("    public CustomRuleTestResult? RunTest(", StringComparison.Ordinal);
        Assert.Contains("ShowTest(id, pasted ?? \"\", result);", code[run..from]);   // and every test shows its answer through it
    });

    /// <summary>C-B3: the Test box shows how long the match took. When a regular expression took as long as the
    /// reader allows a line on average (CustomRules.AverageBudget, 2 ms), one more line says that a rule this slow
    /// is switched off. The time is handed in here, so the test waits for nothing and depends on no PC.</summary>
    [Fact]
    public void ATestOfARegularExpressionThatTookTooLong_SaysTheRuleWouldBeSwitchedOff() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        string id = editor.Add()!.Id;
        Type(Field<TextBox>(editor, "pattern"), "cyno");
        Pick(Field<ComboBox>(editor, "kind"), CustomRules.KindRegex);
        var slow = Field<TextBlock>(editor, "slow");
        var budget = CustomRules.AverageBudget;
        void Show(CustomRuleTestOutcome outcome, TimeSpan took) =>
            editor.ShowTest(id, "(notify) cyno up", new CustomRuleTestResult(outcome, took, "(notify) cyno up", CustomRuleProblem.None));
        Assert.Equal(Visibility.Collapsed, slow.Visibility);
        Assert.Null(UIElementAutomationPeer.FromElement(slow));

        Show(CustomRuleTestOutcome.Matches, budget - TimeSpan.FromTicks(1));  // just under: nothing more is said
        Assert.Equal(Visibility.Collapsed, slow.Visibility);
        Assert.Null(UIElementAutomationPeer.FromElement(slow));

        Show(CustomRuleTestOutcome.Matches, budget);
        Assert.Equal(Visibility.Visible, slow.Visibility);
        Assert.Equal("Slow. A rule whose regular expression takes more than 2 ms on most lines gets switched off. If other lines take this long too, make the pattern simpler.", slow.Text);
        Assert.Contains($"more than {budget.TotalMilliseconds:0} ms", slow.Text);   // the reader's own number, not a second one
        Assert.Matches(@"^Matches \(2[.,]0 ms\)$", Field<TextBlock>(editor, "result").Text);   // the answer itself is as ever
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(slow));
        Assert.NotNull(UIElementAutomationPeer.FromElement(slow));            // and a screen reader is told that too
        // Under the answer, above what the rule saw.
        var lines = ((StackPanel)slow.Parent).Children.OfType<TextBlock>().Select(t => t.Tag as string).Where(t => t != null).ToArray();
        Assert.Equal(new[] { "result", "slow", "seen" }, lines);

        Show(CustomRuleTestOutcome.NoMatch, TimeSpan.FromMilliseconds(30));   // slow to say no costs the reader the same
        Assert.Equal(Visibility.Visible, slow.Visibility);
        Show(CustomRuleTestOutcome.NoMatch, TimeSpan.FromMilliseconds(0.02));
        Assert.Equal((Visibility.Collapsed, ""), (slow.Visibility, slow.Text));

        // A match that was given up says so in the answer itself; a rule that can't run was never tried.
        Show(CustomRuleTestOutcome.TimedOut, CustomRules.MatchTimeout);
        Assert.Equal(Visibility.Collapsed, slow.Visibility);
        Show(CustomRuleTestOutcome.Broken, TimeSpan.Zero);
        Assert.Equal(Visibility.Collapsed, slow.Visibility);

        // A plain text is never timed by the reader and never switched off, however long a test of it took.
        Pick(Field<ComboBox>(editor, "kind"), CustomRules.KindText);
        Show(CustomRuleTestOutcome.Matches, TimeSpan.FromMilliseconds(30));
        Assert.Equal(Visibility.Collapsed, slow.Visibility);
    });

    /// <summary>The control of the page that has the keyboard, by its tag, or by the key of a button's text.</summary>
    private static string Focused(CustomRulesEditor editor)
    {
        for (var at = Keyboard.FocusedElement as DependencyObject; at != null && !ReferenceEquals(at, editor);
             at = LogicalTreeHelper.GetParent(at) ?? (at is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(at) : null))
        {
            if (at is FrameworkElement { Tag: string tag }) return tag;
            if (at is Button { Content: TextBlock or AccessText } button && ButtonKeys.Of(button) is { } key) return key;
            if (at is Button { Content: string symbol }) return symbol;
        }
        return "(elsewhere)";
    }

    /// <summary>T9-m1: Tab goes through a rule's card as it reads: the rule's switch before its buttons, and the
    /// Test box before the Test button. (Both were the other way round: the buttons are docked first so that the
    /// text between takes the room that is left.) The whole order is pinned, from the control before the page to
    /// the one behind it: the page stands between two buttons here, as it stands between the window's own controls,
    /// so an order that reached the Test box out of turn (before everything else in the window) shows.</summary>
    [KeyboardFact]
    public void Tab_ReachesTheSwitchBeforeTheCardsButtons_AndTheTestBoxBeforeItsButton() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        string id = editor.AddExample(CustomRuleExample.CynoInFleet)!.Id;
        var before = new Button { Content = "before" };
        var after = new Button { Content = "after" };
        var all = new StackPanel();
        all.Children.Add(before);
        all.Children.Add(editor);
        all.Children.Add(after);
        var window = InAWindow(all);
        try
        {
            string Where() => ReferenceEquals(Keyboard.FocusedElement, before) ? "(before the page)"
                : ReferenceEquals(Keyboard.FocusedElement, after) ? "(behind the page)" : Focused(editor);
            TakeKeyboard(before);
            var order = new List<string>();
            for (int i = 0; i < 60 && (order.Count == 0 || Where() != order[0]); i++)
            {
                order.Add(Where());
                ((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            }
            Assert.Equal(new[]
            {
                "(before the page)",
                "L.S.Rules.Add", "L.S.Rules.Ex.Name", "L.S.Rules.Ex.Cyno", "L.S.Rules.Ex.Ping",
                "on:" + id, "L.S.Rules.Done", "L.S.Rules.Duplicate", "L.S.Rules.Delete",
                "name", "kind", "pattern", "case", "source", "channel", "ignoreOwn", "once", "L.S.Rules.AddCharacter", "severity",
                "L.S.Sounds.Change", "L.S.Sounds.Tone", "L.S.Sounds.Play", "quiet", "test", "testRun",
                "(behind the page)",
            }, order);
        }
        finally { window.Close(); }
    });

    /// <summary>T9-m3: a field is stored when the keyboard leaves it. Opening another page, or closing the window,
    /// with the keyboard still in a box used to lose what was typed there. It is stored now, every box of the open
    /// rule, when the page goes and when its window closes.</summary>
    [Fact]
    public void WhatWasTypedAndNotLeft_IsStored_WhenAnotherPageOpens_AndWhenTheWindowCloses() => Sta.Run(() =>
    {
        WriteRules();
        string id;
        using (var h = new ShellHarness(_t.Service, ShellHarness.English()))
        {
            h.Open(AlertsPages.CustomId);
            var editor = EditorOf(h);
            id = editor.Model.Rules.Single(r => r.Pattern == "cyno").Id;
            editor.Open(id);
            ShellHarness.Pump(50);
            Field<TextBox>(editor, "pattern").Text = "cyno up";              // typed; the keyboard never leaves the box
            h.Open(AlertsPages.SoundsId);                                     // another page
            Assert.Equal("cyno up", OnDisk().Single(r => r.Id == id).Pattern);

            h.Open(AlertsPages.CustomId);
            Assert.Same(editor, EditorOf(h));
            Assert.Equal(id, editor.OpenId);
            Field<TextBox>(editor, "name").Text = "  Cyno watch ";
            Field<TextBox>(editor, "quiet").Text = "45";
            Field<ComboBox>(editor, "channel").Text = "Alliance";
            Assert.Equal("Cyno in fleet chat", OnDisk().Single(r => r.Id == id).Name);   // nothing is stored while it is typed
        }                                                                     // the window closes
        var saved = OnDisk().Single(r => r.Id == id);
        Assert.Equal(("Cyno watch", "Alliance", 45, "cyno up"), (saved.Name, saved.Channel, saved.QuietSeconds, saved.Pattern));
    });

    /// <summary>T9-m3: nothing is stored twice, and nothing that was not typed: a page that goes with every box as it
    /// was saves nothing. A box that can't be stored says so once and stops there.</summary>
    [Fact]
    public void LeavingThePage_StoresOnlyWhatWasChanged() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        string id = editor.AddExample(CustomRuleExample.CynoInFleet)!.Id;
        int saves = editor.Model.Saves;
        var window = InAWindow(editor);
        window.Content = null;                                                // the page goes
        ShellHarness.Pump(50);
        Assert.Equal(saves, editor.Model.Saves);

        window.Content = editor;
        ShellHarness.Pump(50);
        Field<TextBox>(editor, "name").Text = "First";
        Field<TextBox>(editor, "pattern").Text = "second";
        using (new FileStream(RulesFile, FileMode.Open, FileAccess.Read, FileShare.None)) window.Close();
        Assert.Single(_t.Host.Toasts);                                        // told once, not once for each box
        Assert.Equal(saves, editor.Model.Saves);
        Assert.Equal(("Cyno in fleet chat", "cyno"), (OnDisk().Single().Name, OnDisk().Single().Pattern));
    });

    /// <summary>F-3: what was typed and not left is stored when the page goes or its window closes (T9-m3). But a
    /// text that is only half typed must not switch a running rule off behind the player's back: the store switches
    /// off a rule that can't run, nobody is there to be told, and the rule stays off even after it is mended. So a
    /// box whose text would leave a rule that is switched on unable to run is not stored when the page goes: that
    /// text is dropped, the rule keeps what was saved, and it stays on. Nothing is written at all.</summary>
    [Theory]
    [InlineData("pattern", @"\b(ping|form up", true)]                          // the reviewer's probe: a regular expression .NET can't read
    [InlineData("pattern", @"\b(ping|form up", false)]
    [InlineData("pattern", "", true)]
    [InlineData("name", "", true)]
    [InlineData("name", "   ", false)]
    [InlineData("channel", "", true)]
    [InlineData("channel", " ", false)]
    [InlineData("channel", "Corp*", true)]                                   // no name a chat log file can have
    public void LeavingThePage_DropsHalfTypedTextThatWouldSwitchARunningRuleOff(string box, string typed, bool theWindowCloses) => Sta.Run(() =>
    {
        var editor = Editor(out _);
        string id = editor.AddExample(CustomRuleExample.CorpPing)!.Id;       // switched on: a regular expression on the Corp channel
        var window = InAWindow(editor);
        try
        {
            var before = File.ReadAllBytes(RulesFile);
            int saves = editor.Model.Saves;
            string Shown() => box == "channel" ? Field<ComboBox>(editor, "channel").Text : Field<TextBox>(editor, box).Text;
            string saved = Shown();
            if (box == "channel") Field<ComboBox>(editor, "channel").Text = typed;
            else Field<TextBox>(editor, box).Text = typed;                   // typed; the keyboard never leaves the box

            if (theWindowCloses) window.Close();
            else
            {
                window.Content = null;                                       // another page takes its place
                ShellHarness.Pump(50);
            }

            var rule = OnDisk().Single();
            Assert.True(rule.Enabled, "the rule was switched off");
            Assert.Equal(("Corp ping", CustomRulesModel.PingPattern, "Corp"), (rule.Name, rule.Pattern, rule.Channel));
            Assert.Equal(before, File.ReadAllBytes(RulesFile));              // nothing was written
            Assert.Equal(saves, editor.Model.Saves);
            Assert.Empty(_t.Host.Toasts);
            // The page shows what the file holds: the box has the saved text again, and the rule's switch is on.
            Assert.Equal(saved, Shown());
            Assert.True(Field<CheckBox>(editor, "on:" + id).IsChecked);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    /// <summary>F-3: everything else that was typed is stored as before. A text that leaves the rule able to run is
    /// stored, half-finished or not; of two boxes, the one that would break the rule is dropped and the other is
    /// stored; and a rule that is switched off has nothing to lose: what was typed there is stored as it is, and
    /// its card says what is wrong with it when the page is next shown.</summary>
    [Fact]
    public void LeavingThePage_StillStoresWhatLeavesARunningRuleAbleToRun_AndWhateverARuleThatIsOffHolds() => Sta.Run(() =>
    {
        const string longer = @"\b(ping|form up|cta|undock)\b", halfTyped = @"\b(ping|form up";
        var editor = Editor(out _);
        string id = editor.AddExample(CustomRuleExample.CorpPing)!.Id;
        var window = InAWindow(editor);
        try
        {
            void ThePageGoes()
            {
                window.Content = null;
                ShellHarness.Pump(50);
            }
            void ThePageComesBack()
            {
                window.Content = editor;
                ShellHarness.Pump(50);
            }
            CustomAlertRule Saved() => OnDisk().Single();

            Field<TextBox>(editor, "pattern").Text = longer;                 // one more word to look for
            Field<TextBox>(editor, "name").Text = "Corp pin";                // half a word, and still a name
            ThePageGoes();
            Assert.Equal((true, "Corp pin", longer), (Saved().Enabled, Saved().Name, Saved().Pattern));

            ThePageComesBack();
            Field<TextBox>(editor, "name").Text = "Corp pings";
            Field<TextBox>(editor, "pattern").Text = halfTyped;              // this one would switch the rule off
            Field<ComboBox>(editor, "channel").Text = "Alliance";
            ThePageGoes();
            Assert.Equal((true, "Corp pings", longer, "Alliance"), (Saved().Enabled, Saved().Name, Saved().Pattern, Saved().Channel));
            Assert.Equal(longer, Field<TextBox>(editor, "pattern").Text);    // the half-typed text is gone from the box too
            Assert.Empty(_t.Host.Toasts);

            ThePageComesBack();
            editor.SetOn(id, false);                                         // the player switches the rule off, and goes on typing
            Field<TextBox>(editor, "pattern").Text = halfTyped;
            window.Close();
            Assert.Equal((false, halfTyped), (Saved().Enabled, Saved().Pattern));
            Assert.Empty(_t.Host.Toasts);
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    /// <summary>F-3 with F-2: nor does leaving the page store a channel that would switch ANOTHER running rule off.
    /// The first of eleven rules is given a channel of its own, which by itself is a channel like any other; stored,
    /// it would make the last rule's channel the eleventh. The text is dropped, and all eleven rules stay on.</summary>
    [Fact]
    public void LeavingThePage_DropsAChannelThatWouldSwitchAnotherRunningRuleOff() => Sta.Run(() =>
    {
        var ids = ElevenRulesOnTenChannels();
        var editor = Editor(out _);
        editor.Open(ids[0]);
        var window = InAWindow(editor);
        try
        {
            var before = File.ReadAllBytes(RulesFile);
            Field<ComboBox>(editor, "channel").Text = "Intel 0";
            window.Close();
            Assert.All(OnDisk(), r => Assert.True(r.Enabled, r.Name + " was switched off"));
            Assert.Equal("Intel 1", OnDisk()[0].Channel);
            Assert.Equal(before, File.ReadAllBytes(RulesFile));
            Assert.Empty(_t.Host.Toasts);

            // Typed and left while the page is open, the same channel is stored, and the page says what it did (F-2).
            var channel = Field<ComboBox>(editor, "channel");
            channel.Text = "Intel 0";
            Leave(channel);
            Assert.Equal(("Intel 0", false), (OnDisk()[0].Channel, OnDisk()[^1].Enabled));
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    /// <summary>P69: a failed save builds the cards again from what the file holds, and the Test box lost the line
    /// the player had pasted. It keeps it now, for as long as the same rule stays open; opening another rule, or
    /// closing the card, empties it (a line pasted for one rule means nothing for another).</summary>
    [Fact]
    public void TheTestBox_KeepsItsLineAcrossAFailedSave_ButNotWhenAnotherRuleIsOpenedOrTheCardIsClosed() => Sta.Run(() =>
    {
        WriteRules();
        var (cyno, ping) = (_t.Ctx.CustomAlerts.Rules[1], _t.Ctx.CustomAlerts.Rules[2]);
        var editor = Editor(out _);
        editor.Open(cyno.Id);
        Field<TextBox>(editor, "test").Text = "form up";
        using (new FileStream(RulesFile, FileMode.Open, FileAccess.Read, FileShare.None)) Type(Field<TextBox>(editor, "name"), "Not saved");
        Assert.Single(_t.Host.Toasts);                                        // the save failed and the cards were built again
        Assert.Equal(cyno.Name, Field<TextBox>(editor, "name").Text);         // from what the file holds
        Assert.Equal("form up", Field<TextBox>(editor, "test").Text);         // but the pasted line is still there

        Field<TextBox>(editor, "test").Text = "form up, again";               // changed after the rebuild: the new text is the one kept
        using (new FileStream(RulesFile, FileMode.Open, FileAccess.Read, FileShare.None)) Type(Field<TextBox>(editor, "name"), "Not saved either");
        Assert.Equal("form up, again", Field<TextBox>(editor, "test").Text);

        editor.Open(ping.Id);                                                 // another rule: nothing of the other one's line
        Assert.Equal("", Field<TextBox>(editor, "test").Text);
        editor.Open(cyno.Id);                                                 // and not back again on the first
        Assert.Equal("", Field<TextBox>(editor, "test").Text);

        Field<TextBox>(editor, "test").Text = "cyno up";
        editor.Close();
        editor.Open(cyno.Id);                                                 // the card was closed
        Assert.Equal("", Field<TextBox>(editor, "test").Text);
    });

    /// <summary>P69 (review). Add, Duplicate and AddExample open the new rule without Open: the line pasted for the rule that was open must not follow (the _testFor guard).</summary>
    [Fact]
    public void TheTestBox_IsEmptyOnARuleAddedDuplicatedOrAddedAsAnExample_WhileAnotherWasOpen() => Sta.Run(() =>
    {
        WriteRules();
        var cyno = _t.Ctx.CustomAlerts.Rules[1];
        var editor = Editor(out _);
        editor.Open(cyno.Id);
        Field<TextBox>(editor, "test").Text = "form up";
        editor.Add();
        Assert.Equal("", Field<TextBox>(editor, "test").Text);
        editor.Open(cyno.Id);
        Field<TextBox>(editor, "test").Text = "form up";
        editor.Duplicate(cyno.Id);
        Assert.Equal("", Field<TextBox>(editor, "test").Text);
        editor.Open(cyno.Id);
        Field<TextBox>(editor, "test").Text = "form up";
        editor.AddExample(CustomRuleExample.CynoInFleet);
        Assert.Equal("", Field<TextBox>(editor, "test").Text);
    });

    /// <summary>P69: leaving the page stores every box that was typed in, one after the other, and stops where a
    /// store fails. It stopped at a failed save that had happened long before, when a box was not even changed (the
    /// failed-save flag of the model stays until the next change): a later box that was typed in was dropped.</summary>
    [Fact]
    public void LeavingThePage_StoresALaterBox_AfterAnEarlierSaveFailed() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        string id = editor.AddExample(CustomRuleExample.CynoInFleet)!.Id;
        var window = InAWindow(editor);
        try
        {
            using (new FileStream(RulesFile, FileMode.Open, FileAccess.Read, FileShare.None)) editor.SetOn(id, false);   // an earlier save fails
            Assert.Single(_t.Host.Toasts);
            Assert.True(editor.Model.SaveFailed);                             // and the model goes on saying so until the next change
            Assert.True(OnDisk().Single().Enabled);

            Field<TextBox>(editor, "pattern").Text = "cyno up";               // typed, the keyboard never left the box (the name box before it is as it was)
            window.Content = null;
            ShellHarness.Pump(50);
            Assert.Equal("cyno up", OnDisk().Single().Pattern);
            Assert.Single(_t.Host.Toasts);                                    // and nobody is told twice
        }
        finally { if (window.IsVisible) window.Close(); }
    });

    /// <summary>The button of a rule's card (Edit, Duplicate, Delete), by the rule and the key of its text.</summary>
    private static Button CardButton(CustomRulesEditor editor, string id, string key) =>
        Logical(Field<CheckBox>(editor, "on:" + id).Parent).OfType<Button>().Single(b => ButtonKeys.Of(b) == key);

    /// <summary>T9-m4: where the keyboard goes. A new rule and a copy open with their name selected, ready to be
    /// typed over; a rule opened to be edited has the keyboard in its name with nothing selected. After a delete the
    /// keyboard is on Edit of the card that took the deleted one's place, or on Add rule when there is none: it
    /// used to be nowhere.</summary>
    [KeyboardFact]
    public void AfterAddOrDuplicate_TheNameIsSelected_AndAfterDelete_TheKeyboardIsOnTheNextCard() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        var window = InAWindow(editor);
        try
        {
            TakeKeyboard(Logical(editor).OfType<Button>().First());           // this thread's keyboard is in the window
            string first = editor.Add()!.Id;
            ShellHarness.Pump(50);
            var name = Field<TextBox>(editor, "name");
            Assert.True(name.IsKeyboardFocused, "the keyboard is not in the new rule's name");
            Assert.Equal("New rule", name.SelectedText);

            string copy = editor.Duplicate(first)!.Id;
            ShellHarness.Pump(50);
            name = Field<TextBox>(editor, "name");
            Assert.True(name.IsKeyboardFocused, "the keyboard is not in the copy's name");
            Assert.Equal("New rule (copy)", name.SelectedText);

            string third = editor.Add()!.Id;
            editor.Open(first);                                               // Edit: the name, with nothing selected
            ShellHarness.Pump(50);
            name = Field<TextBox>(editor, "name");
            Assert.True(name.IsKeyboardFocused);
            Assert.Equal("", name.SelectedText);

            _t.Host.ConfirmAnswer = true;
            editor.Delete(copy);                                              // the middle one: the third takes its place
            ShellHarness.Pump(50);
            Assert.Equal(new[] { first, third }, editor.Model.Rules.Select(r => r.Id));
            Assert.Same(CardButton(editor, third, "L.S.Rules.Edit"), Keyboard.FocusedElement);

            editor.Delete(third);                                             // the last one: nothing takes its place
            ShellHarness.Pump(50);
            Assert.Equal("L.S.Rules.Add", Focused(editor));

            using (new FileStream(RulesFile, FileMode.Open, FileAccess.Read, FileShare.None)) editor.Delete(first);   // not deleted: the rule is still there
            ShellHarness.Pump(50);
            Assert.Single(editor.Model.Rules);
            Assert.Same(CardButton(editor, first, "L.S.Rules.Done"), Keyboard.FocusedElement);   // its card is the open one: its first button reads Done

            editor.Delete(first);                                             // the only one
            ShellHarness.Pump(50);
            Assert.Empty(editor.Model.Rules);
            Assert.Equal("L.S.Rules.Add", Focused(editor));
        }
        finally { window.Close(); }
    });

    // ── a rule MultiPreview switched off because it was too slow (C-B5) ──

    /// <summary>What a log monitor would answer: these rules are off, each by the bound named.</summary>
    private static IReadOnlyDictionary<string, string> Off(params (CustomAlertRule Rule, string Word)[] rules) =>
        rules.ToDictionary(r => r.Rule.AlertType, r => r.Word);

    /// <summary>What a rule's card says about MultiPreview having switched it off, or "" when it says nothing.</summary>
    private static string Notice(CustomRulesEditor editor, string id)
    {
        var notice = Field<TextBlock>(editor, "off:" + id);
        return notice.Visibility == Visibility.Visible ? notice.Text : "";
    }

    /// <summary>C-B5: a rule the log monitor switched off for what it cost says so on its card, in words a player can
    /// use, and how it comes back. Its own switch stays on: the player did not switch it off. Each of the three
    /// bounds has its own sentence, and none holds a number.</summary>
    [Fact]
    public void ARuleMultiPreviewSwitchedOff_SaysSoOnItsCard_AndItsOwnSwitchStaysOn() => Sta.Run(() =>
    {
        WriteRules();
        var rules = _t.Ctx.CustomAlerts.Rules;
        var (name, cyno, ping, broken) = (rules[0], rules[1], rules[2], rules[3]);
        Assert.True(name.Enabled && cyno.Enabled && ping.Enabled && !broken.Enabled);

        var editor = Editor(out _);                                           // a window without the app: nobody to ask
        Assert.All(rules, r => Assert.Equal("", Notice(editor, r.Id)));

        var off = Off((name, CustomAlertEngine.OffByTimeout), (cyno, CustomAlertEngine.OffByAverage), (ping, CustomAlertEngine.OffByPeaks), (broken, CustomAlertEngine.OffByTimeout));
        editor.SwitchedOff = () => off;
        editor.Refresh();                                                     // the page is shown
        Assert.Equal(En["L.S.Rules.Off.timeout"], Notice(editor, name.Id));
        Assert.Equal(En["L.S.Rules.Off.average"], Notice(editor, cyno.Id));
        Assert.Equal(En["L.S.Rules.Off.peaks"], Notice(editor, ping.Id));
        var said = new[] { Notice(editor, name.Id), Notice(editor, cyno.Id), Notice(editor, ping.Id) };
        Assert.Equal(3, said.Distinct().Count());
        Assert.All(said, text =>
        {
            Assert.StartsWith("MultiPreview switched this rule off: ", text);
            Assert.EndsWith(" The rule is tried again when you change any of your rules or restart MultiPreview.", text);
            Assert.DoesNotMatch(@"\d", text);                                // no number a player can't act on
        });
        Assert.Contains("A very busy PC can cause this too.", Notice(editor, ping.Id));   // the bound a busy PC can trip for a healthy rule

        // The rule's own switch is as the player left it, and works; a screen reader hears the notice with it.
        foreach (var rule in new[] { name, cyno, ping })
        {
            var on = Field<CheckBox>(editor, "on:" + rule.Id);
            Assert.True(on.IsChecked == true && on.IsEnabled, rule.Name);
            Assert.Equal(Notice(editor, rule.Id), AutomationProperties.GetHelpText(on));
        }
        Assert.All(OnDisk().Take(3), r => Assert.True(r.Enabled));            // and nothing was written: the file has them on

        // A rule that is off anyway (it can't run, or the player switched it off) has no such notice.
        Assert.Equal("", Notice(editor, broken.Id));
        Assert.Equal("", AutomationProperties.GetHelpText(Field<CheckBox>(editor, "on:" + broken.Id)));
        editor.SetOn(cyno.Id, false);
        off = Off((cyno, CustomAlertEngine.OffByAverage));                   // whatever a monitor may still say
        editor.Refresh();
        Assert.Equal("", Notice(editor, cyno.Id));

        // A word this version doesn't know (a later bound) still says the rule is off and how it comes back.
        off = Off((ping, "something new"));
        editor.Refresh();
        Assert.Equal(En["L.S.Rules.Off.average"], Notice(editor, ping.Id));
        Assert.Equal("", Notice(editor, name.Id));
    });

    /// <summary>C-B5: the page asks the monitor when it is shown and when its cards are built, never while the player
    /// types. A change of the page's own that is written makes the monitor take every rule anew, so no card says
    /// "switched off" after it; the monitor takes the new rules a moment later, and what it answers until then (for
    /// the rules as they were) is not shown again. A change that could not be written changes nothing.</summary>
    [Fact]
    public void ThePageAsksWhichRulesAreOff_WhenItIsShownOrItsCardsAreBuilt_AndAWrittenChangeTriesEveryRuleAgain() => Sta.Run(() =>
    {
        WriteRules();
        var rules = _t.Ctx.CustomAlerts.Rules;
        var (cyno, ping) = (rules[1], rules[2]);
        int asked = 0;
        var answer = Off((cyno, CustomAlertEngine.OffByTimeout), (ping, CustomAlertEngine.OffByAverage));
        var editor = Editor(out _);
        editor.SwitchedOff = () => { asked++; return answer; };

        editor.Refresh();                                                     // shown
        Assert.Equal(1, asked);
        editor.Open(ping.Id);                                                 // the cards are built anew
        Assert.Equal(2, asked);
        Field<TextBox>(editor, "name").Text = "Corp pin";                     // typing, and a test, ask nobody
        Field<TextBox>(editor, "test").Text = "form up";
        editor.RunTest(ping.Id, "form up");
        Assert.Equal(2, asked);
        Assert.Equal((En["L.S.Rules.Off.timeout"], En["L.S.Rules.Off.average"]), (Notice(editor, cyno.Id), Notice(editor, ping.Id)));

        // Not written: the monitor still has the rules it had, and the same ones are off.
        using (new FileStream(RulesFile, FileMode.Open, FileAccess.Read, FileShare.None)) Type(Field<TextBox>(editor, "name"), "Not saved");
        Assert.Single(_t.Host.Toasts);
        Assert.Equal((En["L.S.Rules.Off.timeout"], En["L.S.Rules.Off.average"]), (Notice(editor, cyno.Id), Notice(editor, ping.Id)));

        // Written: every rule is tried again, and every card says so at once, not only the changed rule's.
        Type(Field<TextBox>(editor, "name"), "Corp pings");
        Assert.Equal("Corp pings", OnDisk()[2].Name);
        Assert.Equal(("", ""), (Notice(editor, cyno.Id), Notice(editor, ping.Id)));
        Assert.Equal("", AutomationProperties.GetHelpText(Field<CheckBox>(editor, "on:" + ping.Id)));
        // The monitor has not taken the new rules yet and still hands out the map it had: that map is for the old
        // rules, and is not shown, however often the page is shown or its cards are built.
        var old = answer;
        editor.Close();
        editor.Refresh();
        editor.Open(ping.Id);
        Assert.Same(old, answer);
        Assert.Equal(("", ""), (Notice(editor, cyno.Id), Notice(editor, ping.Id)));

        // Now it has the new rules: another map, with nothing in it. Nothing is off.
        answer = new Dictionary<string, string>();
        editor.Refresh();
        Assert.Equal(("", ""), (Notice(editor, cyno.Id), Notice(editor, ping.Id)));

        // A later map names the rule again: it went off once more, and its card says so.
        answer = Off((ping, CustomAlertEngine.OffByTimeout));
        editor.Refresh();
        Assert.Equal(("", En["L.S.Rules.Off.timeout"]), (Notice(editor, cyno.Id), Notice(editor, ping.Id)));
        // And a switch flipped by the player is a written change like any other.
        editor.SetOn(cyno.Id, false);
        Assert.Equal("", Notice(editor, ping.Id));
    });

    /// <summary>P68: a rule can go off while the page is open. RefreshOff asks the monitor again and brings the cards'
    /// notices up to date in place: no card is built anew, so what is typed, the open rule's fields and the keyboard
    /// stay as they are. A snapshot that is the one the page already has touches nothing; the map the monitor still
    /// hands out for the rules as they were before a written change is not shown (as when the page is shown).</summary>
    [Fact]
    public void RefreshOff_ShowsWhatWentOffWhileThePageWasOpen_WithoutRebuildingAnything() => Sta.Run(() =>
    {
        WriteRules();
        var (cyno, ping) = (_t.Ctx.CustomAlerts.Rules[1], _t.Ctx.CustomAlerts.Rules[2]);
        IReadOnlyDictionary<string, string> answer = CustomAlertEngine.NoneSwitchedOff;
        int asked = 0;
        var editor = Editor(out _);
        editor.SwitchedOff = () => { asked++; return answer; };
        editor.Refresh();
        editor.Open(ping.Id);
        var name = Field<TextBox>(editor, "name");
        name.Text = "half typed";                                              // typed, not left
        var test = Field<TextBox>(editor, "test");
        test.Text = "form up";
        int shown = asked;
        Assert.Equal("", Notice(editor, cyno.Id));

        editor.RefreshOff();                                                  // nothing changed: the monitor is asked, and no card is touched
        Assert.Equal(shown + 1, asked);
        Assert.Equal("", Notice(editor, cyno.Id));

        answer = Off((cyno, CustomAlertEngine.OffByPeaks));                   // the monitor switched a rule off meanwhile
        editor.RefreshOff();
        Assert.Equal(En["L.S.Rules.Off.peaks"], Notice(editor, cyno.Id));
        Assert.Equal("", Notice(editor, ping.Id));
        Assert.Equal(En["L.S.Rules.Off.peaks"], AutomationProperties.GetHelpText(Field<CheckBox>(editor, "on:" + cyno.Id)));
        Assert.Same(name, Field<TextBox>(editor, "name"));                    // the open rule's boxes are the ones that were there
        Assert.Same(test, Field<TextBox>(editor, "test"));
        Assert.Equal(("half typed", "form up"), (name.Text, test.Text));
        Assert.Equal(ping.Id, editor.OpenId);

        // The same snapshot again: the heads are not written to (a marker put on the notice stays).
        var notice = Field<TextBlock>(editor, "off:" + cyno.Id);
        notice.Text = "marker";
        editor.RefreshOff();
        Assert.Equal("marker", notice.Text);

        answer = Off((cyno, CustomAlertEngine.OffByPeaks), (ping, CustomAlertEngine.OffByTimeout));   // another one
        editor.RefreshOff();
        Assert.Equal((En["L.S.Rules.Off.peaks"], En["L.S.Rules.Off.timeout"]), (Notice(editor, cyno.Id), Notice(editor, ping.Id)));

        answer = new Dictionary<string, string>();                            // the monitor has new rules: nothing is off
        editor.RefreshOff();
        Assert.Equal(("", ""), (Notice(editor, cyno.Id), Notice(editor, ping.Id)));

        // A change of the page that is written tries every rule again; the monitor goes on handing out the map it had
        // until it takes the new rules, and that map is for the old rules.
        var before = answer = Off((cyno, CustomAlertEngine.OffByAverage));
        editor.RefreshOff();
        Assert.Equal(En["L.S.Rules.Off.average"], Notice(editor, cyno.Id));
        Type(Field<TextBox>(editor, "name"), "Corp pings");
        Assert.Equal("", Notice(editor, cyno.Id));
        editor.RefreshOff();
        Assert.Same(before, answer);
        Assert.Equal("", Notice(editor, cyno.Id));
        answer = Off((ping, CustomAlertEngine.OffByAverage));                 // a new map: it names a rule again
        editor.RefreshOff();
        Assert.Equal(("", En["L.S.Rules.Off.average"]), (Notice(editor, cyno.Id), Notice(editor, ping.Id)));
    });

    /// <summary>P68: the page asks every two seconds while it is loaded, and not when it is not: the timer starts when
    /// the page is loaded and stops when it is unloaded (another page, or the window closing). The tick is the
    /// RefreshOff above; no test waits for it.</summary>
    [Fact]
    public void ThePage_WatchesWhatIsOff_OnlyWhileItIsLoaded() => Sta.Run(() =>
    {
        var editor = Editor(out _);
        Assert.False(editor.WatchesWhatIsOff);                                // built, not shown
        Assert.Equal(TimeSpan.FromSeconds(2), CustomRulesEditor.OffRefresh);
        var window = InAWindow(editor);
        try
        {
            Assert.True(editor.WatchesWhatIsOff);
            window.Content = null;                                            // another page takes its place
            ShellHarness.Pump(50);
            Assert.False(editor.WatchesWhatIsOff);
            window.Content = editor;                                          // and comes back
            ShellHarness.Pump(50);
            Assert.True(editor.WatchesWhatIsOff);
        }
        finally { window.Close(); }
        Assert.False(editor.WatchesWhatIsOff);
    });

    /// <summary>C-B5 from end to end: the real log monitor reads lines with three rules whose regular expressions a
    /// handed-in clock makes slow, each in its own way; the page asks the monitor's own property and says the right
    /// thing on each card. Then the player changes a rule: App hands the monitor the rules anew (its ApplyCustomRules,
    /// here the store's Changed), and no rule is off any more.</summary>
    [Fact]
    public void WhatTheLogMonitorSwitchedOff_IsOnTheCards_UntilARuleIsChanged() => Sta.Run(() =>
    {
        var store = _t.Ctx.CustomAlerts;
        var model = new CustomRulesModel(store);
        var ids = new[] { "Far too slow on some lines", "Slow now and then", "Slow on every line" }.Select(name =>
        {
            string id = model.Add(name)!.Id;
            model.Change(id, r => { r.Kind = CustomRules.KindRegex; r.Pattern = "cyno"; });
            Assert.True(model.SetEnabled(id, true));
            return id;
        }).ToArray();

        // What each match "takes", in the order the matches run (the engine reads its clock directly before and
        // after each): the first rule 300 ms on line 1; on line 2 the second rule 250 ms (the larger wait is
        // forgiven, this one is not); the same again on lines 3 and 4 (the second time: off, by the allowance for
        // rare slow lines); the first rule 50 ms on lines 5 to 7 (off, by the time limit); the third 41 ms on lines
        // 8 to 12 (off, by the average).
        long ticks = 0;
        int reads = 0;
        var costs = new Queue<long>(new long[] { 300, 0, 250, 300, 0, 250, 50, 50, 50, 41, 41, 41, 41, 41 }.Select(ms => ms * System.Diagnostics.Stopwatch.Frequency / 1000));
        long Clock() => ++reads % 2 == 0 ? ticks += costs.Dequeue() : ticks;

        var errors = new ErrorLog(() => _t.Dir.File("error_log.txt"));
        using var golden = new GoldenLog();
        store.Changed += () => golden.Monitor.SetCustomRules(CustomAlertEngine.Build(store.Rules, errors));   // as App does
        golden.Monitor.SetCustomRules(CustomAlertEngine.Build(store.Rules, errors, Clock));
        for (int line = 0; line < 12; line++) golden.Game(Stamp + "(notify) cyno up");
        Assert.Empty(costs);

        var editor = Editor(out _);
        editor.SwitchedOff = () => golden.Monitor.CustomRulesSwitchedOff;
        editor.Refresh();
        Assert.Equal(new[] { En["L.S.Rules.Off.timeout"], En["L.S.Rules.Off.peaks"], En["L.S.Rules.Off.average"] }, ids.Select(id => Notice(editor, id)));
        Assert.All(ids, id => Assert.True(Field<CheckBox>(editor, "on:" + id).IsChecked));
        Assert.All(OnDisk(), r => Assert.True(r.Enabled));

        editor.Open(ids[2]);
        Type(Field<TextBox>(editor, "pattern"), "cyno|cov");                  // the player mends a rule
        Assert.Empty(golden.Monitor.CustomRulesSwitchedOff);                  // the monitor has new rules: all three are tried again
        Assert.All(ids, id => Assert.Equal("", Notice(editor, id)));
        editor.Refresh();
        Assert.All(ids, id => Assert.Equal("", Notice(editor, id)));
    });

    /// <summary>C-B5: in the app the page asks what App handed the window, and App asks the log monitor.</summary>
    [Fact]
    public void InTheApp_ThePageAsksTheLogMonitor_ThroughWhatAppHandsTheWindow() => Sta.Run(() =>
    {
        WriteRules();
        var ping = _t.Ctx.CustomAlerts.Rules[2];
        var inApp = new SettingsContext(_t.Service, _t.Applier,
            new AppServices { CustomAlerts = _t.Ctx.CustomAlerts, CustomRulesSwitchedOff = () => Off((ping, CustomAlertEngine.OffByTimeout)) }, _t.Host);
        var editor = new CustomRulesEditor(inApp);
        Assert.Equal(En["L.S.Rules.Off.timeout"], Notice(editor, ping.Id));

        var app = File.ReadAllText(RepoPaths.File("App.xaml.cs")).Replace("\r\n", "\n");
        int services = app.IndexOf("new SettingsUi.AppServices", StringComparison.Ordinal);
        Assert.Contains("CustomRulesSwitchedOff = () => _logMonitor?.CustomRulesSwitchedOff ?? CustomAlertEngine.NoneSwitchedOff,",
            app[services..app.IndexOf("});", services, StringComparison.Ordinal)]);
    });

    [Theory]
    [InlineData("en", 1240)]
    [InlineData("en", 960)]
    [InlineData("pseudo", 1240)]
    [InlineData("pseudo", 960)]
    [InlineData("zh", 1240)]
    [InlineData("ru", 960)]
    [InlineData("de", 960)]
    [InlineData("fr", 960)]
    [InlineData("es", 1240)]
    [InlineData("ja", 960)]
    [InlineData("ko", 1240)]
    [InlineData("it", 960)]
    public void ThePage_FitsInEveryLanguage_WithARuleOpen_AndEveryControlHasAName(string lang, double width) => Sta.Run(() =>
    {
        WriteRules();
        _t.Service.Settings.EnableChatLogMonitoring = false;                  // so the warning line shows too
        var strings = lang switch { "pseudo" => PseudoLocale.Catalog(), "en" => ShellHarness.English(), _ => ShellHarness.Language(lang) };
        using var h = new ShellHarness(_t.Service, strings, width: width, fontLanguage: lang is "ja" or "zh" or "ko" ? lang : null);
        h.Open(AlertsPages.CustomId);
        var editor = EditorOf(h);
        editor.ChannelNames = () => Array.Empty<string>();                    // a chat log folder with no chat log: the line under the Channel box shows
        editor.RunListing = (list, done) => done(list());
        editor.PlaySound = (_, _) => true;
        var ping = editor.Model.Rules.Single(r => r.IsRegex && r.Enabled);
        // Each of the three notices of a rule MultiPreview switched off, on a card of its own. (Only a regular
        // expression can be off for real; a card shows what the monitor says.)
        var on = editor.Model.Rules.Where(r => r.Enabled).ToList();
        editor.SwitchedOff = () => Off((on[0], CustomAlertEngine.OffByTimeout), (on[1], CustomAlertEngine.OffByAverage), (on[2], CustomAlertEngine.OffByPeaks));
        editor.Open(ping.Id);
        editor.ListChannels();
        string pasted = Stamp + "Bravo Long Name Pilot > form up on the undock, " + new string('w', 200);
        var answer = editor.RunTest(ping.Id, pasted)!;
        editor.ShowTest(ping.Id, pasted, answer with { Took = TimeSpan.FromMilliseconds(3) });   // as if it had been slow: the line under the answer shows
        ShellHarness.Pump(50);
        h.Root.UpdateLayout();

        var noLogs = Field<TextBlock>(editor, "noLogs");
        Assert.True(noLogs.IsVisible);
        Assert.Equal(strings["L.S.Rules.NoChatLogs"], noLogs.Text);
        var slow = Field<TextBlock>(editor, "slow");
        Assert.True(slow.IsVisible);
        Assert.Equal(string.Format(strings["L.S.Rules.Test.Slow"], 2), slow.Text);
        Assert.Equal(new[] { "L.S.Rules.Off.timeout", "L.S.Rules.Off.average", "L.S.Rules.Off.peaks" }.Select(key => strings[key]),
            on.Select(r => Field<TextBlock>(editor, "off:" + r.Id)).Where(t => t.IsVisible).Select(t => t.Text));
        Assert.Empty(h.LayoutProblems());
        Assert.Empty(h.UnnamedControls());
        Assert.Empty(h.RawKeys());
        if (width == 1240 && lang is "en" or "pseudo" or "ja") h.SaveFullPage("custom-rules-" + lang);
    });

    [KeyboardFact]
    public void InTheWindow_TheChannelListIsFilledWhenItIsOpened_AndEveryFieldTakesTheKeyboard() => Sta.Run(() =>
    {
        WriteRules();
        using var h = new ShellHarness(_t.Service, ShellHarness.English());
        h.Open(AlertsPages.CustomId);
        var editor = EditorOf(h);
        int asked = 0;
        editor.ChannelNames = () => { asked++; return new[] { "Corp", "Fleet", "My Intel - North (2)" }; };
        editor.RunListing = (list, done) => done(list());                    // at once: the page's own runner answers later
        var cyno = editor.Model.Rules.Single(r => r.Pattern == "cyno");
        editor.Open(cyno.Id);
        ShellHarness.Pump(50);
        Assert.Equal(0, asked);                                               // opening a rule lists no folder

        var channel = Field<ComboBox>(editor, "channel");
        channel.IsDropDownOpen = true;
        Assert.Equal(1, asked);
        Assert.Equal(new[] { "Corp", "Fleet", "My Intel - North (2)" }, channel.Items.Cast<string>());
        channel.SelectedItem = "My Intel - North (2)";
        channel.IsDropDownOpen = false;
        ShellHarness.Pump(50);                                                // the list closes, and says so, a moment later
        Assert.Equal("My Intel - North (2)", editor.Model.Find(cyno.Id)!.Channel);
        channel.IsDropDownOpen = true;
        Assert.Equal(2, asked);                                               // once for each opening: a channel joined since is offered
        Assert.Equal(new[] { "Corp", "Fleet", "My Intel - North (2)" }, channel.Items.Cast<string>());
        Assert.Equal("My Intel - North (2)", channel.Text);                   // and what the box holds stays
        channel.IsDropDownOpen = false;
        ShellHarness.Pump(50);

        // Every field, switch and button of the open rule can be reached with Tab.
        var fields = Logical(editor).OfType<System.Windows.Controls.Control>()
            .Where(c => c is TextBox or ComboBox or CheckBox or Button && c.IsVisible).ToList();
        Assert.True(fields.Count >= 20, $"only {fields.Count} controls found");
        Assert.All(fields, c => Assert.True(c.Focusable && c.IsTabStop, c.GetType().Name + " " + c.Tag));
    });

    /// <summary>The folder is only ever listed for the list opening, and never by the page's own thread: the page
    /// hands the listing to its runner, in one place, and the runner it has by itself takes a thread of the pool.</summary>
    [Fact]
    public void TheChatLogFolder_IsListedOnlyWhenTheChannelListOpens_AndNeverOnTheWindowsThread()
    {
        var code = File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "Alerts", "CustomRulesEditor.cs")).Replace("\r\n", "\n");
        Assert.DoesNotMatch(@"ChannelNames\(\)", code);                       // the page never calls the listing itself
        Assert.Single(Regex.Matches(code, @"RunListing\(ChannelNames,"));
        Assert.Matches(@"combo\.DropDownOpened \+= \(_, _\) => StartListing\(\);", code);
        Assert.Matches(@"RunListing = \(list, done\) => Task\.Run\(", code);
        Assert.DoesNotContain("Documents", code);
    }

    // ── the Channel list (T8-1, T9-m2) ──

    /// <summary>An editor whose listing of the chat log folder waits until the test lets it run, as the page's own
    /// runner makes it wait for another thread. Each entry of <paramref name="waiting"/> runs one listing and hands
    /// its answer to the page.</summary>
    private CustomRulesEditor EditorThatListsLater(Func<IReadOnlyList<string>> folder, List<Action> waiting)
    {
        var editor = Editor(out _);
        editor.ChannelNames = folder;
        editor.RunListing = (list, done) => waiting.Add(() => done(list()));
        return editor;
    }

    /// <summary>T8-1 / T9-m2: opening the Channel list starts a listing of the chat log folder that runs off the
    /// window's thread. Until it answers the box works as ever: the player can type a name and leave. Opening the
    /// list again before the answer starts no second listing; each later opening lists once more.</summary>
    [Fact]
    public void TheChannelList_IsFilledWhenItsListingAnswers_AndTheBoxCanBeUsedMeanwhile() => Sta.Run(() =>
    {
        var waiting = new List<Action>();
        int listed = 0;
        var names = new[] { "Corp", "Fleet", "My Intel - North (2)" };
        var editor = EditorThatListsLater(() => { listed++; return names; }, waiting);
        editor.AddExample(CustomRuleExample.CynoInFleet);
        var channel = Field<ComboBox>(editor, "channel");
        Assert.Empty(waiting);                                                // opening a rule lists nothing

        editor.ListChannels();                                                // the list is opened
        Assert.Single(waiting);
        Assert.Equal(0, listed);                                              // and nothing was listed on this thread
        Assert.Empty(channel.Items);
        Assert.True(channel.IsEnabled && channel.IsEditable);
        channel.Text = "Alliance";                                            // the player doesn't wait
        Leave(channel);
        Assert.Equal("Alliance", OnDisk().Single().Channel);
        editor.ListChannels();                                                // opened again before the answer: no second listing
        Assert.Single(waiting);

        waiting[0]();                                                         // the answer
        Assert.Equal(1, listed);
        Assert.Equal(names, channel.Items.Cast<string>());
        Assert.Equal("Alliance", channel.Text);                               // what was typed stays
        Assert.Equal("Alliance", OnDisk().Single().Channel);
        Assert.Equal(Visibility.Collapsed, Field<TextBlock>(editor, "noLogs").Visibility);

        names = new[] { "Corp", "Fleet", "My Intel - North (2)", "Standing Fleet" };   // a channel joined since
        editor.ListChannels();
        Assert.Equal(2, waiting.Count);
        waiting[1]();
        Assert.Equal(names, channel.Items.Cast<string>());
        Assert.Equal("Alliance", channel.Text);

        // A channel picked from the list stays in the box too when the list is brought up to date under it.
        channel.SelectedItem = "Fleet";
        Assert.Equal("Fleet", channel.Text);
        names = new[] { "Corp", "Fleet" };
        editor.ListChannels();
        waiting[2]();
        Assert.Equal(names, channel.Items.Cast<string>());
        Assert.Equal("Fleet", channel.Text);
        Assert.Single(_t.Ctx.CustomAlerts.Rules);
    });

    /// <summary>T8-1: an answer that arrives after the card was closed, or built anew, is for a box that is gone: it
    /// changes nothing and nothing fails.</summary>
    [Fact]
    public void AListingThatAnswersAfterItsCardWasClosed_IsDropped() => Sta.Run(() =>
    {
        var waiting = new List<Action>();
        var editor = EditorThatListsLater(() => Array.Empty<string>(), waiting);   // a folder with no chat log: an answer that is taken shows a line
        string id = editor.AddExample(CustomRuleExample.CynoInFleet)!.Id;

        editor.ListChannels();
        editor.Close();
        waiting[0]();                                                         // nobody to tell
        editor.ListChannels();                                                // no rule is open: nothing to list for
        Assert.Single(waiting);

        editor.Open(id);
        Assert.Equal(Visibility.Collapsed, Field<TextBlock>(editor, "noLogs").Visibility);
        editor.ListChannels();
        editor.Close();
        editor.Open(id);                                                      // the same rule, on a card that was built since
        waiting[1]();
        Assert.Equal(Visibility.Collapsed, Field<TextBlock>(editor, "noLogs").Visibility);

        editor.ListChannels();                                                // this card's own listing is taken
        waiting[2]();
        Assert.Equal(Visibility.Visible, Field<TextBlock>(editor, "noLogs").Visibility);
    });

    /// <summary>T9-m2: when the chat log folder is missing or holds no chat log, one line under the Channel box says
    /// so and what to do, and a screen reader is told. It goes when a later listing finds channels, and a rule on the
    /// game log, which has no channel, never shows it.</summary>
    [Fact]
    public void WhenTheChatLogFolderHoldsNoChatLog_ALineUnderTheChannelBoxSaysSo() => Sta.Run(() =>
    {
        IReadOnlyList<string> names = Array.Empty<string>();
        var editor = Editor(out _);
        editor.ChannelNames = () => names;
        editor.AddExample(CustomRuleExample.CynoInFleet);
        var line = Field<TextBlock>(editor, "noLogs");
        var channel = Field<ComboBox>(editor, "channel");
        Assert.Equal(Visibility.Collapsed, line.Visibility);                  // nothing is said before the list was opened
        Assert.Null(UIElementAutomationPeer.FromElement(line));               // in no window: nobody but the page can have asked for it

        editor.ListChannels();
        Assert.Equal(Visibility.Visible, line.Visibility);
        Assert.Equal("L.S.Rules.NoChatLogs", Loc.GetKey(line));
        Assert.Equal("No chat logs found in your chat log folder. Switch on chat logging in EVE, or type the channel's name.", En["L.S.Rules.NoChatLogs"]);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(line));
        Assert.NotNull(UIElementAutomationPeer.FromElement(line));            // it was announced (Announce.Changed makes the peer)
        Assert.Same(channel.Parent, line.Parent);                             // directly under the box, in the controls' column
        Assert.Equal((Grid.GetRow(channel) + 1, Grid.GetColumn(channel)), (Grid.GetRow(line), Grid.GetColumn(line)));
        Assert.True(channel.IsEnabled && channel.IsEditable);                 // the name can still be typed

        Pick(Field<ComboBox>(editor, "source"), CustomRules.SourceGame);      // a game rule has no channel, and no such line
        Assert.Equal(Visibility.Collapsed, line.Visibility);
        Pick(Field<ComboBox>(editor, "source"), CustomRules.SourceChat);
        Assert.Equal(Visibility.Visible, line.Visibility);

        names = new[] { "Fleet" };                                            // chat logging was switched on in EVE
        editor.ListChannels();
        Assert.Equal(Visibility.Collapsed, line.Visibility);
        Assert.Equal(names, channel.Items.Cast<string>());

        // A card that is opened has not looked at the folder yet, and says nothing about it.
        names = Array.Empty<string>();
        editor.ListChannels();
        Assert.Equal(Visibility.Visible, line.Visibility);
        string id = editor.OpenId!;
        editor.Close();
        editor.Open(id);
        Assert.Equal(Visibility.Collapsed, Field<TextBlock>(editor, "noLogs").Visibility);
    });

    /// <summary>T8-1: the runner the page has by itself. The folder is listed on a thread of the pool, never the
    /// window's, and the list is filled on the window's thread, when that thread next takes its messages. A listing
    /// that throws answers like an empty folder, so the box is never left waiting. The test waits for the answer
    /// itself and not for a time: the bound is only there so that a broken page fails instead of hanging.</summary>
    [Fact]
    public void ByItself_ThePageListsTheFolderOnAnotherThread_AndFillsTheListOnItsOwn() => Sta.Run(() =>
    {
        var editor = new CustomRulesEditor(_t.Ctx) { PlaySound = (_, _) => true };
        int window = Environment.CurrentManagedThreadId, listedOn = 0, filledOn = 0;
        editor.ChannelNames = () => { listedOn = Environment.CurrentManagedThreadId; return new[] { "Corp", "Fleet" }; };
        editor.AddExample(CustomRuleExample.CynoInFleet);
        var channel = Field<ComboBox>(editor, "channel");
        ((System.Collections.Specialized.INotifyCollectionChanged)channel.Items).CollectionChanged += (_, _) => filledOn = Environment.CurrentManagedThreadId;

        editor.ListChannels();
        Assert.Empty(channel.Items);                                          // the answer can't be here: it is posted to this thread
        var limit = System.Diagnostics.Stopwatch.StartNew();
        while (channel.Items.Count == 0 && limit.Elapsed < TimeSpan.FromSeconds(60)) ShellHarness.Pump(10);
        Assert.Equal(new[] { "Corp", "Fleet" }, channel.Items.Cast<string>());
        Assert.NotEqual(0, listedOn);
        Assert.NotEqual(window, listedOn);
        Assert.Equal(window, filledOn);

        editor.ChannelNames = () => throw new InvalidOperationException("a listing that fails");
        editor.ListChannels();
        var line = Field<TextBlock>(editor, "noLogs");
        limit.Restart();
        while (line.Visibility != Visibility.Visible && limit.Elapsed < TimeSpan.FromSeconds(60)) ShellHarness.Pump(10);
        Assert.Equal(Visibility.Visible, line.Visibility);
        Assert.Empty(channel.Items);
    });

    // ── search ──

    [Fact]
    public void Search_FindsThePage_ItsHelp_AndARuleByItsNameOrItsPattern()
    {
        WriteRules();
        var rules = _t.Ctx.CustomAlerts.Rules;
        string Resolve(string key) => En.TryGetValue(key, out var text) ? text : "";
        var index = SearchIndex.Build(SettingsRegistry.Pages, HelpTopics.All, Resolve, Resolve,
            extra: CustomRulesEditor.SearchEntries(rules, Resolve));

        foreach (var query in new[] { "custom rules", "regular expression", "chat channel", "custom_alerts.json", "try a line" })
            Assert.Contains(SearchIndex.Query(index, query), e => e.PageId == AlertsPages.CustomId);

        var byName = SearchIndex.Query(index, "Corp ping").First();
        Assert.Equal((SearchKind.Event, "Corp ping", "Alerts › Custom rules", AlertsPages.CustomId, CustomRulesEditor.ItemId),
            (byName.Kind, byName.Text, byName.Path, byName.PageId, byName.ItemId));
        Assert.Contains(SearchIndex.Query(index, "form up"), e => e.Text == "Corp ping");   // a word of its pattern
        Assert.Empty(CustomRulesEditor.SearchEntries(new[] { new CustomAlertRule { Name = "" } }, Resolve));
    }
}
