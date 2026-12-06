using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class LayoutPresetsTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();
    private AppSettings S => _t.Service.Settings;

    private LayoutPresetService Library() => new(_t.Service.ConfigDirectory);

    private void SavePreset(string name, bool withVisibility) =>
        Library().AddOrReplace(new LayoutPreset
        {
            Name = name, IncludesVisibility = withVisibility,
            Slots = { new LayoutSlot { Character = "Logi", Fx = 0.1, Fy = 0.1, Fw = 0.2, Fh = 0.2 } },
        });

    [Fact]
    public void Editor_SelectsThisProfilesLayout_AndWritesNothing() => Sta.Run(() =>
    {
        SavePreset("Wall", false);
        SavePreset("Mining", false);
        CharacterDirectory.Current(S).AppliedLayoutPreset = "mining";   // any case, as the service matches
        var editor = new LayoutPresetsEditor(_t.Ctx);
        Assert.Equal(new[] { "Wall", "Mining" }, editor.Names);
        Assert.Equal("Mining", editor.Selected);
        Assert.False(_t.Timer.Armed);
    });

    /// <summary>Review Focus 4: a layout saved with visibility can turn crop windows on or off.</summary>
    [Fact]
    public void Apply_RemembersThePreset_AndRefreshesCrops() => Sta.Run(() =>
    {
        SavePreset("Wall", withVisibility: true);
        var editor = new LayoutPresetsEditor(_t.Ctx);
        editor.Select("Wall");
        editor.Apply();
        Assert.Equal("Wall", CharacterDirectory.Current(S).AppliedLayoutPreset);
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "crops", "applied" }, _t.Calls);
        Assert.Single(_t.Host.Toasts);
    });

    [Fact]
    public void Apply_APositionsOnlyLayout_OnlySaves() => Sta.Run(() =>
    {
        SavePreset("Old", withVisibility: false);
        var editor = new LayoutPresetsEditor(_t.Ctx);
        editor.Select("Old");
        editor.Apply();
        _t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, _t.Calls);
    });

    [Fact]
    public void Delete_AsksFirst() => Sta.Run(() =>
    {
        SavePreset("Wall", false);
        var editor = new LayoutPresetsEditor(_t.Ctx);
        editor.Select("Wall");
        _t.Host.ConfirmAnswer = false;
        editor.Delete();
        Assert.NotNull(Library().Get("Wall"));
        _t.Host.ConfirmAnswer = true;
        editor.Delete();
        Assert.Null(Library().Get("Wall"));
        Assert.Null(editor.Selected);
        Assert.Equal(2, _t.Host.Confirms.Count);
    });

    [Fact]
    public void Export_ToAnOddPath_ToastsInsteadOfCrashing() => Sta.Run(() =>
    {
        SavePreset("Wall", withVisibility: false);
        var editor = new LayoutPresetsEditor(_t.Ctx);
        editor.Select("Wall");
        _t.Host.SaveFileAnswer = _t.Dir.File("a|b?.emplayout");           // not a legal file name
        editor.Export();
        Assert.Equal(new[] { SettingsContext.Str("L.S.Presets.ExportFailed") }, _t.Host.Toasts);
    });

    [Fact]
    public void ExportThenImport_RoundTrips() => Sta.Run(() =>
    {
        SavePreset("Wall", withVisibility: true);
        var editor = new LayoutPresetsEditor(_t.Ctx);
        editor.Select("Wall");
        var file = _t.Dir.File("wall.emplayout");
        _t.Host.SaveFileAnswer = file;
        editor.Export();
        Assert.True(File.Exists(file));
        editor.Delete();                                       // ConfirmAnswer is true by default
        Assert.Empty(editor.Names);
        _t.Host.FileAnswer = file;
        editor.Import();
        Assert.Equal("Wall", editor.Selected);
        Assert.True(Library().Get("Wall")!.IncludesVisibility);
    });

    [Fact]
    public void Import_RefusesAFileThatIsNotALayout() => Sta.Run(() =>
    {
        var file = _t.Dir.File("junk.json");
        File.WriteAllText(file, "{}");
        _t.Host.FileAnswer = file;
        var editor = new LayoutPresetsEditor(_t.Ctx);
        editor.Import();
        Assert.Empty(editor.Names);
        Assert.Equal(SettingsContext.Str("L.S.Presets.ImportFailed"), _t.Host.Toasts.Single());
    });

    // ── P122: a layout file is checked on import ──────────────────────

    private static string Slot(string character = "Logi", string fx = "0.1", int monitor = 0) =>
        "{\"Character\":\"" + character + "\",\"Monitor\":" + monitor + ",\"Fx\":" + fx + ",\"Fy\":0.1,\"Fw\":0.2,\"Fh\":0.2,\"Hidden\":false}";

    private static string Body(string name, IEnumerable<string> slots) =>
        "{\"Name\":\"" + name + "\",\"Slots\":[" + string.Join(",", slots) + "],\"IncludesVisibility\":false,\"CropsEnabled\":false}";

    /// <summary>Imports a file holding <paramref name="json"/> and returns what the editor showed and toasted.</summary>
    private (string[] Names, string[] Toasts) ImportJson(string json, string fileName = "wall.emplayout")
    {
        var file = _t.Dir.File(fileName);
        File.WriteAllText(file, json);
        _t.Host.FileAnswer = file;
        string[] names = Array.Empty<string>();
        Sta.Run(() =>
        {
            var editor = new LayoutPresetsEditor(_t.Ctx);
            editor.Import();
            names = editor.Names.ToArray();
        });
        return (names, _t.Host.Toasts.ToArray());
    }

    private void AssertRefused(string json)
    {
        var (names, toasts) = ImportJson(json);
        Assert.Empty(names);
        Assert.Empty(Library().Names);
        Assert.Equal(SettingsContext.Str("L.S.Presets.ImportFailed"), Assert.Single(toasts));
    }

    /// <summary>The cap is the only difference between the two files: exactly at it reads, one byte over is refused unread.</summary>
    [Fact]
    public void Import_RefusesAFileOverTheSizeCap()
    {
        var json = Body("Wall", new[] { Slot() });
        string Padded(long bytes) => json + new string(' ', (int)(bytes - json.Length));   // ASCII: one byte a character
        Assert.Equal(1_048_576, LayoutPresetService.MaxFileBytes);
        AssertRefused(Padded(LayoutPresetService.MaxFileBytes + 1));
    }

    [Fact]
    public void Import_AFileExactlyAtTheSizeCap_StillImports()
    {
        var json = Body("Wall", new[] { Slot() });
        var (names, toasts) = ImportJson(json + new string(' ', (int)(LayoutPresetService.MaxFileBytes - json.Length)));
        Assert.Equal(new[] { "Wall" }, names);
        Assert.DoesNotContain(SettingsContext.Str("L.S.Presets.ImportFailed"), toasts);
    }

    [Fact]
    public void Import_RefusesAFileWithMoreSlotsThanTheCap()
    {
        Assert.Equal(256, LayoutPresetService.MaxFileSlots);
        AssertRefused(Body("Wall", Enumerable.Repeat(Slot(), LayoutPresetService.MaxFileSlots + 1)));
    }

    [Fact]
    public void Import_AFileWithExactlyTheSlotCap_StillImports()
    {
        var (names, toasts) = ImportJson(Body("Wall", Enumerable.Repeat(Slot(), LayoutPresetService.MaxFileSlots)));
        Assert.Equal(new[] { "Wall" }, names);
        Assert.DoesNotContain(SettingsContext.Str("L.S.Presets.ImportFailed"), toasts);
        Assert.Equal(LayoutPresetService.MaxFileSlots, Library().Get("Wall")!.Slots.Count);
    }

    [Theory]
    [InlineData("\"NaN\"", 0)]      // not a number at all
    [InlineData("0.1", 99)]         // a monitor that cannot exist
    [InlineData("0.1", -1)]
    public void Import_RefusesASlotThatIsNotANumber_OrOnNoMonitor(string fx, int monitor) =>
        AssertRefused(Body("Wall", new[] { Slot(), Slot(fx: fx, monitor: monitor) }));      // the second slot only: nothing half-imported

    /// <summary>The app's own export can hold a place far off-screen; a finite one is held to the code's range, not refused.</summary>
    [Fact]
    public void Import_AFiniteFractionOutOfRange_IsClampedToTheCodesRange()
    {
        var slot = Slot(fx: "-1.5").Replace("\"Fy\":0.1", "\"Fy\":7.25").Replace("\"Fw\":0.2", "\"Fw\":5").Replace("\"Fh\":0.2", "\"Fh\":0");
        var (names, toasts) = ImportJson(Body("Wall", new[] { Slot(), slot }));
        Assert.Equal(new[] { "Wall" }, names);
        Assert.DoesNotContain(SettingsContext.Str("L.S.Presets.ImportFailed"), toasts);
        var slots = Library().Get("Wall")!.Slots;
        Assert.Equal((0.1, 0.1, 0.2, 0.2), (slots[0].Fx, slots[0].Fy, slots[0].Fw, slots[0].Fh));      // in range: untouched
        Assert.Equal((ShareCode.MinPosition, ShareCode.MaxPosition, ShareCode.MaxSize, ShareCode.MinSize),
            (slots[1].Fx, slots[1].Fy, slots[1].Fw, slots[1].Fh));
    }

    /// <summary>The refused case this replaced: a layout the app saved with a thumbnail far off-screen must survive Export then Import.</summary>
    [Fact]
    public void ExportThenImport_APlaceFarOffScreen_ImportsClamped() => Sta.Run(() =>
    {
        var saved = new LayoutPreset
        {
            Name = "Far",
            Slots = { new LayoutSlot { Character = "Logi", Fx = -3.4, Fy = 9.5, Fw = 2.6, Fh = 0.2 } },
        };
        var file = _t.Dir.File("far.emplayout");
        Library().Export(saved, file);
        _t.Host.FileAnswer = file;
        var editor = new LayoutPresetsEditor(_t.Ctx);
        editor.Import();
        Assert.Equal(new[] { "Far" }, editor.Names);
        Assert.DoesNotContain(SettingsContext.Str("L.S.Presets.ImportFailed"), _t.Host.Toasts);
        var slot = Library().Get("Far")!.Slots.Single();
        Assert.Equal((ShareCode.MinPosition, ShareCode.MaxPosition, ShareCode.MaxSize, 0.2), (slot.Fx, slot.Fy, slot.Fw, slot.Fh));
    });

    [Fact]
    public void Import_RefusesAnInfinitePlace() =>
        AssertRefused(Body("Wall", new[] { Slot(fx: "1e999") }));      // overflows a double: System.Text.Json throws, the file is refused

    [Fact]
    public void Import_RefusesANullSlot() => AssertRefused("{\"Name\":\"Wall\",\"Slots\":[null]}");

    [Theory]
    [InlineData("Logi.")]                   // Windows drops a trailing dot
    [InlineData(" Logi")]                   // a space at an end
    [InlineData("Logi\\u0007")]             // a control character
    [InlineData("Logi?Tank")]               // a path character, which the code's rule also refuses
    public void Import_RefusesACharacterNameThatFailsTheCodesRule(string character) =>
        AssertRefused(Body("Wall", new[] { Slot(character) }));

    /// <summary>P127: an older version exported "PvP/Roam"; the file stays importable under a name that is safe.</summary>
    [Fact]
    public void Import_AFileNamedWithAPathCharacter_KeepsItsWordsAndImports()
    {
        var (names, toasts) = ImportJson(Body("PvP/Roam", new[] { Slot() }));
        Assert.Equal(new[] { "PvP-Roam" }, names);
        Assert.DoesNotContain(SettingsContext.Str("L.S.Presets.ImportFailed"), toasts);
        Assert.NotNull(Library().Get("PvP-Roam"));
    }

    [Fact]
    public void Import_ABlankName_FallsBackToTheFileName()
    {
        var (names, _) = ImportJson(Body("", new[] { Slot() }), "Roam.emplayout");
        Assert.Equal(new[] { "Roam" }, names);
    }

    [Fact]
    public void Import_AnAllPathName_FallsBackToTheFileName()
    {
        var (names, _) = ImportJson(Body("///", new[] { Slot() }), "Fleet.emplayout");
        Assert.Equal(new[] { "Fleet" }, names);
    }

    [Fact]
    public void SaveAndRemap_NeedRunningClients() => Sta.Run(() =>
    {
        SavePreset("Wall", false);
        var editor = new LayoutPresetsEditor(_t.Ctx);
        editor.Select("Wall");
        _t.Host.TextAnswer = "New";
        editor.SaveCurrent();
        editor.Remap();
        Assert.Equal(new[] { "Wall" }, editor.Names);           // nothing captured without thumbnails
        Assert.Equal(2, _t.Host.Toasts.Count);
        Assert.False(_t.Timer.Armed);
    });

    private string PresetFile(string name, double fx)
    {
        var file = _t.Dir.File(name + ".emplayout");
        Library().Export(new LayoutPreset
        {
            Name = name, Slots = { new LayoutSlot { Character = "Logi", Fx = fx, Fy = 0.1, Fw = 0.2, Fh = 0.2 } },
        }, file);
        return file;
    }

    [Fact]
    public void Import_ANewName_AddsWithoutAsking() => Sta.Run(() =>
    {
        _t.Host.FileAnswer = PresetFile("Fresh", 0.5);
        var editor = new LayoutPresetsEditor(_t.Ctx);
        editor.Import();
        Assert.Equal(new[] { "Fresh" }, editor.Names);
        Assert.Empty(_t.Host.Confirms);
    });

    [Theory]
    [InlineData(false, 0.1)]
    [InlineData(true, 0.5)]
    public void Import_AnExistingName_AsksBeforeReplacing(bool accept, double expectedFx) => Sta.Run(() =>
    {
        SavePreset("Wall", false);                               // Fx 0.1
        _t.Host.FileAnswer = PresetFile("Wall", 0.5);
        _t.Host.ConfirmAnswer = accept;
        var editor = new LayoutPresetsEditor(_t.Ctx);
        editor.Import();
        Assert.Single(_t.Host.Confirms);
        Assert.Equal(expectedFx, Library().Get("Wall")!.Slots[0].Fx);
        Assert.Single(Library().Names);
    });

    private static LayoutPreset Captured(string name) =>
        new() { Name = name, Slots = { new LayoutSlot { Character = "Tank", Fx = 0.7, Fy = 0.1, Fw = 0.2, Fh = 0.2 } } };

    [Fact]
    public void Save_ANewName_AddsWithoutAsking() => Sta.Run(() =>
    {
        var editor = new LayoutPresetsEditor(_t.Ctx) { Capture = Captured };
        _t.Host.TextAnswer = "Fresh";
        editor.SaveCurrent();
        Assert.Equal(new[] { "Fresh" }, editor.Names);
        Assert.Equal("Fresh", editor.Selected);
        Assert.Empty(_t.Host.Confirms);
    });

    [Theory]
    [InlineData(false, 0.1)]
    [InlineData(true, 0.7)]
    public void Save_AnExistingName_AsksBeforeReplacing(bool accept, double expectedFx) => Sta.Run(() =>
    {
        SavePreset("Wall", false);                               // Fx 0.1
        var editor = new LayoutPresetsEditor(_t.Ctx) { Capture = Captured };
        _t.Host.TextAnswer = "wall";
        _t.Host.ConfirmAnswer = accept;
        editor.SaveCurrent();
        Assert.Single(_t.Host.Confirms);
        Assert.Equal(expectedFx, Library().Get("Wall")!.Slots[0].Fx);
        Assert.Single(Library().Names);
    });
}
