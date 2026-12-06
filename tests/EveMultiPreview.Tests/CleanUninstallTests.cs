using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P16: the Clean uninstall button removes MultiPreview's own Windows entries and, if asked, its settings
/// folder. It is destructive and an agent never runs it, so every test here hands in a fake registry and a fake (or
/// temp) folder: no test makes the real registry or touches %APPDATA%, %LOCALAPPDATA% or Program Files (Review Focus 3).</summary>
public class CleanUninstallTests : IDisposable
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Value = "EVE MultiPreview";
    private const string NotificationKey = @"Software\Classes\AppUserModelId\EveMultiPreview.Alerts";

    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    /// <summary>The places of a test: all under the test's temp folder, nothing real. The settings folder is the AppData one
    /// (what a non-portable MultiPreview uses), and the exe is beside it.</summary>
    private UninstallPaths Paths() => new(
        ConfigDir: Path.Combine(_t.Path, "Roaming", "EVE MultiPreview"),
        AppDataDir: Path.Combine(_t.Path, "Roaming", "EVE MultiPreview"),
        UserProfile: Path.Combine(_t.Path, "profile"),
        ExeDir: Path.Combine(_t.Path, "Downloads", "MultiPreview"));

    /// <summary>The registry of a test: keys with values, everything asked of it, and the rule of the real one that
    /// matters most here: a whole-key delete anywhere below Run throws, because it would take every program's
    /// start-up entry with it.</summary>
    private sealed class Reg : IUserRegistry
    {
        public readonly Dictionary<string, HashSet<string>> Keys = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Asked = new();
        public string? ThrowAt;                 // refuses what starts like this ("delete-value " + key + "|" + name)
        public string ThrowMessage = "the registry said no";

        public Reg()
        {
            Keys[RunKey] = new(StringComparer.OrdinalIgnoreCase) { Value, "OneDrive", "Steam" };
            Keys[ApprovedKey] = new(StringComparer.OrdinalIgnoreCase) { Value, "OneDrive" };
            Keys[NotificationKey] = new(StringComparer.OrdinalIgnoreCase) { "DisplayName", "IconUri" };
        }

        private void Ask(string what)
        {
            Asked.Add(what);
            if (ThrowAt != null && what.StartsWith(ThrowAt, StringComparison.Ordinal)) throw new InvalidOperationException(ThrowMessage);
        }

        public bool Exists(string key) { Ask("exists " + key); return Keys.ContainsKey(key); }
        public string? Read(string key, string name) { Ask("read " + key + "|" + name); return null; }
        public void Write(string key, string name, string value) => throw new NotSupportedException("a clean uninstall writes nothing");
        public void Delete(string key)
        {
            Ask("delete-key " + key);
            if (key.EndsWith(@"\Run", StringComparison.OrdinalIgnoreCase) || key.Contains(@"\Run\", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("a whole-key delete under Run: " + key);
            Keys.Remove(key);
        }
        public void DeleteValue(string key, string name)
        {
            Ask("delete-value " + key + "|" + name);
            if (Keys.TryGetValue(key, out var values)) values.Remove(name);
        }

        public int Deletes => Asked.Count(a => a.StartsWith("delete-"));
    }

    private sealed class Folders : IFolderOps
    {
        public readonly List<string> Deleted = new();
        public readonly HashSet<string> Links = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Files = new(StringComparer.OrdinalIgnoreCase);
        public bool Throws;
        public bool IsLink(string path) => Links.Contains(path);
        public bool FileExists(string path) => Files.Contains(path);
        public void DeleteTree(string path)
        {
            if (Throws) throw new IOException("the folder is in use");
            Deleted.Add(path);
        }
    }

    private static UninstallStep RunValue => new(UninstallKind.RegistryValue, RunKey, Value);

    // ── the plan ─────────────────────────────────────────────────────────────

    [Fact]
    public void ThePlan_WithoutTheSettings_IsTheTwoStartValuesAndTheNotificationKey_AndNothingElse()
    {
        var plan = CleanUninstall.Plan(Paths(), deleteSettings: false);

        Assert.Equal(new[]
        {
            new UninstallStep(UninstallKind.RegistryValue, RunKey, Value),
            new UninstallStep(UninstallKind.RegistryValue, ApprovedKey, Value),
            new UninstallStep(UninstallKind.RegistryKey, NotificationKey),
        }, plan);
    }

    [Fact]
    public void ThePlan_WithTheSettings_AddsTheSettingsFolder_LastAndOnce()
    {
        var paths = Paths();
        var plan = CleanUninstall.Plan(paths, deleteSettings: true);

        Assert.Equal(4, plan.Count);
        Assert.Equal(new UninstallStep(UninstallKind.SettingsFolder, paths.ConfigDir), plan[^1]);
        Assert.Single(plan, s => s.Kind == UninstallKind.SettingsFolder);
    }

    [Fact]
    public void ThePlan_NamesNoProgramFilesRtssOrEveBackupsFolder()
    {
        foreach (var step in CleanUninstall.Plan(Paths(), deleteSettings: true))
        {
            Assert.DoesNotContain("Program Files", step.Target, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("RTSS", step.Target, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("EVEMPBackups", step.Target, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("CCP", step.Target, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ── the registry ─────────────────────────────────────────────────────────

    [Fact]
    public void Execute_RemovesExactlyTwoValues_AndTheNotificationKey_AndLeavesTheRest()
    {
        var registry = new Reg();
        var folders = new Folders();

        var failures = CleanUninstall.Execute(CleanUninstall.Plan(Paths(), false), Paths(), registry, folders);

        Assert.Empty(failures);
        Assert.Equal(new[]
        {
            "delete-value " + RunKey + "|" + Value,
            "delete-value " + ApprovedKey + "|" + Value,
            "delete-key " + NotificationKey,
        }, registry.Asked);
        // Other programs' entries, and the keys themselves, are still there.
        Assert.Equal(new[] { "OneDrive", "Steam" }, registry.Keys[RunKey].OrderBy(v => v));
        Assert.Equal(new[] { "OneDrive" }, registry.Keys[ApprovedKey]);
        Assert.False(registry.Keys.ContainsKey(NotificationKey));
        Assert.Empty(folders.Deleted);
    }

    public static IEnumerable<object[]> StepsTheRegistryNeverSees() => new[]
    {
        new object[] { new UninstallStep(UninstallKind.RegistryKey, RunKey) },                       // the whole Run key
        new object[] { new UninstallStep(UninstallKind.RegistryKey, ApprovedKey) },
        new object[] { new UninstallStep(UninstallKind.RegistryKey, @"Software\Classes\AppUserModelId") },   // the parent of ours
        new object[] { new UninstallStep(UninstallKind.RegistryKey, @"Software\Microsoft") },
        new object[] { new UninstallStep(UninstallKind.RegistryKey, "") },
        new object[] { new UninstallStep(UninstallKind.RegistryValue, RunKey, "OneDrive") },         // another program's value
        new object[] { new UninstallStep(UninstallKind.RegistryValue, RunKey, "") },
        new object[] { new UninstallStep(UninstallKind.RegistryValue, RunKey) },                     // no value name at all
        new object[] { new UninstallStep(UninstallKind.RegistryValue, RunKey + "Once", Value) },     // our name, another key
        new object[] { new UninstallStep(UninstallKind.RegistryValue, NotificationKey, "DisplayName") },
        new object[] { new UninstallStep(UninstallKind.RegistryValue, "", Value) },
    };

    [Theory]
    [MemberData(nameof(StepsTheRegistryNeverSees))]
    public void Execute_RefusesAStepOutsideTheThreeEntries_AndTheRegistryIsNeverAsked(UninstallStep step)
    {
        var registry = new Reg();

        var failures = CleanUninstall.Execute(new[] { step }, Paths(), registry, new Folders());

        var only = Assert.Single(failures);
        Assert.Equal((step, "refused"), (only.Step, only.Reason));
        Assert.Empty(registry.Asked);
    }

    [Fact]
    public void Execute_AStepThatFails_DoesNotStopTheOthers_AndIsTheOnlyFailure()
    {
        var registry = new Reg { ThrowAt = "delete-value " + RunKey };
        var folders = new Folders();
        var paths = Paths();

        var failures = CleanUninstall.Execute(CleanUninstall.Plan(paths, deleteSettings: true), paths, registry, folders);

        Assert.Equal(RunValue, Assert.Single(failures).Step);
        Assert.DoesNotContain(Value, registry.Keys[ApprovedKey]);           // the second value went
        Assert.False(registry.Keys.ContainsKey(NotificationKey));           // the key went
        Assert.Equal(new[] { paths.ConfigDir }, folders.Deleted);           // and so did the folder
    }

    [Fact]
    public void Execute_AFailureNamesTheKindOfError_NeverTheTextOfIt()
    {
        var registry = new Reg { ThrowAt = "delete-key ", ThrowMessage = @"C:\Users\Fixture Pilot\AppData\Roaming\secret" };

        var failures = CleanUninstall.Execute(CleanUninstall.Plan(Paths(), false), Paths(), registry, new Folders());

        var failure = Assert.Single(failures);
        Assert.Equal("InvalidOperationException", failure.Reason);
        Assert.DoesNotContain("Fixture", failure.Reason);
    }

    // ── the settings folder ──────────────────────────────────────────────────

    [Fact]
    public void WithoutTheTick_NoFolderIsAskedAbout()
    {
        var folders = new Folders();
        CleanUninstall.Execute(CleanUninstall.Plan(Paths(), false), Paths(), new Reg(), folders);
        Assert.Empty(folders.Deleted);
    }

    public static IEnumerable<object[]> Refusals()
    {
        // (name, folder as a function of the test's paths, expected reason)
        yield return new object[] { "empty", "", "empty" };
        yield return new object[] { "blank", "   ", "empty" };
        yield return new object[] { "relative", @"EVE MultiPreview", "not-a-full-path" };
        yield return new object[] { "relative-up", @"..\EVE MultiPreview", "not-a-full-path" };
        yield return new object[] { "drive-root", @"C:\", "root" };
        yield return new object[] { "drive-root-no-slash", @"C:", "not-a-full-path" };
        yield return new object[] { "unc-root", @"\\server\share", "root" };
        yield return new object[] { "profile", "{profile}", "profile" };
        yield return new object[] { "profile-with-slash", "{profile}\\", "profile" };
        yield return new object[] { "above-the-profile", "{above-profile}", "profile" };
        yield return new object[] { "the-exe-folder", "{exe}", "holds-the-program" };
        yield return new object[] { "above-the-exe", "{above-exe}", "holds-the-program" };
        yield return new object[] { "appdata-parent", "{appdata-parent}", "not-the-settings-folder" };
        yield return new object[] { "inside-the-settings-folder", "{settings}\\Backups", "not-the-settings-folder" };
        yield return new object[] { "a-sibling", "{appdata-parent}\\Other", "not-the-settings-folder" };
        yield return new object[] { "program-files", @"C:\Program Files\EVE MultiPreview", "not-the-settings-folder" };
        yield return new object[] { "program-files-root", @"C:\Program Files", "not-the-settings-folder" };
        yield return new object[] { "windows", @"C:\Windows", "not-the-settings-folder" };
        yield return new object[] { "rtss", @"C:\Program Files (x86)\RivaTuner Statistics Server\Profiles", "not-the-settings-folder" };
        yield return new object[] { "eve-backups", @"{local}\CCP\EVE\EVEMPBackups", "not-the-settings-folder" };
    }

    private string Fill(string folder, UninstallPaths p) => folder
        .Replace("{profile}", p.UserProfile)
        .Replace("{above-profile}", Path.GetDirectoryName(p.UserProfile)!)
        .Replace("{exe}", p.ExeDir)
        .Replace("{above-exe}", Path.GetDirectoryName(p.ExeDir)!)
        .Replace("{appdata-parent}", Path.GetDirectoryName(p.AppDataDir)!)
        .Replace("{settings}", p.ConfigDir)
        .Replace("{local}", Path.Combine(_t.Path, "Local"));

    [Theory]
    [MemberData(nameof(Refusals))]
    public void TheGuard_RefusesEveryFolderThatIsNotTheSettingsFolder(string name, string folder, string reason)
    {
        var paths = Paths();
        Assert.False(string.IsNullOrEmpty(name));
        Assert.Equal(reason, CleanUninstall.FolderRefusal(paths, Fill(folder, paths), _ => false));
    }

    [Fact]
    public void TheGuard_AcceptsTheSettingsFolder_AsMultiPreviewMakesIt_InAnyCase_AndWithATrailingSlash()
    {
        var paths = Paths();
        Assert.Null(CleanUninstall.FolderRefusal(paths, paths.ConfigDir, _ => false));
        Assert.Null(CleanUninstall.FolderRefusal(paths, paths.ConfigDir + "\\", _ => false));
        Assert.Null(CleanUninstall.FolderRefusal(paths, paths.ConfigDir.ToUpperInvariant(), _ => false));
    }

    [Fact]
    public void TheGuard_RefusesTheSettingsFolder_WhenItIsALink_OrWhenItIsNamedAsNoneOfOurs()
    {
        var paths = Paths();
        Assert.Equal("link", CleanUninstall.FolderRefusal(paths, paths.ConfigDir, p => p == paths.ConfigDir));
        // The AppData folder given to the guard is wrong (another name): the name check still refuses.
        var odd = paths with { ConfigDir = Path.Combine(_t.Path, "Roaming", "Other"), AppDataDir = Path.Combine(_t.Path, "Roaming", "Other") };
        Assert.Equal("wrong-name", CleanUninstall.FolderRefusal(odd, odd.ConfigDir, _ => false));
    }

    [Fact]
    public void Execute_ReChecksTheFolder_AtTheLastMoment_AndDeletesNothingThatFailsTheGuard()
    {
        var paths = Paths();
        var elsewhere = Path.Combine(_t.Path, "Roaming", "Other");     // not what the settings folder says
        foreach (var target in new[] { "", @"C:\", paths.UserProfile, paths.ExeDir, Path.GetDirectoryName(paths.AppDataDir)!, elsewhere })
        {
            var folders = new Folders();
            var failures = CleanUninstall.Execute(new[] { new UninstallStep(UninstallKind.SettingsFolder, target) }, paths, new Reg(), folders);
            Assert.Single(failures);
            Assert.Empty(folders.Deleted);
        }
    }

    /// <summary>T1-M3: the check that the step names the folder THIS run uses. A portable run keeps its settings in the exe
    /// folder; a step that names the AppData folder (which may hold an older, installed copy of the player's settings)
    /// passes every other guard, so only this check refuses it.</summary>
    [Fact]
    public void Execute_APortableRun_NeverDeletesTheAppDataFolder_EvenWhenAStepNamesIt()
    {
        var paths = Paths() with { ConfigDir = Paths().ExeDir };
        var folders = new Folders();
        var step = new UninstallStep(UninstallKind.SettingsFolder, paths.AppDataDir);
        Assert.Null(CleanUninstall.FolderRefusal(paths, paths.AppDataDir, _ => false));      // the folder alone would pass the guard

        var failures = CleanUninstall.Execute(new[] { step }, paths, new Reg(), folders);

        var failure = Assert.Single(failures);
        Assert.Equal((step, "refused"), (failure.Step, failure.Reason));
        Assert.Empty(folders.Deleted);
    }

    /// <summary>T1-M4: the program is also found by its file name. An exe started through an 8.3 name, a junction or a
    /// mapped drive has an ExeDir that does not read as this folder; the file in the folder still gives it away.</summary>
    [Fact]
    public void TheGuard_RefusesAFolderThatHoldsTheProgramByFileName_WhateverItsPathSaid()
    {
        var paths = Paths() with { ExeName = "EVE.MultiPreview.exe" };
        var folders = new Folders { Files = { Path.Combine(paths.ConfigDir, "EVE.MultiPreview.exe") } };

        Assert.Equal("holds-the-program", CleanUninstall.FolderRefusal(paths, paths.ConfigDir, _ => false, folders.FileExists));
        var failures = CleanUninstall.Execute(CleanUninstall.Plan(paths, true), paths, new Reg(), folders);
        Assert.Equal(UninstallKind.SettingsFolder, Assert.Single(failures).Step.Kind);
        Assert.Empty(folders.Deleted);

        // Another file in the folder, no name given, or no way to look: the folder is the settings folder as before.
        var other = new Folders { Files = { Path.Combine(paths.ConfigDir, "notes.exe") } };
        Assert.Null(CleanUninstall.FolderRefusal(paths, paths.ConfigDir, _ => false, other.FileExists));
        Assert.Null(CleanUninstall.FolderRefusal(paths with { ExeName = "" }, paths.ConfigDir, _ => false, folders.FileExists));
        Assert.Null(CleanUninstall.FolderRefusal(paths, paths.ConfigDir, _ => false));
    }

    /// <summary>Final review m3: the texts say MultiPreview's backups of the EVE settings are kept on purpose, so a backup
    /// folder the player put inside the settings folder is not deleted with it: the settings folder is refused. A folder that
    /// only starts with the same letters, the standard folder under %LOCALAPPDATA%, and no choice at all are not inside.</summary>
    [Fact]
    public void TheGuard_RefusesTheSettingsFolder_WhenTheChosenBackupFolderLiesInsideIt()
    {
        var paths = Paths();
        foreach (var inside in new[]
        {
            Path.Combine(paths.ConfigDir, "Backups"),
            Path.Combine(paths.ConfigDir, "a", "b"),
            paths.ConfigDir,                                  // the folder itself
            paths.ConfigDir + "\\",
            paths.ConfigDir.ToUpperInvariant(),
        })
            Assert.Equal("holds-the-backups", CleanUninstall.FolderRefusal(paths with { BackupDir = inside }, paths.ConfigDir, _ => false));

        foreach (var outside in new[]
        {
            "", "   ",                                       // none chosen: the standard folder, which is not here
            Path.Combine(_t.Path, "Local", "CCP", "EVE", "EVEMPBackups"),
            paths.ConfigDir + "2",                            // a sibling that starts with the same letters
            Path.Combine(paths.ConfigDir + " Backups", "x"),
            Path.GetDirectoryName(paths.ConfigDir)!,          // the folder above holds the settings folder, not the other way round
        })
            Assert.Null(CleanUninstall.FolderRefusal(paths with { BackupDir = outside }, paths.ConfigDir, _ => false));
    }

    [Fact]
    public void Execute_NeverDeletesTheSettingsFolder_WhenTheBackupFolderIsInsideIt_ButTheEntriesStillGo()
    {
        var paths = Paths() with { BackupDir = Path.Combine(Paths().ConfigDir, "My EVE backups") };
        var registry = new Reg();
        var folders = new Folders();

        var failures = CleanUninstall.Execute(CleanUninstall.Plan(paths, true), paths, registry, folders);

        var failure = Assert.Single(failures);
        Assert.Equal((UninstallKind.SettingsFolder, "refused"), (failure.Step.Kind, failure.Reason));
        Assert.Empty(folders.Deleted);
        Assert.Equal(3, registry.Deletes);
    }

    [Fact]
    public void TheRealFolderOps_FileExists_SeesAFileAndNotAFolder_AndCurrentNamesTheRunningProgram()
    {
        var file = Path.Combine(_t.Path, "program.exe");
        File.WriteAllText(file, "x");
        Directory.CreateDirectory(Path.Combine(_t.Path, "dir.exe"));
        Assert.True(new FolderOps().FileExists(file));
        Assert.False(new FolderOps().FileExists(Path.Combine(_t.Path, "dir.exe")));
        Assert.False(new FolderOps().FileExists(Path.Combine(_t.Path, "none.exe")));

        var name = UninstallPaths.Current().ExeName;
        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.Equal(Path.GetFileName(Environment.ProcessPath), name);
        Assert.DoesNotContain(Path.DirectorySeparatorChar, name);
    }

    [Fact]
    public void Execute_AGuardedFolderIsNeverDeleted_EvenWhenThePlanNamesIt()
    {
        // The settings folder is the exe folder (portable), or holds the program: the plan names it, the guard refuses it.
        var paths = Paths() with { ConfigDir = Paths().ExeDir };
        var folders = new Folders();
        var failures = CleanUninstall.Execute(CleanUninstall.Plan(paths, true), paths, new Reg(), folders);
        Assert.Equal(UninstallKind.SettingsFolder, Assert.Single(failures).Step.Kind);
        Assert.Empty(folders.Deleted);

        var link = Paths();
        var linked = new Folders { Links = { link.ConfigDir } };
        Assert.Single(CleanUninstall.Execute(CleanUninstall.Plan(link, true), link, new Reg(), linked));
        Assert.Empty(linked.Deleted);
    }

    [Fact]
    public void Execute_AFolderThatCannotBeDeleted_IsAFailure_ButTheRegistryStepsStillRan()
    {
        var registry = new Reg();
        var paths = Paths();

        var failures = CleanUninstall.Execute(CleanUninstall.Plan(paths, true), paths, registry, new Folders { Throws = true });

        var failure = Assert.Single(failures);
        Assert.Equal((UninstallKind.SettingsFolder, "IOException"), (failure.Step.Kind, failure.Reason));
        Assert.Equal(3, registry.Deletes);
    }

    /// <summary>The real folder code, on a temp folder only: the whole tree goes, a junction inside it goes as a link, and
    /// what the junction leads to is untouched. Nothing outside the temp folder is named.</summary>
    [Fact]
    public void TheRealFolderOps_DeleteTheTree_AndNeverFollowAJunction()
    {
        var settings = Path.Combine(_t.Path, "Roaming", "EVE MultiPreview");
        Directory.CreateDirectory(Path.Combine(settings, "Backups"));
        File.WriteAllText(Path.Combine(settings, "EVE MultiPreview.json"), "{}");
        File.WriteAllText(Path.Combine(settings, "Backups", "old.json"), "{}");
        var readOnly = Path.Combine(settings, "Backups", "locked.json");
        File.WriteAllText(readOnly, "{}");
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);
        var elsewhere = Path.Combine(_t.Path, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "kept.txt"), "kept");
        SettingsHomeTests.Junction(Path.Combine(settings, "Logs"), elsewhere);
        var paths = Paths();

        var failures = CleanUninstall.Execute(CleanUninstall.Plan(paths, true), paths, new Reg(), new FolderOps());

        Assert.Empty(failures);
        Assert.False(Directory.Exists(settings), "the settings folder is still there");
        Assert.True(Directory.Exists(Path.Combine(_t.Path, "Roaming")), "the folder above the settings folder was deleted too");
        Assert.Equal("kept", File.ReadAllText(Path.Combine(elsewhere, "kept.txt")));
    }

    [Fact]
    public void TheRealFolderOps_AFolderThatIsNotThere_IsNoFailure()
    {
        var paths = Paths();                    // the settings folder was never made
        var failures = CleanUninstall.Execute(CleanUninstall.Plan(paths, true), paths, new Reg(), new FolderOps());
        Assert.Empty(failures);
    }

    // ── what the code may touch ──────────────────────────────────────────────

    /// <summary>Review Focus 1 and 3: the uninstall code reaches the registry only through <see cref="IUserRegistry"/>
    /// and the file system only through <see cref="IFolderOps"/>, and no test makes the real registry.</summary>
    [Fact]
    public void TheUninstallCode_NamesNoRealRegistry_AndDeletesOnlyThroughTheFolderSeam()
    {
        var code = SourceText.Code("Services", "CleanUninstall.cs");
        Assert.DoesNotContain("Microsoft.Win32", code);
        Assert.DoesNotContain("Registry.", code);
        Assert.DoesNotContain("LocalMachine", code);
        // The planner and the executor (everything from the static class on) never touch the file system themselves.
        var logic = code[code.IndexOf("public static class CleanUninstall", StringComparison.Ordinal)..];
        Assert.DoesNotContain("Directory.", logic);
        Assert.DoesNotContain("File.", logic);
        Assert.Equal(1, logic.Split("registry.Delete(").Length - 1);          // the one key, never a Run key (the allow-list holds it)
        Assert.Equal(1, logic.Split("registry.DeleteValue(").Length - 1);
        Assert.Equal(1, logic.Split("folders.DeleteTree(").Length - 1);
    }

    [Fact]
    public void Current_ReadsTheRealPlaces_WithoutTouchingThem()
    {
        var current = UninstallPaths.Current();
        Assert.Equal(AppPaths.ConfigDir, current.ConfigDir);
        Assert.Equal(AppPaths.AppDataDir, current.AppDataDir);
        Assert.Equal(AppPaths.ExeDir, current.ExeDir);
        Assert.False(string.IsNullOrWhiteSpace(current.UserProfile));
        Assert.EndsWith(AppPaths.AppDataFolderName, current.AppDataDir);
    }
}
