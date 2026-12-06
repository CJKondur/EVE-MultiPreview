using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Automation;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P80 (1): a snooze can be started from Alerts › Events › Snoozed right now, without a toast. The add
/// logic is a pure helper; the editor calls the store directly (App keeps its one store call) and then tells App through
/// <c>AppServices.SnoozeStarted</c>, which takes the event's Windows notification away.</summary>
public class SnoozeAddTests
{
    private const string Alpha = "Fixture Alpha", Bravo = "Fixture Bravo Two";
    private static readonly DateTime Noon = new(2026, 10, 11, 12, 0, 0, DateTimeKind.Utc);

    // ── the helper ───────────────────────────────────────────────────────────

    [Fact]
    public void ACharacterAnEventAndALength_AreTakenAsTheyAre()
    {
        var made = SnoozeAdd.TryBuild(Alpha, "attack", TimeSpan.FromMinutes(15));
        Assert.NotNull(made);
        Assert.Equal((Alpha, "attack", (TimeSpan?)TimeSpan.FromMinutes(15)), (made!.Value.Character, made.Value.EventKey, made.Value.Length));
        Assert.Null(SnoozeAdd.TryBuild(Alpha, "attack", null)!.Value.Length);          // null: until MultiPreview restarts
    }

    [Theory]
    [InlineData(null, "attack")]
    [InlineData("", "attack")]
    [InlineData("   ", "attack")]
    [InlineData(Alpha, null)]
    [InlineData(Alpha, "")]
    [InlineData(Alpha, "  ")]
    public void WithNoCharacterOrNoEvent_NothingIsAdded(string? character, string? eventKey) =>
        Assert.Null(SnoozeAdd.TryBuild(character, eventKey, TimeSpan.FromHours(1)));

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void ALengthOfNoTime_AddsNothing(int minutes) =>
        Assert.Null(SnoozeAdd.TryBuild(Alpha, "attack", TimeSpan.FromMinutes(minutes)));

    [Fact]
    public void ASpaceAroundTheName_IsDropped_AndTheCaseIsKept()
    {
        Assert.Equal("fixture ALPHA", SnoozeAdd.TryBuild("  fixture ALPHA \t", "attack", null)!.Value.Character);
    }

    /// <summary>A name is never cut: a cut name matches no character, so the snooze would silence nothing. One of the
    /// store's longest length is taken whole, one more unit is refused. Mutant "cut to the limit".</summary>
    [Fact]
    public void ALongName_IsRefused_NotCut()
    {
        Assert.Equal(EventSnoozes.MaxName, SnoozeAdd.TryBuild(new string('w', EventSnoozes.MaxName), "attack", null)!.Value.Character.Length);
        Assert.Null(SnoozeAdd.TryBuild(new string('w', EventSnoozes.MaxName + 1), "attack", null));
        Assert.Null(SnoozeAdd.TryBuild(new string('w', EventSnoozes.MaxName + 50), "attack", null));
        // The space at the ends is dropped before the length is counted.
        Assert.Equal(EventSnoozes.MaxName, SnoozeAdd.TryBuild("  " + new string('w', EventSnoozes.MaxName) + " ", "attack", null)!.Value.Character.Length);
    }

    /// <summary>A pair of UTF-16 halves is one character and counts as its two units, as the store counts them: a pair
    /// that fits whole is taken whole, and one across the limit is refused rather than split.</summary>
    [Fact]
    public void ASurrogatePair_IsTakenWhole_OrTheNameIsRefused()
    {
        var fits = SnoozeAdd.TryBuild(new string('a', EventSnoozes.MaxName - 2) + "\U0001F600", "attack", null)!.Value;
        Assert.Equal(EventSnoozes.MaxName, fits.Character.Length);
        Assert.EndsWith("\U0001F600", fits.Character);
        Assert.Null(SnoozeAdd.TryBuild(new string('a', EventSnoozes.MaxName - 1) + "\U0001F600", "attack", null));   // the pair sits across the limit
    }

