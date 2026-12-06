using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #8: what the Custom rules page does to the rules, without a window. Every file is in a temp folder;
/// names are the invented ones of Fixtures/logs/pool.json.</summary>
public class CustomRulesModelTests : IDisposable
{
    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    private string Folder => _t.File("settings");
    private ErrorLog Errors => new(() => _t.File("error_log.txt"));

    private CustomAlertStore Store()
    {
        var store = new CustomAlertStore(Folder, Errors);
        store.Load();
        return store;
    }

    private CustomRulesModel Model(out CustomAlertStore store) => new(store = Store());

    /// <summary>What a second start of MultiPreview would read.</summary>
    private IReadOnlyList<CustomAlertRule> OnDisk() => Store().Rules;

    [Fact]
    public void ANewRule_IsOff_HasNoPatternYet_AndIsSavedAtOnce()
    {
        var model = Model(out var store);
        int saved = 0;
        store.Changed += () => saved++;

        var rule = model.Add("New rule")!;
        Assert.Equal(("New rule", false, CustomRules.KindText, "", CustomRules.SourceGame, "warning", true),
            (rule.Name, rule.Enabled, rule.Kind, rule.Pattern, rule.Source, rule.Severity, rule.IgnoreOwn));
        Assert.False(rule.Once);                                             // P67: one alert for each listening character, as ever
        Assert.Matches("^[a-z0-9]{8}$", rule.Id);
        Assert.Equal(CustomRuleProblem.PatternEmpty, model.Problem(rule));
        Assert.Equal(1, saved);
        Assert.Equal(rule.Id, Assert.Single(OnDisk()).Id);
    }

    [Fact]
    public void ARuleThatCantRun_CantBeSwitchedOn_AndOneThatBreaksIsSwitchedOff()
    {
        var model = Model(out var store);
        string id = model.Add("Cyno")!.Id;
        int told = 0;
        store.Changed += () => told++;
        string file = Path.Combine(Folder, CustomAlertStore.FileName);
        var written = File.GetLastWriteTimeUtc(file);
        File.SetLastWriteTimeUtc(file, written = written.AddDays(-1));       // so that a write shows, however quick

        // T8-4: no pattern yet. Switching it on is refused before anything is written: no save, and nobody who
        // follows the rules (the log monitor) is told. Without the refusal the store would write the rule and
        // switch it off again, and the answer would look the same.
        Assert.False(model.SetEnabled(id, true));
        Assert.False(model.Find(id)!.Enabled);
        Assert.Equal((0, 1, written), (told, model.Saves, File.GetLastWriteTimeUtc(file)));
        Assert.False(model.SaveFailed);

        Assert.True(model.Change(id, r => r.Pattern = "cyno"));
        Assert.True(model.SetEnabled(id, true));
        Assert.True(OnDisk()[0].Enabled);

        // The pattern is made a regular expression that doesn't read: the rule goes off with the same save.
        Assert.True(model.Change(id, r => { r.Kind = CustomRules.KindRegex; r.Pattern = "(unclosed"; }));
        Assert.Equal((false, CustomRuleProblem.PatternInvalid), (model.Find(id)!.Enabled, model.Problem(model.Find(id)!)));
        Assert.False(OnDisk()[0].Enabled);
        int saves = model.Saves;
        told = 0;
        Assert.False(model.SetEnabled(id, true));                            // a pattern that doesn't read: refused the same way
        Assert.Equal((0, saves), (told, model.Saves));

        // Mended, it stays off until the player switches it on again.
        Assert.True(model.Change(id, r => r.Pattern = "(closed)"));
        Assert.False(model.Find(id)!.Enabled);
        Assert.True(model.SetEnabled(id, true));
        Assert.False(model.SetEnabled(id, false));
        Assert.False(model.SetEnabled("nosuchid", true));
    }

