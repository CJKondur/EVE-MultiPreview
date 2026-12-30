using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json.Serialization;
using EveMultiPreview.Models;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #24, the settings audit: a setting that is saved and shown but that nothing uses is a bug class this
/// app has had more than once. This test fails for any saved setting whose value nothing reads apart from the
/// settings windows and the code that loads and saves the file.
///
/// How: it walks the compiled app (not the source), so a comment, a string or a same-named property of another class
/// can't count as a reader. For every saved property of AppSettings, Profile and the classes they hold, it finds the
/// methods that call the property's getter, and names a setting "read" when at least one caller is neither settings
/// UI nor file code. A caller inside the settings classes themselves or inside SettingsService (a proxy such as
/// AppSettings.ThumbnailOpacity, a helper such as SettingsService.GetThumbnailPosition) passes the question on to
/// its own callers.
///
/// What it can't see (three blind spots; a setting that passes for one of these reasons is still dead):
/// 1. A read with no effect. SeverityCooldowns is read by App and has never changed anything (IDEAS P28).
/// 2. A collection that is only ever added to: adding calls the getter too. AhkEveManager.CharNameCache and
///    AhkCharCacheEntry.Name pass through exactly such a read, the add-and-dedupe in EveManagerService that keeps a
///    looked-up name unless the cache has it already. (That cache is a real one: Tools › EVE settings reads it back,
///    which is settings UI and so doesn't count here. Since Plan 17 (P1) it has a second, real reader: the thumbnail
///    menu looks a character's ID up by name in it for the zKillboard and EveWho links, LookupLinks.CharacterId.)
/// 3. A reader that never runs, or whose result goes nowhere: dead code, and code that copies settings into a
///    snapshot nobody uses, call the getter like any other reader.
///
/// What it skips, because it audits a class's public properties that have both a getter and a setter and no
/// [JsonIgnore]: fields, and properties without a setter (so a collection that is only initialised in place, such as
/// "public List&lt;X&gt; Items { get; } = new();"). An init-only property is NOT skipped: reflection reports "init" as a
/// setter. The settings classes have none of these today; WhatCountsAsASavedSetting pins the rule.</summary>
public class SettingsConsumerAuditTests
{
    private static readonly Assembly App = typeof(AppSettings).Assembly;

    /// <summary>Settings nothing reads today, each with the reason it is harmless. A setting that gets a reader must
    /// leave this list (the second test fails until it does); a new unread setting needs an entry and a reason, or a
    /// reader.</summary>
    private static readonly Dictionary<string, string> Unread = new()
    {
        // The settings windows' own state, and the data of tools that live in them: the window is the user.
        ["AppSettings.SettingsHelpOpen"] = "the settings window's own state: its help column is open",
        ["AppSettings.SettingsUiFontSize"] = "the settings window's own scale",
        ["AppSettings.SimpleMode"] = "the settings window's own state: Simple, or all settings",
        ["AppSettings.CustomColorPalette"] = "the colour picker's saved custom colours",
        ["AppSettings.ColorBlindMode"] = "the switch's own state; turning it on rewrites the colour settings, which are read",
        ["AppSettings.RtssFpsLimit"] = "read by Performance › FPS limiter › Apply to RTSS, which writes it into the RTSS profile",
        ["AppSettings.EveBackupDir"] = "Tools › EVE settings: where the tool keeps its backups",
        ["AppSettings.AccountLabels"] = "Tools › EVE settings: the names the player gave the accounts",
        ["AhkCharCacheEntry.Fetched"] = "Tools › EVE settings: when a cached character name was found",
        ["AhkCharCacheEntry.Method"] = "Tools › EVE settings: how a cached character name was found",
        ["Profile.AppliedLayoutPreset"] = "shown under Thumbnails › Layout & screens as the layout in effect; display only by design (#94)",

        // Linux only; the Linux tests (DropFullscreenTests) check that the Linux app reads it.
        ["AppSettings.DropClientFullscreen"] = "read by the Linux app (Previews.FollowClientFullscreen); Windows has no such state",

        // The AHK version's settings: saved so its files stay whole, with no control here.
        ["AppSettings.EveManagerUseESI"] = "AHK carry-over, kept in the file; IDEAS #21 would be its first reader",
        ["AppSettings.EnableKeyBlockGuard"] = "AHK carry-over, kept in the file",
        ["AppSettings.RtssEnabled"] = "AHK carry-over, kept in the file; ShowRtssFps and RtssFpsLimit are the live ones",
    };

    // ── Who is not a reader ──

    /// <summary>The settings windows: the new one (every class in SettingsUi), the old one, the setup wizard and the
    /// two editor dialogs. They show and edit a setting; that is not using it.</summary>
    private static readonly string[] SettingsWindows =
    {
        "EveMultiPreview.Views.SettingsWindow", "EveMultiPreview.Views.SetupWizard",
        "EveMultiPreview.Views.CharacterStatEditorWindow", "EveMultiPreview.Views.LabelEditorWindow",
    };

    private static bool IsSettingsUi(Type type) =>
        type.Namespace == "EveMultiPreview.SettingsUi" || (type.Namespace ?? "").StartsWith("EveMultiPreview.SettingsUi.", StringComparison.Ordinal)
        || SettingsWindows.Contains(type.FullName);

