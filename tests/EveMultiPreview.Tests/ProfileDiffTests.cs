using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #50: comparing the active profile with another one, and taking single values across. ProfileDiff is
/// pure (Profile in, rows out); the walk is ProfileActions.CompareInteractive, driven through the fake host.</summary>
public class ProfileDiffTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private AppSettings S => _t.Service.Settings;

    private static readonly string[] AllKeys =
    {
        "L.S.Profile.Compare", "L.S.Profile.ComparePick", "L.S.Profile.CompareTitle", "L.S.Profile.CompareRow",
        "L.S.Profile.CompareNone", "L.S.Profile.CompareNoOther", "L.S.Profile.CompareTake", "L.S.Profile.CompareKeep",
        "L.S.Profile.CompareDone", "L.S.Profile.CompareEntries", "L.S.Profile.ComparePositions", "L.S.Profile.ComparePositionsTitle",
    };

    private static string Str(string key) => SettingsContext.Str(key);

    // ── Compare ──────────────────────────────────────────────────────────────

    [Fact]
    public void TwoEqualProfiles_GiveNoRows() => Assert.Empty(ProfileDiff.Compare(new Profile(), new Profile()));

    [Fact]
    public void OneChangedValue_GivesOneRow_WithBothTexts()
    {
        var row = Assert.Single(ProfileDiff.Compare(new Profile { ThumbnailOpacity = 80 }, new Profile { ThumbnailOpacity = 150 }));
        Assert.Equal("ThumbnailOpacity", row.Property);
        Assert.Equal("80", row.TextMine);
        Assert.Equal("150", row.TextOther);
    }

    /// <summary>The first bind of a card or editor ("AppSettings.X" or "Profile.X") names the property it shows.</summary>
    private static HashSet<string> FirstBound() =>
        SettingsRegistry.Items
            .Select(i => i switch { SettingItem s => s.Setting.Binds.FirstOrDefault(), EditorItem e => e.Binds.FirstOrDefault(), _ => null })
            .Where(b => b != null).Select(b => b![(b!.IndexOf('.') + 1)..]).ToHashSet();

    [Fact]
    public void TheRows_UseTheRegistryTitles_AndFallBackToTheName()
    {
        var bound = SettingsRegistry.Settings.First(d => d.Binds.Count > 0 && d.Binds[0] == "AppSettings.ThumbnailOpacity");
        var row = Assert.Single(ProfileDiff.Compare(new Profile(), new Profile { ThumbnailOpacity = 150 }));
        Assert.Equal(bound.LabelKey, row.LabelKey);

        // A property that no card or editor binds first has no title: the row carries the name.
        var unbound = UnboundScalar();
        var plain = Assert.Single(ProfileDiff.Compare(new Profile(), Changed(unbound)));
        Assert.Equal(unbound.Name, plain.Property);
        Assert.Null(plain.LabelKey);
    }

    /// <summary>A bool, int or string setting of Profile that no card or editor binds first (so no title).</summary>
    private static System.Reflection.PropertyInfo UnboundScalar()
    {
        var bound = FirstBound();
        return typeof(Profile).GetProperties().First(p => p.CanRead && p.CanWrite && p.Name != "AutoSelectCharacters"
            && (p.PropertyType == typeof(bool) || p.PropertyType == typeof(int) || p.PropertyType == typeof(string)) && !bound.Contains(p.Name));
    }

    private static Profile Changed(System.Reflection.PropertyInfo p)
    {
        var profile = new Profile();
        p.SetValue(profile, p.PropertyType == typeof(bool) ? !(bool)p.GetValue(profile)! : p.PropertyType == typeof(int) ? (int)p.GetValue(profile)! + 7 : (string)p.GetValue(profile)! + "x");
        return profile;
    }

    [Fact]
    public void PositionsAreOneRow()
    {
        // Different counts on the two sides (2 and 3), so swapping them fails.
        var mine = new Profile { ThumbnailPositions = { ["Fixture Alpha"] = new ThumbnailRect { X = 1 }, ["Fixture Gamma"] = new ThumbnailRect { X = 3 } } };
        var other = new Profile { ClientPositions = { ["Fixture Beta"] = new ClientPosition { X = 2 }, ["Fixture Delta"] = new ClientPosition { X = 4 }, ["Fixture Eps"] = new ClientPosition { X = 5 } } };
        var row = Assert.Single(ProfileDiff.Compare(mine, other));
        Assert.Equal("Positions", row.Property);
        Assert.Equal(ProfileDiff.PositionsLabelKey, row.LabelKey);      // its own title: "Window positions"
        Assert.Equal(string.Format(LocalizationService.Str(ProfileDiff.PositionsKey, "{0} window positions (taking this replaces all of yours)"), 3), row.TextOther);   // and it says taking it replaces all
        Assert.Equal(string.Format(LocalizationService.Str(ProfileDiff.EntriesKey, "{0} entries"), 2), row.TextMine);
        Assert.Empty(ProfileDiff.Compare(new Profile(), new Profile()));
    }

    [Fact]
    public void AutoSelectCharacters_IsNeverARow() =>
        Assert.Empty(ProfileDiff.Compare(new Profile { AutoSelectCharacters = "Fixture Alpha" }, new Profile { AutoSelectCharacters = "Fixture Beta" }));

    /// <summary>The rule: a value is equal when the JSON text of it is equal, with every dictionary (at any depth) read as
    /// a set of key/value pairs sorted by key, so the order two profiles happened to be filled in never makes a row.
    /// A list keeps its order: the order of a list is its meaning.</summary>
    [Fact]
    public void ADictionaryDifferingInOrderOnly_IsNotARow()
    {
        var mine = new Profile { ThumbnailVisibility = { ["Fixture Alpha"] = 1, ["Fixture Beta"] = 0 } };
        var other = new Profile { ThumbnailVisibility = { ["Fixture Beta"] = 0, ["Fixture Alpha"] = 1 } };
        Assert.Equal(new[] { "Fixture Alpha", "Fixture Beta" }, mine.ThumbnailVisibility.Keys);
        Assert.Equal(new[] { "Fixture Beta", "Fixture Alpha" }, other.ThumbnailVisibility.Keys);
        Assert.Empty(ProfileDiff.Compare(mine, other));

        other.ThumbnailVisibility["Fixture Beta"] = 1;                    // a real difference still is one
        Assert.Single(ProfileDiff.Compare(mine, other));

        var a = new Profile { DontMinimizeClients = { "Fixture Alpha", "Fixture Beta" } };
        var b = new Profile { DontMinimizeClients = { "Fixture Beta", "Fixture Alpha" } };
        Assert.Single(ProfileDiff.Compare(a, b));                           // a list is ordered
    }

    [Fact]
    public void ListsAndDictionariesShowTheirCount_AndANullListNeverThrows()
    {
        var mine = new Profile { DontMinimizeClients = { "Fixture Alpha", "Fixture Beta" } };
        var other = new Profile { DontMinimizeClients = null! };
        var row = Assert.Single(ProfileDiff.Compare(mine, other));
        Assert.Equal(string.Format(LocalizationService.Str("L.S.Profile.CompareEntries", "{0} entries"), 2), row.TextMine);
        Assert.Equal(string.Format(LocalizationService.Str("L.S.Profile.CompareEntries", "{0} entries"), 0), row.TextOther);

        var dict = Assert.Single(ProfileDiff.Compare(new Profile(), new Profile { Hotkeys = { ["Fixture Alpha"] = new HotkeyBinding { Key = "F1" }, ["Fixture Beta"] = new HotkeyBinding { Key = "F2" }, ["Fixture Gamma"] = new HotkeyBinding { Key = "F3" } } }));
        Assert.Contains("3", dict.TextOther);
        Assert.DoesNotContain("F1", dict.TextOther);                       // the entries are not listed
    }

    [Fact]
    public void LongTextIsCutAt80()
    {
        var row = Assert.Single(ProfileDiff.Compare(new Profile { AppliedLayoutPreset = new string('x', 200) }, new Profile { AppliedLayoutPreset = "Wall" }));
        Assert.Equal(80, row.TextMine.Length);
        Assert.EndsWith("…", row.TextMine);
        Assert.Contains("Wall", row.TextOther);
        Assert.True(row.TextOther.Length < 80);
    }

    [Fact]
    public void RowsAreOrderedByPageThenName()
    {
        var other = new Profile
        {
            ThumbnailOpacity = 150, ShowAllColoredBorders = true, MinimizeInactiveClients = true, ManageAffinity = true, CropEnabled = true,
            ClientPositionMode = 1, AppliedLayoutPreset = "Wall", DontMinimizeClients = { "Fixture Alpha" }, ThumbnailVisibility = { ["Fixture Alpha"] = 1 },
            PerClientCores = { ["Fixture Alpha"] = 2 }, HotkeyGroups = { ["Fleet"] = new HotkeyGroup() },
        };
        var unbound = UnboundScalar();
        unbound.SetValue(other, unbound.GetValue(Changed(unbound)));
        var rows = ProfileDiff.Compare(new Profile(), other);
        Assert.True(rows.Count >= 8);
        Assert.Contains(unbound.Name, rows.Select(r => r.Property));

        var pages = SettingsRegistry.AllPages.ToList();
        int PageIndex(ProfileDiffRow r)
        {
            if (r.LabelKey == null) return int.MaxValue;
            var item = SettingsRegistry.Items.First(i => i switch { SettingItem s => s.Setting.LabelKey == r.LabelKey, EditorItem e => e.LabelKey == r.LabelKey, _ => false });
            return pages.IndexOf(SettingsRegistry.PageOf(item.Id)!);
        }
        var keys = rows.Select(r => (Page: PageIndex(r), r.Property)).ToList();
        Assert.True(keys.Select(k => k.Page).Distinct().Count() > 2, "the test must span several pages");
        Assert.Equal(keys.OrderBy(k => k.Page).ThenBy(k => k.Property, StringComparer.Ordinal).ToList(), keys);
        Assert.Equal(int.MaxValue, keys[^1].Page);                           // the rows without a card come last
        Assert.Equal(rows.Select(r => r.Property), ProfileDiff.Compare(new Profile(), other).Select(r => r.Property));   // stable
    }

    // ── CopyOne ──────────────────────────────────────────────────────────────

    [Fact]
    public void CopyOne_ClonesTheValue_NeverSharesTheObject()
    {
        var source = new Profile { Hotkeys = { ["Fixture Alpha"] = new HotkeyBinding { Key = "F1" } }, ThumbnailOpacity = 150 };
        var dest = new Profile();
        ProfileDiff.CopyOne(source, dest, "Hotkeys", null);                  // null settings: these profiles belong to none, no group choices to follow
        ProfileDiff.CopyOne(source, dest, "ThumbnailOpacity", null);
        Assert.Equal(150, dest.ThumbnailOpacity);
        Assert.NotSame(source.Hotkeys, dest.Hotkeys);
        Assert.NotSame(source.Hotkeys["Fixture Alpha"], dest.Hotkeys["Fixture Alpha"]);
        source.Hotkeys["Fixture Alpha"].Key = "F9";                          // the source changes after the copy…
        source.Hotkeys["Fixture Beta"] = new HotkeyBinding { Key = "F2" };
        Assert.Equal("F1", dest.Hotkeys["Fixture Alpha"].Key);               // …the copy does not
        Assert.Single(dest.Hotkeys);
        Assert.Empty(new Profile().Hotkeys);                         // and nothing else was touched
        Assert.Equal(new Profile().ShowAllColoredBorders, dest.ShowAllColoredBorders);
    }

    [Fact]
    public void CopyOne_Groups_CarriesTheAlertChoices()
    {
        var s = S;
        s.HotkeyGroups["Fleet"] = new HotkeyGroup { Characters = { "Fixture Alpha" } };
        s.Profiles["Roam"] = new Profile { HotkeyGroups = { ["Scouts"] = new HotkeyGroup { Characters = { "Fixture Beta" } } }, Groups = { ["Wing"] = new ThumbnailGroup { Name = "Wing" } } };
        var text = GroupAlertChoices.Set("", "Fleet", "decloak", false);
        s.GroupAlertProfiles = GroupAlertChoices.Set(text, "Scouts", "attack", false);
        var mine = s.Profiles["Default"];
        var roam = s.Profiles["Roam"];

        ProfileDiff.CopyOne(roam, mine, "HotkeyGroups", s);                  // Fleet goes with the copy, and so do its choices
        Assert.Equal(new[] { "Scouts" }, mine.HotkeyGroups.Keys);
        Assert.Equal(new[] { "Scouts" }, GroupAlertChoices.Read(s.GroupAlertProfiles).Keys);

        ProfileDiff.CopyOne(roam, mine, "Groups", s);
        Assert.Equal(new[] { "Wing" }, mine.Groups.Keys);
        Assert.NotSame(roam.Groups["Wing"], mine.Groups["Wing"]);
        Assert.Equal(new[] { "Scouts" }, GroupAlertChoices.Read(s.GroupAlertProfiles).Keys);
    }

    [Fact]
    public void CopyOne_Positions_CopiesBothTables()
    {
        var source = new Profile
        {
            ThumbnailPositions = { ["Fixture Alpha"] = new ThumbnailRect { X = 5 } },
            ClientPositions = { ["Fixture Alpha"] = new ClientPosition { X = 7 } },
        };
        var dest = new Profile { ThumbnailPositions = { ["Fixture Gone"] = new ThumbnailRect() } };
        ProfileDiff.CopyOne(source, dest, "Positions", null);   // null settings: no group choices to follow here
        Assert.Equal(new[] { "Fixture Alpha" }, dest.ThumbnailPositions.Keys);
        Assert.Equal(5, dest.ThumbnailPositions["Fixture Alpha"].X);
        Assert.Equal(7, dest.ClientPositions["Fixture Alpha"].X);
        Assert.NotSame(source.ThumbnailPositions["Fixture Alpha"], dest.ThumbnailPositions["Fixture Alpha"]);
        Assert.Empty(ProfileDiff.Compare(source, dest));
    }

    [Theory]
    [InlineData("NoSuchSetting")]
    [InlineData("")]
    [InlineData("AutoSelectCharacters")]
    [InlineData("ThumbnailPositions")]                                       // only through "Positions"
    public void CopyOne_UnknownProperty_Throws(string property)
    {
        var dest = new Profile();
        Assert.Throws<ArgumentException>(() => ProfileDiff.CopyOne(new Profile { AutoSelectCharacters = "Fixture Alpha" }, dest, property, null));
        Assert.Equal("", dest.AutoSelectCharacters);
    }

    // ── the walk ─────────────────────────────────────────────────────────────

    private Profile MakeOther(string name, Action<Profile>? change = null)
    {
        var other = new Profile();
        ProfileCopy.CopyFull(S, S.Profiles[S.LastUsedProfile], other);
        change?.Invoke(other);
        S.Profiles[name] = other;
        return other;
    }

    [Fact]
    public void Compare_WithAnIdenticalProfile_SaysNothingDiffers()
    {
        MakeOther("Mining");
        _t.Host.CharacterAnswer = "Mining";
        ProfileActions.CompareInteractive(_t.Ctx);
        Assert.Equal(string.Format(Str("L.S.Profile.CompareNone"), "Mining"), _t.Host.Toasts.Single());
        Assert.Empty(_t.Host.Confirms);
        Assert.Equal(0, _t.Host.Reloads);
    }

    [Fact]
    public void Compare_TakeThenKeepThenCancel_AndCancelStopsTheWalk()
    {
        var en = TestStrings.English();
        LocalizationService.DetachedStrings = key => en.TryGetValue(key, out var v) ? v : null;
        try
        {
            var mining = MakeOther("Mining", p => { p.ThumbnailOpacity = 150; p.ShowAllColoredBorders = true; p.ManageAffinity = true; p.CropEnabled = true; });
            var mine = S.Profiles["Default"];
            var rows = ProfileDiff.Compare(mine, mining);
            Assert.Equal(4, rows.Count);
            _t.Host.CharacterAnswer = "Mining";
            _t.Host.ChoiceAnswers.Enqueue(true);                               // row 1: take it
            _t.Host.ChoiceAnswers.Enqueue(false);                              // row 2: keep mine
            _t.Host.ChoiceAnswers.Enqueue(null);                               // row 3: Cancel, with a fourth row still to come
            _t.Host.ChoiceAnswer = true;                                       // anything asked after that would be taken

            ProfileActions.CompareInteractive(_t.Ctx);

            Assert.Equal(3, _t.Host.Confirms.Count);                           // the walk stops at Cancel: row 4 is never asked
            Assert.Contains("Mining", _t.Host.Confirms[0]);                     // the title names the other profile
            var body = _t.Host.ConfirmBodies[0];
            Assert.Contains("Mining", body);
            Assert.Contains(rows[0].TextMine, body);
            Assert.Contains(rows[0].TextOther, body);
            Assert.All(_t.Host.ChoiceButtons, b => Assert.Equal((en["L.S.Profile.CompareTake"], en["L.S.Profile.CompareKeep"]), b));
            Assert.All(_t.Host.ChoiceSafe, safe => Assert.Equal(SafeAnswer.Second, safe));   // P92: "Keep mine" is the default
            // Exactly the first row was taken; the kept row, the cancelled row and the unasked row are still different.
            Assert.Equal(rows.Skip(1).Select(r => r.Property), ProfileDiff.Compare(mine, mining).Select(r => r.Property));
            Assert.Equal(string.Format(en["L.S.Profile.CompareDone"], 1, "Mining"), _t.Host.Toasts.Single());   // a value taken before Cancel stays taken
            Assert.Equal(1, _t.Host.Reloads);
            Assert.Contains("applied", _t.Calls);                              // live, and saved
            // Nothing was written to the other profile.
            Assert.Equal(150, mining.ThumbnailOpacity);
            Assert.True(mining.ShowAllColoredBorders && mining.ManageAffinity && mining.CropEnabled);
        }
        finally { LocalizationService.DetachedStrings = null; }
    }

    private static string[] Chosen(AppSettings s) => GroupAlertChoices.Read(s.GroupAlertProfiles).Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();

    /// <summary>Taking the key groups of another profile through the walk: the groups that go with the copy forget their
    /// alert choices (a null settings handed to CopyOne would leave them).</summary>
    [Fact]
    public void Compare_TakingTheGroups_MakesTheAlertChoicesFollow()
    {
        S.HotkeyGroups["Fleet"] = new HotkeyGroup { Characters = { "Fixture Alpha" } };
        var mining = MakeOther("Mining", p => p.HotkeyGroups = new Dictionary<string, HotkeyGroup> { ["Scouts"] = new HotkeyGroup { Characters = { "Fixture Beta" } } });
        var text = GroupAlertChoices.Set("", "Fleet", "decloak", false);
        S.GroupAlertProfiles = GroupAlertChoices.Set(text, "Scouts", "attack", false);
        var row = Assert.Single(ProfileDiff.Compare(S.Profiles["Default"], mining));
        Assert.Equal("HotkeyGroups", row.Property);
        _t.Host.CharacterAnswer = "Mining";
        _t.Host.ChoiceAnswer = true;

        ProfileActions.CompareInteractive(_t.Ctx);

        Assert.Equal(new[] { "Scouts" }, S.Profiles["Default"].HotkeyGroups.Keys);
        Assert.Equal(new[] { "Scouts" }, Chosen(S));                           // Fleet is gone from every profile, so are its choices
    }

    /// <summary>A profile hotkey can switch the profile while the question is open. The walk then stops: the answer is not
    /// copied into the profile that is no longer the active one, and nothing is applied.</summary>
    [Fact]
    public void Compare_IfTheProfileChangesWhileAsking_StopsWithoutCopyingMore()
    {
        var mining = MakeOther("Mining", p => { p.ThumbnailOpacity = 150; p.ShowAllColoredBorders = true; p.ManageAffinity = true; });
        var mine = S.Profiles["Default"];
        var rows = ProfileDiff.Compare(mine, mining);
        Assert.Equal(3, rows.Count);
        _t.Host.CharacterAnswer = "Mining";
        _t.Host.ChoiceAnswer = true;
        _t.Host.WhileAsked = () => { if (_t.Host.Confirms.Count == 2) _t.Service.SwitchProfile("Mining"); };   // while the second question is open
        _t.Calls.Clear();

        ProfileActions.CompareInteractive(_t.Ctx);

        Assert.Equal(2, _t.Host.Confirms.Count);                               // no third question
        Assert.Equal(rows.Skip(1).Select(r => r.Property), ProfileDiff.Compare(mine, mining).Select(r => r.Property));   // only row 1 was taken, into the profile it was asked for
        Assert.DoesNotContain("applied", _t.Calls);                            // nothing applied for the profile now active
        Assert.Equal(0, _t.Host.Reloads);
        Assert.Equal(150, mining.ThumbnailOpacity);
    }

    [Fact]
    public void Compare_TakingAValueTwice_StaysAClone()
    {
        var mining = MakeOther("Mining", p => p.Hotkeys["Fixture Alpha"] = new HotkeyBinding { Key = "F1" });
        _t.Host.CharacterAnswer = "Mining";
        _t.Host.ChoiceAnswer = true;
        ProfileActions.CompareInteractive(_t.Ctx);
        ProfileActions.CompareInteractive(_t.Ctx);                             // the second time nothing differs
        var mine = S.Profiles["Default"];
        Assert.NotSame(mining.Hotkeys, mine.Hotkeys);
        mine.Hotkeys["Fixture Alpha"].Key = "F5";
        Assert.Equal("F1", mining.Hotkeys["Fixture Alpha"].Key);
        Assert.Equal(string.Format(Str("L.S.Profile.CompareNone"), "Mining"), _t.Host.Toasts[^1]);
    }

    [Fact]
    public void Compare_WithSelf_OrAnUnknownProfile_IsRefusedCleanly()
    {
        var before = S.Profiles["Default"].ThumbnailOpacity;
        MakeOther("Mining", p => p.ThumbnailOpacity = before + 10);
        foreach (var answer in new[] { "Default", "Scouting" })
        {
            _t.Host.CharacterAnswer = answer;
            ProfileActions.CompareInteractive(_t.Ctx);
        }
        Assert.Equal(new[] { Str("L.S.Profile.CompareNoOther"), Str("L.S.Profile.CompareNoOther") }, _t.Host.Toasts);
        Assert.Empty(_t.Host.Confirms);
        Assert.Equal(before, S.Profiles["Default"].ThumbnailOpacity);
        Assert.Equal(0, _t.Host.Reloads);
    }

    [Fact]
    public void Compare_WithOneProfile_OnlySaysSo()
    {
        _t.Host.CharacterAnswer = "Default";
        ProfileActions.CompareInteractive(_t.Ctx);
        Assert.Equal(Str("L.S.Profile.CompareNoOther"), _t.Host.Toasts.Single());
        Assert.Empty(_t.Host.Confirms);
    }

    [Fact]
    public void TheEditor_HasTheButton_AndOnlyReachesTheWalkThroughTheActions()
    {
        var editor = SourceText.Code("SettingsUi", "Pages", "ProfileEditor.cs");
        Assert.Contains("EditorCard.Button(\"L.S.Profile.Compare\", () => ProfileActions.CompareInteractive(_ctx))", editor);
        var actions = SourceText.Code("SettingsUi", "ProfileActions.cs");
        Assert.DoesNotContain("MessageBox", actions);
        Assert.DoesNotContain("ShowDialog", actions[actions.IndexOf("public static void CompareInteractive", StringComparison.Ordinal)..]);
    }

    // ── the words ────────────────────────────────────────────────────────────

    [Fact]
    public void TheStringsAreInNineLanguages()
    {
        NewKeys.InNineLanguages(AllKeys);
        var en = TestStrings.English();
        static IEnumerable<string> Placeholders(string s) => Regex.Matches(s, @"\{\d\}").Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal);
        foreach (var lang in new[] { "de", "fr", "es", "it", "ru", "zh", "ja", "ko" })
        {
            var tr = TestStrings.Load(lang);
            foreach (var key in AllKeys)
            {
                Assert.True(Placeholders(tr[key]).SequenceEqual(Placeholders(en[key])), lang + ": placeholders of " + key);
                Assert.True(tr[key].Count(c => c == '\n') == en[key].Count(c => c == '\n'), lang + ": line breaks of " + key);
                Assert.NotEqual(en[key], tr[key]);
            }
            Assert.True(System.IO.File.ReadAllText(RepoPaths.File("Resources", $"Strings.{lang}.xaml")).Contains("x:Key=\"L.S.Profile.Compare\">"), lang);
        }
        // The row keeps the two values on lines of their own, and the help names the button by this language's own title.
        Assert.Contains("\n", en["L.S.Profile.CompareRow"]);
        foreach (var lang in new[] { "en", "de", "fr", "es", "it", "ru", "zh", "ja", "ko" })
        {
            var tr = TestStrings.LoadLabels(lang);
            Assert.Contains("**" + tr["L.S.Profile.Compare"] + "**", tr["L.Help.app.profiles.profiles.Body"]);
        }
    }
}
