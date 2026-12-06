using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Rectangle = System.Drawing.Rectangle;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P18 (Plan 21, Task 4): the layout as a picture of boxes and names. Everything here is arithmetic or
/// strings: the plan (what is drawn where), the places a saved layout has on these monitors, the editor's buttons up to
/// the point where the picture would be drawn. Drawing it is LayoutImageRenderTests' (a render class).</summary>
public class LayoutImagePlanTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static LayoutMonitor Monitor(int x, int y, int w, int h, bool primary = false, int taskbar = 0) =>
        new(new Rectangle(x, y, w, h), new Rectangle(x, y, w, h - taskbar), primary);

    private static readonly LayoutMonitor Single = Monitor(0, 0, 1920, 1080, primary: true);

    private static (string, Rectangle) Place(string name, int x, int y, int w, int h) => (name, new Rectangle(x, y, w, h));

    // ── Plan: scaling ─────────────────────────────────────────────────

    [Fact]
    public void Plan_ABigDesktop_IsScaledToTheLongestSide_AndEveryBoxStaysInsideItsMonitor()
    {
        var monitors = new[] { Monitor(0, 0, 3840, 2160, primary: true), Monitor(3840, 0, 3840, 2160) };
        var plan = LayoutImage.Plan(new[] { Place("Fixture A", 100, 100, 800, 450), Place("Fixture B", 4000, 300, 800, 450) }, monitors, false);

        Assert.Equal(LayoutImage.MaxSide + 2 * LayoutImage.Margin, plan.Width);                     // 7680 wide, longest
        Assert.True(plan.Height < plan.Width);
        Assert.Equal(2, plan.Monitors.Count);
        var (first, second) = (plan.Boxes[0].Rect, plan.Boxes[1].Rect);
        Assert.True(plan.Monitors[0].Rect.Contains(first), "box 1 left its monitor");
        Assert.True(plan.Monitors[1].Rect.Contains(second), "box 2 left its monitor");
        Assert.InRange((double)first.Width / first.Height, 1.74, 1.81);                              // the shape is kept
        Assert.True(second.X > first.X + 500, "the second monitor's box is not to the right");
    }

    [Fact]
    public void Plan_ASmallDesktop_IsNeverScaledUp()
    {
        var plan = LayoutImage.Plan(new[] { Place("Fixture A", 100, 100, 300, 200) }, new[] { Monitor(0, 0, 800, 600, primary: true) }, false);
        Assert.Equal(800 + 2 * LayoutImage.Margin, plan.Width);
        Assert.Equal(600 + 2 * LayoutImage.Margin, plan.Height);
        Assert.Equal(new Rectangle(LayoutImage.Margin + 100, LayoutImage.Margin + 100, 300, 200), plan.Boxes[0].Rect);   // 1 : 1
    }

    [Fact]
    public void Plan_AMonitorLeftOfTheOrigin_StartsAtTheMargin()
    {
        var monitors = new[] { Monitor(-1920, 0, 1920, 1080), Monitor(0, 0, 1920, 1080, primary: true) };
        var plan = LayoutImage.Plan(new[] { Place("Fixture A", -1900, 20, 400, 300) }, monitors, false);
        Assert.Equal(LayoutImage.Margin, plan.Monitors.Min(m => m.Rect.X));
        Assert.True(plan.Monitors[0].Rect.Contains(plan.Boxes[0].Rect));
    }

    [Fact]
    public void Plan_NumbersTheMonitors_InTheOrderTheLayoutCountsThem()
    {
        var plan = LayoutImage.Plan(Array.Empty<(string, Rectangle)>(), new[] { Monitor(1920, 0, 1920, 1080), Monitor(0, 0, 1920, 1080, primary: true) }, false);
        Assert.Equal(new[] { "1", "2" }, plan.Monitors.Select(m => m.Label));
        Assert.True(plan.Monitors[0].Rect.X > plan.Monitors[1].Rect.X, "monitor 1 is the one on the right here");
    }

    [Fact]
    public void Plan_NoMonitors_UsesTheBoxes_AndNothingAtAllIsNothing()
    {
        var some = LayoutImage.Plan(new[] { Place("Fixture A", 500, 500, 300, 200) }, Array.Empty<LayoutMonitor>(), false);
        Assert.True(some.Width > 0 && some.Boxes.Count == 1 && some.Monitors.Count == 0);

        var none = LayoutImage.Plan(Array.Empty<(string, Rectangle)>(), Array.Empty<LayoutMonitor>(), false);
        Assert.Equal((0, 0), (none.Width, none.Height));
        Assert.Empty(none.Boxes);
    }

    [Fact]
    public void Plan_ABoxOutsideEveryMonitor_IsLeftOut_AndTheOthersKeepTheirNumbers()
    {
        var rects = new[] { Place("Fixture A", 0, 0, 300, 200), Place("Fixture B", 90000, 90000, 300, 200), Place("Fixture C", 400, 0, 300, 200) };
        var plan = LayoutImage.Plan(rects, new[] { Single }, hideNames: true);
        Assert.Equal(new[] { "1", "3" }, plan.Boxes.Select(b => b.Label));                           // slot 2 is not on the picture
    }

    // ── Plan: names ───────────────────────────────────────────────────

    [Fact]
    public void Plan_ShowsTheNames_AndHidingThemDrawsSlotNumbersWithNoNameAnywhere()
    {
        var rects = new[] { Place("Fixture Alpha", 0, 0, 300, 200), Place("Fixture Beta", 400, 0, 300, 200) };
        var shown = LayoutImage.Plan(rects, new[] { Single }, hideNames: false);
        Assert.Equal(new[] { "Fixture Alpha", "Fixture Beta" }, shown.Boxes.Select(b => b.Label));
        Assert.False(shown.NamesHidden);

        var hidden = LayoutImage.Plan(rects, new[] { Single }, hideNames: true);
        Assert.Equal(new[] { "1", "2" }, hidden.Boxes.Select(b => b.Label));
        Assert.True(hidden.NamesHidden);
        Assert.DoesNotContain(hidden.Boxes.Concat(hidden.Monitors), b => b.Label.Contains("Fixture"));
    }

    [Fact]
    public void Plan_ANameIsCleanedAndCut_AndNeverUsedAsAFormat()
    {
        var long80 = new string('x', 80);
        var plan = LayoutImage.Plan(new[]
        {
            Place("Fixture {0}{1:N} %s", 0, 0, 100, 100),
            Place("Fix\u0007ture\r\nOne", 100, 0, 100, 100),
            Place(long80, 200, 0, 100, 100),
            Place("   ", 300, 0, 100, 100),
        }, new[] { Single }, false);
        Assert.Equal("Fixture {0}{1:N} %s", plan.Boxes[0].Label);                                    // literal text
        Assert.Equal("FixtureOne", plan.Boxes[1].Label);                                            // no control characters
        Assert.Equal(LayoutImage.MaxLabel, plan.Boxes[2].Label.Length);
        Assert.EndsWith("…", plan.Boxes[2].Label);
        Assert.Equal("4", plan.Boxes[3].Label);                                                     // nothing to show: the slot number
    }

    [Fact]
    public void Plan_AName_LosesLineSeparatorsAndBidiAndOtherFormatCharacters_SoItCannotReorderTheTextAroundIt()
    {
        string Label(string name) => LayoutImage.Plan(new[] { Place(name, 0, 0, 100, 100) }, new[] { Single }, false).Boxes[0].Label;
        Assert.Equal("Wall Alpha", Label("Wall\u2028 \u2029Alpha"));                                 // line and paragraph separators
        // The embeddings, overrides and isolates, and the left-to-right and right-to-left marks.
        Assert.Equal("Fixture Alpha", Label("\u202AFixture\u202B \u202DAlpha\u202E\u202C"));
        Assert.Equal("Fixture Alpha", Label("\u2066Fixture\u2067 \u2068Alpha\u2069\u200E\u200F"));
        Assert.Equal("Fixture АБ", Label("Fixture АБ"));                          // letters of other scripts stay
    }

    [Fact]
    public void Plan_ACutName_NeverSplitsASurrogatePair()
    {
        string Label(string name) => LayoutImage.Plan(new[] { Place(name, 0, 0, 100, 100) }, new[] { Single }, false).Boxes[0].Label;
        // 38 letters, then a pair that would straddle the cut after 39 characters.
        var label = Label(new string('x', 38) + "\U0001F600" + new string('y', 20));
        Assert.Equal(new string('x', 38) + "…", label);                                              // the whole pair went, not half of it
        Assert.True(label.Length <= LayoutImage.MaxLabel);
        Assert.All(label, c => Assert.False(char.IsSurrogate(c), "a surrogate half is left"));
        // A pair that ends before the cut is kept whole.
        var kept = Label(new string('x', 30) + "\U0001F600" + new string('y', 30));
        Assert.Contains("\U0001F600", kept);
        Assert.EndsWith("…", kept);
    }

    [Fact]
    public void FileStem_DropsWhatAFileNameCannotHold()
    {
        Assert.Equal("Wall ab", LayoutImage.FileStem("Wall a|b?"));
        Assert.Equal("layout", LayoutImage.FileStem("???"));
        Assert.Equal("layout", LayoutImage.FileStem(null));
        Assert.Equal("Wall", LayoutImage.FileStem("Wall."));
        Assert.Equal(80, LayoutImage.FileStem(new string('a', 300)).Length);
    }

    // ── Resolve: a saved layout on these monitors ─────────────────────

    private static LayoutPreset Preset(bool visibility, params LayoutSlot[] slots) =>
        new() { Name = "Wall", IncludesVisibility = visibility, Slots = slots.ToList() };

    private static LayoutSlot Slot(string name, int monitor, double fx, double fy, double fw, double fh, bool hidden = false) =>
        new() { Character = name, Monitor = monitor, Fx = fx, Fy = fy, Fw = fw, Fh = fh, Hidden = hidden };

    [Fact]
    public void Resolve_TheFractionsAreOfTheWorkArea_NotOfTheWholeMonitor()
    {
        var monitors = new[] { Monitor(0, 0, 1920, 1080, primary: true, taskbar: 40), Monitor(1920, 100, 2560, 1440) };
        var rects = LayoutImage.Resolve(Preset(false, Slot("Fixture A", 0, 0.5, 0.5, 0.25, 0.25), Slot("Fixture B", 1, 0.0, 0.0, 0.5, 0.5)), monitors);
        Assert.Equal(new Rectangle(960, 520, 480, 260), rects[0].Rect);                              // of 1920 x 1040
        Assert.Equal(new Rectangle(1920, 100, 1280, 720), rects[1].Rect);                            // second monitor's own origin
        Assert.Equal("Fixture A", rects[0].Name);
    }

    [Fact]
    public void Resolve_AMonitorThePcDoesNotHave_FallsBackToThePrimary()
    {
        var monitors = new[] { Monitor(0, 0, 1000, 800), Monitor(1000, 0, 2000, 1000, primary: true) };
        var rects = LayoutImage.Resolve(Preset(false, Slot("Fixture A", 7, 0.0, 0.0, 0.5, 0.5), Slot("Fixture B", -1, 0.5, 0.5, 0.25, 0.25)), monitors);
        Assert.Equal(new Rectangle(1000, 0, 1000, 500), rects[0].Rect);
        Assert.Equal(new Rectangle(2000, 500, 500, 250), rects[1].Rect);
    }

    [Fact]
    public void Resolve_AHiddenThumbnail_IsLeftOutOnlyWhereTheLayoutRemembersVisibility()
    {
        var slots = new[] { Slot("Fixture A", 0, 0.0, 0.0, 0.2, 0.2), Slot("Fixture B", 0, 0.3, 0.0, 0.2, 0.2, hidden: true) };
        Assert.Single(LayoutImage.Resolve(Preset(true, slots), new[] { Single }));
        Assert.Equal(2, LayoutImage.Resolve(Preset(false, slots), new[] { Single }).Count);          // an old layout has no visibility
    }

    [Fact]
    public void Resolve_ABoxIsAtLeastTheMinimumSize_AndKeptInsideItsWorkArea()
    {
        var rects = LayoutImage.Resolve(Preset(false, Slot("Fixture A", 0, 0.99, 0.99, 0.0, 0.0), Slot("Fixture B", 0, -2.0, -2.0, 0.1, 0.1)), new[] { Single });
        Assert.Equal(new Rectangle(1920 - 40, 1080 - 30, 40, 30), rects[0].Rect);
        Assert.Equal(new Rectangle(0, 0, 192, 108), rects[1].Rect);
    }

    [Fact]
    public void Resolve_NumbersFromAFile_CannotThrowOrEscapeTheWorkArea()
    {
        var rects = LayoutImage.Resolve(Preset(false,
            Slot("Fixture A", 0, double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.NaN),
            Slot("Fixture B", 0, 1e300, -1e300, 1e300, 1e300)), new[] { Single });
        Assert.Equal(2, rects.Count);
        Assert.All(rects, r => Assert.True(Single.WorkArea.Contains(r.Rect), r.Rect.ToString()));
    }

    [Fact]
    public void Resolve_NoMonitors_PlacesNothing() =>
        Assert.Empty(LayoutImage.Resolve(Preset(false, Slot("Fixture A", 0, 0, 0, 0.2, 0.2)), Array.Empty<LayoutMonitor>()));

    // ── The editor, up to the picture ─────────────────────────────────

    private LayoutPresetsEditor Editor(params LayoutSlot[] slots)
    {
        if (slots.Length > 0) new LayoutPresetService(_t.Service.ConfigDirectory).AddOrReplace(Preset(true, slots));
        var editor = new LayoutPresetsEditor(_t.Ctx) { Monitors = () => new[] { Single } };
        if (slots.Length > 0) editor.Select("Wall");
        return editor;
    }

    [Fact]
    public void ExportImage_WithNoLayoutPicked_AsksToPickOne_AndOpensNoDialog() => Sta.Run(() =>
    {
        var editor = Editor();
        editor.ExportImage();
        Assert.Equal(new[] { SettingsContext.Str("L.S.Presets.PickFirst") }, _t.Host.Toasts);
        Assert.Empty(_t.Host.SaveDefaults);
    });

    [Fact]
    public void ExportImage_ALayoutWithNothingToDraw_SaysSo_AndOpensNoDialog() => Sta.Run(() =>
    {
        var editor = Editor(Slot("Fixture A", 0, 0.1, 0.1, 0.2, 0.2, hidden: true));
        editor.ExportImage();
        Assert.Equal(new[] { SettingsContext.Str("L.S.Presets.ImageEmpty") }, _t.Host.Toasts);
        Assert.Empty(_t.Host.SaveDefaults);
    });

    [Fact]
    public void ExportImage_CancellingTheDialog_EncodesNothingAndSaysNothing() => Sta.Run(() =>
    {
        var editor = Editor(Slot("Fixture A", 0, 0.1, 0.1, 0.2, 0.2));
        int encoded = 0;
        editor.EncodeImage = _ => { encoded++; return new byte[] { 1 }; };
        _t.Host.SaveFileAnswer = null;
        editor.ExportImage();
        Assert.Single(_t.Host.SaveDefaults);
        Assert.Equal(0, encoded);                                                                   // the picture is drawn only once there is a place to put it
        Assert.Empty(_t.Host.Toasts);
    });

    [Fact]
    public void ExportImage_WritesTheChosenFile_AndLeavesNothingBesideIt() => Sta.Run(() =>
    {
        var editor = Editor(Slot("Fixture A", 0, 0.1, 0.1, 0.2, 0.2));
        using var target = new TempDir();
        var chosen = target.File("picture.png");
        File.WriteAllBytes(chosen, new byte[] { 9, 9, 9 });                                          // an older picture of that name is replaced
        editor.EncodeImage = _ => new byte[] { 1, 2, 3, 4 };
        _t.Host.SaveFileAnswer = chosen;
        editor.ExportImage();
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(chosen));
        Assert.Equal(new[] { chosen }, Directory.GetFileSystemEntries(target.Path));                // no temporary file is left
        Assert.Equal(new[] { string.Format(SettingsContext.Str("L.S.Presets.ImageSaved"), "picture.png") }, _t.Host.Toasts);
    });

    [Fact]
    public void ExportImage_WhateverFails_SaysItCouldNotSave_AndLeavesTheOldFileAndNoPartOne() => Sta.Run(() =>
    {
        var editor = Editor(Slot("Fixture A", 0, 0.1, 0.1, 0.2, 0.2));
        using var target = new TempDir();
        var chosen = target.File("picture.png");
        File.WriteAllBytes(chosen, new byte[] { 9, 9, 9 });
        _t.Host.SaveFileAnswer = chosen;
        var failed = SettingsContext.Str("L.S.Presets.ImageFailed");

        editor.EncodeImage = _ => throw new InvalidOperationException("the render device is gone");   // not an IO error
        editor.ExportImage();
        Assert.Equal(new[] { failed }, _t.Host.Toasts);
        Assert.Equal(new byte[] { 9, 9, 9 }, File.ReadAllBytes(chosen));                             // the old picture is untouched
        Assert.Equal(new[] { chosen }, Directory.GetFileSystemEntries(target.Path));

        var folder = target.File("a folder");                                                        // the move onto a folder fails after the temporary file was written
        Directory.CreateDirectory(folder);
        _t.Host.SaveFileAnswer = folder;
        editor.EncodeImage = _ => new byte[] { 1, 2, 3 };
        editor.ExportImage();
        Assert.Equal(new[] { failed, failed }, _t.Host.Toasts);
        Assert.Equal(new[] { chosen, folder }.OrderBy(x => x), Directory.GetFileSystemEntries(target.Path).OrderBy(x => x));   // no .tmp left behind
    });

    [Fact]
    public void ExportImage_OffersTheLayoutsNameAsPng_ButNeverWithNamesHidden() => Sta.Run(() =>
    {
        var editor = Editor(Slot("Fixture A", 0, 0.1, 0.1, 0.2, 0.2));
        editor.ExportImage();
        Assert.False(editor.HideNames);                                                             // not on by itself until streamer mode says so
        editor.HideNames = true;
        editor.ExportImage();
        Assert.Equal(new[] { "Wall.png", "layout.png" }, _t.Host.SaveDefaults);                     // the dialog is on the screen too
    });

    [Fact]
    public void ExportWallImage_WithNothingRunning_SaysThereAreNoThumbnails() => Sta.Run(() =>
    {
        var editor = Editor();
        editor.ExportWallImage();
        Assert.Equal(new[] { SettingsContext.Str("L.S.Presets.NoThumbnails") }, _t.Host.Toasts);
        Assert.Empty(_t.Host.SaveDefaults);
    });

    [Fact]
    public void ExportWallImage_UsesTheLiveLayout_AndOffersAPlainName() => Sta.Run(() =>
    {
        var editor = Editor();
        string? asked = null;
        editor.Capture = name => { asked = name; return Preset(true, Slot("Fixture A", 0, 0.1, 0.1, 0.2, 0.2)); };
        editor.ExportWallImage();
        Assert.NotNull(asked);                                                                      // the live wall was captured
        Assert.Equal(new[] { "layout.png" }, _t.Host.SaveDefaults);
    });

    // ── Strings and source ────────────────────────────────────────────

    [Fact]
    public void TheButtonsAndTheirTexts_AreInNineLanguages_AndTheHelpNamesThem()
    {
        var keys = new[] { "L.S.Presets.ExportImage", "L.S.Presets.WallImage", "L.S.Presets.HideNames", "L.S.Presets.ImageSaved", "L.S.Presets.ImageFailed", "L.S.Presets.ImageEmpty" };
        NewKeys.InNineLanguages(keys);
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.LoadLabels(language);                  // the help names a button by its label, without the "_"
            var help = strings["L.Help.thumbs.layout.presets.Body"];
            foreach (var key in keys.Take(3))
                Assert.True(help.Contains(strings[key], StringComparison.Ordinal), language + ": the help does not name '" + strings[key] + "'");
        }
    }

    [Fact]
    public void TheImageCodeNeverTouchesAClientsPixels_OrLogsAName()
    {
        var code = SourceText.Code("Services", "LayoutImage.cs") + SourceText.Code("Services", "LayoutImage.Wpf.cs");   // the pure half and the drawing
        foreach (var banned in new[] { "Dwm", "CopyFromScreen", "PrintWindow", "BitBlt", "GraphicsCapture", "ThumbnailWindow", "ThumbnailManager", "ErrorLog", "Debug.", "Console." })
            Assert.DoesNotContain(banned, code);
        var editor = SourceText.Code("SettingsUi", "Pages", "Thumbnails", "LayoutPresetsEditor.cs");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(editor, "WriteAllBytes"));        // one file, beside the one the user chose ...
        Assert.Contains("File.WriteAllBytes(temp, bytes);", editor);
        Assert.Contains("File.Move(temp, file, overwrite: true);", editor);                          // ... moved over it
        Assert.Contains("var temp = file + \".\"", editor);
    }
}
