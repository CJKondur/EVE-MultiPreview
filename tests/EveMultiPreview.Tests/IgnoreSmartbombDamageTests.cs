using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Per-profile "Ignore smartbomb damage" option: suppresses attack alerts and under-fire flashes on
/// incoming smartbomb hits while continuing to record damage for stats and still alerting on other weapons.</summary>
public class IgnoreSmartbombDamageTests
{
    private const string Stamp = "[ 2026.01.01 00:00:00 ] ";

    private static string PlayerHit(string attacker, string weapon, string? quality = "Hits") =>
        quality == null
            ? Stamp + $"(combat) <color=0xffcc0000><b>142</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>{attacker}</b><font size=10><color=0x77ffffff> - {weapon}"
            : Stamp + $"(combat) <color=0xffcc0000><b>142</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>{attacker}</b><font size=10><color=0x77ffffff> - {weapon} - {quality}";

    private static string LegacyBoldHit(string attacker, string weapon) =>
        Stamp + $"(combat) <color=0xffcc0000><b>142</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>{attacker}</b> <b> - {weapon} - Hits</b>";

    // ── Weapon extraction & classification ───────────────────────────────────

    [Theory]
    [InlineData("Large EMP Smartbomb II", true)]
    [InlineData("Medium Plasma Smartbomb I", true)]
    [InlineData("Small Proton Smartbomb II", true)]
    [InlineData("Large Graviton Smartbomb II", true)]
    [InlineData("Imperial Navy Large EMP Smartbomb", true)]
    [InlineData("Centus X-Type Large Plasma Smartbomb", true)]
    [InlineData("Estamel's Modified Large Graviton Smartbomb", true)]
    [InlineData("Small YF-12a Smartbomb", true)]
    [InlineData("Large 'Vehemence' Shockwave Charge", true)]
    [InlineData("Medium 'Notos' Explosive Charge", true)]
    [InlineData("'Notos' Compact Large Proton Smartbomb", true)]
    [InlineData("Small Rudimentary Concussion Bomb I", true)]
    [InlineData("Large Degenerative Concussion Bomb I", true)]
    [InlineData("Bombe intelligente IEM grande II", true)]
    [InlineData("Bomba inteligente PEM grande II", true)]
    [InlineData("Concussion Bomb", false)]            // Stealth Bomber bomb: must NOT be ignored
    [InlineData("Electron Bomb", false)]              // Stealth Bomber bomb
    [InlineData("Shrapnel Bomb", false)]              // Stealth Bomber bomb
    [InlineData("125mm Gatling AutoCannon II", false)]
    [InlineData("Heavy Pulse Laser II", false)]
    [InlineData("Scourge Fury Heavy Missile", false)]
    [InlineData("Hobgoblin II", false)]
    [InlineData("Hits", false)]
    [InlineData("", false)]
    public void IsSmartbombWeapon_MatchesAllSmartbombVariants_AndRejectsOtherWeapons(string weapon, bool expected) =>
        Assert.Equal(expected, LogMonitorService.IsSmartbombWeapon(weapon));

