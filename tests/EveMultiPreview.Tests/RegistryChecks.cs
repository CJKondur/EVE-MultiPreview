using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Registry-wide rules, written as functions over a descriptor list so the tests can
/// prove each rule catches a broken sample before trusting it on the real registry.</summary>
public static class RegistryChecks
{
    /// <summary>AppSettings properties that proxy the current profile (same name on Profile).</summary>
    public static readonly HashSet<string> Proxies =
        typeof(AppSettings).GetProperties().Select(p => p.Name)
            .Intersect(typeof(Profile).GetProperties().Select(p => p.Name)).ToHashSet();

    /// <summary>Settings whose Set writes a property its Binds don't declare, or whose Get
    /// doesn't return what Set stored.</summary>
    public static List<string> UndeclaredWrites(IEnumerable<SettingDescriptor> settings)
    {
        var problems = new List<string>();
        foreach (var d in settings.Where(d => !d.External))
        {
            var s = new AppSettings();
            var before = Snapshot(s);
            var value = SampleChange(d, d.Get(s));
            if (value == null) continue;   // a choice with a single option: nothing to change
            d.Set(s, value);
            var allowed = Allowed(d.Binds);
            var changed = Snapshot(s).Where(kv => before[kv.Key] != kv.Value).Select(kv => kv.Key);
            foreach (var name in changed.Where(n => !allowed.Contains(n)))
                problems.Add($"{d.Id}: Set also wrote {name}");
            if (Str(d.Get(s)) != Str(value))
                problems.Add($"{d.Id}: Get returned {Str(d.Get(s))} after Set({Str(value)})");
        }
        return problems;
    }

    public static List<string> MissingApplyScope(IEnumerable<SettingDescriptor> settings) =>
        settings.Where(d => d.Apply == ApplyScope.None).Select(d => d.Id + ": Apply is None (use Save)").ToList();

    /// <summary>A value different from current, valid for the kind.</summary>
    public static object? SampleChange(SettingDescriptor d, object? current) => d.Kind switch
    {
        SettingKind.Toggle => !(bool)current!,
        SettingKind.Choice or SettingKind.Segmented => d.Options.Select(o => o.Value).FirstOrDefault(v => !Equals(v, current)),
        SettingKind.Slider or SettingKind.Number =>
            Convert.ToDouble(current, CultureInfo.InvariantCulture) + d.Step <= d.Max
                ? Convert.ToDouble(current, CultureInfo.InvariantCulture) + d.Step
                : Convert.ToDouble(current, CultureInfo.InvariantCulture) - d.Step,
        SettingKind.Color => (current as string) == "0x123456" ? "0x654321" : "0x123456",   // 0x form: the character cards store #RRGGBB as 0xrrggbb
        SettingKind.Hotkey => (current as string) == "F12" ? "F11" : "F12",
        _ => (current as string ?? "") + "x",
    };

    private static HashSet<string> Allowed(IEnumerable<string> binds)
    {
        var set = new HashSet<string>(binds);
        foreach (var b in set.ToList())
        {
            var name = b[(b.IndexOf('.') + 1)..];
            if (Proxies.Contains(name)) { set.Add("AppSettings." + name); set.Add("Profile." + name); }
        }
        return set;
    }

    /// <summary>JSON of every public property of AppSettings (except Profiles) and of the current Profile.</summary>
    private static Dictionary<string, string> Snapshot(AppSettings s)
    {
        var d = new Dictionary<string, string>();
        foreach (var p in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.GetIndexParameters().Length == 0 && p.Name != nameof(AppSettings.Profiles))
                d["AppSettings." + p.Name] = JsonSerializer.Serialize(p.GetValue(s));
        var cp = s.Profiles[s.LastUsedProfile];
        foreach (var p in typeof(Profile).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            d["Profile." + p.Name] = JsonSerializer.Serialize(p.GetValue(cp));
        return d;
    }

    private static string Str(object? v) => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
}
