using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #14: the command palette's matcher. Pure: names in, rows out. Each test names the mistake it would catch.</summary>
public class PaletteMatcherTests
{
    private static PaletteEntry E(PaletteKind kind, string? name) =>
        new(kind, name, new RemoteCommand(RemoteVerb.Focus, name ?? ""));

    private static PaletteEntry C(string name) => E(PaletteKind.Character, name);

    private static string[] Names(string query, params PaletteEntry[] entries) =>
        PaletteMatcher.Match(query, entries).Select(e => e.Name!).ToArray();

    [Fact]
    public void A_word_prefix_ranks_above_a_substring_even_when_the_substring_name_is_shorter()
    {
        // "Pro" holds "ro" inside a word, "Ashen Road" starts a word with it: the longer name must win.
        Assert.Equal(new[] { "Ashen Road", "Pro" }, Names("ro", C("Pro"), C("Ashen Road")));
    }

    [Fact]
    public void A_substring_inside_a_word_still_matches_and_a_stranger_does_not()
    {
        Assert.Equal(new[] { "Ashen Road" }, Names("oad", C("Ashen Road"), C("Bob")));
        Assert.Empty(Names("zzz", C("Ashen Road")));
    }

    [Fact]
    public void Any_word_of_the_name_may_start_with_the_token_and_hyphens_and_underscores_break_words()
    {
        // "x-Road" and "x_Road" have the word "Road"; "Pro" only has "ro" inside a word.
        Assert.Equal(new[] { "x-Road", "x_Road", "Pro" }, Names("ro", C("Pro"), C("x_Road"), C("x-Road")));
    }

    [Fact]
    public void A_token_with_an_apostrophe_or_hyphen_or_underscore_starts_a_word_when_it_starts_a_blank_separated_word()
    {
        // The names are split at ' - _ for the word list, so "o'b" can never start a piece; it must still count as a prefix of
        // the blank-separated word "O'Brien". "Bo'b" is shorter but only holds it inside: the prefix match comes first.
        Assert.Equal(new[] { "O'Brien Smith", "Bo'b" }, Names("o'b", C("Bo'b"), C("O'Brien Smith")));
        Assert.Equal(new[] { "Mary Jean-Luc Picard", "Xjean-lx" }, Names("jean-l", C("Xjean-lx"), C("Mary Jean-Luc Picard")));
        Assert.Equal(new[] { "Fixture_alpha one", "Xfixture_a" }, Names("fixture_a", C("Xfixture_a"), C("Fixture_alpha one")));
        // a token at the very start of the name, and a piece after the break, still work
        Assert.Equal(new[] { "O'Brien" }, Names("o'brien", C("O'Brien"), C("Bob")));
        Assert.Equal(new[] { "O'Brien" }, Names("brien", C("O'Brien"), C("Bob")));
    }

    [Fact]
    public void Case_makes_no_difference_on_either_side()
    {
        Assert.Equal(new[] { "ashen road" }, Names("ASHEN", C("ashen road")));
        Assert.Equal(new[] { "ASHEN ROAD" }, Names("ashen", C("ASHEN ROAD")));
    }

    [Fact]
    public void Accents_make_no_difference_on_either_side()
    {
        Assert.Equal(new[] { "José Núñez" }, Names("jose nun", C("José Núñez")));
        Assert.Equal(new[] { "Jose Nunez" }, Names("JOSÉ NÚÑ", C("Jose Nunez")));
        Assert.Equal(new[] { "Zoë" }, Names("zoe", C("Zoë")));   // a word-prefix match after the accent is gone
    }

    [Fact]
    public void Every_token_must_match_in_any_order_and_blanks_between_tokens_do_not_matter()
    {
        var entries = new[] { C("Ashen Road"), C("Ashen Hill"), C("Road Ashen") };
        Assert.Equal(new[] { "Ashen Road", "Road Ashen" }, Names("ash ro", entries));
        Assert.Equal(new[] { "Ashen Road", "Road Ashen" }, Names("  ro \t ash  ", entries));
        Assert.Empty(Names("ash zzz", entries));
    }

    [Fact]
    public void A_name_whose_tokens_all_start_words_ranks_above_one_that_needs_a_substring_for_one_token()
    {
        // "Ashbroad": "ash" starts the word, "oad" is only inside it. "Ashen Oadley" starts words with both, though longer.
        Assert.Equal(new[] { "Ashen Oadley", "Ashbroad" }, Names("ash oad", C("Ashbroad"), C("Ashen Oadley")));
    }

    [Fact]
    public void Within_a_class_the_shorter_name_comes_first()
    {
        Assert.Equal(new[] { "Rex", "Rex Alpha", "Rex Alpha Two" }, Names("re", C("Rex Alpha Two"), C("Rex"), C("Rex Alpha")));
    }

