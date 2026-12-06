using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using EveMultiPreview.SettingsUi;
using FontFamily = System.Windows.Media.FontFamily;

namespace EveMultiPreview.Tests;

/// <summary>UI styles spec §11 and §16, "font coverage" (plan S3, Task 8): the eleven families MultiPreview carries, each
/// file the one its project published (SHA-256), compiled into the app; each weight a face of its own; the six without
/// Cyrillic the spec's; every character of every language drawn by the family, the next family of its chain or one of
/// Windows' symbol fonts; each licence the SIL Open Font License 1.1 with its copyright.</summary>
public class BundledFontsTests
{
    /// <summary>Each file as its project published it (Task 8's table).</summary>
    public static readonly Dictionary<string, string> Sha256 = new(StringComparer.Ordinal)
    {
        ["Barlow/Barlow-Regular.ttf"] = "1da0b65f2389aeafb817e63a18ed30569537bfa9c1d68bb45f12c25691481068",
        ["Barlow/Barlow-Medium.ttf"] = "2f51d2a9de6641d33bc2a7c3e7081c37388587377430cc99c89d0d514c52f687",
        ["Barlow/Barlow-SemiBold.ttf"] = "4921fa2882d1835d2f487b3b1121ba483373726c50f92f5381d078846e36f61d",
        ["Barlow/OFL.txt"] = "186d750eb496a4c17a76385f82be6aea2ac1cf2de074a811d63786cf374ea73f",
        ["IBMPlexSans/IBMPlexSans-Regular.ttf"] = "975dcda37d80f038dcd143c22e33ca2d97a0cc5a929aace1c749153b0fe1afa5",
        ["IBMPlexSans/IBMPlexSans-SemiBold.ttf"] = "a20caf8286023a6a7a85e40b1d2a4ae9fc3e3b1f9eda8f4c542dd4986af67bb1",
        ["IBMPlexSans/OFL.txt"] = "7e6b2818edbd8f6a01ae80641cc8f16a51080d08fb4e532be3a0b6f74adb07da",
        ["IBMPlexMono/IBMPlexMono-Regular.ttf"] = "7c6fbddca4b700be918f5f6183d9bd4464fa427fe435f0b480d77fe2bb8c5a43",
        ["IBMPlexMono/IBMPlexMono-Medium.ttf"] = "98fbd727aae340b236955879dabed4d991aac9e8e90b3b2a67ce4a59221cc97c",
        ["IBMPlexMono/OFL.txt"] = "7e6b2818edbd8f6a01ae80641cc8f16a51080d08fb4e532be3a0b6f74adb07da",
        ["Figtree/Figtree-Regular.ttf"] = "448d74e778cc9774db27bd86cf451bba982b2e4dc348f610390eb6e3439cf6ca",
        ["Figtree/Figtree-Medium.ttf"] = "358a4de79ae6c3fd7c6a54fcd778c1101ba376af75b8463e715df6988387bc19",
        ["Figtree/Figtree-SemiBold.ttf"] = "35fc4508d627f8402a7d5ae91d842d1adb36846eea902c0a849642afecd0ac74",
        ["Figtree/Figtree-Bold.ttf"] = "71a35e2bd92a05427e2dc9897bab41f8a865800e148238007735b5934508198a",
        ["Figtree/OFL.txt"] = "140d37233e7f3ce7313798befa9600893bcceaf41a55fa0fa5ad52f7f657a268",
        ["Rubik/Rubik-Regular.ttf"] = "81518bc58b15cfa0cdf4bb149b63032121b691ecf298fc7da6fd2063fb80517e",
        ["Rubik/Rubik-Medium.ttf"] = "0a72404de99c51a873eeb4c1f6fb6188a29716911f44dada1b8fa56d79f0c0d2",
        ["Rubik/Rubik-SemiBold.ttf"] = "9dd8106397ee57ba6950f0c40ca68b774c40bc210b3f8827c4e778e9c1c3d332",
        ["Rubik/OFL.txt"] = "472cbe7c25441df63e9c7864b43eb3c0f4b3df950c66a76224e6cfe1eae843fb",
        ["Overpass/Overpass-Regular.ttf"] = "bf107d7ae99031c2193cd187acc9d4e5ebd45b6ea0e6845159ce68f87eb623aa",
        ["Overpass/Overpass-SemiBold.ttf"] = "d72444ce96344d20cb4b0798dde08c45a8fd22b152e7dec03fc8da5d58ef1e9f",
        ["Overpass/Overpass-Bold.ttf"] = "623f1f421fecc29095d76b3aa472c409e1b0b5db70ef2b3ba4b699546ce3d4af",
        ["Overpass/OFL.txt"] = "86e5ff25c701ec446d20b1a85b02ee6d36de8503a7288a4c948f5459809af1f0",
        ["OverpassMono/OverpassMono-Regular.ttf"] = "8ae8acc4e4c0febde3dfd26a5e5ff116e3ca3eab84ca3049d3f6f24bd7ae8bbb",
        ["OverpassMono/OverpassMono-SemiBold.ttf"] = "99e78a4419e6498a8bbfb36bc0d59670e5226d038d137f06785aeed4a67fe44f",
        ["OverpassMono/OFL.txt"] = "86e5ff25c701ec446d20b1a85b02ee6d36de8503a7288a4c948f5459809af1f0",
        ["Saira/Saira-Regular.ttf"] = "7b7ca56a5bd93823bbbc9c815fd1569cfd1d78627d319b11b6ca95d12af191ea",
        ["Saira/Saira-SemiBold.ttf"] = "5c759178c6d339f4e9bc7064f1139b4250730e184c2eb2613c2a00a27634aa6c",
        ["Saira/OFL.txt"] = "f2665d4718b452b3818a877191355ac884a6b9b419d35408fe7ee487e9e8f30f",
        ["SairaCondensed/SairaCondensed-Bold.ttf"] = "647c3a2f6183d1d4908c0edf8fff4f5e0c4a1854f2303f4d93f1cc3dd2a1c0d3",
        ["SairaCondensed/OFL.txt"] = "f2665d4718b452b3818a877191355ac884a6b9b419d35408fe7ee487e9e8f30f",
        ["DMSans/DMSans-Regular.ttf"] = "a95a338942aa357145427be7c963ff691f9fe859c3512d9c0483e1914d57a208",
        ["DMSans/DMSans-Medium.ttf"] = "26af1a05d62906ffc3316ee6b4cbaf7ae86a1e607c5b9d89c64ec37f85063fbf",
        ["DMSans/DMSans-SemiBold.ttf"] = "52897fabe96fa9dfe59b52681b57493f6bdce268ca3add5b82d701460ecc100d",
        ["DMSans/DMSans-Bold.ttf"] = "6a6924b35d757e32b21d611733d5b9a7bb6234b07b75334b0e2d2359985b26ee",
        ["DMSans/OFL.txt"] = "9af36190332437f5ecd09974de43c1f7c77a310a996cdd8ceb25628b458840e1",
        ["Archivo/Archivo-Regular.ttf"] = "59fbfd8a9bb41301bfe950e7b097fd42d52af224a07761e2c1b2c959a4c9cf9a",
        ["Archivo/Archivo-Medium.ttf"] = "6d42123d7954e72600b2e29284a9c8c95cddb4372b21cd3d2a5e8cd4f231f36b",
        ["Archivo/Archivo-Bold.ttf"] = "951a0ebab63b1bb0d90a26c27625bda803d570dace3851fa2f1eea65852d8983",
        ["Archivo/OFL.txt"] = "108b4e57c9c796d3d38d0428ca7ee39de47ad93187302718d9b2d8864b9b716b",
    };

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    [Fact]
    public void TheCatalogue_IsTheSpecsElevenFamilies_And29Files()
    {
        Assert.Equal(new[] { "Barlow", "IBM Plex Sans", "IBM Plex Mono", "Figtree", "Rubik", "Overpass", "Overpass Mono", "Saira", "Saira Condensed", "DM Sans", "Archivo" },
            BundledFonts.All.Select(f => f.Name));
        Assert.Equal(29, BundledFonts.All.Sum(f => f.Files.Count));
        Assert.All(BundledFonts.All, f => Assert.Equal(f.Files.Count, f.Weights.Count));
        Assert.Equal(40, Sha256.Count);
    }

