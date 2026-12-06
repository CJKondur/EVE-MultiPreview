using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P2 (Plan 21, Task 7): thumbnail text templates. The pure rule (TextTemplate), the overlay that composes a
/// template from the values its setters keep, the setting and its card. An empty template (the default) leaves the four
/// blocks exactly as they were; a template puts the composed text in the name block and hides the other three.</summary>
public class TextTemplateTests
{
    private const string Alpha = "Fixture Alpha";

    private static Dictionary<string, string?> Values(string? name = Alpha, string? system = "Jita", string? timer = "00:01:02", string? label = "Scout", string? jumps = "3") =>
        new() { ["name"] = name, ["system"] = system, ["timer"] = timer, ["label"] = label, ["jumps"] = jumps };

    // ── The rule ────────────────────────────────────────────────

    [Fact]
    public void EveryToken_IsFilled_InTheOrderTheTemplateHasThem()
    {
        Assert.Equal("Fixture Alpha · Jita · 00:01:02 · Scout", TextTemplate.Render("{name} · {system} · {timer} · {label}", Values()));
        Assert.Equal("Scout/00:01:02/Jita/Fixture Alpha", TextTemplate.Render("{label}/{timer}/{system}/{name}", Values()));   // order and separators are the template's
        Assert.Equal("Fixture Alpha", TextTemplate.Render("{name}", Values()));
        Assert.Equal("Fixture Alpha Fixture Alpha", TextTemplate.Render("{name} {NAME}", Values()));                          // letter case of a token does not matter
        Assert.Equal("", TextTemplate.Render("", Values()));
        Assert.Equal("", TextTemplate.Render(null, Values()));
        Assert.Equal("", TextTemplate.Render("   ", Values()));
    }

    [Theory]
    [InlineData("{name} · {system} · {timer}", "Fixture Alpha · 00:01:02")]       // the middle one is empty: one separator is left, not two
    [InlineData("{name} - {system} - {timer}", "Fixture Alpha - 00:01:02")]
    [InlineData("{name} | {system} | {timer}", "Fixture Alpha | 00:01:02")]
    [InlineData("{name}, {system}, {timer}", "Fixture Alpha, 00:01:02")]
    [InlineData("{name}/{system}/{timer}", "Fixture Alpha/00:01:02")]
    [InlineData("{name}{system}{timer}", "Fixture Alpha00:01:02")]                // nothing between them: nothing to collapse
    public void AnEmptyToken_InTheMiddle_TakesOneSeparatorWithIt(string template, string expected) =>
        Assert.Equal(expected, TextTemplate.Render(template, Values(system: "")));

    [Fact]
    public void AnEmptyToken_AtEitherEnd_TakesTheSeparatorNextToIt()
    {
        Assert.Equal("Jita · 00:01:02", TextTemplate.Render("{name} · {system} · {timer}", Values(name: "")));           // first
        Assert.Equal("Fixture Alpha · Jita", TextTemplate.Render("{name} · {system} · {timer}", Values(timer: null)));    // last (null = empty)
        Assert.Equal("Fixture Alpha 00:01:02", TextTemplate.Render("{label} {name} {timer}", Values(label: "")));
        Assert.Equal("Fixture Alpha", TextTemplate.Render("{label} {name} {timer}", Values(label: "", timer: "")));
        Assert.Equal("Fixture Alpha", TextTemplate.Render("{name} · {system} · {timer} · {label}", Values(system: "", timer: "", label: "")));
        Assert.Equal("Fixture Alpha · Scout", TextTemplate.Render("{name} · {system} · {timer} · {label}", Values(system: "", timer: "")));   // two in a row
        Assert.Equal("", TextTemplate.Render("{name} · {system}", Values(name: "", system: "")));                          // nothing left, not " · "
        Assert.Equal("Fixture Alpha", TextTemplate.Render("{name} · {system}", Values(system: "   ")));                    // blank is empty
        Assert.Equal("Fixture Alpha", TextTemplate.Render("{name} · {system}", new Dictionary<string, string?> { ["name"] = Alpha }));   // no entry is empty
    }

    [Fact]
    public void ASeparatorBetweenTwoFilledTokens_IsKeptAsTyped()
    {
        Assert.Equal("Fixture Alpha  ·  Jita", TextTemplate.Render("{name}  ·  {system}", Values()));
        Assert.Equal("Scout: Fixture Alpha", TextTemplate.Render("{label}: {name}", Values()));
        Assert.Equal("Fixture Alpha", TextTemplate.Render("{label}: {name}", Values(label: "")));                           // the colon went with the empty label
    }

