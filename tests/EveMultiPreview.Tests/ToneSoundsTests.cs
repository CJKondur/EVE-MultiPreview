using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using MenuItem = System.Windows.Controls.MenuItem;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P15 (Plan 29 task 2): five generated alert tones. The bytes are fixed (no randomness, no clock), they
/// are written on demand into the settings folder and never over a file that holds something else, the default sound
/// stays "none", and no test plays one: only the files are looked at. Every folder here is a temp folder.</summary>
public class ToneSoundsTests
{
    public static IEnumerable<object[]> Tones() => ToneSounds.All.Select(t => new object[] { t });

    private static string Ascii(byte[] b, int at, int n) => System.Text.Encoding.ASCII.GetString(b, at, n);
    private static int U32(byte[] b, int at) => System.BitConverter.ToInt32(b, at);
    private static int U16(byte[] b, int at) => System.BitConverter.ToUInt16(b, at);
    private static short Sample(byte[] b, int n) => System.BitConverter.ToInt16(b, 44 + 2 * n);

    [Fact]
    public void ThereAreFiveTones_WithFiveDistinctFileNames_ThatTheSoundRuleAccepts()
    {
        Assert.Equal(5, ToneSounds.All.Count);
        var names = ToneSounds.All.Select(ToneSounds.FileName).ToList();
        Assert.Equal(5, names.Distinct(System.StringComparer.OrdinalIgnoreCase).Count());
        using var dir = new TempDir();
        foreach (var tone in ToneSounds.All)
        {
            var path = ToneSounds.PathOf(tone, dir.Path);
            Assert.Equal(path, CustomRuleCheck.LocalSound(path));
            Assert.EndsWith(".wav", path);
            Assert.Equal(Path.Combine(dir.Path, "Sounds"), Path.GetDirectoryName(path));
        }
    }

    [Theory, MemberData(nameof(Tones))]
    public void TheWav_HasTheExactHeader_AndIsAShortQuietEnoughSignal(Tone tone)
    {
        var b = ToneSounds.Wav(tone);
        Assert.True(b.Length > 44, "no samples");
        Assert.Equal("RIFF", Ascii(b, 0, 4));
        Assert.Equal(b.Length - 8, U32(b, 4));
        Assert.Equal("WAVE", Ascii(b, 8, 4));
        Assert.Equal("fmt ", Ascii(b, 12, 4));
        Assert.Equal(16, U32(b, 16));
        Assert.Equal(1, U16(b, 20));                  // PCM
        Assert.Equal(1, U16(b, 22));                  // mono
        Assert.Equal(22050, U32(b, 24));
        Assert.Equal(44100, U32(b, 28));              // bytes per second
        Assert.Equal(2, U16(b, 32));                  // block align
        Assert.Equal(16, U16(b, 34));
        Assert.Equal("data", Ascii(b, 36, 4));
        Assert.Equal(b.Length - 44, U32(b, 40));
        Assert.Equal(0, (b.Length - 44) % 2);

        int samples = (b.Length - 44) / 2;
        Assert.InRange(samples / 22050.0, 0.1, 0.6);  // each tone is at most 0.6 s
        int peak = Enumerable.Range(0, samples).Max(n => System.Math.Abs((int)Sample(b, n)));
        Assert.InRange(peak, 10000, 29500);           // audible, and below full scale
        Assert.Equal(0, Sample(b, 0));                // starts and ends at silence: no click
        Assert.InRange(System.Math.Abs((int)Sample(b, samples - 1)), 0, 200);
    }

