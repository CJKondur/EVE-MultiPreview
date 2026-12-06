using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #58: a group's own alert sound, for every event or for one. The text in the settings key, the
/// picture App publishes, and the order in which a sound is chosen.</summary>
public class GroupSoundsTests
{
    private const string A = "Fixture Alpha", B = "Fixture Bravo Two", C = "Fixture Charlie";
    private const string Ding = @"C:\Sounds\ding.wav", Horn = @"C:\Sounds\horn.wav", Bell = @"C:\Sounds\bell.wav", Own = @"C:\Sounds\own.wav";

    private static void Colour(AppSettings s, string name, params string[] members) =>
        s.ThumbnailGroups.Add(new ThumbnailGroup { Name = name, Color = "#00FF00", Members = members.ToList() });

    private static string Sounds(params (string Group, string Event, string Path)[] sounds)
    {
        string text = "";
        foreach (var (group, evt, path) in sounds) text = GroupSoundChoices.Set(text, group, evt, path);
        return text;
    }

    private static GroupSounds Published(AppSettings s, string sounds)
    {
        var picture = new GroupSounds();
        picture.Publish(s, sounds);
        return picture;
    }

    // ── the text ─────────────────────────────────────────────────────────────

    [Fact]
    public void TheText_RoundTrips_AndWhatCanNotBeReadIsNoSound()
    {
        var text = Sounds(("Miners", GroupSoundChoices.EveryEvent, Ding), ("Miners", "mine_cargo_full", Horn), ("PvP", "attack", Bell));
        Assert.DoesNotContain('\n', text);
        var read = GroupSoundChoices.Read(text);
        Assert.Equal(Ding, read["Miners"][GroupSoundChoices.EveryEvent]);
        Assert.Equal(Horn, read["Miners"]["mine_cargo_full"]);
        Assert.Equal(Bell, read["PvP"]["attack"]);

        Assert.Equal(text, GroupSoundChoices.Set(text, "PvP", "attack", Bell));      // the same choice: the same text
        Assert.False(GroupSoundChoices.Read(GroupSoundChoices.Set(text, "PvP", "attack", "  ")).ContainsKey("PvP"));   // blank clears

        foreach (var bad in new[] { null, "", "  ", "not json", "[1,2]", "{\"Miners\":7}", "{\"Miners\":{\"attack\":true}}", "{\"Miners\":{\"attack\":\"   \"}}" })
            Assert.Empty(GroupSoundChoices.Read(bad));
        Assert.Empty(GroupSoundChoices.Read("{\"Miners\":{\"attack\":\"" + new string('x', GroupSoundChoices.MaxPath + 1) + "\"}}"));
    }

    /// <summary>IDEAS P88 (Plan 25), for the sounds as for the alert choices: half a character written as an escape,
    /// in a group's name, an event's key or a sound's path, loses that entry alone. The text with half a character
    /// as it is can't be taken by .NET at all and holds no sound.</summary>
    [Fact]
    public void AnEntryWithHalfACharacter_LosesOnlyItself_AndTheRestIsKept()
    {
        string escaped = "\\" + "u" + "D83D";
        string ding = Ding.Replace("\\", "\\\\"), horn = Horn.Replace("\\", "\\\\");
        string text = "{\"Miners\":{\"attack\":\"" + ding + "\",\"x" + escaped + "\":\"" + horn + "\",\"decloak\":\"" + horn + "\",\"bad\":\"C:\\\\Sounds\\\\" + escaped + ".wav\"},"
            + "\"M" + escaped + "\":{\"attack\":\"" + horn + "\"},\"PvP\":{\"attack\":\"" + horn + "\"}}";
        var read = GroupSoundChoices.Read(text);
        Assert.Equal(new[] { "Miners", "PvP" }, read.Keys.OrderBy(k => k, System.StringComparer.Ordinal));
        Assert.Equal(new[] { "attack", "decloak" }, read["Miners"].Keys.OrderBy(k => k, System.StringComparer.Ordinal));
        Assert.Equal(Ding, read["Miners"]["attack"]);
        Assert.Equal(Horn, read["Miners"]["decloak"]);
        Assert.Equal(Horn, read["PvP"]["attack"]);
        // the next write leaves out what could not be read
        Assert.Equal("{\"Miners\":{\"attack\":\"" + ding + "\",\"decloak\":\"" + horn + "\"},\"Ore\":{\"attack\":\"" + ding + "\"},\"PvP\":{\"attack\":\"" + horn + "\"}}",
            GroupSoundChoices.Set(text, "Ore", "attack", Ding));

        string half = ((char)0xD83D).ToString();
        Assert.Empty(GroupSoundChoices.Read("{\"Miners\":{\"attack\":\"" + ding + "\"},\"M" + half + "\":{\"attack\":\"" + horn + "\"}}"));
    }

    [Fact]
    public void AChangeThatWouldNotReadBackWhole_IsNotMade()
    {
        var full = "";
        for (int i = 0; i < GroupSoundChoices.MaxGroups; i++) full = GroupSoundChoices.Set(full, "G" + i, "attack", Ding);
        Assert.Equal(GroupSoundChoices.MaxGroups, GroupSoundChoices.Read(full).Count);
        Assert.Equal(full, GroupSoundChoices.Set(full, "One too many", "attack", Ding));
        Assert.Equal(full, GroupSoundChoices.Set(full, "", "attack", Ding));
        Assert.Equal(full, GroupSoundChoices.Set(full, new string('n', GroupSoundChoices.MaxName + 1), "attack", Ding));
    }