    /// <summary>An event key from a hand-written custom_alerts.json can hold a control character, or be as long as the
    /// file allows. The snooze file leaves such a key out at the next start (Restore asks Plain and MaxKey), so the Add row
    /// does not make the snooze either.</summary>
    [Fact]
    public void AnEventKeyTheSnoozeFileWouldLeaveOut_AddsNothing()
    {
        Assert.NotNull(SnoozeAdd.TryBuild(Alpha, "custom:ab12cd34", null));
        Assert.NotNull(SnoozeAdd.TryBuild(Alpha, new string('k', EventSnoozes.MaxKey), null));
        Assert.Null(SnoozeAdd.TryBuild(Alpha, new string('k', EventSnoozes.MaxKey + 1), null));
        Assert.Null(SnoozeAdd.TryBuild(Alpha, "custom:ab\u0007cd", null));        // a control character
        Assert.Null(SnoozeAdd.TryBuild(Alpha, "custom:ab\ncd", null));            // a line break
        Assert.Null(SnoozeAdd.TryBuild(Alpha, "custom:ab‎cd", null));        // a mark that turns the text around
        Assert.Null(SnoozeAdd.TryBuild(Alpha, "attack ", null));                  // a space at the end
        Assert.Null(SnoozeAdd.TryBuild(Alpha, " attack", null));
    }

    /// <summary>The names the snooze file would leave out are not added either: it would be there until the restart and
    /// gone after it.</summary>
    [Theory]
    [InlineData("Fixture\nAlpha")]
    [InlineData("Fixture\u0007Alpha")]
    [InlineData("Fixture\u200EAlpha")]          // a mark that turns the text around
    [InlineData("Fixture\u2028Alpha")]          // a line separator
    public void ANameWithAControlOrFormatCharacter_AddsNothing(string name) =>
        Assert.Null(SnoozeAdd.TryBuild(name, "attack", null));

    /// <summary>Half a character (an unpaired UTF-16 unit) cannot be written to the snooze file. Built here, not given as
    /// theory data: the test runner turns a lone half into replacement characters on its way to the test.</summary>
    [Fact]
    public void ANameWithHalfACharacter_AddsNothing()
    {
        Assert.Null(SnoozeAdd.TryBuild("Fixture" + '\uD800' + "Alpha", "attack", null));       // a first half alone
        Assert.Null(SnoozeAdd.TryBuild("Fixture" + '\uDC00' + "Alpha", "attack", null));       // a second half alone
        Assert.Null(SnoozeAdd.TryBuild("Fixture Alpha" + '\uD83D', "attack", null));           // a first half at the very end
        Assert.NotNull(SnoozeAdd.TryBuild("Fixture 😀 Alpha", "attack", null));      // two halves of one character are fine
    }

    /// <summary>What a player types is a name and nothing else: a placeholder, a percent sign or an ampersand stays text.</summary>
    [Theory]
    [InlineData("{0}")]
    [InlineData("{1} %s %d")]
    [InlineData("R&D {name}")]
    [InlineData("Jürgen Ø 日本語")]
    public void OddNames_AreKeptWhole(string name) =>
        Assert.Equal(name, SnoozeAdd.TryBuild(name, "attack", null)!.Value.Character);

    [Fact]
    public void TheThreeLengths_AreTheToastMenusThree_InItsOrder()
    {
        Assert.Equal(new TimeSpan?[] { TimeSpan.FromMinutes(15), TimeSpan.FromHours(1), null }, SnoozeAdd.Lengths.Select(l => l.Length).ToArray());
        Assert.Equal(new[] { "L.Toast.Snooze15", "L.Toast.Snooze60", "L.Toast.SnoozeRestart" }, SnoozeAdd.Lengths.Select(l => l.TextKey).ToArray());
        // The store holds a timed snooze to its longest; the longest the row offers is exactly that.
        Assert.Equal(EventSnoozes.LongestKept, SnoozeAdd.Lengths.Max(l => l.Length ?? TimeSpan.Zero));
    }

    // ── the editor ───────────────────────────────────────────────────────────

    private sealed class Fixture : IDisposable
    {
        public readonly TestSettings T = new();
        public readonly TempDir Dir = new();
        public readonly EventSnoozes Snoozes = new(() => Noon);
        public readonly CustomAlertStore Rules;
        public readonly List<string> Running = new() { Bravo, Alpha };
        public readonly List<(string Character, string EventKey)> Started = new();
        public readonly SnoozesEditor Editor;

        public Fixture(bool withApp = true)
        {
            Rules = new CustomAlertStore(Dir.File("settings"), new ErrorLog(() => Dir.File("error_log.txt")), () => Noon);
            var services = withApp ? new AppServices { Snoozes = Snoozes, CustomAlerts = Rules, SnoozeStarted = (who, key) => Started.Add((who, key)) } : new AppServices();
            Editor = new SnoozesEditor(new SettingsContext(T.Service, T.Applier, services, T.Host), () => Noon, () => Running);
        }

