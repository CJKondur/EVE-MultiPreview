using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Characters matched to their accounts by when EVE saved the files (3.1.1), on a temp EVE folder only.</summary>
public class EveAccountMatchTests : IDisposable
{
    private readonly TestSettings _t = new();
    private readonly TempDir _eve = new();
    private readonly TempDir _backups = new();
    public void Dispose() { _t.Dispose(); _eve.Dispose(); _backups.Dispose(); }
    private AppSettings S => _t.Service.Settings;
    private static readonly DateTime T0 = new(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc);

    private string Dir(string name = "settings_Default")
    {
        var dir = Path.Combine(_eve.Path, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Writes the file and sets when it was last written.</summary>
    private static void Save(string dir, string file, DateTime atUtc)
    {
        var path = Path.Combine(dir, file);
        File.WriteAllText(path, Path.GetFileName(dir) + ":" + file);
        File.SetLastWriteTimeUtc(path, atUtc);
    }

    [Fact]
    public void Match_OneCharacterAndOneAccountSavedTogether()
    {
        var d = Dir();
        Save(d, "core_char_900.dat", T0);
        Save(d, "core_user_111.dat", T0.AddSeconds(2));
        Save(d, "core_user_222.dat", T0.AddMinutes(-30));
        Assert.Equal("111", EveAccountMatch.Of(d, "900"));
    }

    [Fact]
    public void Match_NoneWhenTheMomentIsNotClear()
    {
        var d = Dir();
        Save(d, "core_char_900.dat", T0);
        Save(d, "core_user_111.dat", T0);
        Save(d, "core_user_222.dat", T0.AddSeconds(1));                // another logged-in account rewrote its file
        Save(d, "core_char_901.dat", T0.AddHours(1));
        Save(d, "core_char_902.dat", T0.AddHours(1));                  // two characters at once (a profile copy, say)
        Save(d, "core_user_333.dat", T0.AddHours(1));
        Save(d, "core_char_903.dat", T0.AddHours(2));                  // no account file near it
        Save(d, "core_user_444.dat", T0.AddHours(2).AddSeconds(30));
        foreach (var id in new[] { "900", "901", "902", "903", "999" })
            Assert.Null(EveAccountMatch.Of(d, id));
    }

    [Fact]
    public void Match_AMissingFolderMatchesNothing() =>
        Assert.Null(EveAccountMatch.Of(Path.Combine(_eve.Path, "nowhere"), "900"));

    private EveAccountLearner Learner() => new(() => _eve.Path);

    [Fact]
    public void Learner_LinksAPairSeenAtTwoSaves()
    {
        var d = Dir();
        var learner = Learner();
        Assert.False(learner.Tick(S, T0));                                       // the first look only notes the time
        Save(d, "core_char_900.dat", T0.AddSeconds(10));                       // login
        Save(d, "core_user_111.dat", T0.AddSeconds(11));
        Assert.False(learner.Tick(S, T0.AddSeconds(30)));                        // seen once: not yet
        Assert.False(learner.Tick(S, T0.AddSeconds(40)));                        // too soon to look again
        Save(d, "core_char_900.dat", T0.AddMinutes(20));                       // logout
        Save(d, "core_user_111.dat", T0.AddMinutes(20).AddSeconds(1));
        Assert.True(learner.Tick(S, T0.AddMinutes(21)));
        Assert.Equal(new[] { "900" }, S.AccountCharacterMap["111"]);
        Assert.False(learner.Tick(S, T0.AddMinutes(22)));                        // nothing new
    }

    [Fact]
    public void Learner_NeverLinksFromOneSave_OrOldFiles_OrOverALink()
    {
        var d = Dir();
        Save(d, "core_char_800.dat", T0.AddMinutes(-10));                      // saved before MultiPreview started
        Save(d, "core_user_888.dat", T0.AddMinutes(-10));
        S.AccountCharacterMap["222"] = new List<string> { "901" };            // Detect accounts… said so
        var learner = Learner();
        learner.Tick(S, T0);
        Save(d, "core_char_900.dat", T0.AddSeconds(10));
        Save(d, "core_user_111.dat", T0.AddSeconds(10));
        Assert.False(learner.Tick(S, T0.AddSeconds(30)));
        Save(d, "core_char_901.dat", T0.AddMinutes(5));
        Save(d, "core_user_111.dat", T0.AddMinutes(5));
        Assert.False(learner.Tick(S, T0.AddMinutes(6)));
        Save(d, "core_char_901.dat", T0.AddMinutes(10));
        Save(d, "core_user_111.dat", T0.AddMinutes(10));
        Assert.False(learner.Tick(S, T0.AddMinutes(11)));
        Assert.Equal(new[] { "222" }, S.AccountCharacterMap.Keys);              // 901 stays on 222; 800 and 900 unlinked
    }

    [Fact]
    public void Learner_ADifferentAccountAtTheSecondSaveStartsOver()
    {
        var d = Dir();
        var learner = Learner();
        learner.Tick(S, T0);
        Save(d, "core_char_900.dat", T0.AddSeconds(10));
        Save(d, "core_user_222.dat", T0.AddSeconds(10));                       // a coincidence
        learner.Tick(S, T0.AddSeconds(30));
        Save(d, "core_char_900.dat", T0.AddMinutes(5));
        Save(d, "core_user_111.dat", T0.AddMinutes(5));
        Assert.False(learner.Tick(S, T0.AddMinutes(6)));
        Save(d, "core_char_900.dat", T0.AddMinutes(10));
        Save(d, "core_user_111.dat", T0.AddMinutes(10));
        Assert.True(learner.Tick(S, T0.AddMinutes(11)));
        Assert.Equal(new[] { "111" }, S.AccountCharacterMap.Keys);
    }

    [Fact]
    public void Learner_NoEveFolderIsQuiet()
    {
        var learner = new EveAccountLearner(() => "");
        learner.Tick(S, T0);
        Assert.False(learner.Tick(S, T0.AddMinutes(1)));
        var throwing = new EveAccountLearner(() => throw new IOException("gone"));
        throwing.Tick(S, T0);
        Assert.False(throwing.Tick(S, T0.AddMinutes(1)));
    }

    private EveSettingsModel Model()
    {
        S.EveSettingsDir = _eve.Path;
        S.EveBackupDir = _backups.Path;
        var m = new EveSettingsModel(_t.Ctx, () => false, _ => new Dictionary<string, string>());
        m.Refresh();
        return m;
    }

    /// <summary>Xtacy's case without Detect accounts…: nothing is linked, but each account was saved with its character.</summary>
    [Fact]
    public void CopyCharacter_WithAccount_MatchesUnlinkedCharactersBySaveTime()
    {
        var d = Dir();
        Save(d, "core_char_900.dat", T0);
        Save(d, "core_user_111.dat", T0);
        Save(d, "core_char_901.dat", T0.AddHours(1));
        Save(d, "core_user_222.dat", T0.AddHours(1));
        Save(d, "core_char_902.dat", T0.AddHours(2));                          // no account saved with it
        var m = Model();
        var p = m.Profiles.Single();
        _t.Host.ConfirmAnswers.Enqueue(true);
        m.CopyCharacterInteractive(p, "900", p, new[] { "901", "902" }, toAll: false, withAccount: true);
        Assert.Equal("settings_Default:core_user_111.dat", File.ReadAllText(Path.Combine(d, "core_user_222.dat")));
        var body = _t.Host.ConfirmBodies.Single();
        Assert.Contains(string.Format(SettingsContext.Str("L.S.Eve.AccountsMatched"), 2), body);   // the source and 901
        Assert.Contains(string.Format(SettingsContext.Str("L.S.Eve.AccountsUnlinked"), 1), body);
        Assert.Empty(S.AccountCharacterMap);                                     // a match is used, never saved as a link
    }
}