    [Theory]
    [InlineData("{name} ({system})", "Fixture Alpha")]                            // the brackets go with the empty system
    [InlineData("[{system}] {name}", "Fixture Alpha")]
    [InlineData("{name} <{system}>", "Fixture Alpha")]
    [InlineData("{name}({system})", "Fixture Alpha")]
    [InlineData("{name} ({system}) · {timer}", "Fixture Alpha 00:01:02")]       // in the middle: one separator is left between the two that stay
    [InlineData("({system}) {name}", "Fixture Alpha")]
    public void ABracketPairRightAroundAnEmptyToken_GoesWithIt(string template, string expected) =>
        Assert.Equal(expected, TextTemplate.Render(template, Values(system: "")));

    [Theory]
    [InlineData("{name} ({system})", "Fixture Alpha (Jita)")]                    // a filled token keeps its brackets
    [InlineData("[{system}] {name}", "[Jita] Fixture Alpha")]
    public void ABracketPair_AroundAFilledToken_Stays(string template, string expected) =>
        Assert.Equal(expected, TextTemplate.Render(template, Values()));

    [Fact]
    public void Brackets_ThatAreNotDirectlyAroundTheEmptyToken_AreLeftAsTyped()
    {
        Assert.Equal("Fixture Alpha (sys: )", TextTemplate.Render("{name} (sys: {system})", Values(system: "")));   // a word between: it is the player's text
        Assert.Equal("Fixture Alpha (  )", TextTemplate.Render("{name} ( {system} )", Values(system: "")));        // a space inside the pair: not directly around it
        Assert.Equal("Fixture Alpha (Scout)", TextTemplate.Render("{name} ({system}{label})", Values(system: "")));   // another token inside the pair: not "around an empty one"
        Assert.Equal("Fixture Alpha (]", TextTemplate.Render("{name} ({system}]", Values(system: "")));              // a pair that does not match is no pair
        Assert.Equal("[ok] Fixture Alpha", TextTemplate.Render("[ok] {name} ({system})", Values(system: "")));        // brackets of literal text stay
    }

    [Fact]
    public void AnUnknownToken_StaysLiteral_AndABraceCanBeTypedTwice()
    {
        Assert.Equal("Fixture Alpha {pilot}", TextTemplate.Render("{name} {pilot}", Values()));
        Assert.Equal("{pilot}", TextTemplate.Render("{pilot} {name}", Values(name: "")));                                    // literal text is not a separator
        Assert.Equal("{ name }", TextTemplate.Render("{ name }", Values()));
        Assert.Equal("{name", TextTemplate.Render("{name", Values()));
        Assert.Equal("{} name}", TextTemplate.Render("{} name}", Values()));
        Assert.Equal("{name}", TextTemplate.Render("{{name}}", Values()));                                                   // typed twice = one brace, no token
        Assert.Equal("{Fixture Alpha}", TextTemplate.Render("{{{name}}}", Values()));
        Assert.Equal("a } b", TextTemplate.Render("a }} b", Values()));
        Assert.Equal("Just words", TextTemplate.Render("Just words", Values()));                                             // no token at all
    }

    [Fact]
    public void TheWeekToken_IsFilledLikeTheOthers_AndEmptyWhenPlaytimeIsNotCounted()
    {
        Assert.Equal("week", TextTemplate.WeekToken);
        var with = Values(); with["week"] = "2 h 5 m";
        var without = Values();                                                                          // no entry: the switch is off
        Assert.Equal("Fixture Alpha · 2 h 5 m", TextTemplate.Render("{name} · {week}", with));
        Assert.Equal("Fixture Alpha 2 h 5 m", TextTemplate.Render("{name} {WEEK}", with));
        Assert.Equal("2 h 5 m this week", TextTemplate.Render("{week} this week", with));                  // words next to it are the player's
        Assert.Equal("Fixture Alpha", TextTemplate.Render("{name} · {week}", without));                    // nothing to show: no dangling " · "
        Assert.Equal("Fixture Alpha", TextTemplate.Render("{name} ({week})", without));                    // the brackets go with it
        with["week"] = "";
        Assert.Equal("Fixture Alpha", TextTemplate.Render("{name} · {week}", with));
        with["week"] = "{timer}";
        Assert.Equal("{timer}", TextTemplate.Render("{week}", with));                                    // a value is only copied
        Assert.Equal("{week}", TextTemplate.Render("{{week}}", with));                                   // typed twice = one brace, no token
        // Six tokens are still inside MaxTokens (8).
        with["week"] = "1 h";
        Assert.Equal("Fixture Alpha · Jita · 00:01:02 · Scout · 3 · 1 h",
            TextTemplate.Render("{name} · {system} · {timer} · {label} · {jumps} · {week}", with));
    }