        public void Dispose() { Dir.Dispose(); T.Dispose(); }
    }

    [Fact]
    public void TheRowOffersTheRunningCharacters_EveryEvent_AndTheThreeLengths() => Sta.Run(() =>
    {
        using var f = new Fixture();
        Assert.Equal(new[] { Bravo, Alpha }, f.Editor.CharacterChoices);
        // Every event the Events page lists, in its order, and none twice.
        Assert.Equal(AlertEvents.Listed.Select(e => e.Key), f.Editor.EventChoices.Take(AlertEvents.Listed.Count));
        Assert.Equal(f.Editor.EventChoices.Count, f.Editor.EventChoices.Distinct().Count());
        Assert.Equal(3, f.Editor.LengthChoices.Count);
    });

    [Fact]
    public void ARuleOfTheirOwn_IsOfferedAsAnEvent_ByItsType() => Sta.Run(() =>
    {
        using var f = new Fixture();
        var on = new CustomAlertRule { Id = "ab12cd34", Name = "Cyno watch", Enabled = true, Pattern = "cyno", Severity = "critical" };
        var off = new CustomAlertRule { Id = "ef56ab78", Name = "Quiet one", Enabled = false, Pattern = "quiet", Severity = "info" };
        Assert.True(f.Rules.Save(new[] { on, off }));
        f.Editor.Refresh();
        Assert.Contains(on.AlertType, f.Editor.EventChoices);
        Assert.DoesNotContain(off.AlertType, f.Editor.EventChoices);          // a rule that is off raises nothing to snooze
        f.Editor.CharacterText = Alpha;
        f.Editor.ChooseEvent(on.AlertType);
        f.Editor.ChooseLength(1);
        Assert.True(f.Editor.Add());
        Assert.True(f.Snoozes.IsSnoozed(Alpha, on.AlertType));
    });

    [Fact]
    public void Add_SnoozesThatEventForThatCharacter_ForTheLengthChosen_AndTheListShowsIt() => Sta.Run(() =>
    {
        using var f = new Fixture();
        f.Editor.CharacterText = Alpha;
        f.Editor.ChooseEvent("mine_asteroid_depleted");
        f.Editor.ChooseLength(0);
        Assert.True(f.Editor.Add());

        var only = Assert.Single(f.Snoozes.Active());
        Assert.Equal((Alpha, "mine_asteroid_depleted", Noon.AddMinutes(15)), (only.Character, only.EventKey, only.UntilUtc));
        Assert.Equal(only, Assert.Single(f.Editor.Shown));                       // the list is up to date at once
        Assert.Contains("Asteroid depleted", f.Editor.Lines[0]);

        f.Editor.ChooseEvent("attack");
        f.Editor.ChooseLength(2);                                                // until MultiPreview restarts
        Assert.True(f.Editor.Add());
        Assert.True(f.Snoozes.Active().Single(s => s.EventKey == "attack").UntilRestart);
        Assert.Equal(2, f.Editor.Shown.Count);
        Assert.False(f.T.Timer.Armed);                                           // a snooze is no setting: nothing is saved
    });

    /// <summary>IDEAS P86: a snooze started on this page takes that event's Windows notification away, so App is told once,
    /// with the name as stored; a refused Add tells nobody.</summary>
    [Fact]
    public void ASuccessfulAdd_TellsApp_OnceWithTheCharacterAndEvent_AndARefusedAddTellsNobody() => Sta.Run(() =>
    {
        using var f = new Fixture();
        f.Editor.CharacterText = "  " + Alpha + " ";
        f.Editor.ChooseEvent("attack");
        f.Editor.ChooseLength(1);
        Assert.True(f.Editor.Add());
        Assert.Equal((Alpha, "attack"), Assert.Single(f.Started));
        Assert.True(f.Snoozes.IsSnoozed(Alpha, "attack"));

        f.Editor.CharacterText = "";                                             // nobody named: refused
        Assert.False(f.Editor.Add());
        Assert.Single(f.Started);
    });

    [Fact]
    public void ATypedName_IsAsGoodAsARunningOne_AndTheHourIsAnHour() => Sta.Run(() =>
    {
        using var f = new Fixture();
        f.Editor.CharacterText = "  Fixture Typed {0}  ";
        f.Editor.ChooseEvent("warp_scramble");
        f.Editor.ChooseLength(1);
        Assert.True(f.Editor.Add());
        var made = Assert.Single(f.Snoozes.Active());
        Assert.Equal("Fixture Typed {0}", made.Character);                       // trimmed, and never read as a format
        Assert.Equal(Noon.AddHours(1), made.UntilUtc);
        Assert.True(f.Snoozes.IsSnoozed("fixture typed {0}", "warp_scramble")); // found whatever its case, as every snooze is
    });

