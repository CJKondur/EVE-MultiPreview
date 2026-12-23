using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P123: a profile with its characters as a code (EMP-P2:). The round trip of every carried store, what is
/// never carried, the accounting against CharacterForget.Purge, the hostile codes, and the remap onto the player's own
/// characters. Hostile codes are packed by the test itself; nothing here touches the clipboard, a file or the screen.</summary>
public class ProfileCodeTests
{
    private const string Alpha = "Fixture Alpha", Bravo = "Fixture Bravo", Charlie = "Fixture Charlie";

    private static string Pack(string prefix, string json) => Pack(prefix, Encoding.UTF8.GetBytes(json));

    private static string Pack(string prefix, byte[] json)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(json);
        return prefix + Convert.ToBase64String(output.ToArray());
    }

    private static string Json(string code)
    {
        using var deflate = new DeflateStream(new MemoryStream(Convert.FromBase64String(code[(code.IndexOf(':') + 1)..])), CompressionMode.Decompress);
        using var reader = new StreamReader(deflate, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>A code whose JSON text is changed as text; the edit must find its place, or the test would pass for nothing.</summary>
    private static string Raw(string code, string find, string replace)
    {
        var json = Json(code);
        Assert.Contains(find, json);
        return Pack("EMP-P2:", json.Replace(find, replace));
    }

    private static string Mutate(string code, Action<JsonObject> change)
    {
        var node = JsonNode.Parse(Json(code))!.AsObject();
        change(node);
        return Pack("EMP-P2:", node.ToJsonString());
    }

    /// <summary>A profile that holds something of every kind for Alpha, less for Bravo and a membership for Charlie, and the
    /// settings-wide stores for them.</summary>
    private static (AppSettings S, Profile P) Source()
    {
        var s = new AppSettings();
        var p = new Profile { ThumbnailOpacity = 180, ThumbnailTextColor = "#00FF00", ShowAllColoredBorders = true, AutoSelectCharacters = Alpha + "," + Bravo };
        p.ThumbnailVisibility[Alpha] = 1;
        p.ThumbnailVisibility[Bravo] = 0;
        p.ThumbnailPositions[Alpha] = new ThumbnailRect { X = 10.5, Y = -1920, Width = 320, Height = 180 };
        p.ThumbnailPositions[Bravo] = new ThumbnailRect { X = 400, Y = 20, Width = 320, Height = 180 };
        p.CustomColors[Alpha] = new CustomColorEntry { Border = "0xe36a0d", Text = "FAC57A", InactiveBorder = "" };
        p.SecondaryThumbnails[Alpha] = new SecondaryThumbnailSettings { Enabled = 1, Opacity = 150, X = 5, Y = 6, Width = 200, Height = 100 };
        p.Crops[Alpha] = new List<CropDefinition>
        {
            new() { Id = "ab12cd34", Name = "Fixture Crop", SourceX = 1, SourceY = 2, SourceWidth = 300, SourceHeight = 200, PopupX = -50, PopupY = 60, PopupWidth = 320, PopupHeight = 240, ShowLabel = false, Opacity = 70, ClickThrough = true },
            new() { Id = "ef56ab78", Name = "", SourceWidth = 40, SourceHeight = 30 },
        };
        p.ClientPositions[Alpha] = new ClientPosition { X = -1920, Y = 0, Width = 1920, Height = 1080, IsMaximized = 1 };
        p.DontMinimizeClients.Add(Alpha);
        p.ClientSlotExcluded.Add(Bravo);
        p.CycleOrder.AddRange(new[] { Bravo, Alpha });   // in this order, not sorted
        p.ClientSlots.Add(new ClientSlot { Name = "Fixture Left", Characters = { Alpha, Charlie }, MonitorDeviceName = @"\\.\DISPLAY9", X = 7, Width = 800 });
        p.HotkeyGroups["Fixture Cycle"] = new HotkeyGroup { ForwardsHotkey = "F7", BackwardsHotkey = "F8", Characters = { Alpha, Bravo } };
        p.Groups["Fixture Miners"] = new ThumbnailGroup { Name = "Fixture Miners", Color = "#4fc3f7", Members = { Alpha, Charlie } };
        // Not carried.
        p.Hotkeys[Alpha] = new HotkeyBinding { Key = "F9" };
        p.PerClientCores[Alpha] = 3;
        p.PerClientAudioVolume[Alpha] = 40;
        s.ThumbnailAnnotations[Alpha] = "Fixture Scout";
        s.ThumbnailLabelStyles[Alpha] = new ThumbnailLabelStyle { Color = "#112233", Size = 14 };
        p.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Fixture Fleet", Color = "#ff0000", Members = { Alpha, Bravo, "Fixture Elsewhere" } });
        s.PerCharacterStats[Alpha] = new CharacterStatSettings();
        s.StatWindowPositions[Alpha] = new ThumbnailRect { X = 1, Y = 2, Width = 3, Height = 4 };
        s.QuickSwitchCardOrder.Add(Alpha);
        return (s, p);
    }

    private static ProfileCode Read(string code)
    {
        var read = ShareCode.ReadWithCharacters(code);
        Assert.Equal("", read.ErrorKey);
        return read.Value!;
    }

    /// <summary>A destination: a fresh settings object and a copy of nothing in particular, with the slot the code's slot
    /// names (a slot is the player's own geometry, never made by a code).</summary>
    private static (AppSettings S, Profile P) Destination()
    {
        var s = new AppSettings();
        var p = new Profile();
        p.ClientSlots.Add(new ClientSlot { Name = "Fixture Left" });
        return (s, p);
    }

    // ── the round trip ───────────────────────────────────────────────────────

    [Fact]
    public void EveryCarriedStore_RoundTrips_OntoTheSameNames()
    {
        var (s, p) = Source();
        var text = ShareCode.WithCharacters(s, p)!;
        Assert.StartsWith("EMP-P2:", text);
        Assert.DoesNotContain(text, c => char.IsWhiteSpace(c) || "_*~`|>".Contains(c));
        var code = Read(text);
        Assert.Equal(new[] { Alpha, Bravo, Charlie }, code.Characters);

        var (d, made) = Destination();
        int applied = code.ApplyTo(d, made, code.DefaultMapping(new[] { Alpha, Bravo, Charlie }));
        Assert.Equal(3, applied);
        Assert.Equal((180, "#00FF00", true), (made.ThumbnailOpacity, made.ThumbnailTextColor, made.ShowAllColoredBorders));
        Assert.Equal(1, made.ThumbnailVisibility[Alpha]);
        Assert.Equal(0, made.ThumbnailVisibility[Bravo]);
        var rect = made.ThumbnailPositions[Alpha];
        Assert.Equal((10.5, -1920.0, 320.0, 180.0), (rect.X, rect.Y, rect.Width, rect.Height));
        Assert.Equal(400, made.ThumbnailPositions[Bravo].X);
        var colours = made.CustomColors[Alpha];
        Assert.Equal(("0xe36a0d", "FAC57A", ""), (colours.Border, colours.Text, colours.InactiveBorder));
        var second = made.SecondaryThumbnails[Alpha];
        Assert.Equal((1, 150, 5, 6, 200, 100), (second.Enabled, second.Opacity, second.X, second.Y, second.Width, second.Height));
        var crops = made.Crops[Alpha];
        Assert.Equal(new[] { "ab12cd34", "ef56ab78" }, crops.Select(c => c.Id));
        Assert.Equal(("Fixture Crop", 1, 2, 300, 200, -50, 60, 320, 240, false, 70, true),
            (crops[0].Name, crops[0].SourceX, crops[0].SourceY, crops[0].SourceWidth, crops[0].SourceHeight, crops[0].PopupX, crops[0].PopupY,
             crops[0].PopupWidth, crops[0].PopupHeight, crops[0].ShowLabel, crops[0].Opacity, crops[0].ClickThrough));
        Assert.Equal("", crops[1].Name);
        var client = made.ClientPositions[Alpha];
        Assert.Equal((-1920.0, 0.0, 1920.0, 1080.0, 1.0), (client.X, client.Y, client.Width, client.Height, client.IsMaximized));
        Assert.Equal(new[] { Alpha }, made.DontMinimizeClients);
        Assert.Equal(new[] { Bravo }, made.ClientSlotExcluded);
        Assert.Equal(new[] { Bravo, Alpha }, made.CycleOrder);
        Assert.Equal(Alpha + "," + Bravo, made.AutoSelectCharacters);
        Assert.Equal(new[] { Alpha, Charlie }, made.ClientSlots[0].Characters);
        Assert.Equal(new[] { Alpha, Bravo }, made.HotkeyGroups["Fixture Cycle"].Characters);
        Assert.Equal(new[] { Alpha, Charlie }, made.Groups["Fixture Miners"].Members);
        Assert.Equal("#4fc3f7", made.Groups["Fixture Miners"].Color);
        Assert.Equal("Fixture Scout", d.ThumbnailAnnotations[Alpha]);
        Assert.Equal(("#112233", 14), (d.ThumbnailLabelStyles[Alpha].Color, d.ThumbnailLabelStyles[Alpha].Size));
        var fleet = Assert.Single(made.ThumbnailGroups);
        Assert.Equal(("Fixture Fleet", "#ff0000"), (fleet.Name, fleet.Color));
        Assert.Equal(new[] { Alpha, Bravo }, fleet.Members);                                 // not the one the profile does not name
    }

    /// <summary>The list in the code is held against the destination by reflection: a name in CarriedStores that arrives nowhere
    /// fails here (a store listed as carried but never applied).</summary>
    [Fact]
    public void EveryStoreListedAsCarried_ArrivesOnTheDestination()
    {
        var (s, p) = Source();
        var code = Read(ShareCode.WithCharacters(s, p)!);
        var (d, made) = Destination();
        code.ApplyTo(d, made, code.DefaultMapping(code.Characters));
        foreach (var store in ProfileCode.CarriedStores)
        {
            var onProfile = typeof(Profile).GetProperty(store);
            var value = onProfile != null ? onProfile.GetValue(made) : typeof(AppSettings).GetProperty(store)!.GetValue(d);
            bool held = store == "ClientSlots" ? made.ClientSlots.Any(x => x.Characters.Count > 0)
                : value is string text ? text.Length > 0 : value is IEnumerable list && list.Cast<object>().Any();
            Assert.True(held, store + " is listed as carried and arrived empty");
        }
    }

    [Fact]
    public void NothingNotCarried_IsInTheCode_OrOnTheDestination_AndNoKeyIsBound()
    {
        var (s, p) = Source();
        var text = ShareCode.WithCharacters(s, p)!;
        var json = Json(text);
        foreach (var secret in new[] { "F9", "F7", "F8", "Forwards", "Backwards", "Hotkey", "DISPLAY9", "Cores" })
            Assert.DoesNotContain(secret, json);
        var code = Read(text);
        var (d, made) = Destination();
        code.ApplyTo(d, made, code.DefaultMapping(code.Characters));
        Assert.Empty(made.Hotkeys);
        Assert.Empty(made.PerClientCores);
        Assert.Empty(made.PerClientAudioVolume);
        Assert.Empty(d.PerCharacterStats);
        Assert.Empty(d.StatWindowPositions);
        Assert.Empty(d.QuickSwitchCardOrder);
        // A cycle group made from a code has no keys.
        Assert.Equal(("", ""), (made.HotkeyGroups["Fixture Cycle"].ForwardsHotkey, made.HotkeyGroups["Fixture Cycle"].BackwardsHotkey));
        // The slot is the player's: its places did not come from the code.
        Assert.Equal((0, ""), (made.ClientSlots[0].X, made.ClientSlots[0].MonitorDeviceName));
    }

    /// <summary>The accounting: every store CharacterForget.Purge touches is either carried or in the not-carried list. A store
    /// added to Purge later fails here until someone decides which it is.</summary>
    [Fact]
    public void EveryStorePurgeTouches_IsCarriedOrNotCarried()
    {
        var purge = PurgeSource(SourceText.Code("SettingsUi", "Pages", "Clients", "CharacterForget.cs"));
        var known = ProfileCode.CarriedStores.Concat(ProfileCode.NotCarriedStores).ToHashSet();
        Assert.NotEmpty(purge);
        Assert.Empty(purge.Where(store => !known.Contains(store)));
        Assert.Empty(ProfileCode.CarriedStores.Intersect(ProfileCode.NotCarriedStores));
        // The other way: nothing listed that Purge does not know (a typo, or a store that was removed).
        Assert.Empty(known.Where(store => !purge.Contains(store)));
        foreach (var store in known)
            Assert.True(typeof(Profile).GetProperty(store) != null || typeof(AppSettings).GetProperty(store) != null, store + " is no store");
    }

    /// <summary>The scanner must see a new store (so the test above can fail): fed a Purge with more, reached by receivers named
    /// neither p nor s, it names them.</summary>
    [Fact]
    public void ThePurgeScanner_SeesAStoreThatIsAdded_WhateverTheVariable()
    {
        var real = SourceText.Code("SettingsUi", "Pages", "Clients", "CharacterForget.cs");
        var more = real.Replace("Keys(s.PerCharacterStats);", "Keys(s.PerCharacterStats);\n        foreach (var other in s.Profiles.Values) other.ShowAllColoredBorders = false;\n        cfg.AlertHistoryEnabled = false;");
        Assert.NotEqual(real, more);
        Assert.Contains("ShowAllColoredBorders", PurgeSource(more));
        Assert.Contains("AlertHistoryEnabled", PurgeSource(more));
        Assert.DoesNotContain("ShowAllColoredBorders", PurgeSource(real));
        Assert.DoesNotContain("AlertHistoryEnabled", PurgeSource(real));
    }

    /// <summary>Every store Purge names, whatever the variable it reaches it by: each <c>x.Name</c> in its body whose Name is a
    /// property of Profile or AppSettings (the stores live there), except the list of profiles itself.</summary>
    private static HashSet<string> PurgeSource(string source)
    {
        int start = source.IndexOf("public static void Purge", StringComparison.Ordinal);
        int end = source.IndexOf("ForgetInteractive", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        var properties = typeof(Profile).GetProperties().Concat(typeof(AppSettings).GetProperties()).Select(p => p.Name).ToHashSet();
        return Regex.Matches(source[start..end], @"\b\w+\.(\w+)").Select(m => m.Groups[1].Value).Where(properties.Contains).Where(n => n != "Profiles").ToHashSet();
    }

    // ── what a code made here always reads ───────────────────────────────────

    [Fact]
    public void ValuesOutOfRange_AreHeldInside_AndAnEntryThatCannotBeMadeValidIsLeftOut()
    {
        var s = new AppSettings();
        var p = new Profile();
        p.ThumbnailPositions[Alpha] = new ThumbnailRect { X = 1e9, Y = -1e9, Width = -5, Height = double.NaN };      // NaN: no entry
        p.ThumbnailPositions[Bravo] = new ThumbnailRect { X = 1e9, Y = -1e9, Width = -5, Height = 900.12345 };
        p.CustomColors[Alpha] = new CustomColorEntry { Border = "red", Text = "FFFFFF", InactiveBorder = "FFFFFF" };   // not a colour: no entry
        p.CustomColors[Bravo] = new CustomColorEntry { Border = "#FFFFFF", Text = "FFFFFF", InactiveBorder = "" };
        p.SecondaryThumbnails[Bravo] = new SecondaryThumbnailSettings { Enabled = 7, Opacity = 900, X = 99999, Width = -1 };
        p.Crops[Bravo] = new List<CropDefinition> { new() { Id = "bad id!", Name = "x" }, new() { Id = "okay-1", Name = "Fixture\nCrop", Opacity = 500, PopupX = 1 << 30 } };
        p.ThumbnailVisibility[Bravo] = 5;
        s.ThumbnailAnnotations[Bravo] = new string('x', 500) + "\n";
        s.ThumbnailLabelStyles[Bravo] = new ThumbnailLabelStyle { Color = "blue", Size = 5 };                       // no entry
        p.ThumbnailVisibility["Fixture/Bad"] = 1;                                                                   // not a clean name: left out
        var code = Read(ShareCode.WithCharacters(s, p)!);
        Assert.Equal(new[] { Alpha, Bravo }, code.Characters);
        var (d, made) = Destination();
        code.ApplyTo(d, made, code.DefaultMapping(code.Characters));
        Assert.DoesNotContain(Alpha, made.ThumbnailPositions.Keys);
        var rect = made.ThumbnailPositions[Bravo];
        Assert.Equal((32767.0, -32768.0, 0.0, 900.12), (rect.X, rect.Y, rect.Width, rect.Height));
        Assert.DoesNotContain(Alpha, made.CustomColors.Keys);
        Assert.Equal("#FFFFFF", made.CustomColors[Bravo].Border);
        var second = made.SecondaryThumbnails[Bravo];
        Assert.Equal((1, 255, 32767, 0), (second.Enabled, second.Opacity, second.X, second.Width));
        var crop = Assert.Single(made.Crops[Bravo]);
        Assert.Equal(("okay-1", "Fixture Crop", 100, 32767), (crop.Id, crop.Name, crop.Opacity, crop.PopupX));
        Assert.Equal(1, made.ThumbnailVisibility[Bravo]);
        Assert.Equal(128, d.ThumbnailAnnotations[Bravo].Length);
        Assert.DoesNotContain(Bravo, d.ThumbnailLabelStyles.Keys);
        Assert.DoesNotContain(made.ThumbnailVisibility.Keys, key => key.Contains('/'));
    }

    [Fact]
    public void MoreThan64Characters_OrMoreThan8CropsOnOne_GiveNoCode()
    {
        var s = new AppSettings();
        var p = new Profile();
        for (int i = 0; i < ProfileCode.MaxCharacters; i++) p.ThumbnailVisibility["Fixture " + i] = 1;
        Assert.Equal(ProfileCode.MaxCharacters, Read(ShareCode.WithCharacters(s, p)!).Characters.Count);
        p.ThumbnailVisibility["Fixture extra"] = 1;
        Assert.Null(ShareCode.WithCharacters(s, p));
        var q = new Profile();
        q.Crops[Alpha] = Enumerable.Range(0, ProfileCode.MaxCropsPerCharacter).Select(i => new CropDefinition { Id = "c" + i }).ToList();
        Assert.NotNull(ShareCode.WithCharacters(s, q));
        q.Crops[Alpha].Add(new CropDefinition { Id = "c9" });
        Assert.Null(ShareCode.WithCharacters(s, q));
    }

    /// <summary>A profile of <paramref name="characters"/> characters, each holding a little of everything and
    /// <paramref name="crops"/> crops, with names and numbers that do not repeat (so they deflate no better than real ones).</summary>
    public static (AppSettings S, Profile P) Busy(int characters, int crops)
    {
        var random = new Random(123);
        string Word(int n) => new(Enumerable.Range(0, n).Select(_ => (char)('a' + random.Next(26))).ToArray());
        var s = new AppSettings();
        var p = new Profile();
        for (int i = 0; i < characters; i++)
        {
            var name = "Fixture " + Word(20);
            p.ThumbnailVisibility[name] = random.Next(2);
            p.ThumbnailPositions[name] = new ThumbnailRect { X = random.Next(-3000, 3000), Y = random.Next(2000), Width = random.Next(100, 600), Height = random.Next(100, 400) };
            p.CustomColors[name] = new CustomColorEntry { Border = "#" + random.Next(0xFFFFFF).ToString("X6"), Text = "#" + random.Next(0xFFFFFF).ToString("X6"), InactiveBorder = "#" + random.Next(0xFFFFFF).ToString("X6") };
            p.SecondaryThumbnails[name] = new SecondaryThumbnailSettings { X = random.Next(3000), Y = random.Next(2000), Width = random.Next(100, 400), Height = random.Next(100, 300) };
            p.Crops[name] = Enumerable.Range(0, crops).Select(_ => new CropDefinition
            {
                Id = Word(8), Name = Word(12), SourceX = random.Next(500), SourceY = random.Next(500), SourceWidth = random.Next(500), SourceHeight = random.Next(500),
                PopupX = random.Next(3000), PopupY = random.Next(2000), PopupWidth = random.Next(500), PopupHeight = random.Next(500),
            }).ToList();
            p.ClientPositions[name] = new ClientPosition { X = random.Next(3000), Y = random.Next(2000), Width = 1920, Height = 1080 };
            s.ThumbnailAnnotations[name] = Word(40);
        }
        return (s, p);
    }

    /// <summary>The paste box of the receiver (AskText: a stock TextBox, 32,767 characters) is the ceiling: 64 characters with six
    /// crops each, the largest busy profile that fits whole, make a code the maker copies and the reader takes.</summary>
    [Fact]
    public void TheLargestBusyProfileThatFits_RoundTrips_UnderTheMakersCeiling()
    {
        var (s, p) = Busy(ProfileCode.MaxCharacters, 6);
        var text = ShareCode.WithCharacters(s, p)!;
        Assert.NotNull(text);
        Assert.True(text.Length > ShareCode.MaxCodeLength, "the old cap would have been enough: " + text.Length);
        Assert.True(text.Length <= ShareCode.MaxProfileCodeToMake, "over the maker's ceiling: " + text.Length);
        Assert.True(Encoding.UTF8.GetByteCount(Json(text)) < ShareCode.MaxProfileJsonBytes);
        var code = Read(text);
        Assert.Equal(ProfileCode.MaxCharacters, code.Characters.Count);
        var (d, made) = Destination();
        code.ApplyTo(d, made, code.DefaultMapping(code.Characters));
        Assert.All(p.Crops, kv => Assert.Equal(kv.Value.Select(c => c.Id), made.Crops[kv.Key].Select(c => c.Id)));
        Assert.Equal(p.ThumbnailPositions.Count, made.ThumbnailPositions.Count);
        // Pasted through the receiver's box the whole text arrives: the box cuts at its limit, the code is under it.
        Assert.True(text.Length <= ShareCode.PasteBoxLimit);
    }

    /// <summary>The edge of the ceiling, found by experiment on this fixture (fixed seed): 58 characters with seven crops each
    /// make 31,879 characters and fit; one more character does not. The refusal is for the length alone (the profile is
    /// inside every other limit), and a refused profile reaches no clipboard (see ShareCodeUiTests).</summary>
    [Fact]
    public void AProfileWhoseCodeWouldPassTheCeiling_IsRefused_AtTheCharacterThatCrossesIt()
    {
        var (fits, pFits) = Busy(58, 7);
        var text = ShareCode.WithCharacters(fits, pFits)!;
        Assert.NotNull(text);
        Assert.InRange(text.Length, 31_000, ShareCode.MaxProfileCodeToMake);
        var (over, pOver) = Busy(59, 7);
        Assert.NotNull(ProfileCode.Of(over, pOver));                                  // inside every other limit
        Assert.Null(ShareCode.WithCharacters(over, pOver));
        var (most, pMost) = Busy(ProfileCode.MaxCharacters, ProfileCode.MaxCropsPerCharacter);
        Assert.NotNull(ProfileCode.Of(most, pMost));
        Assert.Null(ShareCode.WithCharacters(most, pMost));
    }

    [Fact]
    public void TheCodeCaps_AgreeWithTheReceiversPasteBox()
    {
        // 32,767 is the stock WinForms TextBox limit behind Interaction.InputBox, which AskText uses.
        Assert.Equal(32767, ShareCode.PasteBoxLimit);
        Assert.True(ShareCode.MaxProfileCodeLength <= ShareCode.PasteBoxLimit);
        Assert.True(ShareCode.MaxProfileCodeToMake < ShareCode.MaxProfileCodeLength);
        Assert.Contains("Interaction.InputBox", SourceText.Code("SettingsUi", "SettingsShell.xaml.cs"));   // the surface the limit describes
        Assert.Equal(ShareCode.Damaged, ShareCode.ReadWithCharacters("EMP-P2:" + new string('A', ShareCode.PasteBoxLimit)).ErrorKey);
    }

    // ── a code from anyone ───────────────────────────────────────────────────

    [Fact]
    public void ADamagedOrHostileCode_IsRefusedWithAWord_NeverThrows()
    {
        var (s, p) = Source();
        var good = ShareCode.WithCharacters(s, p)!;
        Assert.NotNull(ShareCode.ReadWithCharacters(good).Value);
        foreach (var text in new string?[] { null, "", "   ", "hello", "EMP-X1:abc", "emp-p2:" + good[7..], "EMP-p2:" + good[7..], "EMP-P3:" + good[7..] })
            Assert.Equal(ShareCode.NotACode, ShareCode.ReadWithCharacters(text).ErrorKey);

        string Names(int n) => "[" + string.Join(",", Enumerable.Range(0, n).Select(i => "\"Fixture " + i + "\"")) + "]";
        string Crop(int role, string id) => "{\"r\":" + role + ",\"i\":\"" + id + "\",\"n\":\"c\",\"sx\":0,\"sy\":0,\"sw\":1,\"sh\":1,\"px\":0,\"py\":0,\"pw\":1,\"ph\":1,\"l\":true,\"o\":100,\"t\":false}";
        var damaged = new Dictionary<string, string>
        {
            ["bad base64"] = "EMP-P2:!!!",
            ["half a code"] = good[..(good.Length / 2)],
            ["not deflate"] = "EMP-P2:" + Convert.ToBase64String(Encoding.UTF8.GetBytes("not deflate")),
            ["not json"] = Pack("EMP-P2:", "not json"),
            ["array"] = Pack("EMP-P2:", "[]"),
            ["empty object"] = Pack("EMP-P2:", "{}"),
            ["null"] = Pack("EMP-P2:", "null"),
            ["unknown member"] = Mutate(good, o => o["extra"] = 1),
            ["unknown member in an entry"] = Mutate(good, o => o["v"]![0]!["path"] = "C:\\Fixture\\x"),
            ["missing member"] = Mutate(good, o => o.Remove("p")),
            ["missing member in an entry"] = Mutate(good, o => o["p"]![0]!.AsObject().Remove("w")),
            ["null list"] = Mutate(good, o => o["p"] = null),
            ["null entry"] = Mutate(good, o => o["p"]!.AsArray().Add((JsonNode?)null)),
            ["null look"] = Mutate(good, o => o["l"] = null),
            ["look out of range"] = Mutate(good, o => o["l"]!["ThumbnailOpacity"] = 999),
            ["look colour"] = Mutate(good, o => o["l"]!["ClientHighlightColor"] = "red"),
            ["65 characters"] = Mutate(good, o => o["n"] = JsonNode.Parse(Names(ProfileCode.MaxCharacters + 1))),
            ["a character twice"] = Mutate(good, o => o["n"]![1] = o["n"]![0]!.GetValue<string>().ToUpperInvariant()),
            ["a name with a path character"] = Mutate(good, o => o["n"]![0] = "Fixture/Alpha"),
            ["a name with a space at the start"] = Mutate(good, o => o["n"]![0] = " Fixture Alpha"),
            ["an empty name"] = Mutate(good, o => o["n"]![0] = ""),
            ["a name too long"] = Mutate(good, o => o["n"]![0] = new string('x', ShareCode.MaxNameLength + 1)),
            ["a name with a control character"] = Mutate(good, o => o["n"]![0] = "Fixture" + char.ConvertFromUtf32(7)),
            ["a role past the list"] = Mutate(good, o => o["v"]![0]!["r"] = 3),
            ["a negative role"] = Mutate(good, o => o["v"]![0]!["r"] = -1),
            ["a role twice in a store"] = Mutate(good, o => o["v"]!.AsArray().Add(JsonNode.Parse(o["v"]![0]!.ToJsonString()))),
            ["a role twice in a list"] = Mutate(good, o => o["m"] = JsonNode.Parse("[0,0]")),
            ["a role past the list in a list"] = Mutate(good, o => o["e"] = JsonNode.Parse("[99]")),
            ["hidden is 2"] = Mutate(good, o => o["v"]![0]!["v"] = 2),
            ["x out of range"] = Mutate(good, o => o["p"]![0]!["x"] = 40000),
            ["x as text"] = Mutate(good, o => o["p"]![0]!["x"] = "10"),
            ["a negative size"] = Mutate(good, o => o["p"]![0]!["w"] = -1),
            ["a colour that is a word"] = Mutate(good, o => o["c"]![0]!["b"] = "red"),
            ["a colour of five digits"] = Mutate(good, o => o["c"]![0]!["b"] = "#12345"),
            ["a colour that is not hex"] = Mutate(good, o => o["c"]![0]!["t"] = "0xGGGGGG"),
            ["a colour with a line break"] = Mutate(good, o => o["c"]![0]!["i"] = "#FFFFFF\n"),
            ["second thumbnail enabled 2"] = Mutate(good, o => o["s"]![0]!["e"] = 2),
            ["second thumbnail opacity 256"] = Mutate(good, o => o["s"]![0]!["o"] = 256),
            ["client maximized 2"] = Mutate(good, o => o["q"]![0]!["m"] = 2),
            ["a crop id with a space"] = Mutate(good, o => o["x"]![0]!["i"] = "a b"),
            ["an empty crop id"] = Mutate(good, o => o["x"]![0]!["i"] = ""),
            ["a crop id of 33"] = Mutate(good, o => o["x"]![0]!["i"] = new string('a', 33)),
            ["a crop id twice on a role"] = Mutate(good, o => o["x"]![1]!["i"] = o["x"]![0]!["i"]!.GetValue<string>()),
            ["a crop opacity of 101"] = Mutate(good, o => o["x"]![0]!["o"] = 101),
            ["a crop popup width past the range"] = Mutate(good, o => o["x"]![0]!["pw"] = 32768),
            ["a crop name with a line break"] = Mutate(good, o => o["x"]![0]!["n"] = "a\nb"),
            ["9 crops on one role"] = Mutate(good, o => { var crops = o["x"]!.AsArray(); for (int i = 0; i < 7; i++) crops.Add(JsonNode.Parse(Crop(0, "extra" + i))); }),
            ["a group without a colour"] = Mutate(good, o => o["g"]![0]!["c"] = ""),
            ["a slot with a colour"] = Mutate(good, o => o["sl"]![0]!["c"] = "#FFFFFF"),
            ["a group twice"] = Mutate(good, o => { var g = o["g"]!.AsArray(); var copy = JsonNode.Parse(g[0]!.ToJsonString())!; copy["n"] = g[0]!["n"]!.GetValue<string>().ToUpperInvariant(); g.Add(copy); }),
            ["65 groups"] = Mutate(good, o => { var g = o["g"]!.AsArray(); for (int i = 0; i < 64; i++) g.Add(JsonNode.Parse("{\"n\":\"Fixture group " + i + "\",\"c\":\"#FFFFFF\",\"r\":[]}")); }),
            ["a member twice"] = Mutate(good, o => o["g"]![0]!["r"] = JsonNode.Parse("[1,1]")),
            ["a member past the list"] = Mutate(good, o => o["tg"]![0]!["r"] = JsonNode.Parse("[7]")),
            ["a label with a line break"] = Mutate(good, o => o["an"]![0]!["t"] = "a\nb"),
            ["an empty label"] = Mutate(good, o => o["an"]![0]!["t"] = ""),
            ["a label of 129"] = Mutate(good, o => o["an"]![0]!["t"] = new string('x', ProfileCode.MaxLabel + 1)),
            ["a label size of 201"] = Mutate(good, o => o["ls"]![0]!["s"] = ProfileCode.MaxLabelSize + 1),
            ["a label colour that is a word"] = Mutate(good, o => o["ls"]![0]!["c"] = "blue"),
            ["too deep"] = Mutate(good, o => o["x"]![0]!["n"] = JsonNode.Parse("[[[]]]")),
            ["deeply nested"] = Pack("EMP-P2:", new string('[', 20000) + new string(']', 20000)),
            ["deeply nested object"] = Pack("EMP-P2:", string.Concat(Enumerable.Repeat("{\"l\":", 5000)) + "1" + new string('}', 5000)),
            ["a number that overflows"] = Raw(good, "\"r\":0,\"v\":1", "\"r\":0,\"v\":2147483648"),
            ["a repeated member"] = Raw(good, "\"v\":1}", "\"v\":1,\"v\":1}"),
            ["a trailing comma"] = Raw(good, "\"m\":[0]", "\"m\":[0,]"),
            ["a comment"] = Pack("EMP-P2:", "/*x*/" + Json(good)),
        };
        foreach (var (what, text) in damaged)
        {
            var read = ShareCode.ReadWithCharacters(text);
            Assert.True(read.Value == null && read.ErrorKey == ShareCode.Damaged, what);
        }
    }

    /// <summary>A character name that is a lone surrogate (written as a JSON escape, which a hand-made code can hold) is no
    /// name: the code is refused with a word, in any of the places a name stands, and nothing throws.</summary>
    [Fact]
    public void ALoneSurrogateInAName_IsRefused_NeverThrows()
    {
        var (s, p) = Source();
        var good = ShareCode.WithCharacters(s, p)!;
        Assert.Equal("", ShareCode.ReadWithCharacters(good).ErrorKey);                          // the control: the same code with its real names reads
        foreach (var escape in new[] { "\\ud800", "\\udc00", "\\ud83d", "\\ud83dx\\ude00" })      // a high half, a low half, a high half then a letter, two halves apart
        {
            var forged = Raw(good, "\"Fixture Alpha\"", "\"Fixture " + escape + "\"");
            var read = ShareCode.ReadWithCharacters(forged);
            Assert.True(read.Value == null && read.ErrorKey == ShareCode.Damaged, escape);
        }
        // The same half in a label and in a group's name.
        var lone = Raw(good, "\"Fixture Miners\"", "\"Fixture \\ud800\"");
        Assert.True(ShareCode.ReadWithCharacters(lone).Value == null, "a group name");
        Assert.Equal("", ShareCode.ReadWithCharacters(Raw(good, "\"Fixture Miners\"", "\"Fixture \\ud83d\\ude00\"")).ErrorKey);   // a whole pair is a name
    }

    /// <summary>A code pasted from a chat: Discord's backticks, line breaks and spaces around and inside it are taken out
    /// before it is read, and what is read is the same code.</summary>
    [Fact]
    public void WhiteSpaceAndBackticks_InsideAPastedCode_AreIgnored()
    {
        var (s, p) = Source();
        var good = ShareCode.WithCharacters(s, p)!;
        var expected = Read(good);
        string Wrapped(string pieceBreak) => "```" + pieceBreak + string.Join(pieceBreak, Enumerable.Range(0, (good.Length + 39) / 40).Select(i => good.Substring(i * 40, Math.Min(40, good.Length - i * 40)))) + pieceBreak + "```";
        foreach (var pieceBreak in new[] { "\n", "\r\n", " ", "\t", "  \n\t ", "`\n`", "\u00A0", "\u2003" })
        {
            var read = ShareCode.ReadWithCharacters(Wrapped(pieceBreak));
            Assert.True(read.ErrorKey == "" && read.Value != null, JsonSerializer.Serialize(pieceBreak));
            Assert.Equal(expected.Characters, read.Value!.Characters);
            Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(read.Value));       // all of it, not only the names
        }
        // The prefix itself may be broken by a line break.
        Assert.Equal("", ShareCode.ReadWithCharacters("EMP-\nP2:\n" + good[7..]).ErrorKey);
        Assert.Equal("", ShareCode.ReadWithCharacters("  `" + good + "`  \n").ErrorKey);
        // White space is not a way past the size limit: a code longer than a code may be is refused however it is spaced.
        Assert.Equal(ShareCode.Damaged, ShareCode.ReadWithCharacters("EMP-P2:" + string.Join("\n", Enumerable.Repeat(new string('A', 50), ShareCode.MaxProfileCodeLength / 50 + 5))).ErrorKey);
    }

    /// <summary>Whatever follows the base64: characters that are not base64 make the code damaged; bytes that are base64
    /// after the end of the packed data are never read as more data (the result is the same code, or a refusal).</summary>
    [Fact]
    public void TrailingGarbage_AfterTheBase64_IsNeverReadAsData()
    {
        var (s, p) = Source();
        var good = ShareCode.WithCharacters(s, p)!;
        var expected = Read(good);
        foreach (var tail in new[] { "!", "!!!", ".", "?", "<script>", "{}", "thanks!", "=garbage", "====", "é", "\u200B", "-_" })
        {
            var read = ShareCode.ReadWithCharacters(good + tail);
            // A base64 padding "=" at the end is fine for a code that needs none only if the whole text is still base64: it is not.
            Assert.True(read.Value == null ? read.ErrorKey == ShareCode.Damaged : read.Value.Characters.SequenceEqual(expected.Characters), JsonSerializer.Serialize(tail));
        }
        foreach (var tail in new[] { "AAAA", "AAAAAAAA", "QUJD", "/w==" })                         // valid base64 after the packed data
        {
            var read = ShareCode.ReadWithCharacters(good + tail);
            Assert.True(read.Value == null ? read.ErrorKey == ShareCode.Damaged : read.Value.Characters.SequenceEqual(expected.Characters), tail);
        }
        // Garbage in front of the prefix is not a code.
        Assert.Equal(ShareCode.NotACode, ShareCode.ReadWithCharacters("hello " + good).ErrorKey);
    }

    /// <summary>The bounds are bounds, not walls inside the range: the largest legal values still read.</summary>
    [Fact]
    public void TheEdgesOfEveryRange_StillRead()
    {
        var (s, p) = Source();
        var good = ShareCode.WithCharacters(s, p)!;
        foreach (var edit in new Action<JsonObject>[]
        {
            o => o["p"]![0]!["x"] = 32767, o => o["p"]![0]!["x"] = -32768, o => o["p"]![0]!["w"] = 0, o => o["v"]![0]!["v"] = 0,
            o => o["c"]![0]!["b"] = "0xAABBCCDD", o => o["c"]![0]!["t"] = "ffffff", o => o["c"]![0]!["i"] = "", o => o["s"]![0]!["o"] = 255,
            o => o["x"]![0]!["o"] = 100, o => o["x"]![0]!["pw"] = 32767, o => o["x"]![0]!["i"] = new string('Z', 32),
            o => o["an"]![0]!["t"] = new string('x', ProfileCode.MaxLabel), o => o["ls"]![0]!["s"] = ProfileCode.MaxLabelSize,
            o => o["n"]![0] = new string('x', ShareCode.MaxNameLength),
            o => { var g = o["g"]!.AsArray(); for (int i = 0; i < 63; i++) g.Add(JsonNode.Parse("{\"n\":\"Fixture group " + i + "\",\"c\":\"#FFFFFF\",\"r\":[]}")); },
        })
            Assert.Equal("", ShareCode.ReadWithCharacters(Mutate(good, edit)).ErrorKey);
    }

    [Fact]
    public void ACodeOfAnotherKind_SaysSo_InBothDirections()
    {
        var (s, p) = Source();
        var profile = ShareCode.WithCharacters(s, p)!;
        var look = ShareCode.Look(p);
        var layout = ShareCode.Layout(new LayoutPreset { Name = "Fixture Wall", Slots = { new LayoutSlot { Character = Alpha, Fw = 0.1, Fh = 0.1 } } })!;
        Assert.Equal(ShareCode.IsLayout, ShareCode.ReadWithCharacters(layout).ErrorKey);
        Assert.Equal(ShareCode.IsLook, ShareCode.ReadWithCharacters(look).ErrorKey);
        Assert.Equal(ShareCode.IsLook, ShareCode.ReadLook(profile).ErrorKey);          // "a profile code": pasted with New profile from a code
        Assert.Equal(ShareCode.IsLook, ShareCode.ReadLayout(profile).ErrorKey);
        Assert.True(ShareCode.IsProfileCode("```\n" + profile[..10] + "\n" + profile[10..] + "```"));
        Assert.False(ShareCode.IsProfileCode(look));
        Assert.False(ShareCode.IsProfileCode("emp-p2:abc"));
        Assert.False(ShareCode.IsProfileCode(null));
        // The two older kinds still read as they did.
        Assert.NotNull(ShareCode.ReadLook(look).Value);
        Assert.NotNull(ShareCode.ReadLayout(layout).Value);
    }

    [Fact]
    public void ACodeLongerThanTheCap_OrWhoseJsonIs_IsRefused_AtTheEdge()
    {
        Assert.Equal(ShareCode.Damaged, ShareCode.ReadWithCharacters("EMP-P2:" + new string('A', ShareCode.MaxProfileCodeLength + 1)).ErrorKey);
        var (s, p) = Source();
        var json = Json(ShareCode.WithCharacters(s, p)!);
        int size = Encoding.UTF8.GetByteCount(json);
        // Trailing white space is legal JSON and packs small: the edge is the number of bytes inflated.
        Assert.Equal("", ShareCode.ReadWithCharacters(Pack("EMP-P2:", json + new string(' ', ShareCode.MaxProfileJsonBytes - size))).ErrorKey);
        Assert.Equal(ShareCode.Damaged, ShareCode.ReadWithCharacters(Pack("EMP-P2:", json + new string(' ', ShareCode.MaxProfileJsonBytes - size + 1))).ErrorKey);
        // A "zip bomb": a code that fits the paste box and inflates to many megabytes stops at the cap.
        var bomb = Pack("EMP-P2:", new byte[16 * 1024 * 1024]);
        Assert.True(bomb.Length < ShareCode.MaxProfileCodeLength, "the bomb must reach the inflate cap: " + bomb.Length);
        Assert.Equal(ShareCode.Damaged, ShareCode.ReadWithCharacters(bomb).ErrorKey);
    }

    [Fact]
    public void ACodeOfTheOlderKinds_KeepsTheOlderCaps()
    {
        Assert.Equal(16384, ShareCode.MaxJsonBytes);
        Assert.Equal(8192, ShareCode.MaxCodeLength);
        // The old readers keep their own, smaller cap for a code of their own kind.
        Assert.Equal(ShareCode.Damaged, ShareCode.ReadLook("EMP-P1:" + new string('A', ShareCode.MaxCodeLength)).ErrorKey);
        Assert.Equal(ShareCode.Damaged, ShareCode.ReadLayout("EMP-L1:" + new string('A', ShareCode.MaxCodeLength)).ErrorKey);
        var look = ShareCode.Look(new Profile());
        var json = Json(look);
        int size = Encoding.UTF8.GetByteCount(json);
        Assert.Equal("", ShareCode.ReadLook(Pack("EMP-P1:", json + new string(' ', ShareCode.MaxJsonBytes - size))).ErrorKey);
        Assert.Equal(ShareCode.Damaged, ShareCode.ReadLook(Pack("EMP-P1:", json + new string(' ', ShareCode.MaxJsonBytes - size + 1))).ErrorKey);
    }

    // ── the remap ────────────────────────────────────────────────────────────

    [Fact]
    public void ARenamedCharacter_TakesTheCodesData_AndAskedForNothingElse()
    {
        var (s, p) = Source();
        var code = Read(ShareCode.WithCharacters(s, p)!);
        var (d, made) = Destination();
        const string Zulu = "Fixture Zulu", Xray = "Fixture Xray";
        made.ThumbnailPositions[Zulu] = new ThumbnailRect { X = 1, Y = 1, Width = 1, Height = 1 };
        made.CustomColors[Zulu] = new CustomColorEntry { Border = "AAAAAA", Text = "BBBBBB", InactiveBorder = "CCCCCC" };
        made.SecondaryThumbnails[Zulu] = new SecondaryThumbnailSettings { Opacity = 1 };            // the code has one for Alpha: replaced
        made.Hotkeys[Zulu] = new HotkeyBinding { Key = "F5" };                                        // not carried: stays
        made.PerClientCores[Zulu] = 2;
        made.ThumbnailPositions[Xray] = new ThumbnailRect { X = 7, Y = 7, Width = 7, Height = 7 };    // not mapped: untouched
        made.Groups["Fixture Miners"] = new ThumbnailGroup { Name = "Fixture Miners", Color = "#123456", Members = { Zulu, Xray } };
        var other = d.Profiles["Other"] = new Profile();
        other.ThumbnailPositions[Zulu] = new ThumbnailRect { X = 9 };
        other.Hotkeys[Zulu] = new HotkeyBinding { Key = "F4" };
        var otherBefore = JsonSerializer.Serialize(other);

        int applied = code.ApplyTo(d, made, new Dictionary<int, string> { [0] = Zulu });             // Alpha -> Zulu, the others skipped

        Assert.Equal(1, applied);
        Assert.DoesNotContain(Alpha, made.ThumbnailPositions.Keys);
        Assert.Equal(10.5, made.ThumbnailPositions[Zulu].X);                                         // the code's data wins
        Assert.Equal("0xe36a0d", made.CustomColors[Zulu].Border);
        Assert.Equal(150, made.SecondaryThumbnails[Zulu].Opacity);
        Assert.Equal("F5", made.Hotkeys[Zulu].Key);
        Assert.Equal(2, made.PerClientCores[Zulu]);
        Assert.Equal(7, made.ThumbnailPositions[Xray].X);
        Assert.Equal(new[] { Xray, Zulu }, made.Groups["Fixture Miners"].Members.OrderBy(m => m));   // Zulu back in, by the code's word
        Assert.Equal("#123456", made.Groups["Fixture Miners"].Color);                                 // the player's group keeps its colour
        Assert.Equal(Zulu, made.AutoSelectCharacters);
        Assert.Equal(otherBefore, JsonSerializer.Serialize(d.Profiles["Other"]));                     // another profile: untouched
    }

    [Fact]
    public void ASkippedCharacter_LeavesNoDataBehind()
    {
        var (s, p) = Source();
        var code = Read(ShareCode.WithCharacters(s, p)!);
        var (d, made) = Destination();
        code.ApplyTo(d, made, new Dictionary<int, string> { [1] = Bravo });                          // only Bravo
        Assert.Equal(new[] { Bravo }, made.ThumbnailPositions.Keys);
        Assert.Equal(new[] { Bravo }, made.ThumbnailVisibility.Keys);
        Assert.Empty(made.CustomColors);
        Assert.Empty(made.Crops);
        Assert.Empty(made.DontMinimizeClients);
        Assert.Equal(new[] { Bravo }, made.ClientSlotExcluded);
        Assert.Equal(Bravo, made.AutoSelectCharacters);
        Assert.Empty(made.ClientSlots[0].Characters);
        Assert.Equal(new[] { Bravo }, made.HotkeyGroups["Fixture Cycle"].Characters);
        Assert.Empty(d.ThumbnailAnnotations);
        Assert.Empty(d.ThumbnailLabelStyles);
        Assert.Equal(new[] { Bravo }, Assert.Single(made.ThumbnailGroups).Members);
        // A group no mapped character is in is not made, a global one or a profile one.
        Assert.DoesNotContain("Fixture Miners", made.Groups.Keys);
        // The look is the code's whatever the mapping.
        var (d2, empty) = Destination();
        Assert.Equal(0, code.ApplyTo(d2, empty, new Dictionary<int, string>()));
        Assert.Equal(180, empty.ThumbnailOpacity);
        Assert.Empty(empty.ThumbnailPositions);
        Assert.Empty(empty.ThumbnailGroups);
    }

    [Fact]
    public void TwoCharactersMappedToOne_FirstWins_AndABlankOrBadRoleIsIgnored()
    {
        var (s, p) = Source();
        var code = Read(ShareCode.WithCharacters(s, p)!);
        var (d, made) = Destination();
        int applied = code.ApplyTo(d, made, new Dictionary<int, string> { [0] = "Fixture Zulu", [1] = "fixture zulu", [2] = "  ", [9] = "Fixture Nine", [-1] = "Fixture Minus" });
        Assert.Equal(1, applied);
        Assert.Equal(new[] { "Fixture Zulu" }, made.ThumbnailPositions.Keys);
        Assert.Equal(10.5, made.ThumbnailPositions["Fixture Zulu"].X);                               // Alpha's, not Bravo's
        Assert.Equal(1, made.ThumbnailVisibility["Fixture Zulu"]);
    }

    [Fact]
    public void TheSettingsWideStores_OnlyGain_NeverReplaceWhatTheCharacterHas()
    {
        var (s, p) = Source();
        var code = Read(ShareCode.WithCharacters(s, p)!);
        var (d, made) = Destination();
        d.ThumbnailAnnotations["fixture alpha"] = "Mine";
        d.ThumbnailLabelStyles[Alpha] = new ThumbnailLabelStyle { Color = "#000000", Size = 9 };
        made.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Fixture Own", Color = "#00ff00", Members = { Alpha } });
        code.ApplyTo(d, made, code.DefaultMapping(code.Characters));
        Assert.Equal("Mine", d.ThumbnailAnnotations["fixture alpha"]);
        Assert.DoesNotContain(Alpha, d.ThumbnailAnnotations.Keys);
        Assert.Equal(("#000000", 9), (d.ThumbnailLabelStyles[Alpha].Color, d.ThumbnailLabelStyles[Alpha].Size));
        Assert.Equal(new[] { Alpha }, made.ThumbnailGroups.First(g => g.Name == "Fixture Own").Members);   // already in a group: not added to a second
        Assert.Equal(new[] { Bravo }, made.ThumbnailGroups.First(g => g.Name == "Fixture Fleet").Members); // Bravo had none: joins
    }

    [Fact]
    public void ASlot_IsJoinedByName_NeverMade_AndALocalSlotOfTheCharacterIsLeft()
    {
        var (s, p) = Source();
        var code = Read(ShareCode.WithCharacters(s, p)!);
        var d = new AppSettings();
        var made = new Profile();
        made.ClientSlots.Add(new ClientSlot { Name = "Fixture Right", Characters = { Alpha } });
        made.ClientSlots.Add(new ClientSlot { Name = "fixture left" });                                 // the name matches ignoring case
        code.ApplyTo(d, made, code.DefaultMapping(code.Characters));
        Assert.Equal(2, made.ClientSlots.Count);                                                        // none made
        Assert.Empty(made.ClientSlots[0].Characters);                                                    // Alpha moved: one slot at most
        Assert.Equal(new[] { Alpha, Charlie }, made.ClientSlots[1].Characters);
        // No slot of that name here: nothing is made and a character keeps the slot it had.
        var made2 = new Profile();
        made2.ClientSlots.Add(new ClientSlot { Name = "Fixture Right", Characters = { Alpha } });
        code.ApplyTo(d, made2, code.DefaultMapping(code.Characters));
        Assert.Equal(new[] { Alpha }, Assert.Single(made2.ClientSlots).Characters);
    }

    [Fact]
    public void TheDefaultMapping_IsTheSameNameIgnoringCase_InTheLocalSpelling()
    {
        var (s, p) = Source();
        var code = Read(ShareCode.WithCharacters(s, p)!);
        var map = code.DefaultMapping(new[] { "fixture alpha", "Somebody Else", "", "FIXTURE CHARLIE", "fixture alpha" });
        Assert.Equal(new Dictionary<int, string> { [0] = "fixture alpha", [2] = "FIXTURE CHARLIE" }, map);
        Assert.Empty(code.DefaultMapping(Array.Empty<string>()));
    }

    [Fact]
    public void ACharacterWithAnEmojiOrAccent_RoundTripsByName()
    {
        var s = new AppSettings();
        var p = new Profile();
        p.ThumbnailVisibility["Fixture Éloïse Ünal"] = 1;
        p.ThumbnailVisibility["Fixture \U0001F680 Rocket"] = 1;
        var code = Read(ShareCode.WithCharacters(s, p)!);
        Assert.Equal(new[] { "Fixture Éloïse Ünal", "Fixture \U0001F680 Rocket" }.OrderBy(n => n, StringComparer.OrdinalIgnoreCase), code.Characters);
    }

    [Fact]
    public void TheCodeSource_NamesNoFile_NoLog_AndNoHotkeyApi()
    {
        var source = SourceText.Code("Services", "ProfileCode.cs");
        foreach (var word in new[] { "File.", "Directory.", "Path.", "DebugLog", "ErrorLog", "Log.", "Console.", "Debug.", "string.Format", "HotkeyService", "RegisterHotKey", ".Hotkeys[" })
            Assert.DoesNotContain(word, source);
    }
}