    [Fact]
    public void ADuplicate_SitsBehindItsOriginal_SwitchedOff_WithItsOwnId()
    {
        var model = Model(out _);
        string first = model.Add("First")!.Id;
        string last = model.Add("Last")!.Id;
        model.Change(first, r => { r.Pattern = "cyno"; r.Characters.Add("Fixture Alpha"); r.Sound = @"C:\Sounds\cyno.wav"; r.QuietSeconds = 30; r.Once = true; });
        model.SetEnabled(first, true);

        var copy = model.Duplicate(first, "First (copy)")!;
        Assert.Equal(new[] { first, copy.Id, last }, model.Rules.Select(r => r.Id));
        Assert.NotEqual(first, copy.Id);
        Assert.Equal(("First (copy)", false, "cyno", @"C:\Sounds\cyno.wav", 30), (copy.Name, copy.Enabled, copy.Pattern, copy.Sound, copy.QuietSeconds));
        Assert.Equal(new[] { "Fixture Alpha" }, copy.Characters);
        Assert.True(copy.Once);                                              // and keeps "one alert per line"
        Assert.True(model.Find(first)!.Enabled);                             // the original is as it was
        Assert.Null(model.Duplicate("nosuchid", "x"));
    }

    /// <summary>T8-2: a copy is named "‹name› (copy)". A rule's name can be 40 characters, and so can a copy's: the
    /// rule's name is shortened until the whole fits, never through the middle of a character. The store used to
    /// cut the end off instead, and the copy of a rule with a long name was named exactly like its original.</summary>
    [Fact]
    public void ACopysName_KeepsItsEnding_HoweverLongTheRulesNameIs()
    {
        const string format = "{0} (copy)", forty = "Hostile capital ships on the Jita undock";
        Assert.Equal(CustomRules.MaxName, forty.Length);
        Assert.Equal("Cyno (copy)", CustomRulesModel.CopyName(format, "Cyno"));
        Assert.Equal("Hostile capital ships on the Jita (copy)", CustomRulesModel.CopyName(format, forty));
        Assert.Equal(CustomRules.MaxName, CustomRulesModel.CopyName(format, forty).Length);
        Assert.Equal("A name of exactly thirty-three ch (copy)", CustomRulesModel.CopyName(format, "A name of exactly thirty-three ch"));   // just fits: untouched
        // The cut leaves no second space before the ending (here the 33rd character is a space)...
        Assert.Equal("Hostile capital ships on the Jit (copy)", CustomRulesModel.CopyName(format, "Hostile capital ships on the Jit undock!"));
        // ...and no half of a character: a face is two units. As the 33rd and 34th it goes whole; as the 32nd and 33rd it stays whole.
        string face = char.ConvertFromUtf32(0x1F600);
        Assert.Equal(new string('x', 32) + " (copy)", CustomRulesModel.CopyName(format, new string('x', 32) + face + " more"));
        Assert.Equal(new string('x', 31) + face + " (copy)", CustomRulesModel.CopyName(format, new string('x', 31) + face + " more"));
        // A longer ending, as a translation may have: the name gives way, the ending stays.
        Assert.Equal("Hostile capital ships (eine Kopie davon)", CustomRulesModel.CopyName("{0} (eine Kopie davon)", forty));
        Assert.Equal(CustomRules.MaxName, CustomRulesModel.CopyName("{0} (eine Kopie davon)", forty).Length);
        Assert.Equal("Kopie von Hostile capital ships on the J", CustomRulesModel.CopyName("Kopie von {0}", forty));

        // And through the store: the copy keeps the name it was given, whole.
        var model = Model(out _);
        string id = model.Add(forty)!.Id;
        var copy = model.Duplicate(id, CustomRulesModel.CopyName(format, forty))!;
        Assert.Equal(("Hostile capital ships on the Jita (copy)", forty), (copy.Name, model.Find(id)!.Name));
        Assert.Equal(new[] { forty, "Hostile capital ships on the Jita (copy)" }, OnDisk().Select(r => r.Name));
    }