    /// <summary>Each file on disk and compiled into the app is the one its project published.</summary>
    [Fact]
    public void EveryFile_IsItsProjectsOwn_OnDiskAndCompiledIn()
    {
        var problems = new List<string>();
        foreach (var f in BundledFonts.All)
            foreach (var file in f.Files.Append("OFL.txt"))
            {
                var key = f.Folder + "/" + file;
                var disk = File.ReadAllBytes(RepoPaths.File("Resources", "Fonts", f.Folder, file));
                if (Hash(disk) != Sha256[key]) problems.Add(key + " on disk is not the project's file");
                using var stream = BundledFonts.Open("resources/fonts/" + f.Folder + "/" + file);
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                if (Hash(copy.ToArray()) != Sha256[key]) problems.Add(key + " compiled in is not the project's file");
            }
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    }

    /// <summary>The faces of a family that are files (not simulated), by weight.</summary>
    private static List<(int Weight, GlyphTypeface Face)> Faces(FontFamily family) =>
        family.GetTypefaces().Where(t => t.Style == FontStyles.Normal)
            .Select(t => t.TryGetGlyphTypeface(out var g) ? (t.Weight.ToOpenTypeWeight(), g) : (0, null!))
            .Where(x => x.Item2 != null && x.Item2.StyleSimulations == StyleSimulations.None).ToList();