    /// <summary>The bytes are pinned: a tone that changed between versions would no longer match the file an older
    /// version wrote (it would be written again under another name). A change of a tone is a deliberate edit of this
    /// table.</summary>
    [Theory]
    [InlineData(Tone.Chime, "D85353A787B34C7D7A4EB6D2A281E2A859D99BDD4E131D474494E7B106F8B6A8")]
    [InlineData(Tone.Ping, "D185CD0B687922DA0FA4918062BB6521074AA720597B1EEE352A8B16F16E071C")]
    [InlineData(Tone.DoublePing, "0B8FCC4D3665A4A1434E2A65E7D22CFD87374352C9AEA77479E824116D51A26F")]
    [InlineData(Tone.LowAlarm, "B42CBE3E01FE912048ACD085331B9DBE065E5A6C2401464D5CD79CAC1E1B086D")]
    [InlineData(Tone.Rising, "1294AB103DEEB3B0656644203711E9EF6472FE418AE62EE46326DE898987ECCC")]
    public void TheBytes_AreTheSameEveryTime_AndAreThePinnedOnes(Tone tone, string sha256)
    {
        var first = ToneSounds.Wav(tone);
        var second = ToneSounds.Wav(tone);
        Assert.NotSame(first, second);
        Assert.Equal(first, second);
        var actual = System.Convert.ToHexString(SHA256.HashData(first));
        Assert.True(sha256 == actual, "the tone's bytes changed; SHA-256 is now " + actual);
    }

    [Fact]
    public void TheFiveTones_AreFiveDifferentSounds()
    {
        var hashes = ToneSounds.All.Select(t => System.Convert.ToHexString(SHA256.HashData(ToneSounds.Wav(t)))).ToList();
        Assert.Equal(5, hashes.Distinct().Count());
    }

    [Fact]
    public void EnsureWritesTheTone_IntoTheSoundsFolderOfTheGivenSettingsFolder_Only()
    {
        using var dir = new TempDir();
        var path = ToneSounds.Ensure(Tone.Chime, dir.Path);
        Assert.Equal(ToneSounds.PathOf(Tone.Chime, dir.Path), path);
        Assert.Equal(ToneSounds.Wav(Tone.Chime), File.ReadAllBytes(path!));
        Assert.Equal(new[] { Path.Combine(dir.Path, "Sounds") }, Directory.GetFileSystemEntries(dir.Path));
        Assert.Single(Directory.GetFileSystemEntries(Path.Combine(dir.Path, "Sounds")));
    }

