using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P55 and P56 (1), Plan 34 task 1, on inline synthetic lines (the hash-pinned fixtures are never edited): a
/// hit whose source name cannot be read counts as a player's, so PvE mode never silently drops it; a name that ends
/// "misses you" no longer fakes an English miss.</summary>
public class UnreadableAttackerTests
{
    private static string Stamp => $"[ {LogFixtures.Timestamp} ] ";

    private static string Hit(string color, string word, string name) =>
        Stamp + $"(combat) <color={color}><b>12</b> <color=0x77ffffff><font size=10>{word}</font> <b><color=0xffffffff>{name}</b><font size=10><color=0x77ffffff> - Scourge Fury Heavy Missile - Hits";

    private static string In(string word, string name) => Hit("0xffcc0000", word, name);
    private static string Out(string word, string name) => Hit("0xff00ffff", word, name);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIncomingHit_WhoseFromWordIsNotEnglish_IsAPlayersHit_AlsoInPveMode(bool pveMode)
    {
        // "von" stands for any client whose word is not "from": the name cannot be read, so it must not be taken for an NPC.
        using var golden = new GoldenLog(pveMode);
        Assert.Equal(new[] { "damage_in:player", "alert:attack:critical" }, golden.Game(In("von", "Guristas Despoiler")));
    }

    [Fact]
    public void AnEnglishNpcHit_IsStillAnNpcs_SilentInPveMode_AndAPlayersStillAlerts()
    {
        using var golden = new GoldenLog(pveMode: true);
        Assert.Equal(new[] { "damage_in:npc" }, golden.Game(In("from", "Guristas Despoiler")));
        Assert.Equal(new[] { "damage_in:player", "alert:attack:critical" }, golden.Game(In("from", "Fixture Alpha[FIXT1](Rifter)")));
    }

    [Fact]
    public void AnOutgoingHit_WhoseToWordIsNotEnglish_IsStatsOfAPlayer_AnEnglishNpcStaysAnNpc()
    {
        using var golden = new GoldenLog(pveMode: true);
        var dealt = new List<(string Name, bool IsNpc)>();
        golden.Monitor.DamageDealt += d => dealt.Add((d.SourceName, d.IsNpc));
        golden.Game(Out("an", "Sansha's Minion"));
        golden.Game(Out("to", "Sansha's Minion"));
        Assert.Equal(new[] { ("Unknown", false), ("Sansha's Minion", true) }, dealt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOutgoingHit_OnATargetNamedMissesYou_RaisesNoAttack(bool pveMode)
    {
        using var golden = new GoldenLog(pveMode);
        Assert.Equal(new[] { "damage_out" }, golden.Game(Out("to", "Fixture Bob misses you")));
    }

    [Fact]
    public void ARealEnglishMissLine_AlertsAsBefore_ColorlessAsEveWritesIt()
    {
        foreach (var shape in new[] { "combat.miss.in.npc", "combat.miss.in.weapon", "combat.miss.in.drone" })
        {
            var line = LogFixtures.English.First(l => l.Shape == shape).Line;
            Assert.DoesNotContain("<color=", line);
            using var golden = new GoldenLog();
            Assert.Equal(new[] { "alert:attack:critical" }, golden.Game(line));
        }
    }
}