    /// <summary>Spec §11.1, "a test proves that each weight a style asks for is drawn by a different face".</summary>
    [Fact]
    public void EachWeight_IsAFaceOfItsOwn() => Sta.Run(() =>
    {
        var problems = new List<string>();
        foreach (var f in BundledFonts.All)
        {
            var faces = Faces(BundledFonts.FamilyOf(f));
            var weights = faces.Select(x => x.Weight).OrderBy(w => w).ToList();
            if (!weights.SequenceEqual(f.Weights.OrderBy(w => w))) problems.Add($"{f.Name}: faces {string.Join(",", weights)}, not {string.Join(",", f.Weights)}");
            if (faces.Select(x => x.Face.FontUri).Distinct().Count() != faces.Count) problems.Add($"{f.Name}: two weights share a file");
        }
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    });

    private static readonly string Russian = "АБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдеёжзийклмнопрстуфхцчшщъыьэюя";

    /// <summary>Spec §13: the families without Cyrillic are exactly Barlow, Figtree, Saira, Saira Condensed, DM Sans and
    /// Archivo; the catalogue says so too.</summary>
    [Fact]
    public void TheFamiliesWithoutCyrillic_AreTheSpecsSix() => Sta.Run(() =>
    {
        var without = BundledFonts.All.Where(f => !Faces(BundledFonts.FamilyOf(f)).All(x => Russian.All(c => x.Face.CharacterToGlyphMap.ContainsKey(c))))
            .Select(f => f.Name).ToList();
        Assert.Equal(new[] { "Barlow", "Figtree", "Saira", "Saira Condensed", "DM Sans", "Archivo" }, without);
        Assert.Equal(without, BundledFonts.All.Where(f => !f.Cyrillic).Select(f => f.Name));
    });

    private static HashSet<int> Map(string family)
    {
        var map = new HashSet<int>();
        foreach (var t in new FontFamily(family).GetTypefaces())
            if (t.TryGetGlyphTypeface(out var g) && g.StyleSimulations == StyleSimulations.None)
                foreach (var c in g.CharacterToGlyphMap.Keys) map.Add(c);
        return map;
    }

    /// <summary>Spec §16, "font coverage", style × language: every character of a language's strings is in the family, or
    /// in the next family of its chain (the language's own for Chinese, Japanese and Korean, else Segoe UI), or in one of
    /// Windows' symbol fonts (the arrows, ticks and emoji no text font has, spec §13).</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("es")]
    [InlineData("it")]
    [InlineData("ru")]
    [InlineData("zh")]
    [InlineData("ja")]
    [InlineData("ko")]
    public void EveryCharacter_OfALanguage_IsDrawn_InEveryFamily(string lang) => Sta.Run(() =>
    {
        var strings = lang == "en" ? ShellHarness.English() : ShellHarness.Language(lang);
        var chars = strings.Values.SelectMany(s => s).Where(c => !char.IsWhiteSpace(c) && !char.IsControl(c) && !char.IsSurrogate(c)).Select(c => (int)c).ToHashSet();
        var next = Map(lang switch { "ja" => "Yu Gothic UI", "ko" => "Malgun Gothic", "zh" => "Microsoft YaHei UI", _ => "Segoe UI" });
        var symbols = new[] { "Segoe UI Symbol", "Segoe UI Emoji", "Segoe Fluent Icons", "Segoe MDL2 Assets" }.SelectMany(Map).ToHashSet();
        var problems = new List<string>();
        foreach (var f in BundledFonts.All)
        {
            var own = Faces(BundledFonts.FamilyOf(f)).SelectMany(x => x.Face.CharacterToGlyphMap.Keys).ToHashSet();
            var missing = chars.Where(c => !own.Contains(c) && !next.Contains(c) && !symbols.Contains(c)).ToList();
            if (missing.Count > 0) problems.Add($"{f.Name}, {lang}: {string.Join(" ", missing.Take(20).Select(c => $"U+{c:X4}"))}");
        }
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    });

