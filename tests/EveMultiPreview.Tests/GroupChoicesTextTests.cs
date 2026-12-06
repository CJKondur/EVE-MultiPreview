using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P111: the alert choices and the sound choices share one text helper. What each writes was fixed
/// here, as literal text, before the two were folded into it: the texts are sorted, on one line, with the relaxed
/// escaping, and an empty table is the empty text. A test that read the code's own output back would pass for any
/// output; these compare with the text a player's settings file already holds.</summary>
public class GroupChoicesTextTests
{
    private const string Ding = @"C:\Sounds\ding.wav", Horn = @"C:\Sounds\horn.wav", Bell = @"C:\Sounds\bell.wav";

    private static string Esc(string path) => path.Replace("\\", "\\\\");

    private static string Alerts(params (string Group, string Event, bool? On)[] choices)
    {
        string text = "";
        foreach (var (group, evt, on) in choices) text = GroupAlertChoices.Set(text, group, evt, on);
        return text;
    }

    private static string Sounds(params (string Group, string Event, string? Path)[] sounds)
    {
        string text = "";
        foreach (var (group, evt, path) in sounds) text = GroupSoundChoices.Set(text, group, evt, path);
        return text;
    }

    [Fact]
    public void TheAlertChoicesText_IsWrittenAsItAlwaysWas()
    {
        Assert.Equal("", Alerts());
        Assert.Equal("", Alerts(("Miners", "attack", null)));                                           // clearing what is not there
        Assert.Equal("", Alerts(("Miners", "attack", false), ("Miners", "attack", null)));              // the last choice cleared: no table
        Assert.Equal("{\"Miners\":{\"attack\":false}}", Alerts(("Miners", "attack", false)));

        // sorted by ordinal comparison, groups and events alike, whatever the order they were chosen in
        var several = Alerts(("PvP", "attack", true), ("Miners", "decloak", true), ("Miners", "attack", false), ("Miners", "custom:1a2b", true));
        Assert.Equal("{\"Miners\":{\"attack\":false,\"custom:1a2b\":true,\"decloak\":true},\"PvP\":{\"attack\":true}}", several);

        // the relaxed escaping: letters of other languages, & and < are written as they are
        Assert.Equal("{\"Min\u00e9rs & <co>\":{\"attack\":true}}", Alerts(("Min\u00e9rs & <co>", "attack", true)));

        // 1 and 0 read as true and false and are written as true and false
        Assert.Equal("{\"Miners\":{\"attack\":false,\"decloak\":true}}", GroupAlertChoices.Set("{\"Miners\":{\"attack\":0,\"decloak\":1}}", "Miners", "attack", false));

        // many groups: the names sort as text, not as numbers
        var names = Enumerable.Range(0, GroupAlertChoices.MaxGroups).Select(i => "g" + i).ToList();
        string many = Alerts(names.Select(n => (n, "attack", (bool?)false)).ToArray());
        Assert.Equal("{" + string.Join(",", names.OrderBy(n => n, System.StringComparer.Ordinal).Select(n => $"\"{n}\":{{\"attack\":false}}")) + "}", many);
        Assert.Equal(many, GroupAlertChoices.Set(many, "one too many", "attack", false));               // a table that is full is not changed
    }

    [Fact]
    public void TheAlertChoicesText_ForgetRenameAndFollow_WriteAsTheyAlwaysDid()
    {
        var text = Alerts(("PvP", "attack", true), ("Miners", "decloak", true), ("Miners", "attack", false));
        Assert.Equal("{\"PvP\":{\"attack\":true}}", GroupAlertChoices.Forget(text, "Miners"));
        Assert.Equal("{\"Miners\":{\"decloak\":true}}", GroupAlertChoices.ForgetEvent(text, "attack"));  // PvP had nothing else: it goes
        Assert.Equal(text, GroupAlertChoices.Forget(text, "Nobody"));                                   // nothing to do: the same text
        Assert.Equal(text, GroupAlertChoices.ForgetEvent(text, "nothing"));
        Assert.Equal("{\"Ore\":{\"attack\":false,\"decloak\":true},\"PvP\":{\"attack\":true}}", GroupAlertChoices.Rename(text, "Miners", "Ore"));

        var before = new HashSet<string> { "Miners", "PvP" };
        Assert.Equal("{\"Ore\":{\"attack\":false,\"decloak\":true},\"PvP\":{\"attack\":true}}",
            GroupAlertChoices.Follow(text, before, new HashSet<string> { "Ore", "PvP" }, "Miners", "Ore"));
        Assert.Equal("{\"Miners\":{\"attack\":false,\"decloak\":true}}",
            GroupAlertChoices.Follow(text, before, new HashSet<string> { "Miners" }));                  // PvP is gone

        var two = Alerts(("Miners", "attack", false), ("Miners", "decloak", true), ("Ore", "attack", false));
        Assert.Equal("{\"Ore\":{\"attack\":false,\"decloak\":true}}",                                   // one group now: an "off" only where both said "off"
            GroupAlertChoices.Follow(two, new HashSet<string> { "Miners", "Ore" }, new HashSet<string> { "Ore" }, "Miners", "Ore"));
    }

    /// <summary>Half a character in a name, written out as an escape, as a settings file damaged by hand holds it
    /// (made here in code: a literal escape in source is the half itself).</summary>
    private static readonly string Damaged = "\\" + "uD83D";