    [Fact]
    public void TheSounds_StayWithTheirGroup_AndGoWithIt()
    {
        var text = Sounds(("Miners", "*", Ding), ("PvP", "attack", Bell));
        var before = new HashSet<string> { "Miners", "PvP" };

        var renamed = GroupSoundChoices.Follow(text, before, new HashSet<string> { "Diggers", "PvP" }, "Miners", "Diggers");
        Assert.Equal(Ding, GroupSoundChoices.Read(renamed)["Diggers"]["*"]);
        Assert.False(GroupSoundChoices.Read(renamed).ContainsKey("Miners"));

        // Renamed onto a name another group has: that group keeps its own, and gets the renamed one's where it has none.
        var merged = GroupSoundChoices.Follow(Sounds(("Miners", "*", Ding), ("Miners", "attack", Horn), ("PvP", "attack", Bell)),
            before, new HashSet<string> { "PvP" }, "Miners", "PvP");
        Assert.Equal(Bell, GroupSoundChoices.Read(merged)["PvP"]["attack"]);
        Assert.Equal(Ding, GroupSoundChoices.Read(merged)["PvP"]["*"]);

        var deleted = GroupSoundChoices.Follow(text, before, new HashSet<string> { "PvP" });
        Assert.False(GroupSoundChoices.Read(deleted).ContainsKey("Miners"));
        Assert.Equal(text, GroupSoundChoices.Follow(text, before, before));             // nothing to do: the same text

        Assert.False(GroupSoundChoices.Read(GroupSoundChoices.Forget(text, "PvP")).ContainsKey("PvP"));
        Assert.False(GroupSoundChoices.Read(GroupSoundChoices.ForgetEvent(text, "attack")).ContainsKey("PvP"));
    }

    // ── the picture ──────────────────────────────────────────────────────────

    [Fact]
    public void NoPicture_ForAnswersNull()
    {
        var s = new AppSettings();
        Colour(s, "Miners", A);
        foreach (var none in new[] { "", null, "{}", "not json" })
        {
            var picture = Published(s, none!);
            Assert.False(picture.Any);
            Assert.Null(picture.For(A, "attack"));
        }
        Assert.Null(new GroupSounds().For(A, "attack"));                                 // before anything was published
        Assert.False(Published(s, Sounds(("Nobody", "*", Ding))).Any);                    // a sound of a group that does not exist
        var empty = new AppSettings();
        Colour(empty, "Miners");
        Assert.False(Published(empty, Sounds(("Miners", "*", Ding))).Any);                // a group without a member
    }

    [Fact]
    public void ASoundForTheEvent_BeatsASoundForEveryEvent_AndAmongEqualsTheFirstGroupDecides()
    {
        var s = new AppSettings();
        Colour(s, "Miners", A, B);
        Colour(s, "PvP", A, C);
        var picture = Published(s, Sounds(("Miners", "*", Ding), ("PvP", "attack", Bell), ("PvP", "*", Horn)));

        Assert.Equal(Bell, picture.For(A, "attack"));                  // PvP's sound for this event beats Miners' for every event
        Assert.Equal(Ding, picture.For(A, "mine_cargo_full"));         // both say "every event": Miners comes first
        Assert.Equal(Ding, picture.For(B, "attack"));
        Assert.Equal(Bell, picture.For(C, "attack"));
        Assert.Equal(Horn, picture.For(C, "decloak"));
        Assert.Equal(Ding, picture.For("fixture alpha", "decloak"));   // a character's name, ignoring case, as the groups match it
        Assert.Null(picture.For("Fixture Echo", "attack"));            // in no group
        Assert.Null(picture.For("", "attack"));

        Assert.Equal(new[] { (A, "Miners") }, GroupSounds.Overlaps(s, Sounds(("Miners", "*", Ding), ("PvP", "*", Horn)), "PvP"));
        Assert.Empty(GroupSounds.Overlaps(s, Sounds(("PvP", "*", Horn)), "PvP"));
    }

    // ── the choice ───────────────────────────────────────────────────────────

    [Fact]
    public void WithNoGroupSound_TheChoiceIsTheOneOfBefore()
    {
        var s = new AppSettings { AlertSoundFile = Ding };
        s.AlertSounds["attack"] = Own;
        Assert.Equal(Own, AlertSoundChoice.FileToPlay(s, "attack", _ => true, null));
        Assert.Equal(Ding, AlertSoundChoice.FileToPlay(s, "decloak", _ => true, null));
        Assert.Equal(AlertSoundChoice.FileToPlay(s, "attack", _ => true), AlertSoundChoice.FileToPlay(s, "attack", _ => true, null));
        Assert.Equal(Own, AlertSoundChoice.FileToPlay(s, "attack", _ => true, "   "));
    }

    [Fact]
    public void AGroupsSound_BeatsTheEventsOwn_UnlessItsFileIsGone()
    {
        var s = new AppSettings { AlertSoundFile = Ding };
        s.AlertSounds["attack"] = Own;
        Assert.Equal(Bell, AlertSoundChoice.FileToPlay(s, "attack", _ => true, Bell));
        Assert.Equal(Own, AlertSoundChoice.FileToPlay(s, "attack", file => file != Bell, Bell));      // the group's file is gone
        Assert.Equal(Ding, AlertSoundChoice.FileToPlay(s, "decloak", file => file != Bell, Bell));
    }
}