    /// <summary>Spec §11.1, "the menus": a carried family is loaded into the process for the WinForms menus, which then draw
    /// in it; a family that is not carried gives nothing (the menu takes it by name, or Segoe UI).</summary>
    [Fact]
    public void TheMenus_DrawInTheLooksCarriedFamily() => Sta.Run(() =>
    {
        foreach (var name in new[] { "Figtree", "DM Sans", "IBM Plex Sans", "Rubik", "Saira" })
        {
            using var font = BundledFonts.MenuFont(name, 9.75f);
            Assert.True(font != null, $"{name}: no menu font; Windows' last refusal: {BundledFonts.LastRefusal ?? "none"}");
            Assert.Equal(name, font!.FontFamily.Name);
        }
        Assert.Null(BundledFonts.MenuFont("Segoe UI", 9.75f));
        using var look = TestStyles.Use(UiStyles.Daylight);
        using var strip = new System.Windows.Forms.ContextMenuStrip();
        EveMultiPreview.Views.FluentMenu.Style(strip, showIcons: false);
        Assert.Equal("Figtree", strip.Font.Name);
    });

    /// <summary>Final review M-1: a family Windows refused once (a transient GDI+ failure, injected) is not kept empty: the
    /// next call loads it, and the menus draw in it from then on.</summary>
    [Fact]
    public void AFamilyRefusedOnce_IsLoadedOnTheNextCall() => Sta.Run(() =>
    {
        const string family = "Overpass Mono";
        int loads = 0;
        BundledFonts.Forget(family);
        BundledFonts.Loading = name =>
        {
            if (name != family) return;
            if (loads++ == 0) throw new System.Runtime.InteropServices.ExternalException("Fixture: a transient GDI+ failure");
        };
        try
        {
            Assert.Null(BundledFonts.MenuFont(family, 9.75f));
            Assert.Contains("Fixture: a transient GDI+ failure", BundledFonts.LastRefusal);
            using var font = BundledFonts.MenuFont(family, 9.75f);
            Assert.True(font != null, $"not loaded on the second call; Windows' last refusal: {BundledFonts.LastRefusal}");
            Assert.Equal(family, font!.FontFamily.Name);
            using var again = BundledFonts.MenuFont(family, 9.75f);
            Assert.Equal(2, loads);   // kept once it loaded
        }
        finally { BundledFonts.Loading = null; }
    });

    /// <summary>M-1: a family Windows keeps refusing is tried <see cref="BundledFonts.Tries"/> times a run, then given up
    /// (not tried again on every menu).</summary>
    [Fact]
    public void AFamilyAlwaysRefused_IsTriedABoundedNumberOfTimes() => Sta.Run(() =>
    {
        const string family = "IBM Plex Mono";
        int loads = 0;
        BundledFonts.Forget(family);
        BundledFonts.Loading = name =>
        {
            if (name != family) return;
            loads++;
            throw new System.Runtime.InteropServices.ExternalException("Fixture: GDI+ refuses");
        };
        try
        {
            for (int i = 0; i < BundledFonts.Tries + 3; i++) Assert.Null(BundledFonts.MenuFont(family, 9.75f));
            Assert.Equal(BundledFonts.Tries, loads);
        }
        finally
        {
            BundledFonts.Loading = null;
            BundledFonts.Forget(family);   // a later test loads it afresh
        }
    });

    /// <summary>Spec §11.1: each family's licence is the SIL Open Font License 1.1 with the family's copyright.</summary>
    [Fact]
    public void EachLicence_IsTheOpenFontLicence_WithItsCopyright()
    {
        Assert.All(BundledFonts.All, f =>
        {
            var text = BundledFonts.Licence(f);
            Assert.Contains("SIL OPEN FONT LICENSE Version 1.1", text);
            Assert.Contains(f.Copyright, text);
        });
    }

    /// <summary>Plan S5, item 8: the font folders hold exactly the files the catalogue (App settings › About › Fonts) names
    /// (moved here from LookWordsTests, Task 11 review).</summary>
    [Fact]
    public void EveryFontFolder_HoldsExactlyTheCataloguesFiles_AndItsLicence()
    {
        var root = RepoPaths.File("Resources", "Fonts");
        var onDisk = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var named = BundledFonts.All.SelectMany(f => f.Files.Append("OFL.txt").Select(n => f.Folder + "/" + n))
            .Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Equal(named, onDisk);
    }
}