    /// <summary>T8-3: the examples come switched on. One whose channel would be the eleventh that rules read can't
    /// run: it comes back switched off, with the reason, like any rule that can't run. An example on a channel that
    /// is read already is on.</summary>
    [Fact]
    public void AnExampleOnAnEleventhChannel_ComesBackSwitchedOff_WithItsReason()
    {
        var model = Model(out _);
        for (int i = 1; i <= CustomRules.MaxChannels; i++)
        {
            string id = model.Add("Intel " + i)!.Id;
            model.Change(id, r => { r.Pattern = "red"; r.Source = CustomRules.SourceChat; r.Channel = "Intel " + i; });
        }
        Assert.All(model.Rules, r => Assert.Equal(CustomRuleProblem.None, model.Problem(r)));

        var cyno = model.AddExample(CustomRuleExample.CynoInFleet, "Cyno in fleet chat")!;   // Fleet would be the eleventh
        Assert.Equal((false, CustomRulesModel.FleetChannel, CustomRuleProblem.TooManyChannels), (cyno.Enabled, cyno.Channel, model.Problem(cyno)));
        Assert.False(model.SaveFailed);                                      // it was saved, as it is
        Assert.Equal((cyno.Id, false), (OnDisk().Last().Id, OnDisk().Last().Enabled));
        Assert.False(model.SetEnabled(cyno.Id, true));

        model.Change(model.Rules[0].Id, r => r.Channel = CustomRulesModel.CorpChannel);   // Corp takes the place of "Intel 1"
        var ping = model.AddExample(CustomRuleExample.CorpPing, "Corp ping")!;
        Assert.Equal((true, CustomRuleProblem.None), (ping.Enabled, model.Problem(ping)));
        Assert.Equal(CustomRuleProblem.TooManyChannels, model.Problem(model.Find(cyno.Id)!));   // Fleet is still one too many
    }

    /// <summary>T8-5: a rule's id is MultiPreview's own. A change can't give the rule another one (the page would
    /// lose the card it has open). And a change that throws half-way changes nothing: the page shows what the file
    /// holds, not the half that was done.</summary>
    [Fact]
    public void AChange_CantGiveARuleAnotherId_AndOneThatThrowsChangesNothing()
    {
        var model = Model(out _);
        string id = model.Add("Ping")!.Id, other = model.Add("Pong")!.Id;
        model.Change(id, r => r.Pattern = "ping");

        Assert.True(model.Change(id, r => { r.Id = "zzzz9999"; r.Pattern = "pang"; }));
        Assert.Equal(new[] { id, other }, model.Rules.Select(r => r.Id));
        Assert.Equal((id, "pang"), (OnDisk()[0].Id, OnDisk()[0].Pattern));
        Assert.True(model.Change(id, r => r.Id = other));                    // nor another rule's
        Assert.Equal(new[] { id, other }, OnDisk().Select(r => r.Id));
        Assert.True(model.Change(id, r => r.Id = null!));
        Assert.Equal(new[] { id, other }, OnDisk().Select(r => r.Id));

        int saves = model.Saves;
        var thrown = Assert.Throws<InvalidOperationException>(() => model.Change(id, r =>
        {
            r.Pattern = "half done";
            r.Characters.Add("Fixture Alpha");
            throw new InvalidOperationException("the change failed");
        }));
        Assert.Equal("the change failed", thrown.Message);
        var rule = model.Find(id)!;
        Assert.Equal(("pang", 0), (rule.Pattern, rule.Characters.Count));
        Assert.Equal((saves, false), (model.Saves, model.SaveFailed));
        Assert.Equal("pang", OnDisk()[0].Pattern);
        Assert.True(model.Change(id, r => r.Pattern = "pung"));              // and the model works on
        Assert.Equal("pung", OnDisk()[0].Pattern);
    }