    [Fact]
    public void ATone_ThatIsAlreadyThere_IsNotWrittenAgain()
    {
        using var dir = new TempDir();
        var path = ToneSounds.Ensure(Tone.Ping, dir.Path)!;
        var old = new System.DateTime(2020, 1, 1, 0, 0, 0, System.DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, old);
        Assert.Equal(path, ToneSounds.Ensure(Tone.Ping, dir.Path));
        Assert.Equal(old, File.GetLastWriteTimeUtc(path));                    // untouched: not rewritten
        Assert.Single(Directory.GetFileSystemEntries(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public void AFileOfThatName_WithOtherContent_IsLeftAlone_AndTheToneGoesUnderAnotherName()
    {
        using var dir = new TempDir();
        var wanted = ToneSounds.PathOf(Tone.Chime, dir.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(wanted)!);
        File.WriteAllText(wanted, "the player's own file");

        var other = ToneSounds.Ensure(Tone.Chime, dir.Path)!;
        Assert.NotEqual(wanted, other);
        Assert.Equal(Path.GetDirectoryName(wanted), Path.GetDirectoryName(other));
        Assert.Equal("the player's own file", File.ReadAllText(wanted));
        Assert.Equal(ToneSounds.Wav(Tone.Chime), File.ReadAllBytes(other));
        Assert.Equal(other, CustomRuleCheck.LocalSound(other));

        Assert.Equal(other, ToneSounds.Ensure(Tone.Chime, dir.Path));        // asked again: the same file, not a third
        Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(wanted)!).Length);

        File.WriteAllText(other, "another file of the player's");            // the suffixed name taken by something else too
        var third = ToneSounds.Ensure(Tone.Chime, dir.Path)!;
        Assert.NotEqual(other, third);
        Assert.NotEqual(wanted, third);
        Assert.Equal("another file of the player's", File.ReadAllText(other));
        Assert.Equal("the player's own file", File.ReadAllText(wanted));
        Assert.Equal(ToneSounds.Wav(Tone.Chime), File.ReadAllBytes(third));
    }

    /// <summary>A settings folder the sound rule would refuse (CustomRuleCheck.LocalSound: no drive letter, a name
    /// Windows keeps for a device) gets nothing: the disk is not touched and Ensure says no.</summary>
    [Fact]
    public void AFolderTheSoundRuleRefuses_IsNeverWrittenTo()
    {
        using var dir = new TempDir();
        Assert.Null(ToneSounds.Ensure(Tone.Ping, Path.Combine(dir.Path, "nul", "cfg")));   // a device's name
        Assert.Empty(Directory.GetFileSystemEntries(dir.Path));
        Assert.Null(ToneSounds.Ensure(Tone.Ping, "fixture-relative-cfg"));                // no drive letter
        Assert.False(Directory.Exists("fixture-relative-cfg"));
    }

    /// <summary>T2-F1: "is this file the tone" compares the bytes, not only the length. A file of the tone's exact length
    /// with one sample byte changed is somebody else's file: it is left alone and the tone goes under the next name.</summary>
    [Fact]
    public void AFileOfTheTonesLength_WithOneByteDifferent_IsLeftAlone_AndIsNotTakenForTheTone()
    {
        using var dir = new TempDir();
        var wanted = ToneSounds.PathOf(Tone.Chime, dir.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(wanted)!);
        var flipped = ToneSounds.Wav(Tone.Chime);
        flipped[100] ^= 0x01;
        Assert.Equal(ToneSounds.Wav(Tone.Chime).Length, flipped.Length);
        File.WriteAllBytes(wanted, flipped);

        var other = ToneSounds.Ensure(Tone.Chime, dir.Path)!;

        Assert.Equal(Path.Combine(dir.Path, "Sounds", "Chime (2).wav"), other);
        Assert.Equal(flipped, File.ReadAllBytes(wanted));                         // untouched
        Assert.Equal(ToneSounds.Wav(Tone.Chime), File.ReadAllBytes(other));
    }

    /// <summary>T2-F2: nine files already hold the nine names: the tone is not written over any of them and there is no
    /// tenth name.</summary>
    [Fact]
    public void WhenNineOtherFilesHoldTheNames_NothingIsWritten_AndEnsureSaysNo()
    {
        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "Sounds");
        Directory.CreateDirectory(folder);
        var names = new[] { "Chime.wav" }.Concat(Enumerable.Range(2, 8).Select(n => $"Chime ({n}).wav")).ToList();
        Assert.Equal(9, names.Count);
        foreach (var name in names) File.WriteAllText(Path.Combine(folder, name), "player's " + name);

        Assert.Null(ToneSounds.Ensure(Tone.Chime, dir.Path));

        Assert.Equal(9, Directory.GetFiles(folder).Length);
        foreach (var name in names) Assert.Equal("player's " + name, File.ReadAllText(Path.Combine(folder, name)));
    }

    /// <summary>T2-F2: the Sounds folder cannot be made (a FILE of that name is in its place): Ensure says no, and the picker
    /// says so once, with the catalog's words, and stores nothing and arms no save.</summary>
    [Fact]
    public void WhenTheSoundsFolderCannotBeMade_EnsureSaysNo_AndThePickerToastsOnceAndStoresNothing() => Sta.Run(() =>
    {
        var en = TestStrings.English();
        var before = LocalizationService.DetachedStrings;
        LocalizationService.DetachedStrings = key => en.TryGetValue(key, out var text) ? text : null;
        try
        {
            using var t = new TestSettings();
            File.WriteAllText(Path.Combine(t.Dir.Path, "Sounds"), "not a folder");
            Assert.Null(ToneSounds.Ensure(Tone.Ping, t.Dir.Path));

            var editor = new SoundTableEditor(t.Ctx);
            editor.UseTone("attack", Tone.Ping);

            Assert.Equal(en["L.S.Sounds.ToneFailed"], Assert.Single(t.Host.Toasts));
            Assert.Empty(t.Service.Settings.AlertSounds);
            Assert.Equal("", t.Service.Settings.AlertSoundFile);
            Assert.False(t.Timer.Armed);
            Assert.Equal("not a folder", File.ReadAllText(Path.Combine(t.Dir.Path, "Sounds")));
        }
        finally { LocalizationService.DetachedStrings = before; }
    });