    [Fact]
    public void TheJumpsToken_IsFilledLikeTheOthers_AndEmptyWhenThereIsNoCount()
    {
        Assert.Equal("jumps", TextTemplate.JumpsToken);
        Assert.Equal("Fixture Alpha · 3", TextTemplate.Render("{name} · {jumps}", Values()));
        Assert.Equal("3 jumps", TextTemplate.Render("{jumps} jumps", Values()));                          // words next to it are the player's
        Assert.Equal("Fixture Alpha 3", TextTemplate.Render("{name} {JUMPS}", Values()));
        Assert.Equal("Fixture Alpha (3)", TextTemplate.Render("{name} ({jumps})", Values()));
        Assert.Equal("Fixture Alpha", TextTemplate.Render("{name} · {jumps}", Values(jumps: null)));       // no count: no dangling " · "
        Assert.Equal("Fixture Alpha", TextTemplate.Render("{name} ({jumps})", Values(jumps: "")));         // the brackets go with it
        Assert.Equal("Fixture Alpha · Jita · 00:01:02 · Scout · 3",
            TextTemplate.Render("{name} · {system} · {timer} · {label} · {jumps}", Values()));            // five tokens: still inside MaxTokens
        Assert.Equal("{jumps}", TextTemplate.Render("{{jumps}}", Values()));                              // typed twice = one brace, no token
        Assert.Equal("{timer}", TextTemplate.Render("{jumps}", Values(jumps: "{timer}")));                // a value is only copied
    }

    [Fact]
    public void AValue_IsNeverReadAsATemplate_OrAsAFormat()
    {
        // A name that reads like a token, a brace pair or a format is only copied.
        Assert.Equal("{timer} 00:01:02", TextTemplate.Render("{name} {timer}", Values(name: "{timer}")));
        Assert.Equal("{{name}} · Jita", TextTemplate.Render("{name} · {system}", Values(name: "{{name}}")));
        Assert.Equal("{0}{1} %s · Jita", TextTemplate.Render("{name} · {system}", Values(name: "{0}{1} %s")));
        Assert.Equal("{label}", TextTemplate.Render("{system}", Values(system: "{label}")));
    }

    [Fact]
    public void ATemplate_IsBounded()
    {
        Assert.Equal(120, TextTemplate.MaxLength);
        Assert.Equal(TextTemplate.MaxLength, TextTemplate.Clean(new string('x', 500)).Length);              // cut, not dropped
        Assert.Equal(new string('x', 120), TextTemplate.Clean(new string('x', 120)));                       // exactly the limit is kept
        Assert.Equal("", TextTemplate.Clean(null));
        Assert.Equal("", TextTemplate.Clean(" \t "));
        Assert.Equal("{name} {label}", TextTemplate.Clean("{name}\r\n{label}").Replace("  ", " "));         // a line break is not kept
        Assert.DoesNotContain('\n', TextTemplate.Clean("a\nb"));
        Assert.Equal(TextTemplate.MaxLength, TextTemplate.Render(new string('x', 500), Values()).Length);   // Render cuts the same way

        // A cut that falls between the two halves of a surrogate pair drops the first half too: never a lone high surrogate.
        var throughAPair = new string('x', TextTemplate.MaxLength - 1) + "\U0001F600" + "yy";                 // the pair starts at the 120th character
        var cut = TextTemplate.Clean(throughAPair);
        Assert.Equal(new string('x', TextTemplate.MaxLength - 1), cut);
        Assert.All(cut, c => Assert.False(char.IsSurrogate(c)));
        Assert.Equal(cut, TextTemplate.Render(throughAPair, Values()));
        var keptPair = new string('x', TextTemplate.MaxLength - 2) + "\U0001F600";                             // a pair that fits whole stays whole
        Assert.Equal(keptPair, TextTemplate.Clean(keptPair));

        // Only MaxTokens tokens are filled, so a template of nothing but tokens can't multiply a long name.
        string many = string.Concat(Enumerable.Repeat("{name}", 20));                                       // 120 characters, 20 tokens
        Assert.Equal(string.Concat(Enumerable.Repeat(Alpha, TextTemplate.MaxTokens)), TextTemplate.Render(many, Values()));
    }

