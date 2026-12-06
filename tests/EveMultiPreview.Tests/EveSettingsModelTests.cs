using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Tools › EVE settings rules on a temp EVE folder. EveSettingsDir always points at it (an empty one would
/// scan the real %LOCALAPPDATA%\CCP\EVE), and names come from the test, never from real chat logs.</summary>
public class EveSettingsModelTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    private readonly TempDir _backups = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); _backups.Dispose(); }
    private AppSettings S => _t.Service.Settings;

    private string Profile(string name, params string[] files)
    {
        var dir = Path.Combine(_eve.Path, name);
        Directory.CreateDirectory(dir);
        foreach (var f in files) File.WriteAllText(Path.Combine(dir, f), name + ":" + f);
        return dir;
    }

    private EveSettingsModel Model(bool eveRunning = false, Dictionary<string, string>? names = null)
    {
        S.EveSettingsDir = _eve.Path;
        S.EveBackupDir = _backups.Path;
        var m = new EveSettingsModel(_t.Ctx, () => eveRunning, _ => names ?? new Dictionary<string, string>());
        m.Refresh();
        return m;
    }

    [Fact]
    public void Refresh_ListsTheProfiles_AndCountsRealAccountFiles()
    {
        Profile("settings_Default", "core_user_111.dat", "core_user__.dat", "core_char_900.dat");
        Profile("settings_Alt", "core_char_901.dat");
        var m = Model();
        Assert.Equal(new[] { ("settings_Alt", 0), ("settings_Default", 1) }, m.Profiles.Select(p => (p.Name, p.Accounts)));
        Assert.False(_t.Timer.Armed);                                 // listing writes nothing
    }

    [Fact]
    public void SettingsFolder_CanBeOneProfile_ItsParentIsUsed()
    {
        var one = Profile("settings_Default", "core_char_900.dat");
        var m = Model();
        m.SetSettingsFolder(one);
        Assert.Equal(_eve.Path.TrimEnd('\\'), m.EveDir.TrimEnd('\\'));
        Assert.Single(m.Profiles);
        Assert.Equal(one, S.EveSettingsDir);
        Assert.True(_t.Timer.Armed);
    }

    [Fact]
    public void BackupFolder_StandardIsWrittenOut()
    {
        var m = Model();
        m.ResetBackupFolder();
        Assert.Equal(EveSettingsModel.DefaultBackupRoot, S.EveBackupDir);
        Assert.Equal(EveSettingsModel.DefaultBackupRoot, m.BackupRoot);
    }

    /// <summary>Review Focus 2.</summary>
    [Fact]
    public void CopyProfile_NeverCopiesOntoItsSource_AndBacksUpFirst()
    {
        Profile("settings_Main", "core_char_900.dat", "core_user_111.dat");
        var dst = Profile("settings_Alt", "core_char_901.dat");
        var m = Model();
        var source = m.Profiles.Single(p => p.Name == "settings_Main");
        var result = m.CopyProfile(source, m.Profiles);              // the source is ticked too
        Assert.Equal((2, 1, 0), (result.Files, result.Targets, result.Failed));
        Assert.Equal("settings_Main:core_char_900.dat", File.ReadAllText(Path.Combine(dst, "core_char_900.dat")));
        Assert.Single(Directory.GetDirectories(_backups.Path, "settings_Alt_*"));
        Assert.Empty(Directory.GetDirectories(_backups.Path, "settings_Main_*"));
    }

    /// <summary>Review Focus 2.</summary>
    [Fact]
    public void Copy_AsksWhileEveRuns_AndNoCopiesNothing()
    {
        Profile("settings_Main", "core_char_900.dat");
        var dst = Profile("settings_Alt");
        var m = Model(eveRunning: true);
        _t.Host.ConfirmAnswers.Enqueue(false);
        m.CopyProfileInteractive(m.Profiles.Single(p => p.Name == "settings_Main"), m.Profiles.Where(p => p.Name == "settings_Alt").ToList());
        Assert.Single(_t.Host.Confirms);
        Assert.Empty(Directory.GetFiles(dst));
        Assert.Empty(Directory.GetDirectories(_backups.Path));
        Assert.Equal(SafeAnswer.Cancel, _t.Host.ConfirmSafe.Single());              // P92: a copy over files keeps Cancel as its default
    }

    /// <summary>Review Focus 2.</summary>
    [Fact]
    public void CopyProfileInteractive_RefusesWithoutASourceOrTargets()
    {
        Profile("settings_Main", "core_char_900.dat");
        var m = Model();
        var main = m.Profiles.Single();
        m.CopyProfileInteractive(null, m.Profiles);
        m.CopyProfileInteractive(main, new List<EveProfile>());
        m.CopyProfileInteractive(main, new[] { main });
        Assert.Equal(new[] { "L.S.Eve.NeedSource", "L.S.Eve.NeedTargets", "L.S.Eve.SameProfile" }.Select(SettingsContext.Str), _t.Host.Toasts);
        Assert.Empty(_t.Host.Confirms);
    }

    [Fact]
    public void CopyCharacter_GoesToEveryTicked_AndBacksUpWhatItReplaces()
    {
        Profile("settings_Main", "core_char_900.dat");
        var dst = Profile("settings_Alt", "core_char_901.dat", "core_char_902.dat");
        var m = Model();
        var main = m.Profiles.Single(p => p.Name == "settings_Main");
        var alt = m.Profiles.Single(p => p.Name == "settings_Alt");
        _t.Host.ConfirmAnswers.Enqueue(true);
        m.CopyCharacterInteractive(main, "900", alt, new[] { "901", "902" }, toAll: false);
        Assert.Equal("settings_Main:core_char_900.dat", File.ReadAllText(Path.Combine(dst, "core_char_902.dat")));
        Assert.Equal(2, Directory.GetFiles(_backups.Path, "core_char_*.bak").Length);
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Eve.Copied"), 2, 2), _t.Host.Toasts.Single());
    }

    /// <summary>Xtacy's report (2026-11-05): "copy to every character" left the overview and window layout alone, because
    /// EVE keeps them in the account file. With the account box on, each target's account gets the source's account file once;
    /// the source's own account and unlinked characters are left alone, and the question says so.</summary>
    [Fact]
    public void CopyCharacter_WithAccount_CopiesEachTargetsAccountOnce()
    {
        var dir = Profile("settings_Default", "core_char_900.dat", "core_char_901.dat", "core_char_902.dat", "core_char_903.dat",
            "core_char_904.dat", "core_char_905.dat", "core_user_111.dat", "core_user_222.dat", "core_user_333.dat");
        S.AccountCharacterMap["111"] = new List<string> { "900", "905" };
        S.AccountCharacterMap["222"] = new List<string> { "901", "902" };
        S.AccountCharacterMap["333"] = new List<string> { "903" };
        var m = Model();
        var p = m.Profiles.Single();
        _t.Host.ConfirmAnswers.Enqueue(true);
        m.CopyCharacterInteractive(p, "900", p, new List<string>(), toAll: true, withAccount: true);
        foreach (var c in new[] { "901", "902", "903", "904", "905" })
            Assert.Equal("settings_Default:core_char_900.dat", File.ReadAllText(Path.Combine(dir, $"core_char_{c}.dat")));
        Assert.Equal("settings_Default:core_user_111.dat", File.ReadAllText(Path.Combine(dir, "core_user_222.dat")));
        Assert.Equal("settings_Default:core_user_111.dat", File.ReadAllText(Path.Combine(dir, "core_user_333.dat")));
        Assert.Equal("settings_Default:core_user_111.dat", File.ReadAllText(Path.Combine(dir, "core_user_111.dat")));
        Assert.Equal(2, Directory.GetFiles(_backups.Path, "core_user_*.bak").Length);
        var body = _t.Host.ConfirmBodies.Single();
        Assert.Contains(string.Format(SettingsContext.Str("L.S.Eve.AlsoAccountsConfirm"), m.AccountLabel("111"), 2), body);
        Assert.Contains(string.Format(SettingsContext.Str("L.S.Eve.AccountsUnlinked"), 1), body);
        Assert.EndsWith(string.Format(SettingsContext.Str("L.S.Eve.AccountsCopied"), 2), _t.Host.Toasts.Single());
    }

    [Fact]
    public void CopyCharacter_WithAccount_NeedsTheSourceLinked()
    {
        var dir = Profile("settings_Default", "core_char_900.dat", "core_char_901.dat", "core_user_111.dat", "core_user_222.dat");
        S.AccountCharacterMap["222"] = new List<string> { "901" };
        var m = Model();
        var p = m.Profiles.Single();
        m.CopyCharacterInteractive(p, "900", p, new[] { "901" }, toAll: false, withAccount: true);
        Assert.Empty(_t.Host.Confirms);
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Eve.NeedAccountLink"), "900"), _t.Host.Toasts.Single());
        Assert.Equal("settings_Default:core_char_901.dat", File.ReadAllText(Path.Combine(dir, "core_char_901.dat")));
    }

    [Fact]
    public void CopyCharacter_WithoutAccount_LeavesAccountFilesAlone()
    {
        var dir = Profile("settings_Default", "core_char_900.dat", "core_char_901.dat", "core_user_111.dat", "core_user_222.dat");
        S.AccountCharacterMap["111"] = new List<string> { "900" };
        S.AccountCharacterMap["222"] = new List<string> { "901" };
        var m = Model();
        var p = m.Profiles.Single();
        _t.Host.ConfirmAnswers.Enqueue(true);
        m.CopyCharacterInteractive(p, "900", p, new[] { "901" }, toAll: false);
        Assert.Equal("settings_Default:core_user_222.dat", File.ReadAllText(Path.Combine(dir, "core_user_222.dat")));
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Eve.Copied"), 1, 1), _t.Host.Toasts.Single());
    }

    [Fact]
    public void CopyAccount_ToAll_SkipsTheSourceItself()
    {
        var dir = Profile("settings_Main", "core_user_111.dat", "core_user_222.dat");
        var m = Model();
        var main = m.Profiles.Single();
        _t.Host.ConfirmAnswers.Enqueue(true);
        m.CopyAccountInteractive(main, "111", main, new List<string>(), toAll: true);
        Assert.Equal("settings_Main:core_user_111.dat", File.ReadAllText(Path.Combine(dir, "core_user_222.dat")));
        Assert.Equal("settings_Main:core_user_111.dat", File.ReadAllText(Path.Combine(dir, "core_user_111.dat")));
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Eve.Copied"), 1, 1), _t.Host.Toasts.Single());
    }

    [Fact]
    public void CopyConfirm_NamesTheTargets_AndCapsTheListAtTen()
    {
        Profile("settings_Main", "core_char_900.dat");
        var files = Enumerable.Range(1, 12).Select(i => $"core_char_{910 + i}.dat").ToArray();
        Profile("settings_Alt", files);
        var m = Model(names: new Dictionary<string, string> { ["911"] = "Alpha", ["912"] = "Bravo" });
        var main = m.Profiles.Single(p => p.Name == "settings_Main");
        var alt = m.Profiles.Single(p => p.Name == "settings_Alt");
        _t.Host.ConfirmAnswer = false;
        m.CopyCharacterInteractive(main, "900", alt, new[] { "911", "912" }, toAll: false);
        var body = _t.Host.ConfirmBodies.Single();
        Assert.Contains("Alpha (911)", body);
        Assert.Contains("Bravo (912)", body);
        Assert.DoesNotContain("L.S.Eve.AndMore", body);
        _t.Host.ConfirmBodies.Clear();
        m.CopyCharacterInteractive(main, "900", alt, new string[0], toAll: true);   // all twelve
        body = _t.Host.ConfirmBodies.Single();
        var lines = body.Split('\n').SkipWhile(l => l.Length > 0).Skip(1).ToList();   // after the question and its blank line
        Assert.Equal(11, lines.Count);
        Assert.Equal(Enumerable.Range(913, 10).Select(i => i.ToString()), lines.Take(10));
        Assert.EndsWith("L.S.Eve.AndMore", body);                                    // the key itself without an Application; {0} = 2
        Assert.Empty(Directory.GetDirectories(_backups.Path));                       // declined: nothing copied
    }

    [Fact]
    public void AccountCopyConfirm_NamesTheAccountTargets()
    {
        Profile("settings_Main", "core_user_111.dat", "core_user_222.dat", "core_user_333.dat");
        var m = Model();
        S.AccountLabels["222"] = "Miner";
        var main = m.Profiles.Single();
        _t.Host.ConfirmAnswer = false;
        m.CopyAccountInteractive(main, "111", main, new[] { "222", "333" }, toAll: false);
        var body = _t.Host.ConfirmBodies.Single();
        Assert.Contains(m.AccountLabel("222"), body);
        Assert.Contains(m.AccountLabel("333"), body);
    }

    [Fact]
    public async Task FetchNames_WithNoProfiles_SaysSo_AndMakesNoNetworkCall()
    {
        var m = Model();                                              // an empty temp EVE folder
        Assert.Empty(m.Profiles);
        await m.FetchNamesInteractive();
        Assert.Equal(new[] { string.Format(SettingsContext.Str("L.S.Eve.NoProfiles"), _eve.Path) }, _t.Host.Toasts);
    }

    [Fact]
    public async Task FetchNames_ReportsAFailureBeforeTheLookup_WithoutTheNetwork()
    {
        Profile("settings_Main", "core_char_900.dat");
        S.EveSettingsDir = _eve.Path;
        var m = new EveSettingsModel(_t.Ctx, () => false, _ => throw new IOException("chat logs unreadable"));
        m.Refresh();
        await m.FetchNamesInteractive();                              // MissingNameIds throws; nothing may escape
        Assert.Equal(new[] { SettingsContext.Str("L.S.Eve.FetchFailed") }, _t.Host.Toasts);
    }

    /// <summary>IDEAS P33: names found by the lookup are kept in the settings' name cache, so the next session (a new
    /// model) has them without asking ESI again. The lookup here is the test's own: no network.</summary>
    [Fact]
    public async Task FetchNames_KeepsTheNamesItFinds()
    {
        Profile("settings_Main", "core_char_900.dat", "core_char_901.dat");
        S.EveSettingsDir = _eve.Path;
        var asked = new List<string>();
        Task Lookup(Dictionary<string, string> names, IEnumerable<string> ids)
        {
            asked.AddRange(ids);
            names["900"] = "Bob";                                     // 901 stays unknown, as ESI may answer
            return Task.CompletedTask;
        }
        var m = new EveSettingsModel(_t.Ctx, () => false, _ => new Dictionary<string, string>(), Lookup);
        m.Refresh();
        Assert.Equal(1, await m.FetchMissingNamesAsync());
        Assert.Equal(new[] { "900", "901" }, asked.OrderBy(x => x));
        var kept = S.EveManager!.CharNameCache!["900"];
        Assert.Equal(("Bob", "ESI"), (kept.Name, kept.Method));
        Assert.False(S.EveManager.CharNameCache.ContainsKey("901"));
        Assert.True(_t.Timer.Armed);                                  // saved

        // The next session seeds the name from the settings (LoadCharNameCache step 1) and asks only for 901.
        Assert.Equal("Bob", EveSettingsModel.CachedNames(S)!["900"]["name"]);
        asked.Clear();
        var next = new EveSettingsModel(_t.Ctx, () => false, s => EveSettingsModel.CachedNames(s)!.ToDictionary(kv => kv.Key, kv => kv.Value["name"]), Lookup);
        next.Refresh();
        await next.FetchMissingNamesAsync();
        Assert.Equal(new[] { "901" }, asked);
    }

    /// <summary>A lookup that adds names and then throws: what it found is kept, and the player still gets the failure message.</summary>
    [Fact]
    public async Task FetchNames_KeepsWhatWasFoundBeforeAFailure()
    {
        Profile("settings_Main", "core_char_900.dat", "core_char_901.dat");
        S.EveSettingsDir = _eve.Path;
        Task Lookup(Dictionary<string, string> names, IEnumerable<string> ids)
        {
            names["900"] = "Bob";
            throw new System.Net.Http.HttpRequestException("offline");
        }
        var m = new EveSettingsModel(_t.Ctx, () => false, _ => new Dictionary<string, string>(), Lookup);
        m.Refresh();
        await m.FetchNamesInteractive();
        Assert.Equal("Bob", S.EveManager!.CharNameCache!["900"].Name);
        Assert.True(_t.Timer.Armed);                                  // saved
        Assert.Contains(SettingsContext.Str("L.S.Eve.FetchFailed"), _t.Host.Toasts);
    }

    [Fact]
    public void RememberNames_OnlyCountsWhatChanged()
    {
        var when = new DateTime(2026, 10, 9);
        Assert.Equal(1, EveManagerService.RememberNames(S, new Dictionary<string, string> { ["900"] = "Bob", ["901"] = "" }, when));
        Assert.Equal(0, EveManagerService.RememberNames(S, new Dictionary<string, string> { ["900"] = "Bob" }, when));
        Assert.Equal(1, EveManagerService.RememberNames(S, new Dictionary<string, string> { ["900"] = "Bobby" }, when));
        Assert.Equal(("Bobby", "2026-10-09"), (S.EveManager!.CharNameCache!["900"].Name, S.EveManager.CharNameCache["900"].Fetched));
    }

    [Fact]
    public void AccountLabel_OwnNameThenKnownCharactersThenNumber()
    {
        var m = Model(names: new Dictionary<string, string> { ["900"] = "Logi", ["901"] = "Scout" });
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Eve.Account"), "111"), m.AccountLabel("111"));
        S.AccountCharacterMap["111"] = new List<string> { "900", "901" };
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Eve.AccountNamed"), "Logi, Scout", "111"), m.AccountLabel("111"));
        m.SetAccountLabel("111", "  Main  ");
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Eve.AccountNamed"), "Main", "111"), m.AccountLabel("111"));
        m.SetAccountLabel("111", "");
        Assert.False(S.AccountLabels.ContainsKey("111"));
        Assert.True(_t.Timer.Armed);
    }

    [Fact]
    public void SetLabelInteractive_NeedsAnAccount()
    {
        var m = Model();
        Assert.False(m.SetLabelInteractive(null, "Main"));
        Assert.Empty(S.AccountLabels);
        Assert.True(m.SetLabelInteractive("111", "Main"));
        Assert.Equal("Main", S.AccountLabels["111"]);
        Assert.Equal(2, _t.Host.Toasts.Count);
    }

    [Fact]
    public void Link_MovesTheCharacterToOneAccount()
    {
        var m = Model();
        S.AccountCharacterMap["111"] = new List<string> { "900" };
        m.Link("900", "222");
        Assert.Empty(S.AccountCharacterMap["111"]);
        Assert.Equal(new[] { "900" }, S.AccountCharacterMap["222"]);
        m.Link("900", "222");
        Assert.Single(S.AccountCharacterMap["222"]);
        Assert.True(_t.Timer.Armed);
    }

    [Fact]
    public void DetectSince_IsFreshOnlyForALaterLogin()
    {
        Profile("settings_Default", "core_char_900.dat", "core_user_111.dat");
        var m = Model();
        Assert.Equal(("900", "111", true), m.DetectSince(DateTime.UtcNow.AddMinutes(-5)));
        Assert.Equal(("900", "111", false), m.DetectSince(DateTime.UtcNow.AddMinutes(5)));
    }

    /// <summary>IDEAS P92: the wizard's questions only continue, retry or confirm a pair; OK is their default, so Enter goes on
    /// instead of ending the wizard. (The copy and run questions, which overwrite files, keep Cancel: ConfirmSafetyTests.)</summary>
    [Fact]
    public void DetectInteractive_AsksItsQuestionsWithOkAsTheDefault()
    {
        Profile("settings_Default", "core_char_900.dat", "core_user_111.dat");   // written before the wizard starts: not a fresh login
        var m = Model();
        _t.Host.ConfirmAnswers.Enqueue(true);                                     // step 1
        _t.Host.ConfirmAnswers.Enqueue(true);                                     // step 2
        _t.Host.ConfirmAnswers.Enqueue(false);                                    // "not fresh, try again?": no
        m.DetectInteractive();
        Assert.Equal(3, _t.Host.Confirms.Count);
        Assert.All(_t.Host.ConfirmSafe, safe => Assert.Equal(SafeAnswer.First, safe));
    }

    [Fact]
    public void DetectInteractive_StopsWhenStepOneIsDeclined()
    {
        Profile("settings_Default", "core_char_900.dat", "core_user_111.dat");
        var m = Model();
        _t.Host.ConfirmAnswers.Enqueue(false);
        m.DetectInteractive();
        Assert.Single(_t.Host.Confirms);
        Assert.Empty(S.AccountCharacterMap);
        Assert.False(_t.Timer.Armed);
    }

    [Fact]
    public void MissingNames_ListsUnnamedCharactersOnce()
    {
        Profile("settings_Main", "core_char_900.dat", "core_char_901.dat");
        Profile("settings_Alt", "core_char_901.dat");
        var m = Model(names: new Dictionary<string, string> { ["900"] = "Logi" });
        Assert.Equal(new[] { "901" }, m.MissingNameIds());
        Assert.Equal(new[] { "901", "Logi (900)" }, m.Characters(m.Profiles.Single(p => p.Name == "settings_Main")).Select(e => e.Label));
    }

    [Fact]
    public void Filter_MatchesTheLabelOrTheNumber()
    {
        var list = new[] { new EveEntry("900", "Logi (900)"), new EveEntry("901", "901") };
        Assert.Equal(new[] { "900" }, EveSettingsModel.Filter(list, "log").Select(e => e.Id));
        Assert.Equal(new[] { "901" }, EveSettingsModel.Filter(list, " 901 ").Select(e => e.Id));
        Assert.Equal(2, EveSettingsModel.Filter(list, "").Count);
    }

    [Fact]
    public void CopyProfile_SkipsATargetWhoseBackupFailed()
    {
        Profile("settings_Main", "core_char_900.dat");
        var dst = Profile("settings_Alt", "core_char_901.dat");
        var blocker = Path.Combine(_t.Dir.Path, "not-a-folder");
        File.WriteAllText(blocker, "x");
        var m = Model();
        S.EveBackupDir = blocker;                                     // a FILE: the backup folder can't be created
        var result = m.CopyProfile(m.Profiles.Single(p => p.Name == "settings_Main"), m.Profiles);
        Assert.Equal((0, 0, 1), (result.Files, result.Targets, result.Failed));
        Assert.Equal("settings_Alt:core_char_901.dat", File.ReadAllText(Path.Combine(dst, "core_char_901.dat")));
        Assert.False(File.Exists(Path.Combine(dst, "core_char_900.dat")));
        Assert.Equal(0, m.BackUp(m.Profiles));
    }

    [Fact]
    public void Copy_RefusesIdsThatAreNotNumbers_AndWritesNothingOutsideTheProfile()
    {
        Profile("settings_Main", "core_char_900.dat", "core_user_111.dat");
        var dst = Profile("settings_Alt", "core_char_901.dat");
        var m = Model();
        var main = m.Profiles.Single(p => p.Name == "settings_Main");
        var alt = m.Profiles.Single(p => p.Name == "settings_Alt");
        var r = m.CopyCharacter(main, "900", alt, new[] { @"..\x", "../y", "" });
        Assert.Equal((0, 0, 3), (r.Files, r.Targets, r.Failed));
        Assert.Equal(0, m.CopyAccount(main, @"..\x", alt, new[] { "901" }).Targets);
        Assert.Equal(new[] { "core_char_901.dat" }, Directory.GetFiles(dst).Select(Path.GetFileName));
        Assert.Equal(new[] { "settings_Alt", "settings_Main" }, Directory.GetDirectories(_eve.Path).Select(Path.GetFileName).OrderBy(x => x));
        Assert.Empty(Directory.GetFiles(_eve.Path));
    }

    [Fact]
    public void Copy_DecliningTheCopyQuestionAfterTheRunningOne_WritesNothing()
    {
        Profile("settings_Main", "core_char_900.dat", "core_user_111.dat");
        var dst = Profile("settings_Alt", "core_char_901.dat", "core_user_222.dat");
        var m = Model(eveRunning: true);
        var main = m.Profiles.Single(p => p.Name == "settings_Main");
        var alt = m.Profiles.Single(p => p.Name == "settings_Alt");
        _t.Host.ConfirmAnswers.Enqueue(true); _t.Host.ConfirmAnswers.Enqueue(false);
        m.CopyProfileInteractive(main, new[] { alt });
        _t.Host.ConfirmAnswers.Enqueue(true); _t.Host.ConfirmAnswers.Enqueue(false);
        m.CopyCharacterInteractive(main, "900", alt, new[] { "901" }, toAll: false);
        _t.Host.ConfirmAnswers.Enqueue(true); _t.Host.ConfirmAnswers.Enqueue(false);
        m.CopyAccountInteractive(main, "111", alt, new[] { "222" }, toAll: false);
        Assert.Equal(6, _t.Host.Confirms.Count);
        Assert.Empty(_t.Host.Toasts);
        Assert.Equal(new[] { "core_char_901.dat", "core_user_222.dat" }, Directory.GetFiles(dst).Select(Path.GetFileName).OrderBy(x => x));
        Assert.Equal("settings_Alt:core_char_901.dat", File.ReadAllText(Path.Combine(dst, "core_char_901.dat")));
        Assert.Empty(Directory.GetDirectories(_backups.Path));
        Assert.Empty(Directory.GetFiles(_backups.Path));
    }
}