    /// <summary>The classes that turn the settings file into AppSettings and back: Models/AhkConfigRoot.cs,
    /// Models/EveOConfigRoot.cs and the JSON converters.</summary>
    private static bool IsFileCode(Type type) =>
        type.Namespace == "EveMultiPreview.Converters"
        || (type.Namespace == "EveMultiPreview.Models"
            && (type.Name.StartsWith("Ahk", StringComparison.Ordinal) || type.Name.StartsWith("EveO", StringComparison.Ordinal)
                || type.Name.EndsWith("Converter", StringComparison.Ordinal)));

    /// <summary>The settings classes themselves and SettingsService: a read in them is on behalf of whoever called.</summary>
    private static bool PassesOn(Type type) =>
        type == typeof(SettingsService) || (type.Namespace == "EveMultiPreview.Models" && !IsFileCode(type));

    // ── The compiled app: who calls what ──

    private static readonly Dictionary<byte, OpCode> OneByte = new(), TwoByte = new();

    static SettingsConsumerAuditTests()
    {
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var op = (OpCode)field.GetValue(null)!;
            if (op.Size == 1) OneByte[(byte)op.Value] = op; else TwoByte[(byte)(op.Value & 0xFF)] = op;
        }
    }

    /// <summary>Every method a method's body names: calls, and methods taken as delegates (a lambda is one).</summary>
    private static IEnumerable<MethodBase> Named(MethodBase method)
    {
        byte[]? il;
        try { il = method.GetMethodBody()?.GetILAsByteArray(); } catch { yield break; }
        if (il == null) yield break;
        var typeArgs = method.DeclaringType is { IsGenericType: true } declaring ? declaring.GetGenericArguments() : null;
        var methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : null;
        for (int i = 0; i < il.Length;)
        {
            byte first = il[i++];
            var op = first == 0xFE ? TwoByte[il[i++]] : OneByte[first];
            switch (op.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: i += 1; break;
                case OperandType.InlineVar: i += 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: i += 8; break;
                case OperandType.InlineSwitch: i += 4 + 4 * BitConverter.ToInt32(il, i); break;
                case OperandType.InlineMethod:
                case OperandType.InlineTok:
                    MemberInfo? member = null;
                    try { member = method.Module.ResolveMember(BitConverter.ToInt32(il, i), typeArgs, methodArgs); } catch { }
                    i += 4;
                    if (member is MethodBase named) yield return named;
                    break;
                default: i += 4; break;
            }
        }
    }

    private static Type Outermost(Type type) { while (type.DeclaringType != null) type = type.DeclaringType; return type; }

    private static IEnumerable<Type> TypesOf(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null)!; }
    }

    /// <summary>callee → the app's methods that name it.</summary>
    private static readonly Lazy<Dictionary<MethodBase, List<MethodBase>>> Callers = new(() =>
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var callers = new Dictionary<MethodBase, List<MethodBase>>();
        foreach (var type in TypesOf(App))
            foreach (var method in type.GetMembers(all).OfType<MethodBase>())
                foreach (var callee in Named(method))
                {
                    if (callee.Module != App.ManifestModule) continue;
                    if (!callers.TryGetValue(callee, out var list)) callers[callee] = list = new List<MethodBase>();
                    list.Add(method);
                }
        return callers;
    });

    /// <summary>The classes that use a property's value: the callers of its getter that are neither settings UI nor
    /// file code, looking through the settings classes and SettingsService to their callers.</summary>
    private static SortedSet<string> Readers(PropertyInfo property)
    {
        var readers = new SortedSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<MethodBase>();
        var queue = new Queue<MethodBase>();
        queue.Enqueue(property.GetGetMethod()!);
        while (queue.Count > 0)
        {
            if (!Callers.Value.TryGetValue(queue.Dequeue(), out var from)) continue;
            foreach (var caller in from)
            {
                var type = Outermost(caller.DeclaringType!);
                if (IsSettingsUi(type) || IsFileCode(type)) continue;
                if (PassesOn(type)) { if (seen.Add(caller)) queue.Enqueue(caller); }
                else readers.Add(type.Name);
            }
        }
        return readers;
    }

    // ── The settings ──

    private static IEnumerable<Type> Unwrap(Type type) =>
        type.IsArray ? Unwrap(type.GetElementType()!)
        : type.IsGenericType ? type.GetGenericArguments().SelectMany(Unwrap)
        : new[] { type };

    /// <summary>A saved setting: a public property with a getter and a setter that the file holds (no [JsonIgnore]).</summary>
    private static IEnumerable<PropertyInfo> Saved(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(p => p.GetGetMethod() != null && p.GetSetMethod() != null && p.GetCustomAttribute<JsonIgnoreAttribute>() == null);

    /// <summary>AppSettings, Profile and every class of the app a saved setting of theirs holds (per character, per
    /// crop, per slot, …), found by walking the properties, so a class added later is audited too.</summary>
    private static IReadOnlyList<Type> SettingsClasses()
    {
        var found = new List<Type>();
        var queue = new Queue<Type>(new[] { typeof(AppSettings), typeof(Profile) });
        while (queue.Count > 0)
        {
            var type = queue.Dequeue();
            if (found.Contains(type)) continue;
            found.Add(type);
            foreach (var held in Saved(type).SelectMany(p => Unwrap(p.PropertyType)))
                if (held.Assembly == App && held.IsClass) queue.Enqueue(held);
        }
        return found;
    }

    private static IEnumerable<(string Name, PropertyInfo Property)> Settings() =>
        SettingsClasses().SelectMany(type => Saved(type).Select(p => ($"{type.Name}.{p.Name}", p)));

    [Fact]
    public void EverySavedSetting_IsReadBySomethingOtherThanTheSettingsWindowsAndTheFileCode()
    {
        var unread = Settings().Where(s => Readers(s.Property).Count == 0).Select(s => s.Name)
            .Where(name => !Unread.ContainsKey(name)).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.True(unread.Count == 0,
            "Saved settings nothing reads (wire each to what it should do, or add it to Unread with the reason it is harmless): "
            + string.Join(", ", unread));
    }

    [Fact]
    public void TheUnreadList_HoldsOnlySettingsThatAreStillUnread()
    {
        var all = Settings().ToDictionary(s => s.Name, s => s.Property);
        var gone = Unread.Keys.Where(name => !all.ContainsKey(name)).ToList();
        Assert.True(gone.Count == 0, "Unread lists settings that no longer exist: " + string.Join(", ", gone));
        var readNow = Unread.Keys.Where(name => all.ContainsKey(name) && Readers(all[name]).Count > 0)
            .Select(name => $"{name} (read by {string.Join(", ", Readers(all[name]))})").ToList();
        Assert.True(readNow.Count == 0, "Unread lists settings that have a reader now, take them out: " + string.Join("; ", readNow));
        Assert.All(Unread.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
    }

    /// <summary>The audit finds the readers it should, through each route, and none where there is none: a scan that
    /// found nothing, or everything, would make the two tests above pass or fail for the wrong reason.</summary>
    [Fact]
    public void TheAudit_FindsReadersThroughEveryRoute()
    {
        SortedSet<string> Of(Type type, string property) => Readers(type.GetProperty(property)!);
        Assert.Contains("App", Of(typeof(AppSettings), nameof(AppSettings.PveMode)));                              // a direct read
        Assert.Contains("ThumbnailManager", Of(typeof(Profile), nameof(Profile.ThumbnailOpacity)));                 // through AppSettings' proxy
        Assert.Contains("ThumbnailManager", Of(typeof(Profile), nameof(Profile.ThumbnailPositions)));               // through SettingsService.GetThumbnailPosition
        Assert.Contains("ThumbnailManager", Of(typeof(Profile), nameof(Profile.ClientSlots)));                      // through ClientSlotRules.Resolve and its lambda
        Assert.Contains("CropWindow", Of(typeof(CropDefinition), nameof(CropDefinition.SourceX)));                  // a per-crop setting
        Assert.Empty(Of(typeof(AppSettings), nameof(AppSettings.EveManagerUseESI)));                                // only the file code reads it
        Assert.Empty(Of(typeof(AppSettings), nameof(AppSettings.ColorBlindMode)));                                  // only settings UI reads it
        // 275 when this was written, 333 before IDEAS P53 deleted 19 unsaved, unread ones, 314 after. A floor close under it: an
        // audit that lost a class would otherwise still pass.
        Assert.True(Settings().Count() >= 310, $"the audit looks at {Settings().Count()} settings, expected at least 310");
    }

    private sealed class Shapes
    {
        public int Field = 1;
        public int GetOnly { get; } = 1;
        public List<int> InPlace { get; } = new();
        public int InitOnly { get; init; }
        public int Normal { get; set; }
        [JsonIgnore] public int Ignored { get; set; }
        public static int Shared { get; set; }
        internal int NotPublic { get; set; }
    }

    /// <summary>What the audit takes for a saved setting, as the class summary says it: a public property with a getter
    /// and a setter and no [JsonIgnore]. A field, a property without a setter and a collection only initialised in
    /// place are not looked at; an init-only property is.</summary>
    [Fact]
    public void WhatCountsAsASavedSetting()
    {
        Assert.Equal(new[] { "InitOnly", "Normal" }, Saved(typeof(Shapes)).Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal(1, new Shapes().Field + new Shapes().InPlace.Count);
        // The reads CharNameCache and AhkCharCacheEntry.Name pass through: the add-and-dedupe in EveManagerService, and (Plan 17,
        // P1) the thumbnail menu's name -> ID lookup for the lookup links (ThumbnailMenu reads the cache, LookupLinks the names).
        Assert.Equal(new[] { "EveManagerService", "LookupLinks" }, Readers(typeof(AhkCharCacheEntry).GetProperty(nameof(AhkCharCacheEntry.Name))!));
        var cache = SettingsClasses().SelectMany(Saved).Single(p => p.Name == "CharNameCache");
        Assert.Equal(new[] { "EveManagerService", "ThumbnailMenu" }, Readers(cache));
    }
}