    [Fact]
    public void WithNoCharacterOrNoEventChosen_AddChangesNothing() => Sta.Run(() =>
    {
        using var f = new Fixture();
        int told = 0;
        f.Snoozes.Changed += () => told++;
        f.Editor.ChooseLength(1);
        Assert.False(f.Editor.Add());                                            // nothing chosen at all
        f.Editor.CharacterText = Alpha;
        Assert.False(f.Editor.Add());                                            // no event
        f.Editor.CharacterText = "   ";
        f.Editor.ChooseEvent("attack");
        Assert.False(f.Editor.Add());                                            // no character
        Assert.False(f.Snoozes.Any);
        Assert.Equal(0, told);
        Assert.Empty(f.Editor.Shown);
    });

    [Fact]
    public void ALongTypedName_AndAnOddOne_AreRefused_NotCut() => Sta.Run(() =>
    {
        using var f = new Fixture();
        f.Editor.ChooseEvent("attack");
        f.Editor.ChooseLength(1);
        f.Editor.CharacterText = new string('w', EventSnoozes.MaxName);
        Assert.True(f.Editor.Add());
        Assert.Equal(EventSnoozes.MaxName, Assert.Single(f.Snoozes.Active()).Character.Length);
        f.Editor.CharacterText = new string('w', 300);
        Assert.False(f.Editor.Add());                                            // too long: not cut to a name that matches nobody
        f.Editor.CharacterText = "Fixture‎Alpha";
        Assert.False(f.Editor.Add());
        Assert.Single(f.Snoozes.Active());
    });

    /// <summary>An Add that makes nothing says so on the card, for each reason it can have, until an Add works. Mutants
    /// "no sign", "the sign stays after a good Add".</summary>
    [Fact]
    public void WhenAddMakesNothing_TheCardSaysSo_UntilAnAddWorks() => Sta.Run(() =>
    {
        using var f = new Fixture();
        Assert.False(f.Editor.RefusalShown);                                     // nothing was tried yet
        f.Editor.ChooseLength(1);
        Assert.False(f.Editor.Add());                                            // nothing chosen
        Assert.True(f.Editor.RefusalShown);

        f.Editor.CharacterText = Alpha;
        f.Editor.ChooseEvent("attack");
        Assert.True(f.Editor.Add());                                             // a good one takes the sign away
        Assert.False(f.Editor.RefusalShown);

        f.Editor.ChooseEvent("decloak");
        f.Editor.CharacterText = "   ";
        Assert.False(f.Editor.Add());                                            // an empty name
        Assert.True(f.Editor.RefusalShown);
        f.Editor.CharacterText = Alpha;
        f.Editor.ChooseEvent("not_an_event");                                    // an event the row does not offer chooses none
        Assert.False(f.Editor.Add());
        Assert.True(f.Editor.RefusalShown);
        f.Editor.ChooseEvent("decloak");
        f.Editor.CharacterText = new string('w', EventSnoozes.MaxName + 1);
        Assert.False(f.Editor.Add());                                            // a name that is too long
        Assert.True(f.Editor.RefusalShown);
        f.Editor.CharacterText = "Fixture‎Alpha";
        Assert.False(f.Editor.Add());                                            // an odd one
        Assert.True(f.Editor.RefusalShown);
        f.Editor.CharacterText = Bravo;
        Assert.True(f.Editor.Add());
        Assert.False(f.Editor.RefusalShown);
    });