    [Fact]
    public void TheExamples_AreUsableTemplates()
    {
        Assert.Equal(4, TextTemplateEditor.ExampleTemplates.Length);
        Assert.Contains(TextTemplateEditor.ExampleTemplates, e => e.Contains("{jumps}"));                 // IDEAS P10: the jump count has an example
        foreach (var example in TextTemplateEditor.ExampleTemplates)
        {
            Assert.True(example.Length <= TextTemplate.MaxLength);
            Assert.Equal(example, TextTemplate.Clean(example));
            Assert.NotEqual("", TextTemplate.Render(example, Values()));
        }
        Assert.Equal(TextTemplateEditor.ExampleTemplates.Length, TextTemplateEditor.ExampleTemplates.Distinct().Count());
    }

    [Fact]
    public void TheRule_NeverLogsOrFormatsAValue()
    {
        var code = SourceText.Code("Services", "TextTemplate.cs");
        foreach (var banned in new[] { "Debug.", "Console.", "ErrorLog", "LogError", "string.Format", "File.", "Process." })
            Assert.DoesNotContain(banned, code);
        Assert.Contains("TextTemplate.Render(_template, values)", SourceText.Code("Views", "TextOverlayWindow.xaml.cs"));   // the values are handed over as data
    }

    // ── The overlay ─────────────────────────────────────────────

    private static TextBlock Block(Window w, string name) => (TextBlock)w.FindName(name);

    /// <summary>Streamer mode driven by a test, off again (and no number handed out) when disposed.</summary>
    private sealed class Mode : IDisposable
    {
        public bool On;
        public Mode(bool on = false) { StreamerMask.Reset(); On = on; StreamerMask.Follow(() => On); }
        public void Dispose() => StreamerMask.Reset();
    }

    private static TextOverlayWindow Filled()
    {
        var overlay = new TextOverlayWindow();
        overlay.UpdateCharacterName(Alpha);
        overlay.UpdateAnnotation("Scout");
        overlay.UpdateSystemName("Jita");
        overlay.UpdateSessionTimer(TimeSpan.FromSeconds(62));
        return overlay;
    }