    [Fact]
    public void ExtractWeaponText_HandlesModernLegacyAndQualitylessLines_WithoutReadingAttackerName()
    {
        var modern = PlayerHit("Alt[CORP](Machariel)", "Large EMP Smartbomb II");
        Assert.Equal("Large EMP Smartbomb II", ExtractAfterDamage(modern));

        var noQuality = PlayerHit("Alt[CORP](Machariel)", "Large 'Vehemence' Shockwave Charge", quality: null);
        Assert.Equal("Large 'Vehemence' Shockwave Charge", ExtractAfterDamage(noQuality));

        var legacy = LegacyBoldHit("Alt[CORP](Machariel)", "Large Plasma Smartbomb II");
        Assert.Equal("Large Plasma Smartbomb II", ExtractAfterDamage(legacy));

        var spoofed = PlayerHit("Smartbomb Man[CORP](Rifter)", "125mm Gatling AutoCannon II");
        Assert.Equal("125mm Gatling AutoCannon II", ExtractAfterDamage(spoofed));
        Assert.False(LogMonitorService.IsSmartbombWeapon(ExtractAfterDamage(spoofed)));

        var bareNpc = Stamp + "(combat) <color=0xffcc0000><b>12</b> <color=0x77ffffff><font size=10>from</font> <b><color=0xffffffff>Smartbomb Rat</b><font size=10><color=0x77ffffff> - Hits";
        Assert.Equal("Hits", ExtractAfterDamage(bareNpc));
        Assert.False(LogMonitorService.IsSmartbombWeapon(ExtractAfterDamage(bareNpc)));

        // Attacker block without <color=...> shaped like a legacy weapon block must never spoof a smartbomb.
        var spoofedLegacyAttacker = Stamp + "(combat) <color=0xffcc0000><b>142</b> from <b> - Large EMP Smartbomb II - Foo</b> - 125mm Gatling AutoCannon II - Hits";
        Assert.Equal("125mm Gatling AutoCannon II", ExtractAfterDamage(spoofedLegacyAttacker));
        Assert.False(LogMonitorService.IsSmartbombWeapon(ExtractAfterDamage(spoofedLegacyAttacker)));

        var spoofedLegacyAttackerNoWeapon = Stamp + "(combat) <color=0xffcc0000><b>142</b> from <b> - Large EMP Smartbomb II - Foo</b>";
        Assert.Equal("", ExtractAfterDamage(spoofedLegacyAttackerNoWeapon));
        Assert.False(LogMonitorService.IsSmartbombWeapon(ExtractAfterDamage(spoofedLegacyAttackerNoWeapon)));

        // Uppercase <B>...</B> legacy block must match case-insensitively, and never cross a </b> boundary.
        var upperLegacy = Stamp + "(combat) <color=0xffcc0000><b>142</b> from <B>Alt[CORP](Machariel)</B> <B> - Large EMP Smartbomb II - Hits</B>";
        Assert.Equal("Large EMP Smartbomb II", ExtractAfterDamage(upperLegacy));

        var splitLegacyBlocks = Stamp + "(combat) <color=0xffcc0000><b>142</b> from <b>Alt[CORP](Machariel)</b> <b> - Smartbomb</b> <b>bar - Hits</b>";
        Assert.Equal("", ExtractAfterDamage(splitLegacyBlocks));

        // Boundary inputs must return "" without throwing or mis-slicing.
        Assert.Equal("", LogMonitorService.ExtractWeaponText(null!, 0));
        Assert.Equal("", LogMonitorService.ExtractWeaponText("", 0));
        Assert.Equal("", LogMonitorService.ExtractWeaponText("xxx- Large EMP Smartbomb II", -1));
        Assert.Equal("", LogMonitorService.ExtractWeaponText("no bold tags at all", -5));
        Assert.Equal("", LogMonitorService.ExtractWeaponText(legacy, -1));
        Assert.Equal("", LogMonitorService.ExtractWeaponText(modern, modern.Length));
        Assert.Equal("", LogMonitorService.ExtractWeaponText(modern, modern.Length + 10));

        static string ExtractAfterDamage(string line)
        {
            var m = Regex.Match(line, @"<color=(0x[0-9a-fA-F]+)><b>(\d+)</b>");
            Assert.True(m.Success);
            return LogMonitorService.ExtractWeaponText(line, m.Index + m.Length);
        }
    }

    // ── LogMonitorService behavior ───────────────────────────────────────────

    [Fact]
    public void WhenOff_SmartbombHit_StillRaisesAttackAlert_AndDoesNotSuppressUnderFire()
    {
        using var golden = new GoldenLog();
        var recorded = new List<DamageEvent>();
        golden.Monitor.DamageReceived += d => recorded.Add(d);

        var events = golden.Game(PlayerHit("Alt[CORP](Machariel)", "Large EMP Smartbomb II"));

        Assert.Equal(new[] { "damage_in:player", "alert:attack:critical" }, events);
        var dmg = Assert.Single(recorded);
        Assert.False(dmg.SuppressUnderFire);
        Assert.False(dmg.IsNpc);
        Assert.Equal(142, dmg.Amount);
    }

