using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #12: Copy as code, Paste a code…, Copy look as code and New profile from a code…, and the remap dialog in
/// the player's language. The clipboard is a recorder handed to the editors; nothing here touches the real one.</summary>
public class ShareCodeUiTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;
    private LayoutPresetService Library() => new(_t.Service.ConfigDirectory);

    private static LayoutPreset Wall(string name = "Wall") => new()
    {
        Name = name,
        Slots = { new LayoutSlot { Character = "Fixture Alpha", Fx = 0.1, Fy = 0.2, Fw = 0.3, Fh = 0.2 } },
    };

    [Fact]
    public void CopyAsCode_PutsTheSelectedLayoutOnTheClipboard_AndWritesNothing() => Sta.Run(() =>
    {
        Library().AddOrReplace(Wall());
        string? copied = null;
        var editor = new LayoutPresetsEditor(_t.Ctx) { CopyText = text => { copied = text; return true; } };
        editor.Select("Wall");
        editor.CopyCode();
        Assert.StartsWith(ShareCode.LayoutPrefix, copied);
        Assert.Equal("Wall", ShareCode.ReadLayout(copied).Value!.Name);
        Assert.Single(_t.Host.Toasts);
        editor.CopyText = _ => false;
        editor.CopyCode();
        Assert.Equal(SettingsContext.Str("L.S.Presets.CodeCopyFailed"), _t.Host.Toasts[^1]);
        Assert.False(_t.Timer.Armed);
    });

    /// <summary>A layout of <paramref name="slots"/> places with long, unlike names: a code packs them, so the length
    /// follows how unlike they are. 52 places make a code of about 1,935 characters (checked by the test using it).</summary>
    private static LayoutPreset Crowd(int slots)
    {
        var random = new Random(8);
        var preset = new LayoutPreset { Name = "Wall" };
        for (int i = 0; i < slots; i++)
        {
            var name = new string(Enumerable.Range(0, random.Next(10, 21)).Select(_ => (char)('a' + random.Next(26))).ToArray());
            preset.Slots.Add(new LayoutSlot
            {
                Character = "Fixture " + name, Monitor = random.Next(3),
                Fx = Math.Round(random.NextDouble() * 0.7, 4), Fy = Math.Round(random.NextDouble() * 0.7, 4),
                Fw = Math.Round(0.1 + random.NextDouble() * 0.2, 4), Fh = Math.Round(0.1 + random.NextDouble() * 0.2, 4),
            });
        }
        return preset;
    }

    /// <summary>P128: a code over one Discord message's limit says so after the copy, instead of "Paste it in Discord".
    /// Guard: with the old CopyCode the toast is CodeCopied.</summary>
    [Fact]
    public void ACodeOverDiscordsLimit_SaysSo_AfterTheCopy() => Sta.Run(() =>
    {
        var preset = Crowd(52);
        var length = ShareCode.Layout(preset)!.Length;
        Assert.True(length > ShareCode.DiscordSafeLength, "the layout in this test must be over the limit: " + length);
        Library().AddOrReplace(preset);
        var editor = new LayoutPresetsEditor(_t.Ctx) { CopyText = _ => true };
        editor.Select("Wall");
        editor.CopyCode();
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Presets.CodeLong"), "Wall", length), _t.Host.Toasts[^1]);
        Assert.NotEqual(string.Format(SettingsContext.Str("L.S.Presets.CodeCopied"), "Wall", length), _t.Host.Toasts[^1]);
    });

    [Fact]
    public void ACodeUnderTheLimit_SaysTheUsualThing() => Sta.Run(() =>
    {
        Library().AddOrReplace(Wall());
        var editor = new LayoutPresetsEditor(_t.Ctx) { CopyText = _ => true };
        editor.Select("Wall");
        editor.CopyCode();
        var length = ShareCode.Layout(Wall())!.Length;
        Assert.True(length <= ShareCode.DiscordSafeLength);
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Presets.CodeCopied"), "Wall", length), _t.Host.Toasts[^1]);
    });

    /// <summary>A copy that failed says so whatever the length: "on the clipboard" would be false.</summary>
    [Fact]
    public void ACopyThatFailed_SaysSoWhateverTheLength() => Sta.Run(() =>
    {
        Library().AddOrReplace(Crowd(52));
        var editor = new LayoutPresetsEditor(_t.Ctx) { CopyText = _ => false };
        editor.Select("Wall");
        editor.CopyCode();
        Assert.Equal(SettingsContext.Str("L.S.Presets.CodeCopyFailed"), _t.Host.Toasts[^1]);
    });

    /// <summary>P129: Remap and apply, opened after Paste a code, can be cancelled; the paste then says what to do next, as
    /// it does with no client running. The dialog cannot be reached from a test (FakeHost.DialogOwner is null and no client
    /// runs), so the cancel path is covered by this text pin only.</summary>
    [Fact]
    public void PasteCode_ToastsWhenTheRemapWasNotApplied()
    {
        var presets = SourceText.Code("SettingsUi", "Pages", "Thumbnails", "LayoutPresetsEditor.cs");
        var paste = presets[presets.IndexOf("public void PasteCode()", StringComparison.Ordinal)..];
        paste = paste[..paste.IndexOf("\n    }", StringComparison.Ordinal)];
        int none = paste.IndexOf("CharacterDirectory.Running(_ctx).Count == 0", StringComparison.Ordinal);
        int run = paste.IndexOf("RunRemap()", none, StringComparison.Ordinal);
        Assert.True(none > 0 && run > none, "PasteCode must run RunRemap() after the no-clients check");
        Assert.True(paste.IndexOf("L.S.Presets.CodeAdded", run, StringComparison.Ordinal) > run, "a remap that was not applied must say CodeAdded");
        Assert.Contains("public void Remap() => RunRemap();", presets);
        Assert.Contains("private bool RunRemap()", presets);
    }

    [Fact]
    public void PastingACode_AddsTheLayout_AsksBeforeReplacing_AndWithoutClientsSaysWhatNext() => Sta.Run(() =>
    {
        var code = ShareCode.Layout(Wall())!;
        var editor = new LayoutPresetsEditor(_t.Ctx);
        _t.Host.TextAnswer = "```" + code + "```";
        editor.PasteCode();
        Assert.Equal(new[] { "Wall" }, editor.Names);
        Assert.Equal("Wall", editor.Selected);
        Assert.False(Library().Get("Wall")!.IncludesVisibility);
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Presets.CodeAdded"), "Wall"), _t.Host.Toasts[^1]);
        _t.Host.ConfirmAnswer = false;
        editor.PasteCode();
        Assert.Single(_t.Host.Confirms);                                                    // the same name: asked, and kept
        _t.Host.TextAnswer = "hello";
        editor.PasteCode();
        Assert.Equal(SettingsContext.Str(ShareCode.NotACode), _t.Host.Toasts[^1]);
        _t.Host.TextAnswer = ShareCode.Look(new Profile());
        editor.PasteCode();
        Assert.Equal(SettingsContext.Str(ShareCode.IsLook), _t.Host.Toasts[^1]);
        Assert.Single(Library().Names);
    });

    [Fact]
    public void ALookCode_MakesANewProfile_ACopyOfThisOneWithThatLook() => Sta.Run(() =>
    {
        var current = S.Profiles["Default"];
        current.Hotkeys["Fixture Alpha"] = new HotkeyBinding { Key = "F1" };
        current.AutoSelectCharacters = "Fixture Alpha";
        var code = ShareCode.Look(new Profile { ThumbnailOpacity = 180, ThumbnailTextColor = "#00FF00", ShowAllColoredBorders = true });
        _t.Host.TextAnswers.Enqueue(code);
        _t.Host.TextAnswers.Enqueue("Shared");
        ProfileActions.FromCodeInteractive(_t.Ctx);
        Assert.Equal("Shared", S.LastUsedProfile);
        var made = S.Profiles["Shared"];
        Assert.Equal((180, "#00FF00", true), (made.ThumbnailOpacity, made.ThumbnailTextColor, made.ShowAllColoredBorders));
        Assert.Equal("F1", made.Hotkeys["Fixture Alpha"].Key);                              // the rest is the current profile's
        Assert.Equal("", made.AutoSelectCharacters);                                        // its own characters: none yet
        Assert.Equal(new Profile().ThumbnailOpacity, current.ThumbnailOpacity);             // nothing overwritten
    });

    [Fact]
    public void ABadLookCode_OrACancelledName_MakesNoProfile() => Sta.Run(() =>
    {
        _t.Host.TextAnswers.Enqueue("EMP-P1:!!!");
        ProfileActions.FromCodeInteractive(_t.Ctx);
        Assert.Equal(SettingsContext.Str(ShareCode.Damaged), _t.Host.Toasts.Single());
        _t.Host.TextAnswers.Enqueue(ShareCode.Look(new Profile()));
        _t.Host.TextAnswers.Enqueue(null);                                                 // the name box cancelled
        ProfileActions.FromCodeInteractive(_t.Ctx);
        Assert.Equal(new[] { "Default" }, S.Profiles.Keys);
    });

    [Fact]
    public void CopyLookAsCode_CopiesTheCurrentProfilesLook()
    {
        S.Profiles["Default"].ThumbnailOpacity = 150;
        string? copied = null;
        ProfileActions.CopyLookCode(_t.Ctx, text => { copied = text; return true; });
        var copy = new Profile();
        ShareCode.ReadLook(copied).Value!.ApplyTo(copy);
        Assert.Equal(150, copy.ThumbnailOpacity);
        Assert.Single(_t.Host.Toasts);
    }

    [Fact]
    public void TheEditors_UseTheClipboardOnlyThroughTheirSeam_AndPastingOpensRemap()
    {
        var presets = SourceText.Code("SettingsUi", "Pages", "Thumbnails", "LayoutPresetsEditor.cs");
        Assert.Contains("(CopyText ?? ClipboardText.Set)(code)", presets);
        var paste = presets[presets.IndexOf("public void PasteCode()", StringComparison.Ordinal)..];
        paste = paste[..paste.IndexOf("\n    }", StringComparison.Ordinal)];
        int none = paste.IndexOf("CharacterDirectory.Running(_ctx).Count == 0", StringComparison.Ordinal);
        Assert.True(none > 0 && paste.IndexOf("Remap();", StringComparison.Ordinal) > none);
        Assert.Contains("ProfileActions.CopyLookCode(_ctx, CopyText ?? ClipboardText.Set)", SourceText.Code("SettingsUi", "Pages", "ProfileEditor.cs"));
    }

    /// <summary>Pre-existing bug (a): the remap dialog spoke English only, and told "skip" by its English text.</summary>
    [Fact]
    public void TheRemapDialog_SpeaksThePlayersLanguage_AndSkipsByPlace() => Sta.Run(() =>
    {
        var de = TestStrings.Load("de");
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("de"));
        var dialog = h.Show(new LayoutRemapDialog(null!, new List<LayoutSlot> { new() { Character = "" } }, new[] { "Fixture Alpha" }));
        Assert.Equal(de["L.Remap.Title"], dialog.Title);
        Assert.NotEqual(TestStrings.English()["L.Remap.Title"], dialog.Title);
        Assert.Equal(de["L.Remap.Skip"], dialog.Lists[0].Items[0]);
        var code = SourceText.Code("Views", "LayoutRemapDialog.cs");
        Assert.DoesNotContain("!= \"(skip)\"", code);
        Assert.Contains("_combos[i].SelectedIndex > 0", code);
    });

    // ── IDEAS P123: a whole-profile code that carries characters ─────────────

    /// <summary>A code of a profile that knows Alpha (a place and a colour) and Bravo (a place).</summary>
    private static string CodeWithCharacters()
    {
        var s = new AppSettings();
        var p = new Profile { ThumbnailOpacity = 170 };
        p.ThumbnailPositions["Fixture Alpha"] = new ThumbnailRect { X = 11, Y = 22, Width = 320, Height = 180 };
        p.ThumbnailPositions["Fixture Bravo"] = new ThumbnailRect { X = 400, Y = 22, Width = 320, Height = 180 };
        p.CustomColors["Fixture Alpha"] = new CustomColorEntry { Border = "0xe36a0d", Text = "FAC57A", InactiveBorder = "505050" };
        return ShareCode.WithCharacters(s, p)!;
    }

    [Fact]
    public void CopyProfileCode_PutsTheCurrentProfileAndItsCharactersOnTheClipboard() => Sta.Run(() =>
    {
        S.Profiles["Default"].ThumbnailPositions["Fixture Alpha"] = new ThumbnailRect { X = 1, Y = 2, Width = 3, Height = 4 };
        S.Profiles["Default"].Hotkeys["Fixture Alpha"] = new HotkeyBinding { Key = "F9" };
        string? copied = null;
        ProfileActions.CopyProfileCode(_t.Ctx, text => { copied = text; return true; });
        Assert.StartsWith(ShareCode.ProfilePrefix, copied);
        Assert.Equal(new[] { "Fixture Alpha" }, ShareCode.ReadWithCharacters(copied).Value!.Characters);
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Profile.ProfileCopied"), "Default"), _t.Host.Toasts.Single());
        ProfileActions.CopyProfileCode(_t.Ctx, _ => false);
        Assert.Equal(SettingsContext.Str("L.S.Presets.CodeCopyFailed"), _t.Host.Toasts[^1]);
        // A profile of more characters than a code holds says so and copies nothing.
        for (int i = 0; i <= ProfileCode.MaxCharacters; i++) S.Profiles["Default"].ThumbnailVisibility["Fixture " + i] = 1;
        int calls = 0;
        ProfileActions.CopyProfileCode(_t.Ctx, _ => { calls++; return true; });
        Assert.Equal(0, calls);
        Assert.Equal(SettingsContext.Str("L.S.Profile.CodeTooBig"), _t.Host.Toasts[^1]);
    });

    /// <summary>The receiver pastes into a stock TextBox that takes 32,767 characters: a profile whose code would pass the
    /// maker's ceiling (32,000) is refused at the copy, with no clipboard write; the largest one that fits copies.</summary>
    [Fact]
    public void AProfileTooBusyForOneCode_IsRefusedAtTheCopy_WithNoClipboardWrite() => Sta.Run(() =>
    {
        void Use((AppSettings S, Profile P) busy)
        {
            S.Profiles["Default"] = busy.P;
            S.ThumbnailAnnotations = busy.S.ThumbnailAnnotations;
        }
        int writes = 0;
        string? copied = null;
        Use(ProfileCodeTests.Busy(59, 7));
        ProfileActions.CopyProfileCode(_t.Ctx, text => { writes++; return true; });
        Assert.Equal(0, writes);
        Assert.Equal(SettingsContext.Str("L.S.Profile.CodeTooBig"), _t.Host.Toasts.Single());
        Use(ProfileCodeTests.Busy(58, 7));
        ProfileActions.CopyProfileCode(_t.Ctx, text => { writes++; copied = text; return true; });
        Assert.Equal(1, writes);
        Assert.InRange(copied!.Length, 31_000, ShareCode.MaxProfileCodeToMake);
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Profile.ProfileCopiedLong"), "Default", copied.Length), _t.Host.Toasts[^1]);
        Assert.Equal("", ShareCode.ReadWithCharacters(copied).ErrorKey);
    });

    [Fact]
    public void ACodeWithCharacters_MakesANewProfile_ByTheMappingTheMakerChose() => Sta.Run(() =>
    {
        var current = S.Profiles["Default"];
        current.Hotkeys["Fixture Zulu"] = new HotkeyBinding { Key = "F1" };
        current.ThumbnailPositions["Fixture Zulu"] = new ThumbnailRect { X = 1, Y = 1, Width = 1, Height = 1 };
        IReadOnlyList<string>? asked = null, local = null;
        _t.Host.TextAnswers.Enqueue("```" + CodeWithCharacters() + "```");
        _t.Host.TextAnswers.Enqueue("Shared");
        ProfileActions.FromCodeInteractive(_t.Ctx, (codes, mine) =>
        {
            asked = codes; local = mine;
            return new Dictionary<int, string> { [0] = "Fixture Zulu" };                          // Alpha is Zulu here; Bravo is skipped
        });
        Assert.Equal(new[] { "Fixture Alpha", "Fixture Bravo" }, asked);
        Assert.Contains("Fixture Zulu", local!);
        Assert.Equal("Shared", S.LastUsedProfile);
        var made = S.Profiles["Shared"];
        Assert.Equal(170, made.ThumbnailOpacity);
        Assert.Equal(11, made.ThumbnailPositions["Fixture Zulu"].X);                              // the code's place, under the local name
        Assert.Equal("0xe36a0d", made.CustomColors["Fixture Zulu"].Border);
        Assert.Equal(new[] { "Fixture Zulu" }, made.ThumbnailPositions.Keys);                     // Bravo skipped
        Assert.Equal("F1", made.Hotkeys["Fixture Zulu"].Key);                                      // the copy's own key stays; the code binds none
        Assert.Equal(1, current.ThumbnailPositions["Fixture Zulu"].X);                            // nothing overwritten
        Assert.Equal(new Profile().ThumbnailOpacity, current.ThumbnailOpacity);
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Profile.FromCodeDoneCharacters"), "Shared", 1), _t.Host.Toasts[^1]);
        Assert.Contains("applied", _t.Calls);
    });

    /// <summary>The safe default: cancelling (or closing, or Esc) the mapping, or a dialog that cannot open, makes no profile
    /// and changes and applies nothing.</summary>
    [Fact]
    public void CancellingTheMapping_MakesNoProfile_AppliesNothing_AndSaysNothing() => Sta.Run(() =>
    {
        var before = System.Text.Json.JsonSerializer.Serialize(S.Profiles["Default"]);
        int calls = _t.Calls.Count;
        _t.Host.TextAnswers.Enqueue(CodeWithCharacters());
        _t.Host.TextAnswers.Enqueue("Shared");
        ProfileActions.FromCodeInteractive(_t.Ctx, (_, _) => null);
        Assert.Equal(new[] { "Default" }, S.Profiles.Keys);
        Assert.Equal("Default", S.LastUsedProfile);
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(S.Profiles["Default"]));
        Assert.Equal(calls, _t.Calls.Count);
        Assert.Empty(_t.Host.Toasts);
        Assert.Equal(0, _t.Host.Reloads);
        // The real dialog needs a window to belong to: in a settings window opened without one, the answer is "nothing".
        _t.Host.TextAnswers.Enqueue(CodeWithCharacters());
        _t.Host.TextAnswers.Enqueue("Shared");
        ProfileActions.FromCodeInteractive(_t.Ctx);
        Assert.Equal(new[] { "Default" }, S.Profiles.Keys);
        Assert.Equal(calls, _t.Calls.Count);
    });

    [Fact]
    public void ATakenNameOrADamagedOrOtherKindOfCode_IsRefusedBeforeTheMappingIsAsked() => Sta.Run(() =>
    {
        int asked = 0;
        Dictionary<int, string>? Map(IReadOnlyList<string> _, IReadOnlyList<string> __) { asked++; return new(); }
        _t.Host.TextAnswers.Enqueue(CodeWithCharacters());
        _t.Host.TextAnswers.Enqueue(" Default ");
        ProfileActions.FromCodeInteractive(_t.Ctx, Map);
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Profile.NameTaken"), "Default"), _t.Host.Toasts[^1]);
        _t.Host.TextAnswers.Enqueue("EMP-P2:!!!");
        ProfileActions.FromCodeInteractive(_t.Ctx, Map);
        Assert.Equal(SettingsContext.Str(ShareCode.Damaged), _t.Host.Toasts[^1]);
        _t.Host.TextAnswers.Enqueue(ShareCode.Layout(Wall())!);
        ProfileActions.FromCodeInteractive(_t.Ctx, Map);
        Assert.Equal(SettingsContext.Str(ShareCode.IsLayout), _t.Host.Toasts[^1]);
        _t.Host.TextAnswers.Enqueue("hello");
        ProfileActions.FromCodeInteractive(_t.Ctx, Map);
        Assert.Equal(SettingsContext.Str(ShareCode.NotACode), _t.Host.Toasts[^1]);
        Assert.Equal(0, asked);
        Assert.Equal(new[] { "Default" }, S.Profiles.Keys);
        // The old look code takes the old way: no mapping is asked.
        _t.Host.TextAnswers.Enqueue(ShareCode.Look(new Profile { ThumbnailOpacity = 150 }));
        _t.Host.TextAnswers.Enqueue("Looked");
        ProfileActions.FromCodeInteractive(_t.Ctx, Map);
        Assert.Equal(0, asked);
        Assert.Equal(150, S.Profiles["Looked"].ThumbnailOpacity);
    });

    [Fact]
    public void TheMappingDialog_ForACode_ListsTheCodesCharacters_AndPreselectsTheSameName() => Sta.Run(() =>
    {
        var de = TestStrings.Load("de");
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("de"));
        var dialog = h.Show(new LayoutRemapDialog(null!, new[] { "Fixture Alpha", "Fixture Bravo" }, new[] { "fixture alpha", "Fixture Other" }, profileCode: true));
        Assert.Equal(de["L.Remap.ProfileTitle"], dialog.Title);
        Assert.Equal(2, dialog.Lists.Count);
        Assert.Equal(de["L.Remap.Skip"], dialog.Lists[0].Items[0]);
        Assert.Equal(1, dialog.Lists[0].SelectedIndex);                                             // the same name, ignoring case
        Assert.Equal(0, dialog.Lists[1].SelectedIndex);                                             // no match: skip
        Assert.Empty(dialog.Mapping);                                                                // nothing is mapped until Apply
        // The layout dialog is the same dialog, with its own words.
        var layout = h.Show(new LayoutRemapDialog(null!, new List<LayoutSlot> { new() { Character = "Fixture Alpha" } }, new[] { "Fixture Alpha" }));
        Assert.Equal(de["L.Remap.Title"], layout.Title);
        Assert.Equal(1, layout.Lists[0].SelectedIndex);
    });

    [Fact]
    public void TheProfileCodeStrings_AreInNineLanguages_TheHelpNamesTheButton_AndTheDialogsFallbackIsTheCatalogs()
    {
        NewKeys.InNineLanguages("L.S.Profile.CopyProfileCode", "L.S.Profile.ProfileCopied", "L.S.Profile.ProfileCopiedLong", "L.S.Profile.CodeTooBig",
            "L.S.Profile.FromCodeDoneCharacters", "L.Remap.ProfileTitle", "L.Remap.ProfileIntro");
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var t = TestStrings.LoadLabels(language);
            var help = t["L.Help.app.profiles.profiles.Body"];
            foreach (var key in new[] { "L.S.Profile.CopyLookCode", "L.S.Profile.FromCode", "L.S.Profile.CopyProfileCode" })
                Assert.Contains("**" + t[key] + "**", help);
            Assert.Contains("{0}", t["L.S.Profile.ProfileCopied"]);
            Assert.DoesNotContain("{1}", t["L.S.Profile.ProfileCopied"]);
            Assert.True(t["L.S.Profile.ProfileCopiedLong"].Contains("{0}") && t["L.S.Profile.ProfileCopiedLong"].Contains("{1}"), language);
            Assert.True(t["L.S.Profile.FromCodeDoneCharacters"].Contains("{0}") && t["L.S.Profile.FromCodeDoneCharacters"].Contains("{1}"), language);
        }
        var en = TestStrings.English();
        var dialog = SourceText.Code("Views", "LayoutRemapDialog.cs");
        Assert.Contains(en["L.Remap.ProfileTitle"], dialog);
        Assert.Contains(en["L.Remap.ProfileIntro"], dialog);
        Assert.Contains("L.Remap.ProfileTitle", dialog);
        var editor = SourceText.Code("SettingsUi", "Pages", "ProfileEditor.cs");
        Assert.Contains("ProfileActions.CopyProfileCode(_ctx, CopyText ?? ClipboardText.Set)", editor);
        Assert.Contains("EditorCard.Button(\"L.S.Profile.CopyProfileCode\"", editor);
    }

    [Fact]
    public void TheWordsAndTheHelp_AreInNineLanguages()
    {
        NewKeys.InNineLanguages("L.S.Presets.CopyCode", "L.S.Presets.PasteCode", "L.S.Presets.CodeCopied", "L.S.Presets.CodeCopyFailed",
            "L.S.Presets.CodeTooBig", "L.S.Presets.CodeLong", "L.S.Presets.PasteTitle", "L.S.Presets.PastePrompt", "L.S.Presets.CodeAdded",
            "L.S.Code.NotACode", "L.S.Code.IsLook", "L.S.Code.IsLayout", "L.S.Code.Damaged",
            "L.S.Profile.CopyLookCode", "L.S.Profile.FromCode", "L.S.Profile.LookCopied", "L.S.Profile.FromCodeTitle",
            "L.S.Profile.FromCodePrompt", "L.S.Profile.FromCodeDone",
            "L.Remap.Title", "L.Remap.Intro", "L.Remap.Apply", "L.Remap.Cancel", "L.Remap.Skip", "L.Remap.Slot");
        var en = TestStrings.LabelsEnglish();
        foreach (var key in new[] { "L.S.Presets.CopyCode", "L.S.Presets.PasteCode" })
            Assert.Contains("**" + en[key] + "**", en["L.Help.thumbs.layout.presets.Body"]);
        foreach (var key in new[] { "L.S.Profile.CopyLookCode", "L.S.Profile.FromCode" })
            Assert.Contains("**" + en[key] + "**", en["L.Help.app.profiles.profiles.Body"]);
    }
}
