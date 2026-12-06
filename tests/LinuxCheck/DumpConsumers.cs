using System.Reflection;
using EveMultiPreview.Models;

namespace EveMultiPreview.LinuxChecks;

/// <summary>Temporary: for every AppSettings/Profile property, whether the Linux app (outside its settings windows and the
/// file readers/writers) can read it, with the path. Writes EVEMP_DUMP2 when set.</summary>
public sealed class DumpConsumers
{
    internal static readonly HashSet<string> SettingsUiTypes = new(StringComparer.Ordinal)
    {
        "SharedSettingsWindow", "SettingsEditors", "LinuxEditors", "RecentChangesCard", "LinuxSupport",
    };

    internal static readonly string[] NotConsumers = { "Ahk", "EveO", "ShareCode", "ProfileCode", "ProfileCopy", "BugReport", "PerfLogFile" };

    /// <summary>The settings window's own parts: the page definitions (each card's Get/Set lambdas name its setting), the
    /// view-models and the windows. The live app also uses small SettingsUi helpers (CropEdits.Of …); those are followed.</summary>
    internal static readonly HashSet<string> SettingsUiShared = new(StringComparer.Ordinal)
    {
        "SettingsRegistry", "Setting", "SettingDescriptor", "SettingsContext", "ShellVM", "PageVM", "SectionVM", "ItemVM", "SettingVM",
        "ActionRowVM", "ActionVM", "InfoVM", "EditorVM", "NavGroupVM", "SearchIndex", "HelpTopics", "SettingChanges", "SettingsBackup",
        "HotkeyUses", "CharacterStores", "CharacterForget", "PlaytimeActions", "RegistryChecks",
    };

    internal static bool IsSettingsUi(Type t)
    {
        t = IlReach.Outermost(t);
        if (SettingsUiTypes.Contains(t.Name)) return true;
        if (t.Namespace != "EveMultiPreview.SettingsUi") return false;
        return SettingsUiShared.Contains(t.Name) || t.Name.EndsWith("Pages", StringComparison.Ordinal) || t.Name.EndsWith("Page", StringComparison.Ordinal)
            || t.Name.EndsWith("Actions", StringComparison.Ordinal);
    }

    internal static bool IsFileFormat(Type t)
    {
        t = IlReach.Outermost(t);
        return NotConsumers.Any(n => t.Name.StartsWith(n, StringComparison.Ordinal));
    }

    internal static IlReach LinuxApp()
    {
        var asm = typeof(EveMultiPreview.Linux.SharedSettingsWindow).Assembly;
        var reach = new IlReach(asm, m => m.DeclaringType is { } t && !IsSettingsUi(t) && !IsFileFormat(t));
        foreach (var t in asm.GetTypes())
            if (IlReach.Outermost(t).Namespace?.StartsWith("EveMultiPreview.Linux", StringComparison.Ordinal) == true
                && IlReach.Outermost(t).Namespace != "EveMultiPreview.LinuxChecks" && !IsSettingsUi(t))
                foreach (var m in IlReach.MethodsOf(t)) reach.Add(m);
        return reach.Run();
    }

    [Fact]
    public void Dump()
    {
        var path = Environment.GetEnvironmentVariable("EVEMP_DUMP2");
        if (string.IsNullOrEmpty(path)) return;
        var reach = LinuxApp();
        var lines = new List<string>();
        foreach (var type in new[] { typeof(AppSettings), typeof(Profile) })
            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var get = p.GetGetMethod();
                bool has = get != null && reach.Has(get);
                lines.Add($"{type.Name}.{p.Name}\t{(has ? 1 : 0)}\t{(has ? reach.PathTo(get!) : "")}");
            }
        File.WriteAllLines(path, lines);
    }
}