    [Theory]
    [InlineData("Large EMP Smartbomb II")]
    [InlineData("'Notos' Compact Large Proton Smartbomb")]
    [InlineData("Large 'Vehemence' Shockwave Charge")]
    [InlineData("Large 'Notos' Explosive Charge")]
    [InlineData("Large Rudimentary Concussion Bomb I")]
    [InlineData("<localized hint=\"Large EMP Smartbomb II\">大型电磁脉冲立体炸弹 II</localized>")]
    [InlineData("<localized hint=\"Bombe intelligente IEM grande II\">Large EMP Smartbomb II</localized>")]
    [InlineData("<localized hint=\"Bomba inteligente PEM grande II\">Large EMP Smartbomb II</localized>")]
    public void WhenOn_SmartbombHit_RecordsDamageForStats_AndRaisesNoAttackAlert(string weapon)
    {
        using var golden = new GoldenLog();
        golden.Monitor.IgnoreSmartbombDamage = true;
        var recorded = new List<DamageEvent>();
        golden.Monitor.DamageReceived += d => recorded.Add(d);

        var events = golden.Game(PlayerHit("Alt[CORP](Machariel)", weapon));

        Assert.Equal(new[] { "damage_in:player" }, events);
        var dmg = Assert.Single(recorded);
        Assert.True(dmg.SuppressUnderFire);
    }

    [Fact]
    public void WhenOn_QualitylessAndLegacySmartbombLines_RaiseNoAttackAlert()
    {
        using var golden = new GoldenLog();
        golden.Monitor.IgnoreSmartbombDamage = true;

        Assert.Equal(new[] { "damage_in:player" }, golden.Game(PlayerHit("Alt[CORP](Machariel)", "Large EMP Smartbomb II", quality: null)));
        Assert.Equal(new[] { "damage_in:player" }, golden.Game(LegacyBoldHit("Alt[CORP](Machariel)", "Large Plasma Smartbomb II")));
    }

    [Theory]
    [InlineData("Hostile[EVIL](Rifter)", "125mm Gatling AutoCannon II")]
    [InlineData("Smartbomb Man[EVIL](Sabre)", "125mm Gatling AutoCannon II")]
    [InlineData("Bomber[EVIL](Hound)", "Concussion Bomb")]
    public void WhenOn_NonSmartbombPlayerHit_StillRaisesAttackAlert(string attacker, string weapon)
    {
        using var golden = new GoldenLog(pveMode: true);
        golden.Monitor.IgnoreSmartbombDamage = true;
        var recorded = new List<DamageEvent>();
        golden.Monitor.DamageReceived += d => recorded.Add(d);

        var events = golden.Game(PlayerHit(attacker, weapon));

        Assert.Equal(new[] { "damage_in:player", "alert:attack:critical" }, events);
        var dmg = Assert.Single(recorded);
        Assert.False(dmg.SuppressUnderFire);
    }

    [Fact]
    public void WhenOn_SustainedSmartbombHits_StillRaiseDerivedDpsHighAlert_WithoutAttackAlertOrUnderFire()
    {
        using var golden = new GoldenLog();
        golden.Monitor.IgnoreSmartbombDamage = true;
        golden.Monitor.SetSettings(new AppSettings { DpsAlertThreshold = 100, DpsAlertSeconds = 3 });
        golden.Monitor.SetEnabledAlertTypes(new Dictionary<string, bool> { ["attack"] = true, [CombatWatch.DpsHigh] = true });

        var recorded = new List<DamageEvent>();
        golden.Monitor.DamageReceived += d => recorded.Add(d);

        var clock = new ReaderClock(golden);
        var alerts = new List<string>();
        var hit = PlayerHit("Alt[CORP](Machariel)", "Large EMP Smartbomb II");
        for (int s = 0; s <= 4; s++)
        {
            alerts.AddRange(golden.Game(hit).Where(e => e.StartsWith("alert:", StringComparison.Ordinal)));
            clock.Pass(1);
        }

        Assert.Equal(new[] { "alert:dps_high:critical" }, alerts);
        Assert.Equal(5, recorded.Count);
        Assert.All(recorded, d => Assert.True(d.SuppressUnderFire));
    }

    // ── Per-profile config persistence ───────────────────────────────────────

