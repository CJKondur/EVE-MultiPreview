using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #15, Plan 38: which Stream Deck shortcuts MultiPreview makes, and how the folder is written. The file system and
/// the shell are a dictionary here; one test goes through the real seams in a temp folder.</summary>
public class StreamDeckButtonsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ErrorLog _errors;

    public StreamDeckButtonsTests() => _errors = new ErrorLog(() => _dir.File(Path.Combine("Logs", "error_log.txt")));

    public void Dispose() => _dir.Dispose();

    private const string Exe = @"C:\Fixture\EVE MultiPreview.exe";
    private const string Folder = @"C:\Fixture\Config\Stream Deck buttons";

    private static string Label(RemoteCommand c) => c.Verb + " " + c.Argument;

    private static NameBarEntry Character(string name, string? colour = null) => new(name, colour, null, false);

    private static IReadOnlyList<ButtonSpec> SamplePlan() => StreamDeckButtons.Plan(
        new[] { Character("Fixture Alpha", "#112233"), Character("Fixture Bravo") },
        new (string, string?)[] { ("Crew", "#445566") }, new[] { "Home" }, Label);

    /// <summary>A file system and a shell in a dictionary. <c>Renders</c> counts drawings; a drawing's bytes carry its number.</summary>
    private sealed class Disk
    {
        public readonly Dictionary<string, byte[]> Files = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Directories = new();
        public readonly List<(string Path, string Target, string Args, string? Icon)> Shortcuts = new();
        public int Renders;
        public Func<string, bool>? RenderThrowsFor;
        public Func<string, bool>? WriteThrowsFor;
        public Func<string, bool>? ShortcutFailsFor;

        public ButtonFolderSeams Seams() => new(
            path => Files.ContainsKey(path),
            path => Directories.Add(path),
            (path, bytes) =>
            {
                if (WriteThrowsFor?.Invoke(path) == true) throw new IOException("fixture");
                Files[path] = bytes;
            },
            (path, target, args, icon) =>
            {
                if (ShortcutFailsFor?.Invoke(path) == true) return false;
                Shortcuts.Add((path, target, args, icon));
                Files[path] = Array.Empty<byte>();
                return true;
            },
            (text, glyph, colour, badge) =>
            {
                if (RenderThrowsFor?.Invoke(text) == true) throw new InvalidOperationException("fixture");
                Renders++;
                return new[] { (byte)Renders };
            });
    }

    [Fact]
    public void Plan_OrderAndContents_FollowRuling5()
    {
        var specs = SamplePlan();

        Assert.Equal(new[]
        {
            RemoteVerb.Focus, RemoteVerb.Focus, RemoteVerb.CycleGroup, RemoteVerb.CycleGroupBack, RemoteVerb.PreviousClient,
            RemoteVerb.LastAlert, RemoteVerb.DoNotDisturb, RemoteVerb.FocusMode, RemoteVerb.Profile, RemoteVerb.OpenSettings,
            RemoteVerb.OpenFleetBoard, RemoteVerb.OpenAlertHistory, RemoteVerb.NameBarOn, RemoteVerb.NameBarOff,
            RemoteVerb.MarkAlertsSeen, RemoteVerb.MinimizeClients, RemoteVerb.RestoreClients,
        }, specs.Select(s => s.Command.Verb));

        // A character: its initials on its group colour, no glyph.
        Assert.Equal(new RemoteCommand(RemoteVerb.Focus, "Fixture Alpha"), specs[0].Command);
        Assert.Equal(("FA", false, "#112233", IconBadge.None), (specs[0].IconText, specs[0].IconGlyph, specs[0].IconColour, specs[0].Badge));
        Assert.Null(specs[1].IconColour);                                       // no group, no colour
        // A group: the same colour on both buttons, the verb's own picture.
        foreach (var spec in specs.Skip(2).Take(2))
        {
            Assert.Equal("Crew", spec.Command.Argument);
            Assert.Equal("#445566", spec.IconColour);
            Assert.Equal(ButtonIcon.For(spec.Command.Verb), (spec.IconText, spec.IconGlyph));
        }
        // A profile: initials, no colour.
        var profile = specs.Single(s => s.Command.Verb == RemoteVerb.Profile);
        Assert.Equal(("HO", false, (string?)null), (profile.IconText, profile.IconGlyph, profile.IconColour));
        // Every button carries the label the caller made, and every action its own badge.
        Assert.All(specs, s => Assert.Equal(Label(s.Command), s.Label));
        Assert.All(specs.Where(s => s.Command.Verb is not (RemoteVerb.Focus or RemoteVerb.Profile)),
            s => Assert.Equal(ButtonIcon.BadgeOf(s.Command.Verb), s.Badge));
        Assert.Equal(IconBadge.On, specs.Single(s => s.Command.Verb == RemoteVerb.NameBarOn).Badge);
        Assert.Equal(IconBadge.Off, specs.Single(s => s.Command.Verb == RemoteVerb.NameBarOff).Badge);
    }

    [Fact]
    public void Plan_SkipsNamesWithQuotes_AndDuplicatesIgnoringCase()
    {
        var specs = StreamDeckButtons.Plan(
            new[] { Character("Fixture Alpha"), Character("fixture ALPHA"), Character("Fixture \"Quote\""), Character("Fixture Slash\\"), Character("Fixture Bravo") },
            new (string, string?)[] { ("Crew", null), ("CREW", "#000000"), ("Bad\"Group", null), ("Other", null) },
            new[] { "Home", "HOME", "Bad\"Profile" }, Label);

        Assert.Equal(new[] { "Fixture Alpha", "Fixture Bravo" }, specs.Where(s => s.Command.Verb == RemoteVerb.Focus).Select(s => s.Command.Argument));
        Assert.Equal(new[] { "Crew", "Other" }, specs.Where(s => s.Command.Verb == RemoteVerb.CycleGroup).Select(s => s.Command.Argument));
        Assert.Equal(new[] { "Crew", "Other" }, specs.Where(s => s.Command.Verb == RemoteVerb.CycleGroupBack).Select(s => s.Command.Argument));
        Assert.Equal(new[] { "Home" }, specs.Where(s => s.Command.Verb == RemoteVerb.Profile).Select(s => s.Command.Argument));
        // The first of two names is the one kept, with its own colour.
        Assert.Null(specs.First(s => s.Command.Verb == RemoteVerb.CycleGroup && s.Command.Argument == "Crew").IconColour);
        // What stays can be carried as a command line.
        Assert.All(specs, s => Assert.NotNull(CommandLines.Arguments(s.Command)));
        // A plan with nothing to name still has the buttons that need no name.
        Assert.Equal(12, StreamDeckButtons.Plan(Array.Empty<NameBarEntry>(), Array.Empty<(string, string?)>(), Array.Empty<string>(), Label).Count);
    }

    [Fact]
    public void FolderIn_IsAFolderOfTheConfigDirectory() =>
        Assert.Equal(Path.Combine(@"C:\Fixture\Config", "Stream Deck buttons"), StreamDeckButtons.FolderIn(@"C:\Fixture\Config"));

    [Fact]
    public void Write_MakesFolderAndIcons_ReplacesIconsAndShortcutsOnTheSecondRun()
    {
        var disk = new Disk();
        var specs = StreamDeckButtons.Plan(
            new[] { Character("Fixture Alpha", "#112233"), Character("Fixture Alfa", "#112233") },   // both "FA" on one colour: one picture
            new (string, string?)[] { ("Crew", "#445566") }, new[] { "Home" }, Label);
        var distinctIcons = specs.Select(s => ButtonIcon.FileName(s.IconText, s.IconGlyph, s.IconColour, s.Badge)).Distinct().Count();
        Assert.True(distinctIcons < specs.Count);

        var first = StreamDeckButtons.Write(Folder, Exe, specs, disk.Seams(), _errors);

        Assert.Equal(new ButtonFolderResult(Folder, specs.Count, 0), first);
        Assert.Equal(new[] { Folder, Path.Combine(Folder, "icons") }, disk.Directories);
        Assert.Equal(distinctIcons, disk.Renders);                              // one drawing per picture, not per button
        var icons = disk.Files.Keys.Where(k => k.EndsWith(".ico", StringComparison.Ordinal)).ToList();
        Assert.Equal(distinctIcons, icons.Count);
        Assert.All(icons, k => Assert.Equal(Path.Combine(Folder, "icons"), Path.GetDirectoryName(k)));
        Assert.Equal(specs.Count, disk.Shortcuts.Count);
        Assert.All(disk.Shortcuts, s => Assert.Equal(Folder, Path.GetDirectoryName(s.Path)));
        // The first character's shortcut points at its own icon file.
        var alpha = disk.Shortcuts[0];
        Assert.Equal(Path.Combine(Folder, "icons", ButtonIcon.FileName("FA", false, "#112233")), alpha.Icon);

        // Second run: every picture is drawn again and its file replaced (the name hashes the inputs, not the drawing), and every
        // shortcut is written again over the old one.
        var before = disk.Renders;
        var firstBytes = disk.Files[alpha.Icon!].ToArray();
        disk.Shortcuts.Clear();
        var second = StreamDeckButtons.Write(Folder, Exe, specs, disk.Seams(), _errors);

        Assert.Equal(first, second);
        Assert.Equal(before + distinctIcons, disk.Renders);
        Assert.NotEqual(firstBytes, disk.Files[alpha.Icon!]);
        Assert.Equal(specs.Count, disk.Shortcuts.Count);
        Assert.Equal(distinctIcons, disk.Files.Keys.Count(k => k.EndsWith(".ico", StringComparison.Ordinal)));
    }

    [Fact]
    public void Write_NeverDeletes()
    {
        var disk = new Disk();
        var stale = Path.Combine(Folder, "EVE MultiPreview - Bring Fixture Gone to the front.lnk");
        var staleIcon = Path.Combine(Folder, "icons", "000000000000.ico");
        var notOurs = Path.Combine(Folder, "notes.txt");
        foreach (var path in new[] { stale, staleIcon, notOurs }) disk.Files[path] = new byte[] { 42 };

        StreamDeckButtons.Write(Folder, Exe, SamplePlan(), disk.Seams(), _errors);

        Assert.All(new[] { stale, staleIcon, notOurs }, path => Assert.Equal(new byte[] { 42 }, disk.Files[path]));
        // And the seams cannot: there is no delete among them.
        Assert.DoesNotContain(typeof(ButtonFolderSeams).GetProperties(), p => p.Name.Contains("Delete", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Write_PartFailure_CountsWrittenAndFailed()
    {
        var disk = new Disk();
        var specs = new List<ButtonSpec>(SamplePlan())
        {
            new(new RemoteCommand(RemoteVerb.Focus, "Fixture \"Quote\""), "Quote", "FQ", false, null),    // no command line can carry it
        };
        var bravo = Path.Combine(Folder, ShortcutNameFor(specs, RemoteVerb.Focus, "Fixture Bravo"));
        disk.ShortcutFailsFor = path => path == bravo;

        var result = StreamDeckButtons.Write(Folder, Exe, specs, disk.Seams(), _errors);

        Assert.Equal(new ButtonFolderResult(Folder, specs.Count - 2, 2), result);
        Assert.DoesNotContain(disk.Shortcuts, s => s.Path == bravo);
        Assert.Equal(specs.Count - 2, disk.Shortcuts.Count);
    }

    [Fact]
    public void Write_AnIconThatCannotBeMade_LeavesAShortcutWithoutIt_OrWithTheEarlierOne()
    {
        var disk = new Disk { RenderThrowsFor = text => text == "FB" };
        var specs = SamplePlan();
        var bravoIcon = Path.Combine(Folder, "icons", ButtonIcon.FileName("FB", false, null));

        var first = StreamDeckButtons.Write(Folder, Exe, specs, disk.Seams(), _errors);

        Assert.Equal(0, first.Failed);                                          // the shortcut was written all the same
        Assert.Null(disk.Shortcuts.Single(s => s.Args.Contains("Fixture Bravo")).Icon);
        Assert.NotNull(disk.Shortcuts.Single(s => s.Args.Contains("Fixture Alpha")).Icon);

        // An earlier run's picture of that name is better than none.
        disk.Files[bravoIcon] = new byte[] { 7 };
        disk.Shortcuts.Clear();
        StreamDeckButtons.Write(Folder, Exe, specs, disk.Seams(), _errors);
        Assert.Equal(bravoIcon, disk.Shortcuts.Single(s => s.Args.Contains("Fixture Bravo")).Icon);
        Assert.Equal(new byte[] { 7 }, disk.Files[bravoIcon]);

        // A write that fails leaves no icon on that shortcut (the file may be half written), and counts nothing as failed.
        disk = new Disk { WriteThrowsFor = path => path.EndsWith(".ico", StringComparison.Ordinal) };
        var third = StreamDeckButtons.Write(Folder, Exe, specs, disk.Seams(), _errors);
        Assert.Equal(new ButtonFolderResult(Folder, specs.Count, 0), third);
        Assert.All(disk.Shortcuts, s => Assert.Null(s.Icon));
    }

    [Fact]
    public void Write_FolderThatCannotBeMade_FailsEveryButton_WithoutThrowing()
    {
        var disk = new Disk();
        var specs = SamplePlan();
        var seams = disk.Seams() with { CreateDirectory = _ => throw new UnauthorizedAccessException("fixture") };

        Assert.Equal(new ButtonFolderResult(Folder, 0, specs.Count), StreamDeckButtons.Write(Folder, Exe, specs, seams, _errors));
        Assert.Empty(disk.Shortcuts);
    }

    [Fact]
    public void Write_TargetsTheProgramGiven_WithArgumentsFromCommandLines()
    {
        var disk = new Disk();
        var specs = SamplePlan();
        const string program = @"C:\Games\EVE.MultiPreview.exe";

        StreamDeckButtons.Write(Folder, program, specs, disk.Seams(), _errors);

        Assert.Equal(specs.Count, disk.Shortcuts.Count);
        Assert.All(disk.Shortcuts, s => Assert.Equal(program, s.Target));
        Assert.Equal(specs.Select(s => CommandLines.Arguments(s.Command)), disk.Shortcuts.Select(s => s.Args));
    }

    [Fact]
    public void Write_ShortcutNames_AreSafeAndUnique()
    {
        var disk = new Disk();
        var labels = new[]
        {
            "a:b", "ab", "AB", "..\\..\\evil", "CON", "NUL.txt", "x . .", "trailing dots...", "new\nline\tand\0nul", new string('L', 400),
            "  ", "", "Bring \"Fixture\" <Alpha> to | the * front?", "\u202E\u200Bodd",
        };
        var specs = labels.Select((l, i) => new ButtonSpec(new RemoteCommand(RemoteVerb.Focus, "Fixture " + i), l, "FX", false, null)).ToList();

        var result = StreamDeckButtons.Write(Folder, Exe, specs, disk.Seams(), _errors);

        Assert.Equal(new ButtonFolderResult(Folder, labels.Length, 0), result);
        var names = disk.Shortcuts.Select(s => Path.GetFileName(s.Path)).ToList();
        Assert.Equal(labels.Length, names.Select(n => n.ToLowerInvariant()).Distinct().Count());   // one file per command, case aside
        var invalid = Path.GetInvalidFileNameChars();
        Assert.All(disk.Shortcuts, s =>
        {
            var name = Path.GetFileName(s.Path);
            Assert.Equal(Folder, Path.GetDirectoryName(s.Path));                // never leaves the folder
            Assert.EndsWith(".lnk", name);
            Assert.DoesNotContain(name, c => invalid.Contains(c));
            Assert.StartsWith("EVE MultiPreview", name);                        // never a bare reserved name (CON, NUL)
            Assert.True(name.Length <= 120);
            Assert.Equal(name.TrimEnd(), name);
        });
        // No two labels share a plain name by luck: "ab" and "AB" (both whole) are tagged, the cleaned "a:b" is tagged.
        Assert.DoesNotContain("EVE MultiPreview - ab.lnk", names, StringComparer.OrdinalIgnoreCase);
        Assert.Matches(@"^EVE MultiPreview - ab \[[0-9a-f]{6}\]\.lnk$", names[0]);
    }

    private static ButtonSpec Spec(string argument, string label) => new(new RemoteCommand(RemoteVerb.Focus, argument), label, "FX", false, null);

    private static Dictionary<RemoteCommand, string> NamesOf(params ButtonSpec[] specs) =>
        specs.Zip(StreamDeckButtons.ShortcutNames(specs)).ToDictionary(p => p.First.Command, p => p.Second);

    [Fact]
    public void ShortcutNames_AreAFunctionOfTheCommand_NotOfTheOrder()
    {
        var whole = Spec("One", "AB");              // "AB" survives cleaning
        var cleaned = Spec("Two", "A:B");           // cleaning makes it "AB"
        var upper = Spec("Three", "Crew"); var lower = Spec("Four", "crew");   // two whole labels, one name in any case

        var forward = NamesOf(whole, cleaned, upper, lower);
        var backward = NamesOf(lower, upper, cleaned, whole);

        Assert.Equal(forward, backward);
        Assert.Equal("EVE MultiPreview - AB.lnk", forward[whole.Command]);                        // whole and alone: the plain name
        Assert.NotEqual("EVE MultiPreview - AB.lnk", forward[cleaned.Command]);                   // cleaned: never the plain name
        Assert.NotEqual(forward[upper.Command], forward[lower.Command]);                          // sharing: both tagged
        Assert.All(new[] { upper, lower }, s => Assert.False(string.Equals("EVE MultiPreview - Crew.lnk", forward[s.Command], StringComparison.OrdinalIgnoreCase)));
        // The tag is the first six hex of SHA-256 of "verb|lower-cased name".
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("Focus|two")), 0, 3).ToLowerInvariant();
        Assert.Equal("EVE MultiPreview - AB [" + hash + "].lnk", forward[cleaned.Command]);
    }

    [Fact]
    public void ShortcutNames_ANewCollidingCommand_DoesNotRenameTheOldOne()
    {
        var old = Spec("One", "AB");
        var oldCleaned = Spec("Two", "A:B");
        var before = NamesOf(old, oldCleaned);

        // A cleaned label that makes the same name "AB", listed FIRST.
        var added = Spec("Newcomer", "A?B");
        var after = NamesOf(added, old, oldCleaned);

        Assert.Equal(before[old.Command], after[old.Command]);
        Assert.Equal(before[oldCleaned.Command], after[oldCleaned.Command]);
        Assert.Equal(3, after.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        // A whole label of another name listed first changes nothing either.
        var wholeNewcomer = Spec("Newcomer2", "AB2");
        Assert.Equal(before[oldCleaned.Command], NamesOf(wholeNewcomer, old, oldCleaned)[oldCleaned.Command]);
        Assert.Equal(before[old.Command], NamesOf(wholeNewcomer, old, oldCleaned)[old.Command]);
    }

    /// <summary>Plan 38 final review: files are never deleted, so over successive runs the folder is a map name to command. A run
    /// must never put a different command under a name an earlier run already used (it would rebind a Stream Deck key). Two
    /// sequences: C1 alone, C1 and C2, C2 alone, C1 alone, C2 and C1 for (a) a whole label and a cleaned one that make the same
    /// name, and (b) two whole labels that differ only in case, except that leg (b) never runs C2 alone. KNOWN LIMIT of (b): a
    /// name that is a function of the labels in one run cannot know the run before it; C2 alone after the shared run would take
    /// the plain name C1 held in the first run. The app cannot reach it: its labels are the verb's sentence and the real name,
    /// and the plan lists a (verb, name ignoring case) once, so two commands never have case-equal whole labels (pinned in
    /// CommandButtonsEditorTests).</summary>
    [Fact]
    public void ShortcutNames_OverSuccessiveRuns_NoExistingNameEverHoldsADifferentCommand()
    {
        var onDisk = new Dictionary<string, RemoteCommand>(StringComparer.OrdinalIgnoreCase);
        void Run(string step, params ButtonSpec[] specs)
        {
            var names = StreamDeckButtons.ShortcutNames(specs);
            for (int i = 0; i < specs.Length; i++)
            {
                if (onDisk.TryGetValue(names[i], out var earlier))
                    Assert.True(earlier == specs[i].Command, step + ": '" + names[i] + "' held " + earlier + " and would now hold " + specs[i].Command);
                onDisk[names[i]] = specs[i].Command;
            }
        }

        // (a) "AB" survives cleaning; "A:B" is cleaned to "AB": the cleaned one is never plain, so the order of the runs is free.
        var whole = Spec("One", "AB");
        var cleaned = Spec("Two", "A:B");
        Run("a: C1 alone", whole);
        Run("a: C1 and C2", whole, cleaned);
        Run("a: C2 alone", cleaned);
        Run("a: C1 alone again", whole);
        Run("a: C2 and C1", cleaned, whole);

        // (b) two whole labels that differ only in case: both are tagged while they share a run, and C1 alone is plain again.
        onDisk.Clear();
        var upper = Spec("Three", "Crew");
        var lower = Spec("Four", "crew");
        Run("b: C1 alone", upper);
        Run("b: C1 and C2", upper, lower);
        Run("b: C1 alone again", upper);
        Run("b: C2 and C1", lower, upper);
    }

    [Fact]
    public void ShortcutNames_TheSameCommandListedTwice_StillNeverShareAFile()
    {
        var names = StreamDeckButtons.ShortcutNames(new[] { Spec("One", "AB"), Spec("One", "AB"), Spec("One", "A:B") });
        Assert.Equal(3, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void FileNameFor_DropsInvisibleFormatCharacters_BidiOverridesAndTags()
    {
        var plain = ShortcutFile.FileNameFor("Bring ab to the front");
        Assert.Equal(plain, ShortcutFile.FileNameFor("Bring \u202Eab\u200B to\u200D the front\U000E0041"));
        Assert.False(ShortcutFile.KeepsLabel("Bring \u202Eab"));
        Assert.True(ShortcutFile.KeepsLabel("Bring ab"));
        Assert.False(ShortcutFile.KeepsLabel("Bring  ab"));          // white space collapsed
        Assert.False(ShortcutFile.KeepsLabel(""));
        Assert.False(ShortcutFile.KeepsLabel(new string('x', 81)));  // cut short
    }

    [Fact]
    public void Plan_NamesWithShellCharacters_AreCarriedVerbatimInQuotes_AndASwitchLookalikeIsSkipped()
    {
        // A shortcut hands its arguments to the program, never to a shell: % ^ & are just letters. A name that starts with "--" could be
        // read as a switch and is left out; so is one that only looks like it after trimming.
        var names = new[] { "100%", "%PATH%", "^caret", "a&b", "x --y", "--x", " --x", "-x" };
        var specs = StreamDeckButtons.Plan(names.Select(n => Character(n)).ToList(), Array.Empty<(string, string?)>(), Array.Empty<string>(), Label);

        var focus = specs.Where(s => s.Command.Verb == RemoteVerb.Focus).ToList();
        Assert.Equal(new[] { "100%", "%PATH%", "^caret", "a&b", "x --y", "-x" }, focus.Select(s => s.Command.Argument));
        Assert.Equal(new[]
        {
            "--focus \"100%\"", "--focus \"%PATH%\"", "--focus \"^caret\"", "--focus \"a&b\"", "--focus \"x --y\"", "--focus \"-x\"",
        }, focus.Select(s => CommandLines.Arguments(s.Command)));
    }

    [Fact]
    public void Write_NeverThrows_WhateverASeamThrows_AndCountsTheButtonAsFailed()
    {
        var specs = SamplePlan();
        var seams = new Disk().Seams();

        // A shortcut that throws something no one expects.
        var shortcutThrows = seams with { CreateShortcut = (_, _, _, _) => throw new InvalidOperationException("fixture") };
        Assert.Equal(new ButtonFolderResult(Folder, 0, specs.Count), StreamDeckButtons.Write(Folder, Exe, specs, shortcutThrows, _errors));
        // An icon write and an existence check that throw things the old filter did not name: no icon, shortcuts still written.
        var oddIo = seams with { WriteBytes = (_, _) => throw new ArgumentOutOfRangeException("fixture"), FileExists = _ => throw new InvalidOperationException("fixture") };
        Assert.Equal(new ButtonFolderResult(Folder, specs.Count, 0), StreamDeckButtons.Write(Folder, Exe, specs, oddIo, _errors));
        var noFolder = seams with { CreateDirectory = _ => throw new InvalidOperationException("fixture") };
        Assert.Equal(new ButtonFolderResult(Folder, 0, specs.Count), StreamDeckButtons.Write(Folder, Exe, specs, noFolder, _errors));
        // A drawing that throws on the third picture only: the other shortcuts are still written.
        var calls = 0;
        var thirdDrawing = seams with { RenderIcoBytes = (t, g, c, b) => ++calls == 3 ? throw new NullReferenceException() : seams.RenderIcoBytes(t, g, c, b) };
        Assert.Equal(0, StreamDeckButtons.Write(Folder, Exe, specs, thirdDrawing, _errors).Failed);
        // The failures were noted in the log handed in, by kind only.
        Assert.True(_errors.Count >= 4);
        Assert.True(File.Exists(_errors.FilePath));
        var logged = File.ReadAllText(_errors.FilePath);
        Assert.DoesNotContain("Fixture Alpha", logged);
        Assert.Contains("InvalidOperationException", logged);
    }

    [Fact]
    public void WriteBytesAtomically_ReplacesTheFile_AndLeavesNoTemporaryFile()
    {
        var path = _dir.File("a.ico");
        StreamDeckButtons.WriteBytesAtomically(path, new byte[] { 1, 2, 3 });
        StreamDeckButtons.WriteBytesAtomically(path, new byte[] { 4, 5 });

        Assert.Equal(new byte[] { 4, 5 }, File.ReadAllBytes(path));
        Assert.Equal(new[] { path }, Directory.GetFiles(_dir.Path));            // no a.ico.tmp

        // A move that cannot happen (the name is a folder) throws and takes its temporary file with it.
        var blocked = _dir.File("blocked.ico");
        Directory.CreateDirectory(blocked);
        Assert.ThrowsAny<Exception>(() => StreamDeckButtons.WriteBytesAtomically(blocked, new byte[] { 9 }));
        Assert.False(File.Exists(blocked + ".tmp"));
        Assert.True(Directory.Exists(blocked));
    }

    [Fact]
    public void Write_SameNamesEachRun()
    {
        var disk = new Disk();
        var specs = SamplePlan();
        StreamDeckButtons.Write(Folder, Exe, specs, disk.Seams(), _errors);
        var first = disk.Shortcuts.Select(s => s.Path).ToList();
        disk.Shortcuts.Clear();
        StreamDeckButtons.Write(Folder, Exe, specs, disk.Seams(), _errors);
        Assert.Equal(first, disk.Shortcuts.Select(s => s.Path));
    }

    /// <summary>The real seams in a temp folder: icon files that are .ico files, shortcuts that point at them.</summary>
    [Fact]
    public void Write_WithTheRealSeams_MakesIconsAndShortcutsThatPointAtThem()
    {
        using var dir = new TempDir();
        var folder = StreamDeckButtons.FolderIn(dir.Path);
        var specs = StreamDeckButtons.Plan(new[] { Character("Fixture Alpha", "#4FC3F7") }, Array.Empty<(string, string?)>(), Array.Empty<string>(), Label)
            .Where(s => s.Command.Verb is RemoteVerb.Focus or RemoteVerb.DoNotDisturb).ToList();
        Assert.Equal(2, specs.Count);

        ButtonFolderResult result = null!;
        Sta.Run(() => result = StreamDeckButtons.Write(folder, Exe, specs, StreamDeckButtons.RealSeams(), _errors));

        Assert.Equal(new ButtonFolderResult(folder, 2, 0), result);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(folder, "icons"), "*.ico").Length);
        Assert.Equal(2, Directory.GetFiles(folder, "*.lnk").Length);
        foreach (var ico in Directory.GetFiles(Path.Combine(folder, "icons"), "*.ico"))
            Assert.Equal(new byte[] { 0, 0, 1, 0, 1, 0 }, File.ReadAllBytes(ico).Take(6).ToArray());   // an ICO header with one image
        Sta.Run(() =>
        {
            var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            var focus = Path.Combine(folder, ShortcutFile.FileNameFor(specs[0].Label));
            dynamic link = ((dynamic)shell).CreateShortcut(focus);
            Assert.Equal(Exe, (string)link.TargetPath);
            Assert.Equal("--focus \"Fixture Alpha\"", (string)link.Arguments);
            Assert.Equal(Path.Combine(folder, "icons", ButtonIcon.FileName("FA", false, "#4FC3F7")) + ",0", (string)link.IconLocation);
        });
    }

    private static string ShortcutNameFor(IReadOnlyList<ButtonSpec> specs, RemoteVerb verb, string argument) =>
        ShortcutFile.FileNameFor(specs.Single(s => s.Command.Verb == verb && s.Command.Argument == argument).Label);
}
