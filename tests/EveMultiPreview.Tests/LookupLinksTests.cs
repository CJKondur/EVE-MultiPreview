using System.Collections.Generic;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Plan 17 Task 3 (P1): the three lookup links on a thumbnail's right-click menu. Pure; nothing here opens a URL.</summary>
public class LookupLinksTests
{
    [Fact]
    public void Dotlan_EscapesAndUnderscoresTheName()
    {
        Assert.Equal("https://evemaps.dotlan.net/system/Old_Man_Star", LookupLinks.DotlanSystem("Old Man Star"));
        Assert.Equal("https://evemaps.dotlan.net/system/J123456", LookupLinks.DotlanSystem("J123456"));
        Assert.Equal("https://evemaps.dotlan.net/system/Jita", LookupLinks.DotlanSystem("  Jita "));

        // Whatever is in the name, it stays one path segment on the Dotlan host: no extra part, no query, no fragment.
        foreach (var name in new[] { "a/b", "../etc/passwd", "x?y=1", "x#frag", "100%", "%2F", "a..b", "a b/c?d#e%f", "Ünï cödé", "日本語", "a\\b", "a\0b", "a:b@c", "a\tb" })
        {
            var url = LookupLinks.DotlanSystem(name);
            Assert.NotNull(url);
            var uri = new System.Uri(url!);
            Assert.Equal("evemaps.dotlan.net", uri.Host);
            Assert.Equal(string.Empty, uri.Query);
            Assert.Equal(string.Empty, uri.Fragment);
            Assert.Equal(string.Empty, uri.UserInfo);
            Assert.Equal(2, uri.AbsolutePath.Trim('/').Split('/').Length);       // "system" and the one name
            Assert.StartsWith("/system/", uri.AbsolutePath);
            Assert.True(LookupLinks.IsAllowed(url!), name);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("..")]                                     // a dot segment would climb out of /system/
    public void Dotlan_BlankOrOddName_GivesNull(string? name) => Assert.Null(LookupLinks.DotlanSystem(name));

    [Fact]
    public void Dotlan_OverlongName_GivesNull()
    {
        Assert.NotNull(LookupLinks.DotlanSystem(new string('a', 64)));
        Assert.Null(LookupLinks.DotlanSystem(new string('a', 65)));
    }

    /// <summary>"a\\b" is a real backslash and "a\0b" a real NUL (C# "a\b" would be U+0008, the third case): all are
    /// escaped, so none starts a path part, a query or a fragment.</summary>
    [Theory]
    [InlineData("a\\b", "a%5Cb")]
    [InlineData("a\0b", "a%00b")]
    [InlineData("a\bz", "a%08z")]
    public void Dotlan_BackslashNulAndControlCharacters_AreEscaped(string name, string segment)
    {
        var url = LookupLinks.DotlanSystem(name);
        Assert.Equal("https://evemaps.dotlan.net/system/" + segment, url);
        var uri = new System.Uri(url!);
        Assert.Equal(string.Empty, uri.Query);
        Assert.Equal(string.Empty, uri.Fragment);
        Assert.Equal(2, uri.AbsolutePath.Trim('/').Split('/').Length);
    }

    [Fact]
    public void BrowserTarget_IsTheCanonicalUri_AndNullWhenRefused()
    {
        foreach (var url in new[] { LookupLinks.DotlanSystem("a\\b")!, LookupLinks.DotlanSystem("Old Man Star")!,
                                    LookupLinks.ZKillboardCharacter(5), LookupLinks.EveWhoCharacter(5), "HTTPS://EVEWHO.COM/character/5" })
            Assert.Equal(new System.Uri(url).AbsoluteUri, LookupLinks.BrowserTarget(url));
        Assert.Equal("https://evewho.com/character/5", LookupLinks.BrowserTarget("HTTPS://EVEWHO.COM/character/5"));   // not the original text
        foreach (var url in new[] { "http://zkillboard.com/", "https://zkillboard.com@evil.example/", "javascript:alert(1)", "", null })
            Assert.Null(LookupLinks.BrowserTarget(url));
    }

    [Fact]
    public void CharacterPages_UseOnlyTheNumericId()
    {
        Assert.Equal("https://zkillboard.com/character/2112000001/", LookupLinks.ZKillboardCharacter(2112000001));
        Assert.Equal("https://evewho.com/character/2112000001", LookupLinks.EveWhoCharacter(2112000001));
        Assert.True(LookupLinks.IsAllowed(LookupLinks.ZKillboardCharacter(1)));
        Assert.True(LookupLinks.IsAllowed(LookupLinks.EveWhoCharacter(1)));
    }

    [Theory]
    [InlineData("https://evemaps.dotlan.net/system/Jita", true)]
    [InlineData("https://zkillboard.com/character/1/", true)]
    [InlineData("https://evewho.com/character/1", true)]
    [InlineData("HTTPS://EVEWHO.COM/character/1", true)]
    [InlineData("http://zkillboard.com/character/1/", false)]                    // not https
    [InlineData("https://example.com/", false)]
    [InlineData("https://github.com/CJKondur/EVE-MultiPreview", false)]
    [InlineData("https://zkillboard.com@evil.example/", false)]                  // the host is evil.example
    [InlineData("https://evil.example@zkillboard.com/", false)]                  // userinfo on an allowed host: refused too
    [InlineData("https://zkillboard.com.evil.example/", false)]                  // a look-alike
    [InlineData("https://evil-zkillboard.com/", false)]
    [InlineData("https://sub.zkillboard.com/", false)]
    [InlineData("https://zkillboard.com:8443/", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("/character/1", false)]                                          // relative
    [InlineData("", false)]
    [InlineData("zkillboard.com", false)]
    public void IsAllowed_AcceptsTheThreeHostsOverHttps_AndNothingElse(string url, bool allowed) =>
        Assert.Equal(allowed, LookupLinks.IsAllowed(url));

    [Fact]
    public void IsAllowed_NullIsRefused() => Assert.False(LookupLinks.IsAllowed(null!));

    [Fact]
    public void CharacterId_FindsTheIdByName_IgnoringCase_AndNullForUnknownOrLoginScreen()
    {
        var cache = new Dictionary<string, AhkCharCacheEntry>
        {
            ["2112000001"] = new() { Name = "Fixture Pilot" },
            ["2112000002"] = new() { Name = "Fixture Scout" },
            ["not-a-number"] = new() { Name = "Fixture Broken" },
            ["0"] = new() { Name = "Fixture Zero" },
            ["2112000003"] = new() { Name = null },
        };
        Assert.Equal(2112000001L, LookupLinks.CharacterId(cache, "Fixture Pilot"));
        Assert.Equal(2112000002L, LookupLinks.CharacterId(cache, "fixture SCOUT"));
        Assert.Null(LookupLinks.CharacterId(cache, "Fixture Nobody"));
        Assert.Null(LookupLinks.CharacterId(cache, "Fixture Broken"));              // the key is not an id
        Assert.Null(LookupLinks.CharacterId(cache, "Fixture Zero"));
        Assert.Null(LookupLinks.CharacterId(cache, "EVE"));                         // the login screen
        Assert.Null(LookupLinks.CharacterId(cache, ""));
        Assert.Null(LookupLinks.CharacterId(cache, "   "));
        Assert.Null(LookupLinks.CharacterId(null, "Fixture Pilot"));                // no cache yet
        Assert.Null(LookupLinks.CharacterId(new Dictionary<string, AhkCharCacheEntry>(), "Fixture Pilot"));
    }

    [Theory]
    [InlineData("Turnur", 5, "https://evemaps.dotlan.net/range/Redeemer,5/Turnur")]
    [InlineData("Turnur", 0, "https://evemaps.dotlan.net/range/Redeemer,0/Turnur")]
    [InlineData("Turnur", 9, "https://evemaps.dotlan.net/range/Redeemer,5/Turnur")]     // clamped to 5
    [InlineData("Turnur", -2, "https://evemaps.dotlan.net/range/Redeemer,0/Turnur")]    // clamped to 0
    [InlineData("a/../b", 5, "https://evemaps.dotlan.net/range/Redeemer,5/a%2F..%2Fb")] // one escaped segment, as /system/
    public void DotlanRange_IsTheHullFromTheSystem_AtAClampedLevel(string system, int level, string url) =>
        Assert.Equal(url, LookupLinks.DotlanRange(system, "Redeemer", level));

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("..")]
    public void DotlanRange_NoUsableSystem_GivesNull(string? system) => Assert.Null(LookupLinks.DotlanRange(system, "Redeemer", 5));

    [Fact]
    public void RangeClasses_AreTheEightAskedFor_InOrder() =>
        Assert.Equal(new[] { "Redeemer", "Archon", "Gaia", "Bane", "Rhea", "Rorqual", "Nyx", "Avatar" },
            LookupLinks.RangeClasses.Select(c => c.DotlanShip));
}