    /// <summary>T2-F3: a write that stops half-way (disk full) leaves a short file. A test cannot make the disk fail, so the
    /// code is read: the file this call created is deleted in the catch, and no file that was there before can be (it is
    /// only named after CreateNew succeeded).</summary>
    [Fact]
    public void AToneThatCouldNotBeWrittenToTheEnd_IsDeletedAgain_ButOnlyTheFileThisCallCreated()
    {
        var code = SourceText.Code("Services", "ToneSounds.cs");
        int create = code.IndexOf("FileMode.CreateNew", StringComparison.Ordinal);
        int made = code.IndexOf("made = path;", StringComparison.Ordinal);
        int write = code.IndexOf("file.Write(bytes);", StringComparison.Ordinal);
        int caught = code.IndexOf("catch (Exception e) when (e is IOException or UnauthorizedAccessException)", StringComparison.Ordinal);
        int delete = code.IndexOf("File.Delete(made);", StringComparison.Ordinal);
        Assert.True(create > 0 && made > create && write > made, "the created file is remembered once CreateNew has succeeded, before it is written");
        Assert.True(caught > write && delete > caught, "and it is deleted in the catch of a failed write");
        Assert.Equal(1, code.Split("File.Delete(").Length - 1);                   // the only delete in the file
        Assert.Equal(1, code.Split("made = path;").Length - 1);                   // and the only place that names a file to delete
    }

    [Fact]
    public void APickedTone_ResolvesThroughTheAlertSoundChoice_ForAnEvent_TheDefault_AndARule()
    {
        using var dir = new TempDir();
        var path = ToneSounds.Ensure(Tone.DoublePing, dir.Path)!;
        Assert.Equal(path, CustomRuleCheck.LocalSound(path));

        var s = new AppSettings();
        s.AlertSounds["attack"] = path;
        Assert.Equal(path, AlertSoundChoice.FileFor(s, "attack"));
        Assert.Equal(path, AlertSoundChoice.FileToPlay(s, "attack", File.Exists));

        var byDefault = new AppSettings { AlertSoundFile = path };
        Assert.Equal(path, AlertSoundChoice.FileFor(byDefault, "decloak"));

        var rule = new CustomAlertRule { Sound = path };
        Assert.Equal(path, AlertSoundChoice.FileFor(new AppSettings(), rule));
    }

    [Fact]
    public void TheDefaultSound_StaysEmpty_AndBuildingThePickersWritesNothing() => Sta.Run(() =>
    {
        var fresh = new AppSettings();
        Assert.Equal("", fresh.AlertSoundFile);
        Assert.Empty(fresh.AlertSounds);
        Assert.Equal("", fresh.CycleWrapSoundFile);
        Assert.Equal("", fresh.GroupAlertSounds);

        using var t = new TestSettings();
        t.Service.Settings.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Miners", Members = new() { "Fixture Alpha" } });
        var table = new SoundTableEditor(t.Ctx);
        var groups = new GroupSoundsEditor(t.Ctx);
        var rules = new CustomRulesEditor(t.Ctx) { ChannelNames = () => System.Array.Empty<string>(), RunListing = (list, done) => done(list()) };
        table.Refresh();
        groups.Refresh();
        Assert.False(t.Timer.Armed);
        rules.Add();
        Assert.False(Directory.Exists(Path.Combine(t.Dir.Path, "Sounds")));
        Assert.Equal("", t.Service.Settings.AlertSoundFile);
    });

    [Fact]
    public void TheToneFiles_NeverPlayAnything_NorUseChanceOrTheClock()
    {
        foreach (var file in new[] { RepoPaths.File("Services", "ToneSounds.cs"), RepoPaths.File("SettingsUi", "Pages", "Alerts", "ToneMenu.cs") })
        {
            var code = File.ReadAllText(file);
            foreach (var player in new[] { "MediaPlayer", "SoundPlayer", "AlertSoundPreview", "System.Media", "Random", "DateTime" })
                Assert.DoesNotContain(player, code);
        }
    }

    [Fact]
    public void TheNewTexts_AreInNineLanguages_AndEveryToneHasAName()
    {
        var keys = new[] { "L.S.Sounds.Tone", "L.S.Sounds.ToneFor", "L.S.Sounds.ToneFailed" }.Concat(ToneSounds.All.Select(ToneSounds.NameKey)).ToArray();
        NewKeys.InNineLanguages(keys);
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
            Assert.Contains("{0}", TestStrings.Load(language)["L.S.Sounds.ToneFor"]);
    }