    [Fact]
    public void PerProfileSetting_DefaultsOffOnOlderFiles_RoundTrips_AndDivergesPerProfile()
    {
        LegacyConfigGuard.ThrowIfPresent();
        using var dir = new TempDir();
        var path = dir.File("EVE MultiPreview.json");

        var seed = new AppSettings();
        seed.Profiles["Default"] = new Profile();
        seed.Profiles["Smartbomb"] = new Profile();
        seed.LastUsedProfile = "Default";
        var olderDoc = JsonNode.Parse(SettingsService.Canonical(seed))!;
        foreach (var (_, p) in olderDoc["_Profiles"]!.AsObject())
            p!["Thumbnail Settings"]!.AsObject().Remove("IgnoreSmartbombDamage");
        var older = olderDoc.ToJsonString();
        Assert.DoesNotContain("IgnoreSmartbombDamage", older);
        File.WriteAllText(path, older);

        var loaded = new SettingsService(path);
        loaded.Load();
        Assert.False(loaded.Settings.Profiles["Default"].IgnoreSmartbombDamage);
        Assert.False(loaded.Settings.Profiles["Smartbomb"].IgnoreSmartbombDamage);

        loaded.Settings.LastUsedProfile = "Default";
        loaded.Settings.IgnoreSmartbombDamage = false;
        loaded.Settings.LastUsedProfile = "Smartbomb";
        loaded.Settings.IgnoreSmartbombDamage = true;
        loaded.Save();

        var again = new SettingsService(path);
        again.Load();
        Assert.False(again.Settings.Profiles["Default"].IgnoreSmartbombDamage);
        Assert.True(again.Settings.Profiles["Smartbomb"].IgnoreSmartbombDamage);

        again.Settings.LastUsedProfile = "Default";
        Assert.False(again.Settings.IgnoreSmartbombDamage);
        again.Settings.LastUsedProfile = "Smartbomb";
        Assert.True(again.Settings.IgnoreSmartbombDamage);

        // ProfileDiff sees it and can copy it cleanly to the other profile.
        var diff = ProfileDiff.Compare(again.Settings.Profiles["Default"], again.Settings.Profiles["Smartbomb"]);
        Assert.Contains(diff, r => r.Property == nameof(Profile.IgnoreSmartbombDamage) && r.LabelKey == "L.S.alerts.events.ignoreSmartbomb");
        ProfileDiff.CopyOne(again.Settings.Profiles["Smartbomb"], again.Settings.Profiles["Default"], nameof(Profile.IgnoreSmartbombDamage), again.Settings);
        Assert.True(again.Settings.Profiles["Default"].IgnoreSmartbombDamage);
    }

    // ── Settings UI, Help & Localization ─────────────────────────────────────

    [Fact]
    public void CardHelpAndTranslations_AreWiredInEveryLanguage()
    {
        var card = SettingsRegistry.Settings.Single(s => s.Id == "alerts.events.ignoreSmartbomb");
        Assert.Equal(SettingKind.Toggle, card.Kind);
        Assert.Equal(new[] { "AppSettings.IgnoreSmartbombDamage" }, card.Binds);
        Assert.Empty(card.Replaces);
        Assert.Equal(AlertsPages.EventsId, SettingsRegistry.PageOf(card.Id)!.Id);

        var topic = HelpTopics.ForSetting(card.Id)!;
        Assert.Equal((AlertsPages.EventsId, "combat"), (topic.PageId, topic.Id));

        foreach (var lang in new[] { "en" }.Concat(LocalizationConsistencyTests.Languages))
        {
            var strings = lang == "en" ? TestStrings.English() : TestStrings.Load(lang);
            Assert.False(string.IsNullOrWhiteSpace(strings[card.LabelKey]), lang);
            Assert.False(string.IsNullOrWhiteSpace(strings[card.DescKey]), lang);
            Assert.Contains("**" + strings[card.LabelKey] + "**", strings[topic.BodyKey], StringComparison.OrdinalIgnoreCase);
        }
    }

    // ── Under-fire guard in App.xaml.cs and Linux/Alerts.cs ──────────────────

    [Fact]
    public void AppAndLinux_GuardUnderFireBorder_AndPushSettingToLogMonitor()
    {
        var app = SourceText.Code("App.xaml.cs");
        // Startup, settings applied, and profile switch — matching PveMode.
        Assert.Equal(3, app.Split("_logMonitor.IgnoreSmartbombDamage = _settings.Settings.IgnoreSmartbombDamage;").Length - 1);
        Assert.Matches(@"if \(!dmg\.SuppressUnderFire\)\s*_thumbnailManager\?\.SignalUnderFire\(dmg\.CharacterName\);", app);

        var linux = SourceText.Code("Linux/Alerts.cs");
        Assert.Contains("_monitor.IgnoreSmartbombDamage = S.IgnoreSmartbombDamage;", linux);
        Assert.Contains("!d.SuppressUnderFire && UnderFire is { } fire", linux);
    }
}
