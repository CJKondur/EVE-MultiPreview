using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>P14: the notes of every version a player skipped, as one text. Pure: no network, no clock.</summary>
public class ReleaseNotesTests
{
    private static readonly Version Running = new(3, 0, 0);

    private static (Version? Version, string Tag, string? Body, bool Prerelease, bool Draft) R(
        string version, string? body = "notes", bool pre = false, bool draft = false) =>
        (Version.Parse(version), "v" + version, body, pre, draft);

    private static string Combine(IEnumerable<(Version? Version, string Tag, string? Body, bool Prerelease, bool Draft)> list,
        bool pre = false, int max = 16000) => ReleaseNotes.Combine(list, Running, pre, max);

    [Fact]
    public void NewestFirst_AndOnlyNewerThanTheRunningVersion()
    {
        var text = Combine(new[] { R("3.0.1", "one"), R("3.2.0", "three"), R("2.9.0", "old"), R("3.1.0", "two") });
        Assert.Equal("Version 3.2.0\n\nthree\n\nVersion 3.1.0\n\ntwo\n\nVersion 3.0.1\n\none", text);
        Assert.DoesNotContain("old", text);
    }

    [Fact]
    public void DraftsAndPrereleases_AreLeftOut_ForAStablePlayer()
    {
        var text = Combine(new[] { R("3.3.0", "draft", draft: true), R("3.2.0", "beta", pre: true), R("3.1.0", "stable") });
        Assert.Equal("Version 3.1.0\n\nstable", text);
    }

    [Fact]
    public void PrereleasesStay_WhenAsked_ButDraftsDoNot()
    {
        var text = Combine(new[] { R("3.3.0", "draft", draft: true), R("3.2.0", "beta", pre: true), R("3.1.0", "stable") }, pre: true);
        Assert.Equal("Version 3.2.0\n\nbeta\n\nVersion 3.1.0\n\nstable", text);
    }

    [Fact]
    public void AnEqualVersion_IsNotIncluded()
    {
        Assert.Equal("", Combine(new[] { R("3.0.0", "same as running") }));
        Assert.Equal("Version 3.0.1\n\nnext", Combine(new[] { R("3.0.0"), R("3.0.1", "next") }));
    }

    [Fact]
    public void AnUnparsableTag_IsSkippedNotThrown()
    {
        var list = new (Version? Version, string Tag, string? Body, bool Prerelease, bool Draft)[]
        {
            (null, "nightly", "no version", false, false),
            (null, "v3.4.0", "read from the tag", false, false),
            (null, "", "empty tag", false, false),
            R("3.1.0", "two"),
        };
        Assert.Equal("Version 3.4.0\n\nread from the tag\n\nVersion 3.1.0\n\ntwo", Combine(list));
    }

    [Fact]
    public void TheBody_IsTrimmed()
    {
        Assert.Equal("Version 3.1.0\n\n- a fix", Combine(new[] { R("3.1.0", "\r\n  - a fix \r\n\r\n") }));
    }

    [Fact]
    public void TheCap_CutsAtABlockBoundary_AndCountsTheRest()
    {
        var long1 = new string('a', 400);
        var list = Enumerable.Range(1, 30).Select(i => R($"3.{i}.0", long1)).ToList();   // 30 versions of long notes
        var text = Combine(list, max: 1500);

        Assert.True(text.Length <= 1500);
        var blocks = text.Split("\n\n");
        Assert.Equal("Version 3.30.0", blocks[0]);                                 // newest first
        int whole = blocks.Count(b => b.StartsWith("Version ", StringComparison.Ordinal));
        Assert.Equal(whole * 2 + 1, blocks.Length);                                // heading + body per version, then the count line
        Assert.All(blocks.Where(b => b.Length == 400), b => Assert.Equal(long1, b)); // no body cut mid-way
        Assert.Equal($"… and {30 - whole} older versions", blocks[^1]);          // (more than one is left at this cap)
        Assert.InRange(whole, 1, 29);
    }

    [Fact]
    public void WhenEverythingFits_NoCountLineIsAdded()
    {
        var text = Combine(new[] { R("3.2.0", "two"), R("3.1.0", "one") }, max: 16000);
        Assert.DoesNotContain("older versions", text);
        Assert.Equal("Version 3.2.0\n\ntwo\n\nVersion 3.1.0\n\none", Combine(new[] { R("3.2.0", "two"), R("3.1.0", "one") }, max: text.Length));
    }

    [Fact]
    public void TheNewestVersion_IsKept_EvenWhenItAloneIsOverTheCap()
    {
        var text = Combine(new[] { R("3.2.0", new string('b', 5000)), R("3.1.0", "one") }, max: 1000);
        Assert.True(text.Length <= 1000);
        Assert.StartsWith("Version 3.2.0\n\nbbb", text);
        Assert.EndsWith("… and 1 older version", text);
    }

    [Fact]
    public void TheCountLine_IsSingularForOne_AndPluralOtherwise()
    {
        var long1 = new string('a', 400);
        string Tail(int versions) => Combine(Enumerable.Range(1, versions).Select(i => R($"3.{i}.0", long1)), max: 1000).Split("\n\n")[^1];
        // 1000 chars holds two whole versions (about 430 each) and the count line, never three.
        Assert.Equal("… and 1 older version", Tail(3));
        Assert.Equal("… and 2 older versions", Tail(4));
        Assert.Equal("… and 3 older versions", Tail(5));
    }

    [Fact]
    public void AnEmptyList_GivesEmpty()
    {
        Assert.Equal("", Combine(Array.Empty<(Version?, string, string?, bool, bool)>()));
        Assert.Equal("", Combine(new[] { R("2.0.0") }));                           // none newer
    }

    [Fact]
    public void ANullBody_GivesTheHeadingOnly()
    {
        Assert.Equal("Version 3.1.0", Combine(new[] { R("3.1.0", null) }));
        Assert.Equal("Version 3.2.0\n\nVersion 3.1.0\n\nx", Combine(new[] { R("3.2.0", "  "), R("3.1.0", "x") }));
    }
}
