using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using EveMultiPreview.Models;

namespace EveMultiPreview.Tests;

public sealed class ParityData
{
    public string GeneratedFrom { get; set; } = "";
    public List<string> Controls { get; set; } = new();
    public List<string> Actions { get; set; } = new();
    public Dictionary<string, List<string>> Settings { get; set; } = new();
    public Dictionary<string, string> Excluded { get; set; } = new();

    public static ParityData Load()
    {
        var path = RepoPaths.File("docs", "superpowers", "specs", "2026-10-07-settings-ui-parity.json");
        return JsonSerializer.Deserialize<ParityData>(File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }
}

/// <summary>Guards the feature-parity matrix (spec companion) until the new
/// settings window lands. If a setting is added or removed, update the matrix
/// and its JSON in the same change. That is the point of these tests.</summary>
[Trait("Category", "LocalOnly")] // needs docs/superpowers/specs/2026-10-07-settings-ui-parity.json, which is local only (docs/ is not in git)
public class ParityTests
{
    private static readonly ParityData Data = ParityData.Load();

    private static IEnumerable<string> PublicProps(Type t) =>
        t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
         .Where(p => p.GetGetMethod() != null)
         .Select(p => p.Name);

    [Fact]
    public void EverySavedSetting_IsMappedOrExcluded()
    {
        var missing = new List<string>();
        foreach (var (cls, type) in new[] { ("AppSettings", typeof(AppSettings)), ("Profile", typeof(Profile)) })
        {
            var mapped = Data.Settings.GetValueOrDefault(cls) ?? new List<string>();
            foreach (var prop in PublicProps(type))
                if (!mapped.Contains(prop) && !Data.Excluded.ContainsKey(cls + "." + prop))
                    missing.Add(cls + "." + prop);
        }
        Assert.True(missing.Count == 0,
            "Settings with no home in the parity matrix (add them to 2026-10-07-settings-ui-parity.md/.json): " + string.Join(", ", missing));
    }

    [Fact]
    public void EveryMappedSetting_StillExists()
    {
        var gone = new List<string>();
        foreach (var (cls, type) in new[] { ("AppSettings", typeof(AppSettings)), ("Profile", typeof(Profile)) })
        {
            var props = PublicProps(type).ToHashSet();
            foreach (var name in Data.Settings.GetValueOrDefault(cls) ?? new List<string>())
                if (!props.Contains(name)) gone.Add(cls + "." + name);
        }
        foreach (var key in Data.Excluded.Keys)
        {
            var parts = key.Split('.');
            var type = parts[0] == "Profile" ? typeof(Profile) : typeof(AppSettings);
            if (!PublicProps(type).Contains(parts[1])) gone.Add(key);
        }
        Assert.True(gone.Count == 0, "Parity matrix lists settings that no longer exist: " + string.Join(", ", gone));
    }

    /// <summary>The two lists of settings are kept in ordinal order (capitals before small letters), so a key is
    /// found where a reader looks for it and a new one has one place to go. Nothing reads the order.</summary>
    [Fact]
    public void TheSettingLists_AreInOrdinalOrder()
    {
        foreach (var (cls, keys) in Data.Settings)
        {
            var misplaced = keys.Zip(keys.Skip(1)).Where(pair => string.CompareOrdinal(pair.First, pair.Second) >= 0)
                .Select(pair => pair.Second + " after " + pair.First).ToList();
            Assert.True(misplaced.Count == 0, cls + ": " + string.Join(", ", misplaced));
        }
    }

    [Fact]
    public void EveryLegacyControl_ExistsInTodaysWindow()
    {
        var xaml = File.ReadAllText(RepoPaths.File("Views", "SettingsWindow.xaml"));
        var names = Regex.Matches(xaml, "x:Name=\"(\\w+)\"").Select(m => m.Groups[1].Value).ToHashSet();
        var unknown = Data.Controls.Where(c => !names.Contains(c)).ToList();
        Assert.True(unknown.Count == 0, "Parity matrix names controls missing from SettingsWindow.xaml: " + string.Join(", ", unknown));
    }

    [Fact]
    public void EveryLegacyAction_ExistsInTodaysCodeBehind()
    {
        var code = string.Concat(Directory.GetFiles(RepoPaths.File("Views"), "SettingsWindow*.cs").Select(File.ReadAllText));
        var unknown = Data.Actions.Where(a => !Regex.IsMatch(code, "void " + Regex.Escape(a) + "\\s*\\(")).ToList();
        Assert.True(unknown.Count == 0, "Parity matrix names handlers missing from the code-behind: " + string.Join(", ", unknown));
    }
}