    [Fact]
    public void Equal_names_tie_by_kind_character_label_group_profile_whatever_order_they_come_in()
    {
        var rows = PaletteMatcher.Match("ana", new[]
        {
            E(PaletteKind.Profile, "Ana"), E(PaletteKind.Group, "Ana"), E(PaletteKind.Label, "Ana"), E(PaletteKind.Character, "Ana"),
        });
        Assert.Equal(new[] { PaletteKind.Character, PaletteKind.Label, PaletteKind.Group, PaletteKind.Profile }, rows.Select(r => r.Kind));
    }

    [Fact]
    public void The_kind_breaks_a_tie_only_after_length_the_shorter_group_beats_the_longer_character()
    {
        Assert.Equal(new[] { "Ana", "Anabel" }, Names("an", C("Anabel"), E(PaletteKind.Group, "Ana")));
    }

    [Fact]
    public void Same_kind_same_length_ties_by_ordinal_so_capitals_come_first()
    {
        // an ignore-case or culture comparison would keep "bob" first
        Assert.Equal(new[] { "Bob", "bob" }, Names("bo", C("bob"), C("Bob")));
        Assert.Equal(new[] { "Abd", "Abe" }, Names("ab", C("Abe"), C("Abd")));
    }

    [Fact]
    public void At_most_twelve_rows_come_back_and_they_are_the_best_twelve()
    {
        var entries = Enumerable.Range(1, 20).Select(i => C($"Pilot {i:00}")).ToList();
        entries.Add(C("Pi"));   // the shortest: must survive the cut
        var rows = Names("pi", entries.ToArray());
        Assert.Equal(PaletteMatcher.MaxResults, rows.Length);
        Assert.Equal(12, PaletteMatcher.MaxResults);
        Assert.Equal("Pi", rows[0]);
        Assert.Equal("Pilot 11", rows[^1]);
    }

    [Fact]
    public void An_empty_query_gives_the_running_characters_only_in_the_order_handed_in()
    {
        var rows = PaletteMatcher.Match("", new[]
        {
            C("Zed"), E(PaletteKind.Label, "Miner"), E(PaletteKind.Group, "Ratting"), C("Abe"), E(PaletteKind.Profile, "Home"),
        });
        Assert.Equal(new[] { "Zed", "Abe" }, rows.Select(r => r.Name));
    }

    [Fact]
    public void A_blank_or_missing_query_is_an_empty_query_and_is_capped_too()
    {
        var entries = Enumerable.Range(1, 20).Select(i => C($"Pilot {i:00}")).ToArray();
        var expected = entries.Take(12).Select(e => e.Name).ToArray();
        Assert.Equal(expected, PaletteMatcher.Match("   ", entries).Select(r => r.Name));
        Assert.Equal(expected, PaletteMatcher.Match(null, entries).Select(r => r.Name));
    }

    [Fact]
    public void A_query_matches_every_kind_not_only_characters()
    {
        var rows = Names("ra", C("Rafa"), E(PaletteKind.Label, "Ratter"), E(PaletteKind.Group, "Rats"), E(PaletteKind.Profile, "Raid"));
        Assert.Equal(new[] { "Rafa", "Rats", "Raid", "Ratter" }, rows);   // length, then character/group/profile
    }

    [Fact]
    public void Entries_with_no_name_are_ignored_and_never_throw()
    {
        var entries = new[] { E(PaletteKind.Character, null), E(PaletteKind.Character, ""), E(PaletteKind.Label, "   "), E(PaletteKind.Character, "   "), C("Ana") };
        Assert.Equal(new[] { "Ana" }, Names("", entries));
        Assert.Equal(new[] { "Ana" }, Names("a", entries));
        Assert.Empty(Names("zzz", entries));
    }

    [Fact]
    public void A_query_over_sixty_four_characters_is_cut_to_sixty_four()
    {
        // 70 a's would not be a prefix of a 64-a name; the cut query is.
        var name = new string('a', 64);
        Assert.Equal(new[] { name }, Names(new string('a', 70), C(name)));
    }

    [Fact]
    public void A_cut_that_splits_a_surrogate_pair_does_not_throw()
    {
        var query = new string('a', 63) + "\U0001F600";   // the 64-character cut leaves half of the pair
        var ex = Record.Exception(() => PaletteMatcher.Match(query, new[] { C("Ana") }));
        Assert.Null(ex);
    }

    [Fact]
    public void The_row_handed_back_is_the_entry_handed_in_with_its_command()
    {
        var entry = new PaletteEntry(PaletteKind.Group, "Ratting", new RemoteCommand(RemoteVerb.CycleGroup, "Ratting"));
        var row = Assert.Single(PaletteMatcher.Match("rat", new[] { entry }));
        Assert.Same(entry, row);
        Assert.Equal(new RemoteCommand(RemoteVerb.CycleGroup, "Ratting"), row.Command);
    }
}