    // ── the pickers ──

    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var deeper in Logical(child)) yield return deeper;
        }
    }

    private static int ToneButtons(DependencyObject root) =>
        Logical(root).OfType<System.Windows.Controls.Button>().Count(b => ButtonKeys.Of(b) == "L.S.Sounds.Tone");

    private static string Wanted(TestSettings t, Tone tone) => Path.Combine(t.Dir.Path, "Sounds", ToneSounds.FileName(tone));

    [Fact]
    public void TheMenu_ListsTheFiveTonesByTheirCatalogNames_AndHandsOverTheOneChosen() => Sta.Run(() =>
    {
        var en = TestStrings.English();
        var before = LocalizationService.DetachedStrings;
        LocalizationService.DetachedStrings = key => en.TryGetValue(key, out var text) ? text : null;
        try
        {
            var chosen = new List<Tone>();
            var menu = ToneMenu.Build(chosen.Add);
            var items = menu.Items.OfType<MenuItem>().ToList();
            Assert.Equal(ToneSounds.All.Select(t => en[ToneSounds.NameKey(t)]), items.Select(i => (string)i.Header));
            Assert.Equal(new[] { "Chime", "Ping", "Double ping", "Low alarm", "Rising" }, items.Select(i => (string)i.Header));
            foreach (var item in items) item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(ToneSounds.All, chosen);
        }
        finally { LocalizationService.DetachedStrings = before; }
    });

    [Fact]
    public void TheSoundTable_OffersTheTonesOnEveryRow_AndStoresAPickedOneLikeAPickedFile() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var editor = new SoundTableEditor(t.Ctx);
        Assert.Equal(editor.Keys.Count + 1, ToneButtons(editor));              // each event and the default sound

        editor.UseTone("attack", Tone.Ping);
        Assert.Equal(Wanted(t, Tone.Ping), t.Service.Settings.AlertSounds["attack"]);
        Assert.Equal(ToneSounds.Wav(Tone.Ping), File.ReadAllBytes(Wanted(t, Tone.Ping)));
        Assert.True(t.Timer.Armed);
        t.Timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, t.Calls);

        editor.UseTone(null, Tone.Chime);                                       // the default sound
        Assert.Equal(Wanted(t, Tone.Chime), t.Service.Settings.AlertSoundFile);
        Assert.Empty(t.Host.Toasts);
        Assert.Equal(Wanted(t, Tone.Ping), AlertSoundChoice.FileFor(t.Service.Settings, "attack"));
    });

    [Fact]
    public void TheGroupSounds_OfferTheTones_AndStoreAPickedOneForTheGroup() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        t.Service.Settings.ThumbnailGroups.Add(new ThumbnailGroup { Name = "Miners", Members = new() { "Fixture Alpha" } });
        var card = new GroupSoundsEditor(t.Ctx);
        Assert.Equal(card.Keys.Count, ToneButtons(card));

        card.UseTone(GroupSoundChoices.EveryEvent, Tone.Rising);
        card.UseTone("attack", Tone.LowAlarm);
        var chosen = GroupSoundChoices.Read(t.Service.Settings.GroupAlertSounds)["Miners"];
        Assert.Equal(Wanted(t, Tone.Rising), chosen[GroupSoundChoices.EveryEvent]);
        Assert.Equal(Wanted(t, Tone.LowAlarm), chosen["attack"]);
        Assert.True(t.Timer.Armed);
        Assert.Empty(t.Host.Toasts);
    });

    [Fact]
    public void ACustomRule_OffersTheTones_AndKeepsAPickedOne() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var editor = new CustomRulesEditor(t.Ctx) { ChannelNames = () => System.Array.Empty<string>(), RunListing = (list, done) => done(list()) };
        string id = editor.Add()!.Id;
        Assert.Equal(1, ToneButtons(editor));

        editor.UseTone(id, Tone.DoublePing);
        Assert.Equal(Wanted(t, Tone.DoublePing), t.Ctx.CustomAlerts.Rules.Single().Sound);
        Assert.Equal(ToneSounds.Wav(Tone.DoublePing), File.ReadAllBytes(Wanted(t, Tone.DoublePing)));
        Assert.Empty(t.Host.Toasts);
    });
}