    /// <summary>The sign is a line of words on the card, in a window: the catalog's sentence, and no raw key.</summary>
    [Fact]
    public void TheSign_ReadsInWords_InAWindow() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var f = new Fixture();
        var window = h.Show(new System.Windows.Window { Content = f.Editor, Width = 900, Height = 500 });
        window.UpdateLayout();
        var sentence = SurfaceHarness.Catalog("en")["L.S.Snoozes.AddRefused"];
        Assert.DoesNotContain(SurfaceHarness.Texts(f.Editor), t => t.Text == sentence);      // not before an Add that failed
        Assert.False(f.Editor.Add());
        window.UpdateLayout();
        Assert.Contains(SurfaceHarness.Texts(f.Editor), t => t.Text == sentence);
        Assert.Empty(SurfaceHarness.RawKeys(f.Editor));
    });

    /// <summary>A list that is open is not refilled (it would close under the pointer). The look must not take that as
    /// done: once the list is closed, the next look sees the clients that came meanwhile. Mutant "the signature is
    /// recorded when the refill was left alone".</summary>
    [Fact]
    public void ARefillThatWasLeftAlone_IsTriedAgain_AtTheNextLook() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        using var f = new Fixture();
        var window = h.Show(new System.Windows.Window { Content = f.Editor, Width = 900, Height = 500 });   // a list opens only in a loaded control
        window.UpdateLayout();
        var character = (ComboBox)typeof(SnoozesEditor).GetField("_character", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(f.Editor)!;
        f.Editor.Poll();
        Assert.DoesNotContain("Fixture Charlie", f.Editor.CharacterChoices);

        character.IsDropDownOpen = true;
        Assert.True(character.IsDropDownOpen);
        f.Running.Add("Fixture Charlie");
        f.Editor.Poll();                                                         // the look finds a change, and leaves the open list alone
        Assert.DoesNotContain("Fixture Charlie", f.Editor.CharacterChoices);
        f.Editor.Poll();
        Assert.DoesNotContain("Fixture Charlie", f.Editor.CharacterChoices);

        character.IsDropDownOpen = false;
        f.Editor.Poll();
        Assert.Contains("Fixture Charlie", f.Editor.CharacterChoices);          // the next look fills it
    });

    /// <summary>While the player types in the character box the look leaves it alone (clearing its items resets the text,
    /// and the caret and selection with it), and tries again once the keyboard is elsewhere. The keyboard focus is set as
    /// WPF sets it (UIElement.IsKeyboardFocusWithinPropertyKey, internal; the property, not the CLR getter's cached flag):
    /// real focus needs an active window, which a test must not take from the owner. Mutant "the focus is not asked".</summary>
    [Fact]
    public void WhileTheCharacterBoxIsBeingTypedIn_TheLookDoesNotRefillIt() => Sta.Run(() =>
    {
        using var f = new Fixture();
        var character = (ComboBox)typeof(SnoozesEditor).GetField("_character", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(f.Editor)!;
        var key = typeof(System.Windows.UIElement).GetField("IsKeyboardFocusWithinPropertyKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.GetValue(null) as System.Windows.DependencyPropertyKey
                  ?? throw new Xunit.Sdk.XunitException("WPF's UIElement.IsKeyboardFocusWithinPropertyKey changed: find how IsKeyboardFocusWithin is set now");
        character.SetValue(key, true);
        Assert.True((bool)character.GetValue(System.Windows.UIElement.IsKeyboardFocusWithinProperty));
        f.Editor.CharacterText = "Fixture Ch";                                    // half a name, being typed
        var items = character.Items.Count;
        f.Running.Add("Fixture Charlie");
        f.Editor.Poll();
        f.Editor.Poll();
        Assert.DoesNotContain("Fixture Charlie", f.Editor.CharacterChoices);      // not refilled while the keyboard is in the box
        Assert.Equal(items, character.Items.Count);
        Assert.Equal("Fixture Ch", f.Editor.CharacterText);

        character.SetValue(key, false);                                           // the player clicked away
        f.Editor.Poll();
        Assert.Contains("Fixture Charlie", f.Editor.CharacterChoices);            // the look that was skipped is made up
        Assert.Equal("Fixture Ch", f.Editor.CharacterText);
    });

    [Fact]
    public void ARowForANameThatLooksLikeAFormat_ReadsOutWithoutThrowing() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));       // the End button's name is worded from the catalog
        using var f = new Fixture();
        f.Editor.CharacterText = "{0}{1} %s";
        f.Editor.ChooseEvent("attack");
        f.Editor.ChooseLength(2);
        Assert.True(f.Editor.Add());
        var end = Ends(f.Editor).Single();
        Assert.Contains("{0}{1} %s", AutomationProperties.GetName(end));         // the End button's name is built with the name as an argument
    });

    [Fact]
    public void TheChoices_FollowTheClientsThatRun_AndKeepWhatWasTyped() => Sta.Run(() =>
    {
        using var f = new Fixture();
        f.Editor.CharacterText = "Typed";
        f.Editor.ChooseEvent("decloak");
        f.Running.Add("Fixture Charlie");
        f.Editor.Refresh();
        Assert.Contains("Fixture Charlie", f.Editor.CharacterChoices);
        Assert.Equal("Typed", f.Editor.CharacterText);                           // a refresh does not wipe the box
        f.Editor.CharacterText = Alpha;
        f.Editor.ChooseLength(1);
        Assert.True(f.Editor.Add());                                             // the event chosen before the refresh is still chosen
        Assert.True(f.Snoozes.IsSnoozed(Alpha, "decloak"));
    });

    [Fact]
    public void WithoutTheApp_TheRowIsNotShown_AndAddDoesNothing() => Sta.Run(() =>
    {
        using var f = new Fixture(withApp: false);
        Assert.False(f.Editor.AddRowShown);
        f.Editor.CharacterText = Alpha;
        f.Editor.ChooseEvent("attack");
        f.Editor.ChooseLength(1);
        Assert.False(f.Editor.Add());
    });

    /// <summary>The row in a real window, off-screen: its labels and button read, nothing is a raw key, the controls have
    /// names for a screen reader, and Add on the button itself adds. (The settings window's own layout test opens the
    /// card in the long pseudo-locale and at the narrowest width.)</summary>
    [Fact]
    public void TheRow_InAWindow_ReadsInWords_HasNamedControls_AndItsButtonAdds() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));       // first: the row's words are read when it is built
        using var f = new Fixture();
        var window = h.Show(new System.Windows.Window { Content = f.Editor, Width = 900, Height = 500 });
        window.UpdateLayout();
        var shown = SurfaceHarness.Texts(f.Editor).Select(t => t.Text).ToList();
        Assert.Contains("Add snooze", shown);
        Assert.Contains("Character", shown);
        Assert.Contains("Event", shown);
        Assert.Contains("For 15 minutes", f.Editor.LengthChoices);
        Assert.Empty(SurfaceHarness.RawKeys(f.Editor));

        var combos = SurfaceHarness.Descendants(f.Editor).OfType<ComboBox>().ToList();
        Assert.Equal(3, combos.Count);
        Assert.All(combos, c => Assert.True(Loc.GetNameKey(c) != null || !string.IsNullOrWhiteSpace(AutomationProperties.GetName(c))));
        Assert.Single(combos, c => c.IsEditable);                                // the character, and only it, takes a typed name

        f.Editor.CharacterText = Alpha;
        f.Editor.ChooseEvent("attack");
        f.Editor.ChooseLength(1);
        var add = SurfaceHarness.Descendants(f.Editor).OfType<Button>().Single(b => ButtonKeys.Of(b) == "L.S.Snoozes.Add");
        add.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.True(f.Snoozes.IsSnoozed(Alpha, "attack"));
    });

    private static List<Button> Ends(System.Windows.DependencyObject root)
    {
        var found = new List<Button>();
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            if (child is Button button && !string.IsNullOrEmpty(AutomationProperties.GetName(button))) found.Add(button);
            found.AddRange(Ends(child));
        }
        return found;
    }

    // ── what must not change around it ───────────────────────────────────────

    /// <summary>App.SnoozeEvent is pinned as exact source text and keeps its one call; the new row goes to the store
    /// itself, and App's one wiring line (not a second store call) puts the thumbnail back and takes the notification away.</summary>
    [Fact]
    public void TheRow_CallsTheStoreItself_AndAppKeepsItsOneSnoozeCall()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Equal(1, app.Split("_snoozes.Snooze(").Length - 1);
        Assert.Contains("                    SnoozeStarted = (who, type) => { _notificationsWay?.Snoozed(who, type); _thumbnailManager?.PutBackForASnooze(who); },\n", app);
        Assert.Contains("_ctx.Services.SnoozeStarted?.Invoke(made.Character, made.EventKey);", SourceText.Code("SettingsUi", "Pages", "Alerts", "SnoozesEditor.cs"));
        var editor = SourceText.Code("SettingsUi", "Pages", "Alerts", "SnoozesEditor.cs");
        Assert.Contains("_snoozes.Snooze(made.Character, made.EventKey, made.Length);", editor);
        Assert.DoesNotContain("SnoozeEvent", editor);
    }

    [Fact]
    public void TheNewStrings_AreInNineLanguages() =>
        NewKeys.InNineLanguages("L.S.Snoozes.AddCharacter", "L.S.Snoozes.AddEvent", "L.S.Snoozes.AddLength", "L.S.Snoozes.Add", "L.S.Snoozes.AddRefused");
}