    [Fact]
    public void NoTemplate_LeavesTheFourBlocksAsTheyAlwaysWere() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = Filled();
        overlay.SetTextTemplate("");                                                              // what an apply with no template does
        overlay.SetTextTemplate(null);
        overlay.SetTextTemplate("   ");
        Assert.Equal((Alpha, "Scout", "Jita", "00:01:02"),
            (Block(overlay, "NameOverlay").Text, Block(overlay, "AnnotationOverlay").Text, Block(overlay, "SystemOverlay").Text, Block(overlay, "TimerOverlay").Text));
        foreach (var name in new[] { "NameOverlay", "AnnotationOverlay", "SystemOverlay", "TimerOverlay" })
            Assert.Equal(Visibility.Visible, Block(overlay, name).Visibility);
        overlay.HideSessionTimer();
        Assert.Equal(Visibility.Collapsed, Block(overlay, "TimerOverlay").Visibility);           // the timer switch still hides its block
        overlay.SetTextOverlayVisible(false);
        Assert.Equal(Visibility.Collapsed, Block(overlay, "NameOverlay").Visibility);            // and so does the name switch
        overlay.Close();
    });

    [Fact]
    public void ATemplate_ShowsTheComposedText_InTheNameBlock_AndHidesTheOtherThree() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = Filled();
        overlay.SetTextTemplate("{name} · {system} · {timer} · {label}");
        var name = Block(overlay, "NameOverlay");
        Assert.Equal("Fixture Alpha · Jita · 00:01:02 · Scout", name.Text);
        Assert.Equal(Visibility.Visible, name.Visibility);
        foreach (var other in new[] { "AnnotationOverlay", "SystemOverlay", "TimerOverlay" })
        {
            Assert.Equal(Visibility.Collapsed, Block(overlay, other).Visibility);
            Assert.Equal("", Block(overlay, other).Text);                                        // hidden means gone: no real text behind a collapsed block
        }

        overlay.UpdateAnnotation(null);                                                          // every setter composes again
        Assert.Equal("Fixture Alpha · Jita · 00:01:02", name.Text);
        overlay.UpdateSystemName("Amarr");
        Assert.Equal("Fixture Alpha · Amarr · 00:01:02", name.Text);
        overlay.UpdateCharacterName("Fixture Bravo");
        Assert.Equal("Fixture Bravo · Amarr · 00:01:02", name.Text);
        foreach (var other in new[] { "AnnotationOverlay", "SystemOverlay", "TimerOverlay" })
            Assert.Equal(Visibility.Collapsed, Block(overlay, other).Visibility);                // none of the setters showed its own block
        overlay.Close();
    });

    [Fact]
    public void AJumpCount_ComposesIntoTheTemplate_AndIsEmptyUntilTheManagerSendsOne() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = new TextOverlayWindow();
        overlay.UpdateCharacterName(Alpha);
        overlay.SetTextTemplate("{name} · {jumps}");
        var name = Block(overlay, "NameOverlay");
        Assert.Equal(Alpha, name.Text);                                                          // nothing sent yet: no dangling " · "
        overlay.SetJumps(0);
        Assert.Equal("Fixture Alpha · 0", name.Text);                                            // a count of none is still a count
        overlay.SetJumps(7);
        Assert.Equal("Fixture Alpha · 7", name.Text);
        overlay.SetJumps(1234);
        Assert.Equal("Fixture Alpha · 1234", name.Text);                                         // digits only, no group separator of the PC's culture
        overlay.UpdateCharacterName("Fixture Bravo");                                            // the other setters keep it
        Assert.Equal("Fixture Bravo · 1234", name.Text);
        overlay.Close();
    });

    [Fact]
    public void WithoutATemplate_ACountChangesNoBlock_ButIsKeptForWhenOneIsSet() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = Filled();
        overlay.SetJumps(5);
        Assert.Equal((Alpha, "Scout", "Jita", "00:01:02"),
            (Block(overlay, "NameOverlay").Text, Block(overlay, "AnnotationOverlay").Text, Block(overlay, "SystemOverlay").Text, Block(overlay, "TimerOverlay").Text));
        overlay.SetTextTemplate("{name} · {jumps}");
        Assert.Equal("Fixture Alpha · 5", Block(overlay, "NameOverlay").Text);
        overlay.SetTextTemplate("");
        Assert.Equal(Alpha, Block(overlay, "NameOverlay").Text);                                 // and the template gone leaves the name as it was
        overlay.Close();
    });

    [Fact]
    public void StreamerMode_DoesNotTouchTheJumpCount() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = Filled();
        overlay.SetTextTemplate("{name} · {jumps}");
        overlay.SetJumps(4);
        mode.On = true;
        overlay.ApplyStreamerMask();
        Assert.Equal("Client 1 · 4", Block(overlay, "NameOverlay").Text);                        // the name is masked, the number is just a number
        mode.On = false;
        overlay.ApplyStreamerMask();
        Assert.Equal("Fixture Alpha · 4", Block(overlay, "NameOverlay").Text);
        overlay.Close();
    });

    [Fact]
    public void TheWeek_ComposesIntoTheTemplate_AndIsEmptyUntilTheManagerSendsOne() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = new TextOverlayWindow();
        overlay.UpdateCharacterName(Alpha);
        overlay.SetTextTemplate("{name} · {week}");
        var name = Block(overlay, "NameOverlay");
        Assert.Equal(Alpha, name.Text);                                                          // nothing sent: no dangling " · "
        overlay.SetWeek("2 h 5 m");
        Assert.Equal("Fixture Alpha · 2 h 5 m", name.Text);
        overlay.SetWeek("2 h 6 m");
        Assert.Equal("Fixture Alpha · 2 h 6 m", name.Text);
        overlay.UpdateCharacterName("Fixture Bravo");                                            // the other setters keep it
        Assert.Equal("Fixture Bravo · 2 h 6 m", name.Text);
        overlay.SetWeek(null);                                                                   // the switch went off
        Assert.Equal("Fixture Bravo", name.Text);
        overlay.SetWeek("");
        Assert.Equal("Fixture Bravo", name.Text);
        overlay.Close();
    });

    [Fact]
    public void WithoutATemplate_TheWeekChangesNoBlock_ButIsKeptForWhenOneIsSet() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = Filled();
        overlay.SetWeek("14 h");
        Assert.Equal((Alpha, "Scout", "Jita", "00:01:02"),
            (Block(overlay, "NameOverlay").Text, Block(overlay, "AnnotationOverlay").Text, Block(overlay, "SystemOverlay").Text, Block(overlay, "TimerOverlay").Text));
        overlay.SetTextTemplate("{name} · {week}");
        Assert.Equal("Fixture Alpha · 14 h", Block(overlay, "NameOverlay").Text);
        overlay.Close();
    });

    [Fact]
    public void StreamerMode_LeavesTheWeekAlone_ItIsOnlyADuration() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = Filled();
        overlay.SetTextTemplate("{name} · {week}");
        overlay.SetWeek("14 h");
        mode.On = true;
        overlay.ApplyStreamerMask();
        Assert.Equal("Client 1 · 14 h", Block(overlay, "NameOverlay").Text);                     // the name is masked, the duration is just a duration
        mode.On = false;
        overlay.ApplyStreamerMask();
        Assert.Equal("Fixture Alpha · 14 h", Block(overlay, "NameOverlay").Text);
        overlay.Close();
    });

    [Fact]
    public void ATemplate_TakesTheNameStyle() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = Filled();
        overlay.SetTextTemplate("{name} · {system}");
        overlay.SetTextStyle("Segoe UI", 20, System.Windows.Media.Color.FromRgb(1, 2, 3));
        var name = Block(overlay, "NameOverlay");
        Assert.Equal(20 * 96.0 / 72.0, name.FontSize, 6);                                           // the name's size, not the smaller one of the others
        Assert.Equal(System.Windows.Media.Color.FromRgb(1, 2, 3), ((System.Windows.Media.SolidColorBrush)name.Foreground).Color);
        overlay.Close();
    });

    [Fact]
    public void TheTimerTick_ComposesTheTemplateAgain_AndAnEmptyTimerLeavesItsSeparator() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = new TextOverlayWindow();
        overlay.UpdateCharacterName(Alpha);
        overlay.SetTextTemplate("{name} · {timer}");
        var name = Block(overlay, "NameOverlay");
        Assert.Equal(Alpha, name.Text);                                                          // no timer yet: no dangling " · "
        overlay.UpdateSessionTimer(TimeSpan.FromSeconds(1));
        Assert.Equal("Fixture Alpha · 00:00:01", name.Text);
        overlay.UpdateSessionTimer(TimeSpan.FromSeconds(2));                                     // the next tick
        Assert.Equal("Fixture Alpha · 00:00:02", name.Text);
        overlay.HideSessionTimer();                                                              // "show session timer" turned off
        Assert.Equal(Alpha, name.Text);
        Assert.Equal(Visibility.Collapsed, Block(overlay, "TimerOverlay").Visibility);
        overlay.Close();
    });

    [Fact]
    public void ASwitchThatIsOff_LeavesItsTokenEmpty() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = Filled();
        overlay.SetTextTemplate("{name} · {system} · {timer} · {label}");
        var name = Block(overlay, "NameOverlay");
        overlay.SetTextOverlayVisible(false);                                                    // "show character name" off
        Assert.Equal("Jita · 00:01:02 · Scout", name.Text);
        overlay.SetTextOverlayVisible(true);
        overlay.UpdateSystemName(null);                                                          // "show system name" off: the manager clears it
        Assert.Equal("Fixture Alpha · 00:01:02 · Scout", name.Text);
        overlay.HideSessionTimer();
        Assert.Equal("Fixture Alpha · Scout", name.Text);
        overlay.SetTextOverlayVisible(false);
        overlay.UpdateAnnotation(null);                                                          // nothing left to show: the block hides
        Assert.Equal(Visibility.Collapsed, name.Visibility);
        overlay.SetTextOverlayVisible(true);
        Assert.Equal((Visibility.Visible, Alpha), (name.Visibility, name.Text));
        overlay.Close();
    });

    [Fact]
    public void AValueThatReadsLikeAToken_IsNotExpandedAgain() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = new TextOverlayWindow();
        overlay.SetTextTemplate("{name} {timer}");
        overlay.UpdateCharacterName("{timer}");
        overlay.UpdateSessionTimer(TimeSpan.FromSeconds(5));
        Assert.Equal("{timer} 00:00:05", Block(overlay, "NameOverlay").Text);
        overlay.Close();
    });

    [Fact]
    public void StreamerMode_AppliesInsideATemplate_AndIsUndoneWhenItGoesOff() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = Filled();
        overlay.SetTextTemplate("{name} · {system} · {timer} · {label}");
        var name = Block(overlay, "NameOverlay");

        mode.On = true;
        overlay.ApplyStreamerMask();                                                             // what turning the mode on does to a live overlay
        Assert.Equal("Client 1 · 00:01:02", name.Text);                                          // the label and the system are gone with their separators
        Assert.DoesNotContain("Jita", name.Text);
        Assert.DoesNotContain("Scout", name.Text);
        Assert.DoesNotContain(Alpha, name.Text);

        overlay.UpdateCharacterName("Fixture Bravo");                                            // set while the mode is on
        overlay.UpdateAnnotation("Logi");
        overlay.UpdateSystemName("Amarr");
        Assert.Equal("Client 2 · 00:01:02", name.Text);

        overlay.AnimateSystemTransition("Jita", "Amarr");                                        // a system change is hidden too
        Assert.Equal("Client 2 · 00:01:02", name.Text);

        mode.On = false;
        overlay.ApplyStreamerMask();
        Assert.Equal("Fixture Bravo · Amarr · 00:01:02 · Logi", name.Text);
        overlay.Close();
    });

    [Fact]
    public void ASystemChange_ReadsFromTo_InsideTheTemplate_AndSettles() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = new TextOverlayWindow();
        overlay.UpdateCharacterName(Alpha);
        overlay.SetTextTemplate("{name} · {system}");
        overlay.UpdateSystemName("Jita");
        var name = Block(overlay, "NameOverlay");
        overlay.AnimateSystemTransition("Jita", "Amarr");
        Assert.Equal("Fixture Alpha · Jita → Amarr", name.Text);
        Assert.Equal(Visibility.Collapsed, Block(overlay, "SystemOverlay").Visibility);          // the system block is not used for it
        overlay.ApplyStreamerMask();                                                             // a change in flight settles
        Assert.Equal("Fixture Alpha · Amarr", name.Text);
        overlay.AnimateSystemTransition("Amarr", "Dodixie");
        overlay.UpdateSystemName("Hek");                                                         // a plain set ends it too
        Assert.Equal("Fixture Alpha · Hek", name.Text);
        overlay.Close();
    });

    [Fact]
    public void RemovingTheTemplate_GivesTheSeparateBlocksBack_AsTheSwitchesHaveThem() => Sta.Run(() =>
    {
        using var mode = new Mode();
        var overlay = Filled();
        overlay.SetTextTemplate("{name} {label}");
        overlay.UpdateSystemName("Amarr");                                                       // changed while the template was on
        overlay.UpdateSessionTimer(TimeSpan.FromSeconds(7));
        overlay.SetTextTemplate("");
        Assert.Equal((Alpha, "Scout", "Amarr", "00:00:07"),
            (Block(overlay, "NameOverlay").Text, Block(overlay, "AnnotationOverlay").Text, Block(overlay, "SystemOverlay").Text, Block(overlay, "TimerOverlay").Text));
        foreach (var name in new[] { "NameOverlay", "AnnotationOverlay", "SystemOverlay", "TimerOverlay" })
            Assert.Equal(Visibility.Visible, Block(overlay, name).Visibility);

        overlay.SetTextTemplate("{name}");
        overlay.SetTextOverlayVisible(false);
        overlay.HideSessionTimer();
        overlay.SetTextTemplate("");
        Assert.Equal(Visibility.Collapsed, Block(overlay, "NameOverlay").Visibility);            // a hidden name stays hidden
        Assert.Equal(Visibility.Collapsed, Block(overlay, "TimerOverlay").Visibility);          // and so does a timer that is off
        overlay.Close();
    });

    // ── The setting, its card and the places that use it ────────

    [Fact]
    public void TheSetting_IsEmpty_HasItsCardOnTheTextPage_AndAnOlderFileLoadsItEmpty()
    {
        Assert.Equal("", new AppSettings().ThumbnailTextTemplate);
        var editor = SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == TextTemplateEditor.ItemId);
        Assert.Equal(new[] { "AppSettings.ThumbnailTextTemplate" }, editor.Binds);
        Assert.Equal(ThumbnailsPages.TextId, SettingsRegistry.PageOf(editor.Id)!.Id);
        var topic = HelpTopics.ForSetting(editor.Id)!;
        Assert.Equal((ThumbnailsPages.TextId, "template"), (topic.PageId, topic.Id));
        NewKeys.OlderFileLoads("ThumbnailTextTemplate", s => s.ThumbnailTextTemplate, "", s => s.ThumbnailTextTemplate = "{name} · {system}", "{name} · {system}");
    }

    [Fact]
    public void AHandEditedFile_CannotMakeTheTemplateLongOrMultiLine()
    {
        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");
        var canonical = SettingsService.Canonical(new AppSettings());
        Assert.Contains("\"ThumbnailTextTemplate\": \"\"", canonical);
        File.WriteAllText(path, canonical.Replace("\"ThumbnailTextTemplate\": \"\"", "\"ThumbnailTextTemplate\": \"" + new string('x', 5000) + "\""));
        var first = new SettingsService(path);
        first.Load();
        Assert.Equal(new string('x', TextTemplate.MaxLength), first.Settings.ThumbnailTextTemplate);

        File.WriteAllText(path, canonical.Replace("\"ThumbnailTextTemplate\": \"\"", "\"ThumbnailTextTemplate\": \"{name}\\r\\n{label}\""));
        var second = new SettingsService(path);
        second.Load();
        Assert.DoesNotMatch("[\r\n]", second.Settings.ThumbnailTextTemplate);
        Assert.Contains("{label}", second.Settings.ThumbnailTextTemplate);

        File.WriteAllText(path, canonical.Replace("\"ThumbnailTextTemplate\": \"\"", "\"ThumbnailTextTemplate\": null"));
        var third = new SettingsService(path);
        third.Load();
        Assert.Equal("", third.Settings.ThumbnailTextTemplate);                                  // a written null is no template
    }

    [Fact]
    public void ApplySettings_GivesTheTemplateToEveryThumbnail_BeforeTheSettersThatFillIt()
    {
        var manager = SourceText.Code("Services", "ThumbnailManager.cs");
        int template = manager.IndexOf("thumb.SetTextTemplate(s.ThumbnailTextTemplate);", StringComparison.Ordinal);
        int visible = manager.IndexOf("thumb.SetTextOverlayVisible(s.ShowThumbnailTextOverlay);", StringComparison.Ordinal);
        Assert.True(template > 0 && template < visible, "the template is set first");
        Assert.Single(Regex.Matches(manager, Regex.Escape("SetTextTemplate(")));      // one place sets it: the same one for a new thumbnail and a re-apply
        Assert.Contains("public void SetTextTemplate(string? template) => _textOverlay?.SetTextTemplate(template);", SourceText.Code("Views", "ThumbnailWindow.cs"));
        // Second thumbnails and crop windows draw only a name, through the same overlay: they never get a template.
        Assert.DoesNotContain("SetTextTemplate", SourceText.Code("Views", "CropWindow.xaml.cs"));
    }

    [Fact]
    public void TheEditor_FillsTheBoxFromAnExample_WritesOnlyItsKey_AndKeepsItBounded() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var s = t.Service.Settings;
        var editor = new TextTemplateEditor(t.Ctx);
        Assert.Equal(1 + TextTemplateEditor.ExampleTemplates.Length, editor.ExamplesList.Items.Count);   // a heading, then the examples
        Assert.Equal(0, editor.ExamplesList.SelectedIndex);
        Assert.Equal("", editor.Box.Text);
        Assert.Equal(TextTemplate.MaxLength, editor.Box.MaxLength);
        Assert.False(t.Timer.Armed);                                                                     // building it writes nothing

        var before = SettingsService.Canonical(s);
        editor.ExamplesList.SelectedIndex = 2;
        Assert.Equal(TextTemplateEditor.ExampleTemplates[1], s.ThumbnailTextTemplate);
        Assert.Equal(TextTemplateEditor.ExampleTemplates[1], editor.Box.Text);
        Assert.Equal(0, editor.ExamplesList.SelectedIndex);                                              // back to the heading
        Assert.True(t.Timer.Armed);
        t.Timer.Elapse();
        Assert.Contains("thumbnails", t.Calls);                                                          // every thumbnail composes again
        s.ThumbnailTextTemplate = "";
        Assert.Equal(before, SettingsService.Canonical(s));                                              // nothing else was written

        editor.Box.Text = new string('y', 300);                                                          // more than a person can type
        editor.Box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        Assert.Equal(new string('y', TextTemplate.MaxLength), s.ThumbnailTextTemplate);
        Assert.Equal(s.ThumbnailTextTemplate, editor.Box.Text);

        t.Timer.Elapse();
        editor.Box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));                            // unchanged: nothing to apply
        Assert.False(t.Timer.Armed);
        editor.Box.Text = "   ";
        editor.Box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        Assert.Equal("", s.ThumbnailTextTemplate);                                                       // blank is no template
        s.ThumbnailTextTemplate = "{label}";
        editor.Refresh();
        Assert.Equal("{label}", editor.Box.Text);
    });

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages_AndKeepTheTokensAsTyped()
    {
        var keys = new[] { "L.S.thumbs.text.template", "L.S.thumbs.text.template.Desc", "L.S.Opt.TemplateExamples",
            "L.Help.thumbs.text.template.Title", "L.Help.thumbs.text.template.Body" };
        NewKeys.InNineLanguages(keys);
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            // The five words are code, not language: a translation that changed one would build a template nothing reads.
            foreach (var key in new[] { "L.S.thumbs.text.template.Desc", "L.Help.thumbs.text.template.Body" })
                foreach (var token in new[] { "{name}", "{system}", "{timer}", "{label}", "{jumps}", "{week}" })
                    Assert.Contains(token, strings[key]);
            Assert.Equal(strings["L.S.thumbs.text.template"], strings["L.Help.thumbs.text.template.Title"]);
            Assert.Contains("120", strings["L.Help.thumbs.text.template.Body"]);                         // the length the code keeps
        }
    }
}