    /// <summary>C-B3: the Test box says so when a regular expression's match took as long as the average allows a
    /// line (CustomRules.AverageBudget, the one number): a rule that slow on most lines is switched off.</summary>
    [Fact]
    public void ATestThatTookAsLongAsTheAverageAllows_IsSlow()
    {
        Assert.False(CustomRulesModel.IsSlow(TimeSpan.Zero));
        Assert.False(CustomRulesModel.IsSlow(CustomRules.AverageBudget - TimeSpan.FromTicks(1)));
        Assert.True(CustomRulesModel.IsSlow(CustomRules.AverageBudget));
        Assert.True(CustomRulesModel.IsSlow(CustomRules.MatchTimeout));
        var code = File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "Alerts", "CustomRulesModel.cs"));
        Assert.Contains("public static bool IsSlow(TimeSpan took) => took >= CustomRules.AverageBudget;", code);
    }

    [Fact]
    public void Delete_RemovesTheRule_FromTheFileToo()
    {
        var model = Model(out _);
        string a = model.Add("A")!.Id, b = model.Add("B")!.Id;
        Assert.True(model.Delete(a));
        Assert.Equal(new[] { b }, OnDisk().Select(r => r.Id));
        Assert.False(model.Delete(a));
    }

    [Fact]
    public void NoMoreThanFiftyRules()
    {
        var model = Model(out _);
        for (int i = 0; i < CustomRules.MaxRules; i++) Assert.NotNull(model.Add("Rule " + i));
        Assert.False(model.CanAdd);
        Assert.Null(model.Add("One too many"));
        Assert.Null(model.Duplicate(model.Rules[0].Id, "Copy"));
        Assert.Null(model.AddExample(CustomRuleExample.CynoInFleet, "Cyno"));
        Assert.Equal(CustomRules.MaxRules, OnDisk().Count);
    }

    /// <summary>The three examples can run as they are added: on, and so cheap that nothing ever switches one off.</summary>
    [Fact]
    public void TheExamples_AreRulesThatRun()
    {
        var model = Model(out _);
        var name = model.AddExample(CustomRuleExample.NameInFleet, "My name in fleet chat", " Fixture Alpha ")!;
        var cyno = model.AddExample(CustomRuleExample.CynoInFleet, "Cyno in fleet chat")!;
        var ping = model.AddExample(CustomRuleExample.CorpPing, "Corp ping")!;

        Assert.Equal((true, "text", "Fixture Alpha", "chat", "Fleet", "warning", true), (name.Enabled, name.Kind, name.Pattern, name.Source, name.Channel, name.Severity, name.IgnoreOwn));
        Assert.Equal(new[] { "Fixture Alpha" }, name.Characters);            // only on that character's own client
        Assert.Equal((true, "text", "cyno", "Fleet", "critical"), (cyno.Enabled, cyno.Kind, cyno.Pattern, cyno.Channel, cyno.Severity));
        Assert.Empty(cyno.Characters);
        Assert.Equal((true, "regex", CustomRulesModel.PingPattern, "Corp", "info"), (ping.Enabled, ping.Kind, ping.Pattern, ping.Channel, ping.Severity));
        Assert.All(model.Rules, r => Assert.Equal(CustomRuleProblem.None, model.Problem(r)));

        const string stamp = "[ 2026.01.01 00:00:00 ] ";
        // The reader's bounds on what a rule may cost (CustomAlertEngine) leave all three alone, over thousands of lines.
        var errors = new ErrorLog(() => _t.File("error_log.txt"));
        var engine = CustomAlertEngine.Build(model.Rules, errors)!;
        Assert.Equal(3, engine.Count);
        int raised = 0;
        for (int i = 0; i < 3000; i++)
        {
            string said = stamp + "Fixture Bravo Two > " + (i % 3 == 0 ? "form up on the undock, cyno in " : "shopping in Jita for the ") + i + " of us, fixture alpha";
            engine.MatchChat(said, FleetOrCorp(i), "Fixture Alpha", (_, _) => raised++);
        }
        Assert.Empty(engine.SwitchedOff);
        Assert.Equal(0, errors.Count);
        Assert.True(raised > 1000, "the examples matched nothing: the test proves nothing");
        static string FleetOrCorp(int i) => i % 2 == 0 ? CustomRulesModel.FleetChannel : CustomRulesModel.CorpChannel;

        Assert.Equal(CustomRuleTestOutcome.Matches, CustomAlertEngine.Test(name, stamp + "Fixture Bravo Two > fixture alpha, warp to me").Outcome);
        Assert.Equal(CustomRuleTestOutcome.Matches, CustomAlertEngine.Test(cyno, stamp + "Fixture Bravo Two > CYNO UP").Outcome);
        Assert.Equal(CustomRuleTestOutcome.Matches, CustomAlertEngine.Test(ping, stamp + "Fixture Bravo Two > Form up on the undock").Outcome);
        Assert.Equal(CustomRuleTestOutcome.NoMatch, CustomAlertEngine.Test(ping, stamp + "Fixture Bravo Two > shopping in Jita").Outcome);

        // The first example looks for a name: without one there is nothing to add.
        Assert.Null(model.AddExample(CustomRuleExample.NameInFleet, "My name in fleet chat", "  "));
        Assert.Null(model.AddExample(CustomRuleExample.NameInFleet, "My name in fleet chat"));
        Assert.Equal(3, OnDisk().Count);
    }

    [Fact]
    public void ARulesSound_IsAFileOnThisPc_OrNone()
    {
        var model = Model(out _);
        string id = model.Add("Ping")!.Id;
        Assert.True(model.SetSound(id, @" C:\Sounds\ping.wav "));
        Assert.Equal(@"C:\Sounds\ping.wav", OnDisk()[0].Sound);
        Assert.False(model.SetSound(id, @"\\server\share\ping.wav"));       // said so on the page, and nothing changes
        Assert.Equal(@"C:\Sounds\ping.wav", OnDisk()[0].Sound);
        Assert.True(model.SetSound(id, null));
        Assert.Equal("", OnDisk()[0].Sound);
    }

    [Fact]
    public void Characters_AreAddedOnce_AndRemoved()
    {
        var model = Model(out _);
        string id = model.Add("Ping")!.Id;
        Assert.True(model.AddCharacter(id, " Fixture Alpha "));
        Assert.False(model.AddCharacter(id, "fixture alpha"));
        Assert.False(model.AddCharacter(id, "  "));
        Assert.True(model.AddCharacter(id, "golden delta"));
        Assert.Equal(new[] { "Fixture Alpha", "golden delta" }, OnDisk()[0].Characters);
        Assert.True(model.RemoveCharacter(id, "FIXTURE ALPHA"));
        Assert.False(model.RemoveCharacter(id, "Fixture Alpha"));
        Assert.Equal(new[] { "golden delta" }, OnDisk()[0].Characters);
    }

    /// <summary>A save that fails loses the change and nothing else: the page goes back to what the file holds.</summary>
    [Fact]
    public void AChangeThatCantBeSaved_IsNotShownAsMade()
    {
        var model = Model(out _);
        string id = model.Add("Ping")!.Id;
        model.Change(id, r => r.Pattern = "ping");
        using (new FileStream(Path.Combine(Folder, CustomAlertStore.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(model.SaveFailed);
            Assert.False(model.Change(id, r => r.Pattern = "pong"));
            Assert.True(model.SaveFailed);
            Assert.Equal("ping", model.Find(id)!.Pattern);
            Assert.Null(model.Add("Another"));
            Assert.Single(model.Rules);
            // What is refused before anything is written is no failed save: the flag speaks of the last change only.
            Assert.False(model.SetSound(id, @"\\server\share\ping.wav"));
            Assert.False(model.SaveFailed);
            Assert.False(model.Delete("nosuchid"));
            Assert.False(model.SaveFailed);
        }
        Assert.True(model.Change(id, r => r.Pattern = "pong"));
        Assert.False(model.SaveFailed);
        Assert.Equal("pong", OnDisk()[0].Pattern);
    }

    /// <summary>C-B5: the page counts on this: each change that was written makes the log monitor take every rule
    /// anew (a rule it had switched off is tried again), and nothing else does.</summary>
    [Fact]
    public void TheChangesThatWereWritten_AreCounted_AndNoOthers()
    {
        var model = Model(out _);
        Assert.Equal(0, model.Saves);
        string id = model.Add("Ping")!.Id;
        Assert.Equal(1, model.Saves);
        model.Change(id, r => r.Pattern = "ping");
        model.SetEnabled(id, true);
        Assert.Equal(3, model.Saves);

        model.SetEnabled(id, true);                                          // on already: nothing to write
        Assert.False(model.SetSound(id, @"\\server\share\ping.wav"));       // refused before anything is written
        Assert.False(model.Delete("nosuchid"));
        Assert.False(model.AddCharacter(id, "  "));
        model.Reload();
        Assert.Equal(3, model.Saves);

        using (new FileStream(Path.Combine(Folder, CustomAlertStore.FileName), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(model.Change(id, r => r.Pattern = "pong"));           // asked for, and not written
            Assert.Null(model.Add("Another"));
        }
        Assert.Equal(3, model.Saves);
        Assert.True(model.Delete(id));
        Assert.Equal(4, model.Saves);
    }

    [Fact]
    public void Reload_TakesWhatTheStoreHoldsNow()
    {
        var model = Model(out var store);
        var other = new CustomRulesModel(store);                             // a second settings page on the same store
        string id = other.Add("From the other page")!.Id;
        Assert.Empty(model.Rules);
        model.Reload();
        Assert.Equal(id, Assert.Single(model.Rules).Id);
    }

    [Theory]
    [InlineData("", null, null)]
    [InlineData("  ", null, null)]
    [InlineData("0", 0, null)]
    [InlineData(" 45 ", 45, null)]
    [InlineData("3600", 3600, null)]
    [InlineData("3601", null, "L.S.Rules.QuietError")]
    [InlineData("-1", null, "L.S.Rules.QuietError")]
    [InlineData("soon", null, "L.S.Rules.QuietError")]
    [InlineData("1.5", null, "L.S.Rules.QuietError")]
    public void AQuietTime_IsEmptyOrZeroTo3600(string typed, int? seconds, string? error)
    {
        Assert.Equal(error, CustomRulesModel.CheckQuiet(typed, out var got));
        Assert.Equal(seconds, got);
    }

    [Fact]
    public void TheTimeATestTook_IsShownInMilliseconds()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal("0.02", CustomRulesModel.TookText(TimeSpan.FromMilliseconds(0.02)));
            Assert.Equal("1.5", CustomRulesModel.TookText(TimeSpan.FromMilliseconds(1.5)));
            Assert.Equal("50", CustomRulesModel.TookText(TimeSpan.FromMilliseconds(50.4)));
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal("1,5", CustomRulesModel.TookText(TimeSpan.FromMilliseconds(1.5)));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    /// <summary>The Channel box offers the channels the chat log folder has logs of. Only names are read; here the
    /// folder is a temp folder, and no file in it is opened.</summary>
    [Fact]
    public void TheChannelsOfAFolder_AreTheNamesBeforeTheDate()
    {
        using var logs = new TempDir();
        foreach (var name in new[]
        {
            "Local_20260101_000000_9900000001.txt", "Local_20260102_000000_9900000001.txt", "Fleet_20260101_000000_9900000001.txt",
            "fleet_20260103_000000_9900000002.txt", "Corp_20260101_000000.txt", "My Intel - North (2)_20260101_000000_9900000001.txt",
            "Fleet_Ops_20260101_000000_9900000001.txt", "notes.txt", "Fleet_notes.txt", "Fleet_20260101_000000_9900000001.log",
            new string('x', CustomRules.MaxChannel + 1) + "_20260101_000000_9900000001.txt",
        })
            File.WriteAllText(logs.File(name), "");

        Assert.Equal(new[] { "Corp", "Fleet", "Fleet_Ops", "Local", "My Intel - North (2)" }, CustomRulesModel.ChannelsIn(logs.Path));
        Assert.Equal(2, CustomRulesModel.ChannelsIn(logs.Path, maxNames: 2).Count);
        Assert.True(CustomRulesModel.ChannelsIn(logs.Path, maxFiles: 1).Count <= 1);
        Assert.Empty(CustomRulesModel.ChannelsIn(logs.File("no such folder")));
        Assert.Empty(CustomRulesModel.ChannelsIn(null));
        Assert.Empty(CustomRulesModel.ChannelsIn("  "));
        Assert.Empty(CustomRulesModel.ChannelsIn("C:\\a|b<c>"));
        // Every name it offers is one a rule may use.
        Assert.All(CustomRulesModel.ChannelsIn(logs.Path), c =>
            Assert.Equal(CustomRuleProblem.None, CustomRuleCheck.Problem(new CustomAlertRule { Name = "r", Pattern = "p", Source = CustomRules.SourceChat, Channel = c })));
    }

    /// <summary>The names of a chat log folder as a listing gives them: one after the other, in the order of the
    /// alphabet, never all at once. Pulled counts how many were asked for.</summary>
    private sealed class Listing
    {
        public int Pulled;
        public IEnumerable<string> Of(params (string Channel, int Logs)[] channels)
        {
            foreach (var (channel, logs) in channels)
                for (int i = 0; i < logs; i++)
                {
                    Pulled++;
                    yield return $@"C:\Logs\Chatlogs\{channel}_2020{1 + i / 86400 % 12:00}{1 + i / 3600 % 24:00}_{i % 3600 / 60:00}{i % 60:00}00_9900000001.txt";
                }
        }
    }

    /// <summary>T8-1: a chat log folder holds every log since the account was made, and a listing gives them by name.
    /// The walk used to stop after 20,000 names, so with years of Alliance and Corp logs no channel later in the
    /// alphabet was ever offered. It goes to the end of the folder now.</summary>
    [Fact]
    public void AFolderWhoseFirst25000NamesAreOneChannel_StillListsALaterChannel()
    {
        var folder = new Listing();
        Assert.Equal(new[] { "Alliance", "Fleet", "Zulu Intel" },
            CustomRulesModel.ChannelsOf(folder.Of(("Alliance", 25_000), ("Fleet", 40_000), ("Zulu Intel", 1))));
        Assert.Equal(65_001, folder.Pulled);                                 // every name was looked at, once
    }

    /// <summary>T8-1: the walk has an end whatever the folder holds: 200,000 names, or 200 channels. It never holds
    /// the names it has passed, and never asks for more than it uses.</summary>
    [Fact]
    public void TheWalkThroughAFolder_EndsAfter200000Names_OrWith200Channels()
    {
        Assert.Equal((200_000, 200), (CustomRulesModel.MaxLogNames, CustomRulesModel.MaxChannelsOffered));

        // More names than are looked at: the walk stops there, and a channel behind the bound is not offered.
        var huge = new Listing();
        Assert.Equal(new[] { "Alliance" }, CustomRulesModel.ChannelsOf(huge.Of(("Alliance", 250_000), ("Zulu Intel", 1))));
        Assert.Equal(CustomRulesModel.MaxLogNames, huge.Pulled);
        var edge = new Listing();
        Assert.Equal(new[] { "Alliance", "Zulu Intel" }, CustomRulesModel.ChannelsOf(edge.Of(("Alliance", 199_999), ("Zulu Intel", 1), ("Zz", 1))));
        Assert.Equal(CustomRulesModel.MaxLogNames, edge.Pulled);

        // More channels than are offered: the first 200 different ones are kept, and the walk ends with the 200th.
        var many = new Listing();
        var channels = Enumerable.Range(0, 500).Select(i => ($"Intel {i:000}", 3)).ToArray();
        var offered = CustomRulesModel.ChannelsOf(many.Of(channels));
        Assert.Equal(Enumerable.Range(0, 200).Select(i => $"Intel {i:000}"), offered);
        Assert.Equal(199 * 3 + 1, many.Pulled);
        // A channel is counted once, however its logs spell it.
        Assert.Equal(new[] { "Fleet" }, CustomRulesModel.ChannelsOf(new[] { "Fleet_20260101_000000_1.txt", "FLEET_20260102_000000_1.txt", "fleet_20260103_000000_2.TXT" }));

        // A listing that fails half-way (the folder went away) gives what it found until then.
        static IEnumerable<string> Breaks()
        {
            yield return "Corp_20260101_000000_1.txt";
            yield return "Fleet_20260101_000000_1.txt";
            throw new IOException("the folder is gone");
        }
        Assert.Equal(new[] { "Corp", "Fleet" }, CustomRulesModel.ChannelsOf(Breaks()));
        Assert.Empty(CustomRulesModel.ChannelsOf(Array.Empty<string>()));
        Assert.Empty(CustomRulesModel.ChannelsOf(new[] { "Fleet_20260101_000000_1.txt" }, maxNames: 0));
        Assert.Empty(CustomRulesModel.ChannelsOf(new[] { "Fleet_20260101_000000_1.txt" }, maxFiles: 0));
    }

    /// <summary>T8-1: only names are read. Every file of the folder is held open by this test with no sharing at
    /// all, so opening one would fail, and the channels are found all the same.</summary>
    [Fact]
    public void ListingAFoldersChannels_OpensNoFile()
    {
        using var logs = new TempDir();
        var held = new List<FileStream>();
        try
        {
            foreach (var name in new[] { "Fleet_20260101_000000_9900000001.txt", "Corp_20260101_000000_9900000001.txt", "notes.txt" })
                held.Add(new FileStream(logs.File(name), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None));
            Assert.Equal(new[] { "Corp", "Fleet" }, CustomRulesModel.ChannelsIn(logs.Path));
        }
        finally { held.ForEach(f => f.Dispose()); }

        var code = File.ReadAllText(RepoPaths.File("SettingsUi", "Pages", "Alerts", "CustomRulesModel.cs"));
        Assert.Contains("ChannelsOf(Directory.EnumerateFiles(folder, \"*_*.txt\"), maxFiles, maxNames)", code);
        Assert.DoesNotContain("File.Open", code);
        Assert.DoesNotContain("File.Read", code);
        Assert.DoesNotContain("GetFiles", code);                              // a listing that is held whole before the first name is looked at
    }

    /// <summary>A settings window made without the app works on the settings folder it was given, and nowhere else.</summary>
    [Fact]
    public void WithoutTheApp_TheWindowsRulesAreInItsOwnSettingsFolder()
    {
        using var t = new TestSettings();
        Assert.Null(t.Ctx.Services.CustomAlerts);
        var store = t.Ctx.CustomAlerts;
        Assert.Same(store, t.Ctx.CustomAlerts);
        Assert.Equal(Path.Combine(t.Dir.Path, CustomAlertStore.FileName), store.FilePath);
        Assert.Empty(store.Rules);

        var apps = new CustomAlertStore(Folder, Errors);
        var inApp = new SettingsContext(t.Service, t.Applier, new AppServices { CustomAlerts = apps }, t.Host);
        Assert.Same(apps, inApp.CustomAlerts);                               // in the app: App's store, so a save reaches the log monitor
    }
}