    /// <summary>IDEAS P88: an entry that is skipped for being damaged does not count toward the limit of groups, and
    /// does not shift which of the others are kept: the first hundred good groups, in the file's order.</summary>
    [Fact]
    public void GroupLimit_DamagedEntriesDoNotCountAndDoNotShiftWhichAreKept()
    {
        var parts = new List<string>();
        for (int i = 0; i < GroupAlertChoices.MaxGroups + 5; i++)
        {
            if (i == 3 || i == 50 || i == 99) parts.Add($"\"d{i}{Damaged}\":{{\"attack\":false}}");
            parts.Add($"\"g{i:000}\":{{\"attack\":false}}");
        }
        var text = "{" + string.Join(",", parts) + "}";
        var read = GroupAlertChoices.Read(text);
        Assert.Equal(GroupAlertChoices.MaxGroups, read.Count);
        Assert.Equal(Enumerable.Range(0, GroupAlertChoices.MaxGroups).Select(i => $"g{i:000}"), read.Keys.OrderBy(x => x, System.StringComparer.Ordinal));
        Assert.Equal(text, GroupAlertChoices.Set(text, "new", "attack", true));                          // a full table is never written over
    }

    /// <summary>The same for the events of a group: a damaged key does not count toward the limit of events.</summary>
    [Fact]
    public void EventLimit_DamagedKeysDoNotCount()
    {
        var parts = new List<string>();
        for (int i = 0; i < GroupAlertChoices.MaxEvents + 5; i++)
        {
            if (i == 3 || i == 120) parts.Add($"\"d{i}{Damaged}\":false");
            parts.Add($"\"e{i:000}\":false");
        }
        var read = GroupAlertChoices.Read("{\"G\":{" + string.Join(",", parts) + "}}");
        Assert.Equal(GroupAlertChoices.MaxEvents, read["G"].Count);
        Assert.Equal(Enumerable.Range(0, GroupAlertChoices.MaxEvents).Select(i => $"e{i:000}"), read["G"].Keys.OrderBy(x => x, System.StringComparer.Ordinal));
    }

    [Fact]
    public void TheSoundChoicesText_IsWrittenAsItAlwaysWas()
    {
        Assert.Equal("", Sounds());
        Assert.Equal("", Sounds(("Miners", "attack", null)));
        Assert.Equal("", Sounds(("Miners", "attack", Ding), ("Miners", "attack", "   ")));              // blank clears
        Assert.Equal("{\"Miners\":{\"attack\":\"" + Esc(Ding) + "\"}}", Sounds(("Miners", "attack", "  " + Ding + " ")));   // trimmed

        var several = Sounds(("PvP", "attack", Bell), ("Miners", "mine_cargo_full", Horn), ("Miners", GroupSoundChoices.EveryEvent, Ding), ("Miners", "custom:1a2b", Bell));
        Assert.Equal("{\"Miners\":{\"*\":\"" + Esc(Ding) + "\",\"custom:1a2b\":\"" + Esc(Bell) + "\",\"mine_cargo_full\":\"" + Esc(Horn) + "\"},\"PvP\":{\"attack\":\"" + Esc(Bell) + "\"}}", several);

        const string Accent = "C:\\Sounds\\d\u00efng.wav";
        Assert.Equal("{\"Min\u00e9rs & <co>\":{\"attack\":\"" + Esc(Accent) + "\"}}", Sounds(("Min\u00e9rs & <co>", "attack", Accent)));

        var names = Enumerable.Range(0, GroupSoundChoices.MaxGroups).Select(i => "g" + i).ToList();
        string many = Sounds(names.Select(n => (n, "attack", (string?)Ding)).ToArray());
        Assert.Equal("{" + string.Join(",", names.OrderBy(n => n, System.StringComparer.Ordinal).Select(n => $"\"{n}\":{{\"attack\":\"{Esc(Ding)}\"}}")) + "}", many);
        Assert.Equal(many, GroupSoundChoices.Set(many, "one too many", "attack", Ding));
    }

    [Fact]
    public void TheSoundChoicesText_ForgetAndFollow_WriteAsTheyAlwaysDid()
    {
        var text = Sounds(("PvP", "attack", Bell), ("Miners", "decloak", Horn), ("Miners", "attack", Ding));
        Assert.Equal("{\"PvP\":{\"attack\":\"" + Esc(Bell) + "\"}}", GroupSoundChoices.Forget(text, "Miners"));
        Assert.Equal("{\"Miners\":{\"decloak\":\"" + Esc(Horn) + "\"}}", GroupSoundChoices.ForgetEvent(text, "attack"));
        Assert.Equal(text, GroupSoundChoices.Forget(text, "Nobody"));
        Assert.Equal(text, GroupSoundChoices.ForgetEvent(text, "nothing"));

        var before = new HashSet<string> { "Miners", "PvP" };
        Assert.Equal("{\"Ore\":{\"attack\":\"" + Esc(Ding) + "\",\"decloak\":\"" + Esc(Horn) + "\"},\"PvP\":{\"attack\":\"" + Esc(Bell) + "\"}}",
            GroupSoundChoices.Follow(text, before, new HashSet<string> { "Ore", "PvP" }, "Miners", "Ore"));
        Assert.Equal("{\"Miners\":{\"attack\":\"" + Esc(Ding) + "\",\"decloak\":\"" + Esc(Horn) + "\"}}",
            GroupSoundChoices.Follow(text, before, new HashSet<string> { "Miners" }));

        var two = Sounds(("Miners", GroupSoundChoices.EveryEvent, Ding), ("Ore", GroupSoundChoices.EveryEvent, Horn), ("Ore", "attack", Bell));
        Assert.Equal("{\"Ore\":{\"*\":\"" + Esc(Horn) + "\",\"attack\":\"" + Esc(Bell) + "\"}}",       // the group that had the name keeps its own
            GroupSoundChoices.Follow(two, new HashSet<string> { "Miners", "Ore" }, new HashSet<string> { "Ore" }, "Miners", "Ore"));
    }
}
