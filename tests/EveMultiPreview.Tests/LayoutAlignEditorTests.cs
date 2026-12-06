using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;
using Button = System.Windows.Controls.Button;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #36: Thumbnails › Layout &amp; screens › Align, distribute and nudge. The tick list is the running characters;
/// the buttons are greyed out until enough are ticked; each click is one ThumbnailManager.ApplyAlign. The thumbnails are made
/// headless and never shown, far off-screen (DragAllTests).</summary>
public class LayoutAlignEditorTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo", C = "Fixture Charlie";
    private static readonly System.IntPtr WindowA = (System.IntPtr)2001, WindowB = (System.IntPtr)2002, WindowC = (System.IntPtr)2003;
    private static readonly string[] Languages = { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" };

    private static readonly AlignOp[] Operations =
    {
        AlignOp.Left, AlignOp.Right, AlignOp.Top, AlignOp.Bottom, AlignOp.DistributeH, AlignOp.DistributeV, AlignOp.MatchWidth, AlignOp.MatchHeight,
    };

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;

    private static ThumbnailWindow Thumb(System.IntPtr hwnd, string who, int x, int y)
    {
        var thumb = new ThumbnailWindow();
        thumb.Initialize(hwnd, who, 200, 120, x, y);
        return thumb;
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    private static int UndoSteps(ThumbnailManager manager) => Field<IList>(manager, "_layoutUndo").Count;

    private static (int X, int Y) At(ThumbnailWindow t) => ((int)t.Left, (int)t.Top);

    /// <summary>Three running characters (their windows stand far off-screen) and a settings context that holds their manager.</summary>
    private static void Run(System.Action<LayoutAlignEditor, ThumbnailManager, ThumbnailWindow, ThumbnailWindow, ThumbnailWindow, TestSettings> body) => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var manager = new ThumbnailManager(new WindowDiscoveryService(), t.Service);
        using var a = Thumb(WindowA, A, -20000, -20000);
        using var b = Thumb(WindowB, B, -19000, -18000);
        using var c = Thumb(WindowC, C, -19500, -19000);
        try
        {
            var mains = Field<ConcurrentDictionary<System.IntPtr, ThumbnailWindow>>(manager, "_thumbnails");
            mains[WindowA] = a; mains[WindowB] = b; mains[WindowC] = c;
            var ctx = new SettingsContext(t.Service, t.Applier, new AppServices { Thumbnails = manager }, t.Host);
            body(new LayoutAlignEditor(ctx), manager, a, b, c, t);
        }
        finally { t.Service.Dispose(); }
    });

    private static EditorItem Editor() => SettingsRegistry.Items.OfType<EditorItem>().Single(e => e.Id == "thumbs.layout.align");

    // ── the list and the greyed-out buttons ──────────────────────────────

    [Fact]
    public void WithoutThumbnails_TheListIsEmpty_EveryButtonIsGreyedOut_AndNothingThrows() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var editor = new LayoutAlignEditor(t.Ctx);            // a settings window opened without the app: no ThumbnailManager
        Assert.Empty(editor.Listed);
        Assert.All(Operations, op => Assert.False(editor.ButtonFor(op).IsEnabled));
        Assert.All(editor.NudgeButtons, b => Assert.False(b.IsEnabled));
        editor.TickAll();
        editor.Run(AlignOp.Left);
        editor.Run(AlignOp.Nudge, 1, 0);
        Assert.Empty(editor.Ticked);
    });

    [Fact]
    public void TheListIsTheRunningCharacters_Sorted_AndAButtonWaitsForEnoughTicks() => Run((editor, manager, a, b, c, t) =>
    {
        Assert.Equal(new[] { A, B, C }, editor.Listed);

        Assert.All(Operations, op => Assert.False(editor.ButtonFor(op).IsEnabled));          // nothing ticked
        Assert.All(editor.NudgeButtons, n => Assert.False(n.IsEnabled));

        editor.Tick(A, true);                                                                // one: only the nudge
        Assert.All(editor.NudgeButtons, n => Assert.True(n.IsEnabled));
        Assert.All(Operations, op => Assert.False(editor.ButtonFor(op).IsEnabled));

        editor.Tick(B, true);                                                                // two: align and match, not spacing
        foreach (var op in new[] { AlignOp.Left, AlignOp.Right, AlignOp.Top, AlignOp.Bottom, AlignOp.MatchWidth, AlignOp.MatchHeight })
            Assert.True(editor.ButtonFor(op).IsEnabled, op.ToString());
        Assert.False(editor.ButtonFor(AlignOp.DistributeH).IsEnabled);
        Assert.False(editor.ButtonFor(AlignOp.DistributeV).IsEnabled);

        editor.Tick(C, true);                                                                // three: all
        Assert.All(Operations, op => Assert.True(editor.ButtonFor(op).IsEnabled, op.ToString()));

        editor.ClearTicks();
        Assert.All(Operations, op => Assert.False(editor.ButtonFor(op).IsEnabled));
    });

    [Fact]
    public void TheTicksKeepTheirOrder_TickAllAndUntickAllWork_AndAnUnknownNameCannotBeTicked() => Run((editor, manager, a, b, c, t) =>
    {
        editor.Tick(C, true);
        editor.Tick(A, true);
        Assert.Equal(new[] { C, A }, editor.Ticked);                                          // the order they were ticked
        editor.Tick("Fixture Nobody", true);
        Assert.Equal(new[] { C, A }, editor.Ticked);
        editor.Tick(C, false);
        editor.Tick(C, true);
        Assert.Equal(new[] { A, C }, editor.Ticked);                                          // ticked again: last now

        editor.TickAll();
        Assert.Equal(3, editor.Ticked.Count);
        Assert.Equal(new[] { A, C, B }, editor.Ticked);
        editor.ClearTicks();
        Assert.Empty(editor.Ticked);
    });

    [Fact]
    public void ACharacterWhoseThumbnailIsGone_LeavesTheListAndTheTicks() => Run((editor, manager, a, b, c, t) =>
    {
        editor.TickAll();
        Assert.True(editor.ButtonFor(AlignOp.DistributeH).IsEnabled);

        Field<ConcurrentDictionary<System.IntPtr, ThumbnailWindow>>(manager, "_thumbnails").TryRemove(WindowB, out _);
        editor.Refresh();

        Assert.Equal(new[] { A, C }, editor.Listed);
        Assert.Equal(new[] { A, C }, editor.Ticked);
        Assert.False(editor.ButtonFor(AlignOp.DistributeH).IsEnabled);                       // two are left: spacing needs three
        Assert.True(editor.ButtonFor(AlignOp.Left).IsEnabled);
    });

    // ── the buttons do the work ──────────────────────────────────────────

    [Fact]
    public void AClickOnMatchWidth_RunsOneUndoStep_AndCopiesTheWidthOfTheFirstTickedNotTheFirstListed() => Run((editor, manager, a, b, c, t) =>
    {
        b.Resize(300, 90);
        editor.Tick(B, true);
        editor.Tick(A, true);

        Click(editor.ButtonFor(AlignOp.MatchWidth));

        Assert.Equal(300, (int)a.Width);                                                     // A took B's width: B was ticked first
        Assert.Equal(300, (int)b.Width);
        Assert.Equal(200, (int)c.Width);                                                     // C was not ticked
        Assert.Equal(1, UndoSteps(manager));
    });

    [Fact]
    public void AClickOnAGreyedOutButton_DoesNothing() => Run((editor, manager, a, b, c, t) =>
    {
        editor.Tick(A, true);                                                                // one ticked: Align left is greyed out
        var before = At(a);
        Click(editor.ButtonFor(AlignOp.Left));
        Click(editor.ButtonFor(AlignOp.DistributeH));
        Assert.Equal(0, UndoSteps(manager));
        Assert.Equal(before, At(a));
    });

    [Fact]
    public void TheEightArrowButtons_NudgeBy1And10InTheirDirections() => Run((editor, manager, a, b, c, t) =>
    {
        editor.Tick(A, true);
        var arrows = editor.NudgeButtons;
        Assert.Equal(8, arrows.Count);

        // The first move pulls the far-off thumbnail onto a screen, at its corner; the next two step away from it, so that
        // no later move runs into the screen edge. Then every button must move the thumbnail by exactly its own step.
        Click(arrows[5]);                                                                    // 10 px right: lands in the corner
        Click(arrows[5]);                                                                    // 10 px right again
        Click(arrows[7]);                                                                    // 10 px down
        var expected = new[] { (-1, 0), (1, 0), (0, -1), (0, 1), (-10, 0), (10, 0), (0, -10), (0, 10) };
        for (int i = 0; i < arrows.Count; i++)
        {
            var before = At(a);
            Click(arrows[i]);
            Assert.Equal((before.X + expected[i].Item1, before.Y + expected[i].Item2), At(a));
        }
    });

    [Fact]
    public void ANudge_SavesThePlace_AndIsOneUndoStepEachTime() => Run((editor, manager, a, b, c, t) =>
    {
        editor.Tick(A, true);
        Click(editor.NudgeButtons[1]);
        Click(editor.NudgeButtons[1]);
        Assert.Equal(2, UndoSteps(manager));
        Assert.Equal((int)a.Left, (int)t.Service.GetThumbnailPosition(A)!.X);
    });

    // ── registry, help and words ─────────────────────────────────────────

    [Fact]
    public void TheEditor_IsOnTheLayoutPage_BetweenTheSavedLayoutsAndUndo_AndOwnsNoSetting()
    {
        Assert.Equal(ThumbnailsPages.LayoutId, SettingsRegistry.PageOf("thumbs.layout.align")!.Id);
        var sections = SettingsRegistry.Page(ThumbnailsPages.LayoutId)!.Sections.Select(s => s.Id).ToList();
        Assert.True(sections.IndexOf("thumbs.layout.saved") < sections.IndexOf("thumbs.layout.align"));
        Assert.True(sections.IndexOf("thumbs.layout.align") < sections.IndexOf("thumbs.layout.undo"));
        Assert.Empty(Editor().Binds);                                                        // no new settings key
        Assert.Empty(Editor().Replaces);
        var help = HelpTopics.All.Single(h => h.PageId == ThumbnailsPages.LayoutId && h.Id == "align");
        Assert.Equal(new[] { "thumbs.layout.align" }, help.SettingIds);
    }

    private static readonly string[] AllKeys =
    {
        "L.S.Sec.thumbs.layout.align", "L.S.thumbs.layout.align", "L.S.thumbs.layout.align.Desc",
        "L.S.Act.thumbs.layout.alignLeft", "L.S.Act.thumbs.layout.alignRight", "L.S.Act.thumbs.layout.alignTop", "L.S.Act.thumbs.layout.alignBottom",
        "L.S.Act.thumbs.layout.distributeH", "L.S.Act.thumbs.layout.distributeV", "L.S.Act.thumbs.layout.matchWidth", "L.S.Act.thumbs.layout.matchHeight",
        "L.S.Align.Pick", "L.S.Align.None", "L.S.Align.Ticked", "L.S.Align.Hint", "L.S.Align.All", "L.S.Align.Clear",
        "L.S.Align.Nudge1", "L.S.Align.Nudge10", "L.S.Align.NudgeLeft", "L.S.Align.NudgeRight", "L.S.Align.NudgeUp", "L.S.Align.NudgeDown",
        "L.Help.thumbs.layout.align.Title", "L.Help.thumbs.layout.align.Body",
    };

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages() => NewKeys.InNineLanguages(AllKeys);

    [Fact]
    public void ThePlaceholders_AreTheSameInEveryLanguage()
    {
        foreach (var language in Languages)
        {
            var s = TestStrings.Load(language);
            foreach (var key in new[] { "L.S.Align.Ticked", "L.S.Align.NudgeLeft", "L.S.Align.NudgeRight", "L.S.Align.NudgeUp", "L.S.Align.NudgeDown" })
                Assert.Contains("{0}", s[key]);
            foreach (var key in AllKeys.Except(new[] { "L.S.Align.Ticked", "L.S.Align.NudgeLeft", "L.S.Align.NudgeRight", "L.S.Align.NudgeUp", "L.S.Align.NudgeDown" }))
                Assert.DoesNotContain("{", s[key]);
        }
    }

    /// <summary>The help names every button as the window shows it, in every language (the label in bold).</summary>
    [Fact]
    public void TheHelp_NamesEveryButtonByItsOwnLabel_InNineLanguages()
    {
        foreach (var language in Languages)
        {
            var s = TestStrings.LoadLabels(language);
            foreach (var key in AllKeys.Where(k => k.StartsWith("L.S.Act.thumbs.layout.align") || k.StartsWith("L.S.Act.thumbs.layout.distribute") || k.StartsWith("L.S.Act.thumbs.layout.match")))
                Assert.True(s["L.Help.thumbs.layout.align.Body"].Contains("**" + s[key] + "**", System.StringComparison.Ordinal), language + ": " + key);
            // and the setting that makes Match keep each shape, by the label it has on the Appearance page
            Assert.Contains("**" + s["L.S.thumbs.appearance.lockAspect"] + "**", s["L.Help.thumbs.layout.align.Body"]);
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("ja")]
    [InlineData("ru")]
    [InlineData("zh")]
    public void TheEditor_ShowsTheCatalogsWords_WithNoRawKeys_AndNamesTheArrowsForAScreenReader(string language) => Run((editor, manager, a, b, c, t) =>
    {
        using var words = new SurfaceHarness(SurfaceHarness.Catalog(language), fontLanguage: language == "en" ? null : language);
        var fresh = new LayoutAlignEditor(new SettingsContext(t.Service, t.Applier, new AppServices { Thumbnails = manager }, t.Host));
        words.Lay(fresh);
        fresh.Tick(A, true);

        Assert.Empty(SurfaceHarness.RawKeys(fresh));
        var texts = SurfaceHarness.Texts(fresh).Select(x => x.Text).ToList();
        foreach (var key in new[] { "L.S.Act.thumbs.layout.alignLeft", "L.S.Act.thumbs.layout.distributeV", "L.S.Act.thumbs.layout.matchHeight", "L.S.Align.Pick", "L.S.Align.Hint" })
            Assert.Contains(AccessKeys.Strip(words.Strings[key]), texts);                  // a button's label is shown without its "_"
        Assert.Contains(string.Format(CultureInfo.CurrentCulture, words.Strings["L.S.Align.Ticked"], 1), texts);

        var names = fresh.NudgeButtons.Select(n => AutomationProperties.GetName(n)).ToList();
        Assert.Equal(8, names.Distinct().Count());                                           // no two arrows share a name
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, words.Strings["L.S.Align.NudgeRight"], 10), names[5]);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, words.Strings["L.S.Align.NudgeUp"], 1), names[2]);
    });
}
