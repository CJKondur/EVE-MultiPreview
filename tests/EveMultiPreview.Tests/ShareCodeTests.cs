using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #12: a layout and a profile's look as one line of text, and how strictly a pasted one is read. The
/// hostile codes are packed by the test itself; nothing here touches the clipboard or a file.</summary>
public class ShareCodeTests
{
    private static string Pack(string prefix, string json)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(Encoding.UTF8.GetBytes(json));
        return prefix + Convert.ToBase64String(output.ToArray());
    }

    private static string Pack(string prefix, byte[] json)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(json);
        return prefix + Convert.ToBase64String(output.ToArray());
    }

    /// <summary>A code whose JSON text is changed as text, so what a JsonObject cannot say (a repeated member, a number that
    /// overflows, an escape of half a character) can be said.</summary>
    private static string Raw(string code, Func<string, string> change)
    {
        var json = Unpack(code);
        var changed = change(json);
        Assert.NotEqual(json, changed);                                                      // the edit found its place
        return Pack(code[..(code.IndexOf(':') + 1)], changed);
    }

    private static string Unpack(string code)
    {
        using var deflate = new DeflateStream(new MemoryStream(Convert.FromBase64String(code[(code.IndexOf(':') + 1)..])), CompressionMode.Decompress);
        using var reader = new StreamReader(deflate, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static string Mutate(string code, Action<JsonObject> change)
    {
        var node = JsonNode.Parse(Unpack(code))!.AsObject();
        change(node);
        return Pack(code[..(code.IndexOf(':') + 1)], node.ToJsonString());
    }

    private static LayoutPreset Wall() => new()
    {
        Name = "Fixture Wall",
        IncludesVisibility = true,
        CropsEnabled = true,
        Slots =
        {
            new LayoutSlot { Character = "Fixture Alpha", Monitor = 0, Fx = 0.1, Fy = 0.2, Fw = 0.25, Fh = 0.2, Hidden = true },
            new LayoutSlot { Character = "", Monitor = 1, Fx = -0.05, Fy = 0.912345678, Fw = 0.3, Fh = 0.25 },
            new LayoutSlot { Character = "Fixture Bravo", Monitor = 2, Fx = 0.5, Fy = 1.1, Fw = 0.2, Fh = 0.2 },
        },
    };

    [Fact]
    public void ALayout_RoundTrips_AsOneLineThatDiscordLeavesAlone()
    {
        var code = ShareCode.Layout(Wall())!;
        Assert.StartsWith("EMP-L1:", code);
        Assert.True(code.Length < 2000, code.Length.ToString());
        Assert.DoesNotContain(code, c => char.IsWhiteSpace(c) || "_*~`|>".Contains(c));
        var read = ShareCode.ReadLayout(code);
        Assert.Equal("", read.ErrorKey);
        var preset = read.Value!;
        Assert.Equal("Fixture Wall", preset.Name);
        Assert.False(preset.IncludesVisibility || preset.CropsEnabled);                     // places only
        Assert.Equal(new[] { "Fixture Alpha", "", "Fixture Bravo" }, preset.Slots.Select(s => s.Character));
        Assert.Equal(new[] { 0, 1, 2 }, preset.Slots.Select(s => s.Monitor));
        Assert.Equal(-0.05, preset.Slots[1].Fx, 4);
        Assert.Equal(0.9123, preset.Slots[1].Fy, 4);
        Assert.All(preset.Slots, s => Assert.False(s.Hidden));
    }

    /// <summary>Review Focus 2.</summary>
    [Fact]
    public void ACodeWrappedInDiscordsFormatting_StillReads()
    {
        var code = ShareCode.Layout(Wall())!;
        Assert.Equal("Fixture Wall", ShareCode.ReadLayout("```\r\n" + code[..20] + "\n  " + code[20..] + "\n```").Value!.Name);
        Assert.Equal("Fixture Wall", ShareCode.ReadLayout("`" + code + "`").Value!.Name);
    }

    [Fact]
    public void TooManyPlaces_OrNone_GiveNoCode()
    {
        var big = new LayoutPreset { Name = "Fixture Big" };
        for (int i = 0; i <= ShareCode.MaxSlots; i++) big.Slots.Add(new LayoutSlot { Character = "Fixture " + i, Fw = 0.1, Fh = 0.1 });
        Assert.Null(ShareCode.Layout(big));
        big.Slots.RemoveAt(0);
        Assert.Equal(ShareCode.MaxSlots, ShareCode.ReadLayout(ShareCode.Layout(big)).Value!.Slots.Count);
        Assert.Null(ShareCode.Layout(new LayoutPreset { Name = "Fixture Empty" }));
    }

    /// <summary>Review Focus 2: refused with a word, never thrown.</summary>
    [Fact]
    public void ADamagedOrHostileCode_IsRefused_NeverThrows()
    {
        var good = ShareCode.Layout(Wall())!;
        foreach (var text in new string?[] { null, "", "   ", "hello", "EMP-X1:abc" })
            Assert.Equal(ShareCode.NotACode, ShareCode.ReadLayout(text).ErrorKey);
        var damaged = new List<string>
        {
            "EMP-L1:", "EMP-L1:!!!", good[..(good.Length / 2)], "EMP-L1:" + Convert.ToBase64String(Encoding.UTF8.GetBytes("not deflate")),
            Pack("EMP-L1:", "not json"), Pack("EMP-L1:", "[]"), Pack("EMP-L1:", "{}"),
            Mutate(good, o => o["extra"] = 1),
            Mutate(good, o => o.Remove("n")),
            Mutate(good, o => o["n"] = null),
            Mutate(good, o => o["n"] = ""),
            Mutate(good, o => o["n"] = new string('x', ShareCode.MaxNameLength + 1)),
            Mutate(good, o => o["n"] = "Fixture" + char.ConvertFromUtf32(7)),
            Mutate(good, o => o["n"] = "Fixture" + char.ConvertFromUtf32(0x202E) + "Wall"),
            Mutate(good, o => o["s"] = new JsonArray()),
            Mutate(good, o => o["s"]!.AsArray().Add((JsonNode?)null)),
            Mutate(good, o => o["s"]![0]!["c"] = " Fixture Alpha"),
            Mutate(good, o => o["s"]![0]!["c"] = null),
            Mutate(good, o => o["s"]![0]!["m"] = 16),
            Mutate(good, o => o["s"]![0]!["m"] = -1),
            Mutate(good, o => o["s"]![0]!["x"] = 3),
            Mutate(good, o => o["s"]![0]!["y"] = -2),
            Mutate(good, o => o["s"]![0]!["w"] = 0),
            Mutate(good, o => o["s"]![0]!["h"] = 2.5),
            Mutate(good, o => o["s"]![0]!["x"] = "0.1"),
            Mutate(good, o => o["s"]![0]!.AsObject().Remove("h")),
            Mutate(good, o => o["s"]![0]!["path"] = "C:\\Fixture\\x.emplayout"),
            // Never thrown, whatever the reader meets inside the JSON (fix round 1).
            Pack("EMP-L1:", "null"),
            Raw(good, j => j.Replace("\"m\":0,", "\"m\":2147483648,")),                      // overflows an int
            Raw(good, j => j.Replace("\"x\":0.1,", "\"x\":1e999,")),                         // overflows a double
            Raw(good, j => j.Replace("\"n\":\"Fixture Wall\"", "\"n\":\"" + Backslash + "uD800\"")),   // half a character
            Raw(good, j => j.Replace("\"c\":\"Fixture Alpha\"", "\"c\":\"" + Backslash + "uDC00x\"")),
            Pack("EMP-L1:", "{\"n\":\"a\",\"s\":[[[[[]]]]]}"),                              // deeper than the cap
            Pack("EMP-L1:", Encoding.UTF8.GetBytes("{\"n\":\"").Concat(new byte[] { 0xC3, 0x28, 0xFF }).Concat(Encoding.UTF8.GetBytes("\",\"s\":[]}")).ToArray()),
            Pack("EMP-L1:", new byte[] { 0xFF, 0xFE, 0x00 }),
            // A repeated member: both values are good, so only the repetition refuses the code.
            Raw(good, j => "{\"n\":\"Fixture Other\"," + j[1..]),
            Raw(good, j => j.Replace("\"m\":0,", "\"m\":0,\"m\":1,")),
        };
        foreach (var text in damaged) Assert.Equal(ShareCode.Damaged, ShareCode.ReadLayout(text).ErrorKey);
    }

    private static readonly string Backslash = new('\\', 1);

    /// <summary>A look code gets the same: refused with a word, never thrown, a repeated member included.</summary>
    [Fact]
    public void ALookCode_ThatCannotBeParsed_IsRefused_NeverThrows()
    {
        var good = ShareCode.Look(new Profile());
        var damaged = new List<string>
        {
            "EMP-P1:", "EMP-P1:!!!", good[..(good.Length / 2)], Pack("EMP-P1:", "null"), Pack("EMP-P1:", "[]"), Pack("EMP-P1:", "{}"),
            Pack("EMP-P1:", new byte[] { 0xFF, 0xFE, 0x00 }),
            Raw(good, j => j.Replace("\"ThumbnailOpacity\":80", "\"ThumbnailOpacity\":2147483648")),
            Raw(good, j => j.Replace("\"TextMarginX\":5", "\"TextMarginX\":1e999")),
            Raw(good, j => j.Replace("\"ThumbnailTextFont\":\"Gill Sans MT\"", "\"ThumbnailTextFont\":\"" + Backslash + "uD800\"")),
            Raw(good, j => j.Replace("\"ThumbnailTextFont\":\"Gill Sans MT\"", "\"ThumbnailTextFont\":\"A\",\"ThumbnailTextFont\":\"B\"")),
            Raw(good, j => "{\"ThumbnailOpacity\":80," + j[1..]),
        };
        foreach (var text in damaged) Assert.Equal(ShareCode.Damaged, ShareCode.ReadLook(text).ErrorKey);
    }

    /// <summary>A layout's name becomes a file name when the player saves it from the Your layouts card, so a name that is a path
    /// or a Windows file-name hazard is not read. The character is held to the same: no EVE name has these.</summary>
    [Fact]
    public void ALayoutName_ThatIsAPathOrAFileNameHazard_IsRefused()
    {
        var good = ShareCode.Layout(Wall())!;
        foreach (var c in "\\/:*?\"<>|")
        {
            Assert.Equal(ShareCode.Damaged, ShareCode.ReadLayout(Mutate(good, o => o["n"] = "Fixture" + c + "Wall")).ErrorKey);
            Assert.Equal(ShareCode.Damaged, ShareCode.ReadLayout(Mutate(good, o => o["s"]![0]!["c"] = "Fixture" + c + "Alpha")).ErrorKey);
        }
        foreach (var name in new[] { ".", "..", "...", "Wall.", "Wall..", "C:\\Fixture", "..\\Wall", "../Wall" })
            Assert.Equal(ShareCode.Damaged, ShareCode.ReadLayout(Mutate(good, o => o["n"] = name)).ErrorKey);
        // What a player writes still reads: spaces, an apostrophe, brackets, a dot inside or at the start, non-Latin letters.
        foreach (var name in new[] { "Fixture Wall", "Pilot's wall (2)", "PvP - Roam", ".Wall", "A.B", "Wall 1.5", "Fixture \u58C1" })
            Assert.Equal(name, ShareCode.ReadLayout(Mutate(good, o => o["n"] = name)).Value!.Name);
    }

    /// <summary>P127: a name with a path character keeps its words in the code (the old rule threw them all away: "Layout"). A
    /// character with one still goes as an empty place, as before.</summary>
    [Fact]
    public void ALayoutNamedLikeAPath_KeepsItsWords_InTheCode()
    {
        var path = Wall();
        path.Name = "Fixture/Wall:1";
        path.Slots[0].Character = "Fixture?Alpha";
        var read = ShareCode.ReadLayout(ShareCode.Layout(path)).Value!;
        Assert.Equal(("Fixture-Wall-1", ""), (read.Name, read.Slots[0].Character));
        Assert.Equal("Fixture Wall", ShareCode.ReadLayout(ShareCode.Layout(Wall())).Value!.Name);   // a plain name is unchanged

        // Review Focus 5: a code that reads back; never empty, never a path character.
        foreach (var (name, expected) in new[] { ("PvP/Roam", "PvP-Roam"), ("a:b", "a-b"), ("x.", "x"), ("///", "Layout"), ("..", "Layout"), ("/Wall", "Wall"), (".Wall", ".Wall") })
        {
            var preset = Wall();
            preset.Name = name;
            var back = ShareCode.ReadLayout(ShareCode.Layout(preset));
            Assert.Equal("", back.ErrorKey);
            Assert.Equal(expected, back.Value!.Name);
            Assert.True(back.Value.Name.IndexOfAny("\\/:*?\"<>|".ToCharArray()) < 0);
        }
    }

    /// <summary>SafeName is what a layout file's name goes through on import: a name that cleans to nothing is "".</summary>
    [Fact]
    public void SafeName_ReplacesInnerPathCharacters_AndNeverReturnsAHazard()
    {
        Assert.Equal("PvP-Roam", ShareCode.SafeName("PvP/Roam"));
        Assert.Equal("", ShareCode.SafeName(null));
        Assert.Equal("", ShareCode.SafeName("///"));
        Assert.Equal("", ShareCode.SafeName(" . "));
        Assert.Equal(ShareCode.MaxNameLength, ShareCode.SafeName(new string('x', 200)).Length);
        foreach (var name in new[] { "a\r\nb", "Wall.", "C:\\Fixture\\x", " pad ", new string('/', 5) + "q" + new string('.', 70), "x" + char.ConvertFromUtf32(7) + "y" })
        {
            var safe = ShareCode.SafeName(name);
            Assert.True(safe.Length == 0 || ShareCode.ReadLayout(ShareCode.Layout(new LayoutPreset { Name = safe, Slots = { new LayoutSlot { Fw = 0.1, Fh = 0.1 } } })).Value!.Name == safe, safe);
        }
    }

    /// <summary>Review Focus 2: a code that inflates past the cap is refused at the cap, and so is one too long to paste.</summary>
    [Fact]
    public void AZipBomb_IsRefusedAtTheCap()
    {
        var bomb = Pack("EMP-L1:", "{\"n\":\"" + new string('a', ShareCode.MaxJsonBytes) + "\",\"s\":[]}");
        Assert.True(bomb.Length < 1000, "deflate makes it small");
        Assert.Equal(ShareCode.Damaged, ShareCode.ReadLayout(bomb).ErrorKey);
        Assert.Equal(ShareCode.Damaged, ShareCode.ReadLayout("EMP-L1:" + new string('A', ShareCode.MaxCodeLength)).ErrorKey);

        // The bomb above would also fail on its shape (a 16 KB name, no places), so it cannot show the cap on its own. These
        // are good codes padded with white space: exactly at the cap one reads, one byte more is refused, and so is a megabyte
        // (still a few hundred characters packed). Only the cap tells them from a good code.
        var json = Unpack(ShareCode.Layout(Wall())!);
        string Padded(int bytes) => Pack("EMP-L1:", json + new string(' ', bytes - Encoding.UTF8.GetByteCount(json)));
        var atCap = Padded(ShareCode.MaxJsonBytes);
        Assert.True(atCap.Length < 1000, atCap.Length.ToString());
        Assert.Equal("", ShareCode.ReadLayout(atCap).ErrorKey);
        Assert.Equal(ShareCode.Damaged, ShareCode.ReadLayout(Padded(ShareCode.MaxJsonBytes + 1)).ErrorKey);
        var megabyte = Padded(1 << 20);
        Assert.True(megabyte.Length < 8000, megabyte.Length.ToString());
        Assert.Equal(ShareCode.Damaged, ShareCode.ReadLayout(megabyte).ErrorKey);
    }

    [Fact]
    public void TheOtherKind_SaysWhereItGoes()
    {
        var layout = ShareCode.Layout(Wall())!;
        var look = ShareCode.Look(new Profile());
        Assert.StartsWith("EMP-P1:", look);
        Assert.Equal(ShareCode.IsLook, ShareCode.ReadLayout(look).ErrorKey);
        Assert.Equal(ShareCode.IsLayout, ShareCode.ReadLook(layout).ErrorKey);
    }

    [Fact]
    public void ALook_RoundTrips_AndCarriesNoCharacterNoKeyNoPosition()
    {
        var p = new Profile
        {
            ShowAllColoredBorders = true, HideThumbnailsOnLostFocus = true, ShowThumbnailsAlwaysOnTop = false,
            KeepThumbnailsAboveClients = true, ThumbnailOpacity = 200, OpacityOnHover = true,
            ClientHighlightBorderThickness = 6, ClientHighlightColor = "0xFF8800", ShowClientHighlightBorder = false,
            HighlightOverridesGroupColor = true, ThumbnailTextFont = "Segoe UI Semibold", ThumbnailTextSize = "14",
            ThumbnailTextColor = "#80FFFFFF", ShowThumbnailTextOverlay = false,
            ThumbnailTextMargins = new ThumbnailMargins { X = 12, Y = 7.5 },
            InactiveClientBorderThickness = 0, InactiveClientBorderColor = "", NotLoggedInIndicator = "dim", NotLoggedInColor = "#123456",
            AutoSelectCharacters = "Fixture Alpha",
        };
        p.Hotkeys["Fixture Alpha"] = new HotkeyBinding { Key = "F1" };
        p.ThumbnailPositions["Fixture Alpha"] = new ThumbnailRect();
        var code = ShareCode.Look(p);
        Assert.DoesNotContain("Fixture", Unpack(code));
        var copy = new Profile();
        ShareCode.ReadLook(code).Value!.ApplyTo(copy);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(ProfileLook.Of(p)), System.Text.Json.JsonSerializer.Serialize(ProfileLook.Of(copy)));
        Assert.Equal(("14", 7.5, "dim", ""), (copy.ThumbnailTextSize, copy.ThumbnailTextMargins.Y, copy.NotLoggedInIndicator, copy.InactiveClientBorderColor));
        Assert.Empty(copy.Hotkeys);
        Assert.Empty(copy.ThumbnailPositions);
        Assert.Equal("", copy.AutoSelectCharacters);
    }

    /// <summary>Review Focus 2.</summary>
    [Fact]
    public void ALookCode_OutsideItsRanges_IsRefused()
    {
        var good = ShareCode.Look(new Profile());
        Assert.NotNull(ShareCode.ReadLook(good).Value);
        foreach (var (member, value) in new (string, JsonNode?)[]
                 {
                     ("ThumbnailOpacity", 256), ("ThumbnailOpacity", -1), ("ClientHighlightBorderThickness", 0),
                     ("ClientHighlightBorderThickness", 31), ("InactiveClientBorderThickness", 31), ("ThumbnailTextSize", 5),
                     ("ThumbnailTextSize", 49), ("TextMarginX", 501), ("TextMarginY", -1), ("ClientHighlightColor", "red"),
                     ("ClientHighlightColor", "#12345"), ("ThumbnailTextColor", ""), ("NotLoggedInColor", "rgb(1,2,3)"),
                     ("InactiveClientBorderColor", "#GG0000"), ("ThumbnailTextFont", "C:\\Windows\\Fonts\\x.ttf"),
                     ("ThumbnailTextFont", ""), ("ThumbnailTextFont", new string('a', 65)), ("ThumbnailTextFont", "Arial" + char.ConvertFromUtf32(10)),
                     ("NotLoggedInIndicator", "blink"), ("ShowAllColoredBorders", 1), ("ThumbnailOpacity", "200"), ("ThumbnailTextColor", null),
                 })
            Assert.Equal(ShareCode.Damaged, ShareCode.ReadLook(Mutate(good, o => o[member] = value?.DeepClone())).ErrorKey);
        Assert.Equal(ShareCode.Damaged, ShareCode.ReadLook(Mutate(good, o => o.Remove("ThumbnailOpacity"))).ErrorKey);
        Assert.Equal(ShareCode.Damaged, ShareCode.ReadLook(Mutate(good, o => o["AlertSoundFile"] = "C:\\Fixture\\x.wav")).ErrorKey);
    }

    [Fact]
    public void AStoredValueOutsideItsRange_IsHeldToItInTheCode()
    {
        var p = new Profile
        {
            ThumbnailOpacity = 999, ThumbnailTextSize = "abc", ClientHighlightColor = "rgb(1,2,3)",
            ThumbnailTextFont = "", NotLoggedInIndicator = "?", ClientHighlightBorderThickness = 0,
        };
        var copy = new Profile();
        ShareCode.ReadLook(ShareCode.Look(p)).Value!.ApplyTo(copy);
        var d = new Profile();
        Assert.Equal((255, "12", d.ClientHighlightColor, d.ThumbnailTextFont, d.NotLoggedInIndicator, 1),
            (copy.ThumbnailOpacity, copy.ThumbnailTextSize, copy.ClientHighlightColor, copy.ThumbnailTextFont, copy.NotLoggedInIndicator, copy.ClientHighlightBorderThickness));
    }
}
