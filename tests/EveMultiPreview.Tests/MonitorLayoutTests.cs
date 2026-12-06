using System.Collections;
using System.Collections.Concurrent;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #10 (Plan 21, Task 3): a layout saved per monitor arrangement and applied by itself when the arrangement
/// returns. The fingerprint, the layouts file, the follower with its debounce and its switch, the editor's mark and the
/// key's trail. Nothing here reads the real clock or waits: the monitors, the clock and the timer are handed in, and no
/// test hooks a display event.</summary>
public class MonitorLayoutTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static readonly Rectangle Left = new(0, 0, 1920, 1080), Right = new(1920, 0, 2560, 1440), Laptop = new(0, 0, 1536, 864);

    private static LayoutPreset Preset(string name, string? fingerprint, string character = "Fixture Alpha") => new()
    {
        Name = name,
        MonitorFingerprint = fingerprint,
        Slots = { new LayoutSlot { Character = character, Fx = 0.1, Fy = 0.1, Fw = 0.2, Fh = 0.2 } },
    };

    private LayoutPresetService Library() => new(_t.Service.ConfigDirectory);

    // ── The fingerprint ───────────────────────────────────────────────

    [Fact]
    public void TheFingerprint_DoesNotDependOnTheOrderWindowsListsTheMonitorsIn()
    {
        Assert.Equal(MonitorFingerprint.Of(new[] { Left, Right }), MonitorFingerprint.Of(new[] { Right, Left }));
        Assert.Equal(MonitorFingerprint.Of(new[] { Left, Right, Laptop }), MonitorFingerprint.Of(new[] { Laptop, Right, Left }));
    }

    [Fact]
    public void TheFingerprint_ChangesWithTheCountThePlaceOrTheSizeOfAMonitor()
    {
        var two = MonitorFingerprint.Of(new[] { Left, Right });
        Assert.NotEqual(two, MonitorFingerprint.Of(new[] { Left }));                                  // one unplugged
        Assert.NotEqual(two, MonitorFingerprint.Of(new[] { Left, Right, Laptop }));                   // one more
        Assert.NotEqual(two, MonitorFingerprint.Of(new[] { Left, new Rectangle(-2560, 0, 2560, 1440) }));   // the other on the other side
        Assert.NotEqual(two, MonitorFingerprint.Of(new[] { Left, new Rectangle(1920, 0, 1920, 1080) }));    // another resolution
        Assert.NotEqual(two, MonitorFingerprint.Of(new[] { Left, new Rectangle(1920, 120, 2560, 1440) }));  // moved down in Windows' arrangement
        Assert.Equal(MonitorFingerprint.Of(new[] { Left, Right }), two);                              // and the same monitors give the same line
    }

    [Fact]
    public void TheFingerprint_IsTheSameInEveryCulture_AndHoldsNoName()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            var reference = MonitorFingerprint.Of(new[] { new Rectangle(-1920, -200, 1920, 1080), Right });
            CultureInfo.CurrentCulture = new CultureInfo("sv-SE");   // writes its minus sign as U+2212
            Assert.Equal(reference, MonitorFingerprint.Of(new[] { new Rectangle(-1920, -200, 1920, 1080), Right }));
            Assert.All(reference, c => Assert.True(c < 128, "an ASCII line"));
            Assert.True(MonitorFingerprint.IsValid(reference));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void AValidLine_IsExactlyWhatOfWrites_AndCountsItsMonitors()
    {
        var line = MonitorFingerprint.Of(new[] { Right, Left });
        Assert.True(MonitorFingerprint.IsValid(line));
        Assert.Equal(2, MonitorFingerprint.Count(line));
        Assert.Equal(0, MonitorFingerprint.Count(MonitorFingerprint.Of(Array.Empty<Rectangle>())));
        // From outside a file: a wrong count, an order Of never writes, a stray part, text, a huge count are no line.
        var parts = line.Split('|');
        foreach (var bad in new string?[]
        {
            null, "", "x", "|", "2|0,0,1920,1080", "1|0,0,1920,1080|1920,0,2560,1440", $"2|{parts[2]}|{parts[1]}", line + "|1,2,3,4",
            "1|0,0,1920", "1|0,0,1920,1080,5", "1|a,b,c,d", "-1", "99999999999", "33" + string.Concat(Enumerable.Repeat("|0,0,1,1", 33)),
            line + " ", " " + line, new string('9', 5000),
        })
        {
            Assert.False(MonitorFingerprint.IsValid(bad), bad);
            Assert.Equal(-1, MonitorFingerprint.Count(bad));
        }
    }

    // ── The layouts file ──────────────────────────────────────────────

    [Fact]
    public void FindForFingerprint_FindsTheLayoutSavedForThatArrangement_AndOnlyThat()
    {
        var docked = MonitorFingerprint.Of(new[] { Left, Right });
        var undocked = MonitorFingerprint.Of(new[] { Laptop });
        var library = Library();
        library.AddOrReplace(Preset("Docked", docked));
        library.AddOrReplace(Preset("Away", undocked));
        library.AddOrReplace(Preset("Nowhere", null));

        Assert.Equal("Docked", library.FindForFingerprint(docked)!.Name);
        Assert.Equal("Away", library.FindForFingerprint(undocked)!.Name);
        Assert.Null(library.FindForFingerprint(MonitorFingerprint.Of(new[] { Left })));      // an arrangement nothing was saved for
        Assert.Null(library.FindForFingerprint(null));
        Assert.Null(library.FindForFingerprint(""));
        Assert.Null(library.FindForFingerprint("not a line"));
        Assert.Null(library.FindForFingerprint(MonitorFingerprint.Of(Array.Empty<Rectangle>())));   // no monitors: nothing to follow
    }

    [Fact]
    public void FindForFingerprint_NeverMatchesALayoutWithoutOne_EvenForEmptyOrJunkLines()
    {
        var library = Library();
        library.AddOrReplace(Preset("Old", null));
        library.AddOrReplace(Preset("Junk", "garbage"));
        library.AddOrReplace(Preset("Empty", ""));
        foreach (var asked in new[] { "", "garbage", "0", MonitorFingerprint.Of(new[] { Left }) })
            Assert.Null(library.FindForFingerprint(asked));
    }

    [Fact]
    public void WhenSeveralWereSavedForTheSameArrangement_TheLastInTheFileWins()
    {
        var line = MonitorFingerprint.Of(new[] { Left });
        var library = Library();
        library.AddOrReplace(Preset("Second saved", line));
        library.AddOrReplace(Preset("Third saved", line));
        Assert.Equal("Third saved", library.FindForFingerprint(line)!.Name);
        library.Delete("Third saved");
        Assert.Equal("Second saved", library.FindForFingerprint(line)!.Name);
    }

    /// <summary>Saving a layout again moves it to the end of the file (AddOrReplace removes and appends), so it then beats a
    /// staler layout for the same arrangement that was saved after its first save.</summary>
    [Fact]
    public void SavingALayoutAgain_MovesItBehindAStaleOneForTheSameArrangement_AndItThenWins()
    {
        var line = MonitorFingerprint.Of(new[] { Left, Right });
        var library = Library();
        library.AddOrReplace(Preset("Mine", line));
        library.AddOrReplace(Preset("Stale", line));
        Assert.Equal("Stale", library.FindForFingerprint(line)!.Name);
        library.AddOrReplace(Preset("mine", line));                    // saved again under the same name (any case)
        Assert.Equal(new[] { "Stale", "mine" }, library.Names);
        Assert.Equal("mine", Library().FindForFingerprint(line)!.Name);   // and on disk
    }

    /// <summary>The file an older version wrote has no such property: it loads as no arrangement, matches nothing, and
    /// saves again without gaining a property it did not have, with every other field kept.</summary>
    [Fact]
    public void AnOlderPresetsFile_LoadsUnchanged_MatchesNothing_AndSavesWithoutTheNewProperty()
    {
        var older = "[{\"Name\":\"Wall\",\"Slots\":[{\"Character\":\"Fixture Alpha\",\"Monitor\":1,\"Fx\":0.25,\"Fy\":0.5,\"Fw\":0.125,\"Fh\":0.0625,\"Hidden\":true}],"
            + "\"IncludesVisibility\":true,\"CropsEnabled\":true}]";
        var path = Path.Combine(_t.Service.ConfigDirectory, "layout_presets.json");
        File.WriteAllText(path, older);

        var library = Library();
        var wall = library.Get("Wall")!;
        Assert.Null(wall.MonitorFingerprint);
        Assert.Null(library.FindForFingerprint(MonitorFingerprint.Of(new[] { Left })));
        library.Save();

        var saved = File.ReadAllText(path);
        Assert.DoesNotContain("MonitorFingerprint", saved);
        var again = Library().Get("Wall")!;
        Assert.Equal((true, true), (again.IncludesVisibility, again.CropsEnabled));
        var slot = again.Slots.Single();
        Assert.Equal(("Fixture Alpha", 1, 0.25, 0.5, 0.125, 0.0625, true), (slot.Character, slot.Monitor, slot.Fx, slot.Fy, slot.Fw, slot.Fh, slot.Hidden));
    }

    [Fact]
    public void AStampedPreset_KeepsItsFingerprintThroughASaveAndALoad()
    {
        var line = MonitorFingerprint.Of(new[] { Left, Right });
        Library().AddOrReplace(Preset("Docked", line));
        Assert.Equal(line, Library().Get("Docked")!.MonitorFingerprint);
        Assert.Contains("MonitorFingerprint", File.ReadAllText(Path.Combine(_t.Service.ConfigDirectory, "layout_presets.json")));
    }

    /// <summary>An older version never wrote the property, but a hostile or damaged file might hold anything in it: it is
    /// text, never matched, and the editor shows it as not recorded.</summary>
    [Fact]
    public void ADamagedFingerprint_InTheFile_IsHarmless()
    {
        File.WriteAllText(Path.Combine(_t.Service.ConfigDirectory, "layout_presets.json"),
            "[{\"Name\":\"Odd\",\"MonitorFingerprint\":\"" + new string('9', 3000) + "\",\"Slots\":[{\"Character\":\"Fixture Alpha\",\"Monitor\":0,\"Fx\":0.1,\"Fy\":0.1,\"Fw\":0.2,\"Fh\":0.2}]}]");
        var library = Library();
        Assert.Equal("Odd", library.Get("Odd")!.Name);
        Assert.Null(library.FindForFingerprint(MonitorFingerprint.Of(new[] { Left })));
        Sta.Run(() =>
        {
            var editor = new LayoutPresetsEditor(_t.Ctx) { Screens = () => new[] { Left } };
            editor.Select("Odd");
            Assert.Equal(SettingsContext.Str("L.S.Presets.ArrangementNone"), editor.ArrangementText);
        });
    }

    // ── Files and codes from outside ──────────────────────────────────

    [Fact]
    public void AFileFromOutside_NeverBringsAnArrangement_ValidOrNot_SoItCanNotTriggerAnApply()
    {
        var line = MonitorFingerprint.Of(new[] { Laptop });                // a common one: a stranger could guess it
        var library = Library();
        foreach (var stamp in new[] { line, "2|0,0,1,1|9,9,9,9\nsecond line" })
        {
            var json = "{\"Name\":\"Theirs\",\"MonitorFingerprint\":" + System.Text.Json.JsonSerializer.Serialize(stamp)
                + ",\"Slots\":[{\"Character\":\"Fixture Alpha\",\"Monitor\":0,\"Fx\":0.1,\"Fy\":0.1,\"Fw\":0.2,\"Fh\":0.2}]}";
            var file = _t.Dir.File("theirs.emplayout");
            File.WriteAllText(file, json);
            var read = library.ReadFile(file);
            Assert.NotNull(read);                                          // the layout is kept
            Assert.Null(read!.MonitorFingerprint);                         // the trigger is not
            Assert.Single(read.Slots);
        }
    }

    [Fact]
    public void AnImportedLayout_MatchesNothing_EvenWhenTheFileCarriedAValidStamp_AndYourOwnStampedLayoutsAreKept()
    {
        var line = MonitorFingerprint.Of(new[] { Laptop });
        var library = Library();
        library.AddOrReplace(Preset("Mine", MonitorFingerprint.Of(new[] { Left, Right })));
        var file = _t.Dir.File("theirs.emplayout");
        File.WriteAllText(file, "{\"Name\":\"Theirs\",\"MonitorFingerprint\":\"" + line
            + "\",\"Slots\":[{\"Character\":\"Fixture Alpha\",\"Monitor\":0,\"Fx\":0.1,\"Fy\":0.1,\"Fw\":0.2,\"Fh\":0.2}]}");

        Assert.NotNull(library.Import(file));
        Assert.Equal("Theirs", library.Get("Theirs")!.Name);
        Assert.Null(library.FindForFingerprint(line));                    // not in memory
        Assert.Null(Library().FindForFingerprint(line));                  // and not on disk
        Assert.Equal("Mine", Library().FindForFingerprint(MonitorFingerprint.Of(new[] { Left, Right }))!.Name);   // Load keeps your own
    }

    [Fact]
    public void AnExportNeverCarriesTheArrangement_StampedOrNot_AndKeepsTheRest()
    {
        var file = _t.Dir.File("out.emplayout");
        var stamped = Preset("Docked", MonitorFingerprint.Of(new[] { Left, Right }));
        Library().Export(stamped, file);
        Assert.DoesNotContain("MonitorFingerprint", File.ReadAllText(file));         // not the exporter's monitor sizes
        Assert.DoesNotContain("1920", File.ReadAllText(file));
        Assert.NotNull(stamped.MonitorFingerprint);                                  // the library's own copy is untouched
        var back = Library().ReadFile(file)!;
        Assert.Equal(("Docked", 1), (back.Name, back.Slots.Count));
        Library().Export(Preset("Plain", null), file);
        Assert.DoesNotContain("MonitorFingerprint", File.ReadAllText(file));
    }

    /// <summary>"Share codes and layout codes must stay unchanged": a code holds places only, so the arrangement is neither
    /// written into it nor read from it.</summary>
    [Fact]
    public void ALayoutCode_IsTheSameWithOrWithoutAnArrangement_AndReadsBackWithNone()
    {
        var plain = ShareCode.Layout(Preset("Wall", null))!;
        var stamped = ShareCode.Layout(Preset("Wall", MonitorFingerprint.Of(new[] { Left, Right })))!;
        Assert.Equal(plain, stamped);
        Assert.Null(ShareCode.ReadLayout(stamped).Value!.MonitorFingerprint);
    }

    // ── The follower ──────────────────────────────────────────────────

    /// <summary>A follower on a hand-made clock, hand-made monitors and a timer that only remembers its last request.</summary>
    private sealed class Rig
    {
        public DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        public bool On = true;
        public Rectangle[] Screens = { Left, Right };
        public int ScreenReads;
        public readonly List<TimeSpan> Scheduled = new();
        public readonly List<string> Applied = new();
        public readonly Dictionary<string, LayoutPreset> Library = new();
        public readonly List<string> Asked = new();
        public MonitorLayoutFollower Follower;

        public Rig()
        {
            Follower = new MonitorLayoutFollower(() => On, () => { ScreenReads++; return Screens; }, () => Now,
                Scheduled.Add, line => { Asked.Add(line); return Library.GetValueOrDefault(line); }, p => Applied.Add(p.Name));
        }

        public string Line(params Rectangle[] r) => MonitorFingerprint.Of(r);
        public void Save(string name, params Rectangle[] r) => Library[Line(r)] = Preset(name, Line(r));
        public void Pass(double seconds) => Now += TimeSpan.FromSeconds(seconds);
    }

    [Fact]
    public void WhenTheMonitorsSettle_TheLayoutSavedForThemIsAppliedOnce()
    {
        var rig = new Rig();
        rig.Save("Away", Laptop);
        rig.Follower.Start();                                  // docked
        rig.Screens = new[] { Laptop };                        // undocked
        rig.Follower.Changed();
        Assert.Equal(new[] { MonitorLayoutFollower.Settle }, rig.Scheduled);
        Assert.Empty(rig.Applied);                             // nothing yet: the wait has not ended

        rig.Pass(2);
        rig.Follower.Tick();
        Assert.Equal(new[] { "Away" }, rig.Applied);
        rig.Follower.Tick();                                   // a stray tick after it
        Assert.Equal(new[] { "Away" }, rig.Applied);
        Assert.False(rig.Follower.Waiting);
    }

    /// <summary>The clock is set back an hour (a wall clock after a time change) while a change waits: the wait starts again
    /// from now instead of waiting an hour.</summary>
    [Fact]
    public void AClockSteppedBack_DoesNotStallTheSettle()
    {
        var rig = new Rig();
        rig.Save("Away", Laptop);
        rig.Follower.Start();
        rig.Screens = new[] { Laptop };
        rig.Follower.Changed();
        rig.Pass(-3600);                                       // the clock steps back an hour
        rig.Follower.Tick();
        Assert.Empty(rig.Applied);
        Assert.Equal(MonitorLayoutFollower.Settle, rig.Scheduled.Last());   // asked for one settle, not an hour
        rig.Pass(2);
        rig.Follower.Tick();
        Assert.Equal(new[] { "Away" }, rig.Applied);
    }

    /// <summary>One plug-in raises DisplaySettingsChanged several times over a second or two. Each one moves the end of the
    /// wait, and the monitors are only read once the wait ends.</summary>
    [Fact]
    public void ABurstOfChanges_AppliesOnce_TwoSecondsAfterTheLastOne_AndReadsTheMonitorsOnce()
    {
        var rig = new Rig();
        rig.Save("Away", Laptop);
        rig.Follower.Start();
        int readsAtStart = rig.ScreenReads;
        rig.Screens = new[] { Laptop };

        rig.Follower.Changed();
        rig.Pass(1.5);
        rig.Follower.Changed();                                // a second event, 1.5 s later
        rig.Pass(1);                                           // 2.5 s after the first, 1 s after the second
        rig.Follower.Tick();                                   // the first timer fires: too early for the second event
        Assert.Empty(rig.Applied);
        Assert.Equal(TimeSpan.FromSeconds(1), rig.Scheduled.Last());   // asks for the rest of the wait only
        Assert.True(rig.Follower.Waiting);

        rig.Pass(1);
        rig.Follower.Tick();
        Assert.Equal(new[] { "Away" }, rig.Applied);
        Assert.Equal(readsAtStart + 1, rig.ScreenReads);       // one read for the whole burst
        Assert.Single(rig.Asked);
    }

    [Fact]
    public void WithTheSwitchOff_TheListenerDoesNothing_ItReadsNoMonitorsAndSchedulesNothing()
    {
        var rig = new Rig { On = false };
        rig.Save("Away", Laptop);
        rig.Follower.Start();
        int reads = rig.ScreenReads;
        rig.Screens = new[] { Laptop };

        rig.Follower.Changed();
        rig.Pass(10);
        rig.Follower.Tick();

        Assert.Empty(rig.Scheduled);
        Assert.Empty(rig.Applied);
        Assert.Empty(rig.Asked);
        Assert.Equal(reads, rig.ScreenReads);
        Assert.False(rig.Follower.Waiting);
    }

    [Fact]
    public void AChangeThatIsWaitingWhenTheSwitchGoesOff_IsNotApplied()
    {
        var rig = new Rig();
        rig.Save("Away", Laptop);
        rig.Follower.Start();
        rig.Screens = new[] { Laptop };
        rig.Follower.Changed();
        rig.On = false;
        rig.Pass(3);
        rig.Follower.Tick();
        Assert.Empty(rig.Applied);
        Assert.Empty(rig.Asked);
        Assert.False(rig.Follower.Waiting);
    }

    [Fact]
    public void TheSwitchTurnedOnLater_ApplyAtTheNextChange_EvenBackToTheArrangementItStartedIn()
    {
        var rig = new Rig { On = false };
        rig.Save("Docked", Left, Right);
        rig.Follower.Start();                                  // docked, switch off
        rig.Screens = new[] { Laptop };                        // undocked while it was off: not followed
        rig.Follower.Changed();
        rig.On = true;
        rig.Screens = new[] { Left, Right };                   // docked again, now with the switch on
        rig.Follower.Changed();
        rig.Pass(2);
        rig.Follower.Tick();
        Assert.Equal(new[] { "Docked" }, rig.Applied);         // the start arrangement was forgotten while off
    }

    [Fact]
    public void AChangeThatEndsInTheSameArrangement_AppliesNothing()
    {
        var rig = new Rig();
        rig.Save("Docked", Left, Right);
        rig.Follower.Start();                                  // a refresh rate or colour change raises the event too
        rig.Follower.Changed();
        rig.Pass(2);
        rig.Follower.Tick();
        Assert.Empty(rig.Applied);
        Assert.Empty(rig.Asked);                               // not even looked up: your hand-made tweaks stay
    }

    [Fact]
    public void AnArrangementWithNoLayout_AppliesNothing_AndDoesNotThrow_AndTheWayBackStillApplies()
    {
        var rig = new Rig();
        rig.Save("Docked", Left, Right);
        rig.Follower.Start();
        rig.Screens = new[] { Laptop };                        // nothing saved for the laptop alone
        rig.Follower.Changed();
        rig.Pass(2);
        rig.Follower.Tick();
        Assert.Empty(rig.Applied);

        rig.Screens = new[] { Left, Right };                   // and back
        rig.Follower.Changed();
        rig.Pass(2);
        rig.Follower.Tick();
        Assert.Equal(new[] { "Docked" }, rig.Applied);
    }

    [Fact]
    public void ALayoutWithoutAnArrangement_IsNeverAppliedByAChange()
    {
        var library = Library();
        library.AddOrReplace(Preset("Old", null));
        var rig = new Rig();
        var follower = new MonitorLayoutFollower(() => true, () => rig.Screens, () => rig.Now, rig.Scheduled.Add,
            line => new LayoutPresetService(_t.Service.ConfigDirectory).FindForFingerprint(line), p => rig.Applied.Add(p.Name));
        follower.Start();
        rig.Screens = new[] { Laptop };
        follower.Changed();
        rig.Pass(2);
        follower.Tick();
        Assert.Empty(rig.Applied);
    }

    // ── ThumbnailManager: the real gate and the real layouts file ─────

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;

    private static ThumbnailWindow Thumb(IntPtr hwnd, string who, int x, int y)
    {
        var thumb = new ThumbnailWindow();
        thumb.Initialize(hwnd, who, 200, 120, x, y);
        return thumb;
    }

    [Fact]
    public void TheManagersFollower_ReadsTheSwitchFromTheSettings_AndTheLayoutFromTheFile()
    {
        var docked = MonitorFingerprint.Of(new[] { Left, Right });
        Library().AddOrReplace(Preset("Docked", docked));
        Sta.Run(() =>
        {
            var manager = new ThumbnailManager(new WindowDiscoveryService(), _t.Service);
            var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            var screens = new[] { Laptop };
            var applied = new List<string>();
            var scheduled = new List<TimeSpan>();
            var follower = manager.NewMonitorFollower(() => screens, () => now, scheduled.Add, p => applied.Add(p.Name));
            follower.Start();
            screens = new[] { Left, Right };

            _t.Service.Settings.AutoLayoutOnMonitorChange = false;       // the shipped default
            follower.Changed();
            Assert.Empty(scheduled);
            now += TimeSpan.FromSeconds(3);
            follower.Tick();
            Assert.Empty(applied);

            _t.Service.Settings.AutoLayoutOnMonitorChange = true;        // the player turns it on
            follower.Changed();
            Assert.Single(scheduled);
            now += TimeSpan.FromSeconds(3);
            follower.Tick();
            Assert.Equal(new[] { "Docked" }, applied);
        });
    }

    /// <summary>The apply the manager gives its follower by itself (not a test's) tells App which layout was applied, so App
    /// can refresh the crop windows and record the name as the profile's applied layout.</summary>
    [Fact]
    public void TheManagersOwnApply_RaisesMonitorLayoutApplied_WithTheLayoutsName() => Sta.Run(() =>
    {
        Library().AddOrReplace(Preset("Docked", MonitorFingerprint.Of(new[] { Left, Right })));
        var manager = new ThumbnailManager(new WindowDiscoveryService(), _t.Service);
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var screens = new[] { Laptop };
        var told = new List<string>();
        manager.MonitorLayoutApplied += told.Add;
        var follower = manager.NewMonitorFollower(() => screens, () => now, _ => { });   // no apply handed in: the manager's own
        _t.Service.Settings.AutoLayoutOnMonitorChange = true;
        follower.Start();
        screens = new[] { Left, Right };
        follower.Changed();
        Assert.Empty(told);                                    // the wait has not ended
        now += TimeSpan.FromSeconds(3);
        follower.Tick();
        Assert.Equal(new[] { "Docked" }, told);
        follower.Tick();                                       // a stray tick after it tells nothing
        Assert.Equal(new[] { "Docked" }, told);

        _t.Service.Settings.AutoLayoutOnMonitorChange = false;       // off: nothing is applied, nothing is told
        screens = new[] { Laptop };
        follower.Changed();
        now += TimeSpan.FromSeconds(3);
        follower.Tick();
        Assert.Single(told);
    });

    /// <summary>App does for the monitors' layout what the layouts editor does for one the player applied: the crop windows
    /// are refreshed, the profile records the name, the settings are saved.</summary>
    [Fact]
    public void App_RefreshesTheCrops_AndRecordsTheLayout_WhenTheMonitorsLayoutIsApplied()
    {
        var app = SourceText.Code("App.xaml.cs");
        int hook = app.IndexOf("_thumbnailManager.MonitorLayoutApplied += name =>", StringComparison.Ordinal);
        Assert.True(hook >= 0);
        var body = app[hook..app.IndexOf("};", hook, StringComparison.Ordinal)];
        Assert.Contains("_cropManager?.Refresh();", body);
        Assert.Contains("_settings.CurrentProfile.AppliedLayoutPreset = name;", body);
        Assert.True(body.IndexOf("_settings.Save();", StringComparison.Ordinal) > body.IndexOf("AppliedLayoutPreset = name;", StringComparison.Ordinal));
    }

    [Fact]
    public void TheCaptureStampsTheMonitorsItWasTakenOn_SoSavingAgainRestampsAnOlderLayout()
    {
        // The older layout of this name has no arrangement (a file from before, or one an older version brought back).
        Library().AddOrReplace(Preset("Wall", null, "Fixture Alpha"));
        Assert.Null(Library().FindForFingerprint(MonitorFingerprint.Of(ThumbnailManager.CurrentMonitorBounds())));
        Sta.Run(() =>
        {
            var manager = new ThumbnailManager(new WindowDiscoveryService(), _t.Service);
            using var a = Thumb((IntPtr)1001, "Fixture Alpha", -20000, -20000);
            Field<ConcurrentDictionary<IntPtr, ThumbnailWindow>>(manager, "_thumbnails")[(IntPtr)1001] = a;

            var captured = manager.CaptureCurrentLayoutPreset("Wall");
            Assert.Equal(MonitorFingerprint.Of(ThumbnailManager.CurrentMonitorBounds()), captured.MonitorFingerprint);
            Assert.True(MonitorFingerprint.IsValid(captured.MonitorFingerprint));

            var library = Library();
            library.AddOrReplace(captured);                                 // what the editor's Save does when asked to replace
            Assert.Single(library.Presets);
            Assert.Equal("Wall", library.FindForFingerprint(captured.MonitorFingerprint)!.Name);
            Assert.Equal(captured.MonitorFingerprint, Library().Get("Wall")!.MonitorFingerprint);   // and it is on disk
        });
    }

    /// <summary>The event is hooked when the focus tracking starts and unhooked, with the timer stopped, in Dispose; the
    /// switch is read through the setting each time (the follower's gate). No test hooks a display event.</summary>
    [Fact]
    public void TheDisplayEvent_IsHookedAtStart_AndUnhookedInDispose()
    {
        var code = SourceText.Code("Services", "ThumbnailManager.cs");
        int start = code.IndexOf("public void StartFocusTracking(", StringComparison.Ordinal);
        var startBody = code[start..code.IndexOf("public static IReadOnlyList<System.Drawing.Rectangle> CurrentMonitorBounds", start, StringComparison.Ordinal)];
        Assert.Contains("StartMonitorFollowing();", startBody);
        Assert.Equal(1, code.Split("Microsoft.Win32.SystemEvents.DisplaySettingsChanged += _displayChanged;").Length - 1);
        int dispose = code.IndexOf("public void Dispose()", StringComparison.Ordinal);
        var disposeBody = code[dispose..];
        Assert.Contains("Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= _displayChanged;", disposeBody);
        Assert.Contains("_monitorSettleTimer?.Stop();", disposeBody);
        Assert.Contains("() => _settings.Settings.AutoLayoutOnMonitorChange", code);
        // The event comes on a thread of its own: the follower is only touched through the dispatcher.
        Assert.Contains("Application.Current?.Dispatcher.BeginInvoke(() => _monitorFollower?.Changed())", code);
        // The timer is stopped, given its new time, then started: one tick, the latest request.
        var body = code[code.IndexOf("private void ScheduleMonitorSettle(", StringComparison.Ordinal)..];
        int stop = body.IndexOf("_monitorSettleTimer.Stop();\n        _monitorSettleTimer.Interval = after;", StringComparison.Ordinal);
        Assert.True(stop >= 0, "stop, then the new interval");
        Assert.True(body.IndexOf("_monitorSettleTimer.Start();", stop, StringComparison.Ordinal) > stop, "then start");
        Assert.Contains("ApplyLayoutPreset(preset, forMonitors: true)", code);
    }

    // ── The editor's mark ─────────────────────────────────────────────

    private void WithEditor(Action<LayoutPresetsEditor> body) => Sta.Run(() =>
        body(new LayoutPresetsEditor(_t.Ctx) { Screens = () => new[] { Left, Right } }));

    [Fact]
    public void TheEditor_SaysHowManyMonitorsTheSelectedLayoutWasSavedFor_AndWhetherTheyAreTheOnesYouHave() => WithEditor(editor =>
    {
        Library().AddOrReplace(Preset("Docked", MonitorFingerprint.Of(new[] { Left, Right })));
        Library().AddOrReplace(Preset("Away", MonitorFingerprint.Of(new[] { Laptop })));
        Library().AddOrReplace(Preset("Plain", null));
        editor.Refresh();

        editor.Select("Docked");
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Presets.ArrangementNow"), 2), editor.ArrangementText);
        editor.Select("Away");
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Presets.Arrangement"), 1), editor.ArrangementText);
        editor.Select("Plain");
        Assert.Equal(SettingsContext.Str("L.S.Presets.ArrangementNone"), editor.ArrangementText);
        Assert.NotEqual(SettingsContext.Str("L.S.Presets.Arrangement"), SettingsContext.Str("L.S.Presets.ArrangementNow"));
    });

    [Fact]
    public void TheEditor_ShowsNothingWithNoLayoutSelected_AndNeverADeviceName() => WithEditor(editor =>
    {
        Assert.Equal("", editor.ArrangementText);
        Library().AddOrReplace(Preset("Docked", MonitorFingerprint.Of(new[] { Left, Right })));
        editor.Refresh();
        editor.Select("Docked");
        Assert.DoesNotContain("DISPLAY", editor.ArrangementText);
        Assert.DoesNotContain("1920", editor.ArrangementText);       // numbers of monitors, not their sizes
    });

    // ── The key's trail ───────────────────────────────────────────────

    [Fact]
    public void TheSwitch_IsOff_HasItsCardOnTheLayoutPage_AndAnOlderFileLoadsItOff()
    {
        Assert.False(new AppSettings().AutoLayoutOnMonitorChange);
        var card = SettingsRegistry.Settings.Single(d => d.Id == "thumbs.layout.autoOnMonitorChange");
        Assert.Equal((SettingKind.Toggle, "AppSettings.AutoLayoutOnMonitorChange"), (card.Kind, card.Binds.Single()));
        Assert.Equal(ApplyScope.Save, card.Apply);                     // the follower reads it when the monitors change
        Assert.Equal(ThumbnailsPages.LayoutId, SettingsRegistry.PageOf(card.Id)!.Id);
        var topic = HelpTopics.ForSetting(card.Id);
        Assert.Equal(("thumbs.layout", "presets"), (topic!.PageId, topic.Id));
        NewKeys.OlderFileLoads("AutoLayoutOnMonitorChange", s => s.AutoLayoutOnMonitorChange, false, s => s.AutoLayoutOnMonitorChange = true, true);
    }

    [Fact]
    public void TheCard_SitsInTheSavedLayoutsSection_AboveTheEditor()
    {
        var section = SettingsRegistry.Page(ThumbnailsPages.LayoutId)!.Sections.Single(s => s.Id == "thumbs.layout.saved");
        var ids = section.Items.Select(i => i.Id).ToList();
        Assert.True(ids.IndexOf("thumbs.layout.autoOnMonitorChange") >= 0);
        Assert.True(ids.IndexOf("thumbs.layout.autoOnMonitorChange") < ids.IndexOf("thumbs.layout.presets"));
    }

    [Fact]
    public void TheWordsAreInNineLanguages() => NewKeys.InNineLanguages(
        "L.S.thumbs.layout.autoOnMonitorChange", "L.S.thumbs.layout.autoOnMonitorChange.Desc",
        "L.S.Presets.Arrangement", "L.S.Presets.ArrangementNow", "L.S.Presets.ArrangementNone", "L.Msg.LayoutAppliedForMonitors");

    [Fact]
    public void TheArrangementTexts_TakeTheCount_AndTheTooltipTakesTheName()
    {
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            foreach (var key in new[] { "L.S.Presets.Arrangement", "L.S.Presets.ArrangementNow", "L.Msg.LayoutAppliedForMonitors" })
                Assert.Contains("{0}", strings[key]);
            Assert.DoesNotContain("{0}", strings["L.S.Presets.ArrangementNone"]);
        }
    }

    /// <summary>The help of the saved-layouts topic names the card in every language: one paragraph added to the body.</summary>
    [Fact]
    public void TheSavedLayoutsHelp_NamesTheSwitch_InNineLanguages()
    {
        foreach (var language in new[] { "en", "de", "es", "fr", "it", "ja", "ko", "ru", "zh" })
        {
            var strings = TestStrings.Load(language);
            Assert.Contains("**" + strings["L.S.thumbs.layout.autoOnMonitorChange"] + "**", strings["L.Help.thumbs.layout.presets.Body"]);
        }
    }
}
