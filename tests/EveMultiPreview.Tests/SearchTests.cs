using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class SearchTests
{
    private static readonly PageDef[] Pages =
    {
        new("thumbs.look", NavGroup.Thumbnails, new[]
        {
            new SectionDef("thumbs.look.size", new PageItem[]
            {
                new SettingItem(Setting.Slider("thumbs.look.opacity", s => s.ThumbnailOpacity, 0, 100)),
                new SettingItem(Setting.Toggle("thumbs.look.hover", s => s.OpacityOnHover)),
            }),
        }),
        new("app.general", NavGroup.App, new[]
        {
            new SectionDef("app.general.lang", new PageItem[]
            {
                new ActionRow("app.general.logs", new[] { new ActionDef("app.general.openLogs", _ => { }) }),
                new EditorItem("app.general.table"),
            }),
        }),
    };

    private static readonly HelpTopic[] Topics = { new("thumbs.look", "fading", new[] { "thumbs.look.opacity" }) };

    private static readonly Dictionary<string, string> En = new()
    {
        ["L.S.Nav.Thumbnails"] = "Thumbnails",
        ["L.S.Nav.App"] = "App",
        ["L.S.Page.thumbs.look"] = "Appearance",
        ["L.S.Page.app.general"] = "General",
        ["L.S.Sec.thumbs.look.size"] = "Size and opacity",
        ["L.S.Sec.app.general.lang"] = "Language",
        ["L.S.thumbs.look.opacity"] = "Opacity",
        ["L.S.thumbs.look.opacity.Desc"] = "How see-through thumbnails are.",
        ["L.S.thumbs.look.hover"] = "Full opacity on hover",
        ["L.S.app.general.logs"] = "Log files",
        ["L.S.app.general.table"] = "Keys used twice",
        ["L.S.Act.app.general.openLogs"] = "Open logs folder",
        ["L.Help.thumbs.look.fading.Title"] = "Fading thumbnails",
        ["L.Help.thumbs.look.fading.Body"] = "Lower values let the game show through.",
    };

    private static readonly Dictionary<string, string> De = new(En)
    {
        ["L.S.thumbs.look.opacity"] = "Deckkraft",
        ["L.S.Page.thumbs.look"] = "Darstellung",
    };

    private static string Get(Dictionary<string, string> d, string k) => d.TryGetValue(k, out var v) ? v : "";
    private static IReadOnlyList<SearchEntry> Index(Dictionary<string, string> lang) =>
        SearchIndex.Build(Pages, Topics, k => Get(lang, k), k => Get(En, k));

    [Fact]
    public void FindsASettingByLabel()
    {
        var hit = SearchIndex.Query(Index(En), "opac").First();
        Assert.Equal(("thumbs.look", "thumbs.look.opacity"), (hit.PageId, hit.ItemId));
        Assert.Equal("Thumbnails › Appearance", hit.Path);
    }

    [Fact]
    public void PrefixMatchesRankAboveContains() =>
        Assert.Equal(new[] { "Opacity", "Full opacity on hover" },
            SearchIndex.Query(Index(En), "opacity").Where(e => e.Kind == SearchKind.Setting).Select(e => e.Text));

    [Fact]
    public void FindsPagesActionsAndHelp()
    {
        var index = Index(En);
        Assert.Contains(SearchIndex.Query(index, "appear"), e => e.Kind == SearchKind.Page && e.PageId == "thumbs.look");
        Assert.Contains(SearchIndex.Query(index, "logs folder"), e => e.Kind == SearchKind.Action && e.ItemId == "app.general.logs");
        Assert.Contains(SearchIndex.Query(index, "show through"), e => e.Kind == SearchKind.Help && e.ItemId == "thumbs.look.opacity");
    }

    [Fact]
    public void FindsAHandBuiltEditorByItsCardTitle()
    {
        var hit = SearchIndex.Query(Index(En), "used twice").Single();
        Assert.Equal((SearchKind.Setting, "app.general", "app.general.table"), (hit.Kind, hit.PageId, hit.ItemId));
    }

    [Fact]
    public void FindsASectionByTitle()
    {
        var hit = SearchIndex.Query(Index(En), "size and").Single(e => e.Kind == SearchKind.Section);
        Assert.Equal(("thumbs.look", "thumbs.look.opacity"), (hit.PageId, hit.ItemId));
    }

    [Fact]
    public void EnglishStillMatchesInAnotherLanguage()
    {
        var hit = SearchIndex.Query(Index(De), "opacity").Single(e => e.Kind == SearchKind.Setting && e.ItemId == "thumbs.look.opacity");
        Assert.Equal("Deckkraft", hit.Text);           // shown in German, found by the English word
        Assert.Equal("Thumbnails › Darstellung", hit.Path);
    }

    [Theory]
    [InlineData("")]
    [InlineData("o")]
    [InlineData("zzzz")]
    public void ShortOrUnknownQueries_FindNothing(string q) => Assert.Empty(SearchIndex.Query(Index(En), q));

    [Fact]
    public void ResultsAreCapped()
    {
        Assert.True(SearchIndex.Query(Index(En), "op").Count > 1);    // "op" matches several entries
        Assert.Single(SearchIndex.Query(Index(En), "op", max: 1));    // and max caps them
    }

    private static readonly Dictionary<string, string> Ja = new(En)
    {
        ["L.S.thumbs.look.opacity"] = "不透明度",
        ["L.S.Page.thumbs.look"] = "外観",
    };

    [Fact]
    public void OneCjkCharacter_IsEnoughToSearch()
    {
        var hit = SearchIndex.Query(Index(Ja), "透").Single(e => e.Kind == SearchKind.Setting);
        Assert.Equal("thumbs.look.opacity", hit.ItemId);
        Assert.True(SearchIndex.IsSearchable("열"));            // Hangul too
        Assert.False(SearchIndex.IsSearchable("o"));           // one Latin letter still finds nothing
    }
}
