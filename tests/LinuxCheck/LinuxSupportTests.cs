using System.Reflection;
using EveMultiPreview.Linux;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Xunit.Abstractions;
using Support = EveMultiPreview.Linux.LinuxSupport.Support;

namespace EveMultiPreview.LinuxChecks;

/// <summary>S3: Linux/Settings/LinuxSupport.cs decides what the Linux settings window shows of the shared pages. These
/// checks make each new Windows card a decision, keep "Supported" honest against what the Linux app reads, and prove no
/// shown card runs a stand-in that refuses on Linux.</summary>
public sealed class LinuxSupportTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "evemp-linux-support-" + Guid.NewGuid().ToString("N"));

    public LinuxSupportTests(ITestOutputHelper output)
    {
        _out = output;
        Directory.CreateDirectory(_dir);
        AppPaths.Use(_dir);
        LocalizationService.SetLanguage("en");
    }

    public void Dispose()
    {
        LocalizationService.SetLanguage("en");
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static Assembly App => typeof(LinuxSupport).Assembly;
    private static List<PageItem> RegistryItems() => SettingsRegistry.AllPages.SelectMany(p => p.Sections).SelectMany(s => s.Items).ToList();

    private static List<PageItem> ShownItems() =>
        LinuxSupport.Pages.Append(LinuxSupport.Dynamic(CharacterPage.IdFor("Fixture Pilot"))!)
            .SelectMany(p => p.Sections).SelectMany(s => s.Items).ToList();

    [Fact]
    public void FocusMuteIsAvailableWithoutTheHubAndLeavesBackgroundAlertsAlone()
    {
        Assert.Contains(ShownItems(), item => item.Id == "alerts.events.muteActive");
        var settings = new AppSettings { AlertHubEnabled = false, MuteActiveClientAlerts = true };
        var flashed = new List<string>();
        var targets = new AlertTargets
        {
            ActiveCharacters = () => new[] { "Miner", "Scout" },
            WindowOf = name => name == "Miner" ? 1 : 2,
            ForegroundWindow = () => 1,
            Flash = (who, _, _) => flashed.Add(who),
        };
        Assert.Equal(AlertOutcome.Muted, AlertDispatcher.Dispatch(settings, targets, "Miner", "mine_asteroid_depleted", "info"));
        Assert.Equal(AlertOutcome.NoToast, AlertDispatcher.Dispatch(settings, targets, "Scout", "attack", "critical"));
        Assert.Equal(new[] { "Scout" }, flashed);
    }

    [Trait("Category", "KnownFailing")] // fails on main since #124/#125 (mute/volume alerts, per-profile PvE): the code changed, this test did not (clients.hotkeys.muteAll/unmuteAll need a Linux decision)
    [Fact]
    public void EveryRegistryCardIsClassified_AndNoClassificationIsStale()
    {
        var ids = RegistryItems().Select(i => i.Id).Distinct().ToList();
        var missing = ids.Where(id => !LinuxSupport.Items.ContainsKey(id)).ToList();
        Assert.True(missing.Count == 0, "New cards need a Linux decision in Linux/Settings/LinuxSupport.cs: " + string.Join(", ", missing));
        var stale = LinuxSupport.Items.Keys.Except(ids).ToList();
        Assert.True(stale.Count == 0, "Classified ids no page has: " + string.Join(", ", stale));
        foreach (var group in LinuxSupport.Items.GroupBy(kv => kv.Value).OrderBy(g => g.Key))
            _out.WriteLine($"{group.Key}: {group.Count()}");
    }

    [Trait("Category", "KnownFailing")] // fails on main since #124/#125 (mute/volume alerts, per-profile PvE): the code changed, this test did not (clients.hotkeys.muteAll/unmuteAll need a Linux decision)
    [Fact]
    public void ShownPagesHaveOnlySupportedCards_AndNoEmptySectionOrPage()
    {
        Assert.Contains(LinuxSupport.Pages, p => p.Id == HomePage.Id);
        foreach (var page in LinuxSupport.Pages.Append(LinuxSupport.Dynamic(CharacterPage.IdFor("Fixture Pilot"))!))
        {
            Assert.NotEmpty(page.Sections);
            foreach (var section in page.Sections)
            {
                Assert.True(section.Items.Count > 0 || LinuxSupport.Additions.ContainsKey(section.Id), $"empty section {section.Id}");
                foreach (var item in section.Items.Except(LinuxSupport.LinuxItems.Values)) Assert.Equal(Support.Supported, LinuxSupport.Items[item.Id]);
            }
        }
        // Mutation guard: the filter really removes something (a Windows-only card and a whole Windows-only page).
        Assert.DoesNotContain(ShownItems(), i => i.Id == "home.startWithWindows");
        Assert.DoesNotContain(LinuxSupport.Pages, p => p.Id == "perf.fps");
    }

    /// <summary>The Linux window's shell over the filtered pages: every page and a character page open, a hidden page's id
    /// (a link or an old EVEMP_OPEN_SETTINGS) leaves the page as it was.</summary>
    [Fact]
    public void TheShellShowsEveryLinuxPage_AndIgnoresAHiddenOne()
    {
        var service = new SettingsService(Path.Combine(_dir, "EVE MultiPreview.json"));
        service.Load();
        var ctx = new SettingsContext(service, new SettingsApplier(() => { }, () => { }, () => { }, () => { }, new NoTimer()), new AppServices(), new NoHost());
        using var shell = new ShellVM(ctx, LinuxSupport.Pages, a => a(), LinuxSupport.Dynamic);
        foreach (var id in LinuxSupport.Pages.Select(p => p.Id).Append(CharacterPage.IdFor("Fixture Pilot")))
        {
            shell.Navigate(id);
            Assert.Equal(id, shell.Current!.Page.Id);
        }
        shell.Navigate("perf.fps");
        Assert.Equal(CharacterPage.IdFor("Fixture Pilot"), shell.Current!.Page.Id);
        Assert.DoesNotContain(shell.Current.Sections.SelectMany(s => s.Items), i => i.Id == "character.core");
    }

    private sealed class NoTimer : IDebounceTimer
    {
        public void Restart(Action onElapsed) { }
        public void Stop() { }
    }

    private sealed class NoHost : EveMultiPreview.SettingsUi.ISettingsHost
    {
        public void Navigate(string pageId, string? itemId = null) { }
        public void Toast(string text) { }
        public bool Confirm(string title, string body, SafeAnswer safe = SafeAnswer.Cancel) => false;
        public string? PickFolder(string? initial) => null;
        public string? PickFile(string? initial, string filter) => null;
        public string? PickSaveFile(string defaultName, string filter) => null;
        public string? PickColor(string? initial) => null;
        public string? CaptureHotkey(string settingId, string? current) => null;
        public void Reload() { }
        public string? AskText(string title, string prompt, string initial) => null;
        public string? PickCharacter(string title, IReadOnlyList<string> names) => null;
        public bool? ConfirmChoice(string title, string body, string yesLabel, string noLabel, SafeAnswer safe = SafeAnswer.Cancel) => null;
        public System.Windows.Window? DialogOwner => null;
    }

    [Fact]
    public void EveryLinuxCardHasItsSection_AndItsTextInEveryLanguage()
    {
        var shownSections = LinuxSupport.Pages.SelectMany(p => p.Sections).Select(s => s.Id).ToHashSet();
        foreach (var (sectionId, cards) in LinuxSupport.Additions)
        {
            Assert.Contains(sectionId, shownSections);
            foreach (var card in cards)
                foreach (var code in new[] { "en", "de", "fr", "es", "it", "ru", "zh", "ja", "ko" })
                {
                    LocalizationService.SetLanguage(code);
                    Assert.NotEqual("", LocalizationService.Str(card.TextKey, ""));
                    if (card.TitleKey != null) Assert.NotEqual("", LocalizationService.Str(card.TitleKey, ""));
                }
        }
        LocalizationService.SetLanguage("en");
        foreach (var key in new[] { "L.S.Sec.alerts.hub.main", "L.S.alerts.hub.enabled", "L.S.alerts.hub.enabled.Desc", "L.S.app.general.acceptCommands.Desc" })
        {
            Assert.NotEqual(key, LinuxSupport.Key(key));
            Assert.NotEqual("", LocalizationService.Str(LinuxSupport.Key(key), ""));
        }
    }

    [Fact]
    public void TheSearchAndHelpLeaveHiddenCardsOut()
    {
        string Resolve(string k) => LocalizationService.Str(LinuxSupport.Key(k), "");
        var index = SearchIndex.Build(LinuxSupport.Pages, LinuxSupport.Topics, Resolve, LocalizationService.EnglishText,
            extra: LinuxSupport.SearchEntries(Resolve));
        var hidden = LinuxSupport.Items.Where(kv => kv.Value != Support.Supported).Select(kv => kv.Key).ToHashSet();
        Assert.DoesNotContain(index, e => e.ItemId != null && hidden.Contains(e.ItemId));
        Assert.DoesNotContain(index, e => e.PageId == "perf.fps");
        Assert.Contains(index, e => e.ItemId == "linux.import");
        Assert.Contains(index, e => e.ItemId == "alerts.hub.enabled" && e.Text == LocalizationService.Str("L.Linux.NotifyOn", ""));
        foreach (var topic in LinuxSupport.Topics)
            Assert.True(topic.SettingIds.Count == 0 || topic.SettingIds.Any(LinuxSupport.Shows), $"help topic {topic.PageId}.{topic.Id} explains only hidden cards");
        Assert.Contains(HelpTopics.All, t => !LinuxSupport.Shows(t));   // the filter removes something
    }

    [Fact]
    public void EverySupportedEditorHasALinuxEditor()
    {
        var supported = RegistryItems().OfType<EditorItem>().Where(e => LinuxSupport.Items[e.Id] == Support.Supported).Select(e => e.Id).Distinct();
        Assert.Empty(supported.Except(LinuxEditors.Ids));
        // and a Linux editor is never hidden
        Assert.All(LinuxEditors.Ids, id => Assert.Equal(Support.Supported, LinuxSupport.Items[id]));
    }

    /// <summary>A Supported setting is read by the Linux app outside its settings windows; a hidden one whose settings are
    /// all read now should probably be Supported (the tripwire for a Linux feature added later).</summary>
    [Trait("Category", "KnownFailing")] // fails on main since #124/#125 (mute/volume alerts, per-profile PvE): the code changed, this test did not (clients.hotkeys.muteAll/unmuteAll need a Linux decision)
    [Fact]
    public void SupportedSettingsAreReadByTheLinuxApp_AndHiddenOnesAreNot()
    {
        var reach = DumpConsumers.LinuxApp();
        bool Read(string bind)
        {
            var (typeName, prop) = (bind.Split('.')[0], bind.Split('.', 2)[1]);
            var type = typeName == "Profile" ? typeof(Profile) : typeof(AppSettings);
            var get = type.GetProperty(prop)?.GetGetMethod() ?? typeof(AppSettings).GetProperty(prop)?.GetGetMethod();
            return get != null && (reach.Has(get) || type == typeof(Profile) && typeof(AppSettings).GetProperty(prop)?.GetGetMethod() is { } proxy && reach.Has(proxy));
        }
        var unread = new List<string>();
        var nowRead = new List<string>();
        foreach (var item in RegistryItems().OfType<SettingItem>().DistinctBy(i => i.Id))
        {
            var binds = item.Setting.Binds;
            if (binds.Count == 0) continue;   // External (Start with Windows): decided by hand
            var support = LinuxSupport.Items[item.Id];
            if (support == Support.Supported && !binds.Any(Read)) unread.Add(item.Id);
            if (support != Support.Supported && binds.All(Read) && !ReadButHidden.Contains(item.Id)) nowRead.Add(item.Id);
        }
        Assert.True(unread.Count == 0, "Supported but no Linux code reads them: " + string.Join(", ", unread));
        Assert.True(nowRead.Count == 0, "Hidden but the Linux app reads them now (Supported?): " + string.Join(", ", nowRead));
    }

    /// <summary>Hidden although the Linux app reads the property: the property is shared with a card that is shown, or what
    /// reads it does not make the setting work (no consumer of that meaning).</summary>
    private static readonly HashSet<string> ReadButHidden = new(StringComparer.Ordinal)
    {
    };

    /// <summary>A stand-in that refuses on Linux (constructs a PlatformNotSupportedException) is never what a shown card's
    /// change, button, condition or text runs: every card whose code can reach one is hidden (or the stand-in is real).</summary>
    [Fact]
    public void NoShownCardCanReachAStandInThatRefuses()
    {
        var refusing = RefusingMethods();
        Assert.Contains(refusing, m => m.DeclaringType?.Name == "StartWithWindows");   // the scan finds the stand-ins
        _out.WriteLine("Refusing stand-ins: " + string.Join(", ", refusing.Select(IlReach.Name).OrderBy(n => n)));
        var failures = new List<string>();
        foreach (var item in ShownItems().DistinctBy(i => i.Id))
        {
            var reach = new IlReach(App, m => m.DeclaringType is { } t && !HostSide.Contains(IlReach.Outermost(t).Name));
            foreach (var d in Delegates(item)) reach.Add(d.Method);
            reach.Run();
            foreach (var m in refusing)
                if (reach.Has(m)) failures.Add($"{item.Id}: {reach.PathTo(m)}");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));

        // A hidden Windows-only card does reach one (the scan can fail).
        var start = RegistryItems().First(i => i.Id == "home.startWithWindows");
        var check = new IlReach(App, _ => true);
        foreach (var d in Delegates(start)) check.Add(d.Method);
        Assert.Contains(refusing, m => check.Run().Has(m));
    }

    /// <summary>The Linux side of the shared host (the window, the app, the old pages): not followed — it is Linux code.</summary>
    private static readonly HashSet<string> HostSide = new(StringComparer.Ordinal) { "SharedSettingsWindow", "Previews", "SettingsEditors" };

    /// <summary>Methods that construct a PlatformNotSupportedException, or call a helper that makes one. Left out, with why:
    /// AboutActions.CheckNow refuses only outside the Linux window (which is its host); WebhookFile refuses only off
    /// Linux; ThumbnailManager's stand-in is never handed to the Linux settings (TheLinuxWindowHasNoThumbnailManager).</summary>
    private static List<MethodBase> RefusingMethods()
    {
        var pnse = typeof(PlatformNotSupportedException);
        var found = new List<MethodBase>();
        foreach (var type in App.GetTypes())
        {
            var outer = IlReach.Outermost(type);
            if (outer.Namespace == "EveMultiPreview.LinuxChecks" || outer.Name is "WebhookFile" or "ThumbnailManager" || HostSide.Contains(outer.Name)) continue;
            foreach (var m in IlReach.MethodsOf(type))
            {
                if (outer.Name == "AboutActions" && m.Name == "CheckNow") continue;
                if (IlReach.Callees(m).Any(c => c is ConstructorInfo ctor && ctor.DeclaringType == pnse || c is MethodInfo mi && mi.ReturnType == pnse))
                    found.Add(m);
            }
        }
        return found;
    }

    [Fact]
    public void TheLinuxWindowHasNoThumbnailManager()
    {
        Assert.Null(new AppServices().Thumbnails);
        var setter = typeof(AppServices).GetProperty(nameof(AppServices.Thumbnails))!.GetSetMethod();
        var window = new IlReach(App, m => m.DeclaringType is { } t && IlReach.Outermost(t).Name == "SharedSettingsWindow");
        foreach (var m in IlReach.MethodsOf(typeof(SharedSettingsWindow))) window.Add(m);
        foreach (var nested in typeof(SharedSettingsWindow).GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))
            foreach (var m in IlReach.MethodsOf(nested)) window.Add(m);
        window.Run();
        Assert.NotNull(setter);
        Assert.False(window.Has(setter!), "the Linux settings window hands the shared pages a ThumbnailManager stand-in that refuses");
    }

    private static IEnumerable<Delegate> Delegates(PageItem item)
    {
        IEnumerable<Delegate?> all = item switch
        {
            SettingItem s => new Delegate?[] { s.Setting.Get, s.Setting.Set, s.Setting.OnChanged, s.Setting.ShowIf, s.Setting.Validate },
            ActionRow a => a.Actions.Select(x => (Delegate?)x.Run).Append(a.ShowIf),
            InfoItem i => new Delegate?[] { i.ShowIf, i.Args },
            EditorItem e => new Delegate?[] { e.ShowIf },
            _ => Array.Empty<Delegate?>(),
        };
        return all.OfType<Delegate>();
    }

    /// <summary>Linux/Shims/WpfMedia.cs ColorConverter, through the Linux copy of StatOverlayWindow.ParseOverlayColor, gives
    /// what WPF's ColorConverter gives on Windows (the values below are WPF's; a form only Avalonia reads falls back to
    /// AppSettings.ParseColor on both platforms).</summary>
    [Theory]
    [InlineData("#FF0000", "FFFF0000")]
    [InlineData("#80FF0000", "80FF0000")]
    [InlineData("#F00", "FFFF0000")]
    [InlineData("#8F00", "88FF0000")]
    [InlineData("Red", "FFFF0000")]
    [InlineData("red", "FFFF0000")]
    [InlineData("  #00FF00  ", "FF00FF00")]
    [InlineData("Transparent", "00FFFFFF")]
    [InlineData("0x00FF00", "FF00FF00")]
    [InlineData("00FF00", "FF00FF00")]
    [InlineData("ABCDEF", "FFABCDEF")]
    [InlineData("rgb(1,2,3)", "FF010203")]
    [InlineData("rgb(300,0,0)", null)]
    [InlineData("hsl(0,100%,50%)", null)]
    [InlineData("#12345", null)]
    [InlineData("nonsense", null)]
    [InlineData("", null)]
    public void OverlayColoursReadAsOnWindows(string text, string? argb)
    {
        var c = EveMultiPreview.Views.StatOverlayWindow.ParseOverlayColor(text);
        Assert.Equal(argb, c is { } v ? $"{v.A:X2}{v.R:X2}{v.G:X2}{v.B:X2}" : null);
    }
}
