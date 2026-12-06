using System.Globalization;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Xunit.Abstractions;

namespace EveMultiPreview.LinuxChecks;

/// <summary>S2's first check (carried from S1): on Linux, building the shared settings pages and reading what a page shows
/// must not throw (static initialisers, the stand-ins in Linux/Shims answer render-time calls). Runs the Linux app's own
/// sources on a Windows test host; no window is made.</summary>
public sealed class SharedPagesTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "evemp-linux-check-" + Guid.NewGuid().ToString("N"));

    public SharedPagesTests(ITestOutputHelper output)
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

    private const string Pilot = "Fixture Pilot";

    private SettingsContext Context()
    {
        var service = new SettingsService(Path.Combine(_dir, "EVE MultiPreview.json"));
        service.Load();
        var applier = new SettingsApplier(() => { }, () => { }, () => { }, () => { }, new NoTimer());
        return new SettingsContext(service, applier, new AppServices(), new FakeHost());
    }

    private static IEnumerable<PageDef> EveryPage() =>
        SettingsRegistry.Pages.Concat(SettingsRegistry.Templates).Append(SettingsRegistry.Dynamic(CharacterPage.IdFor(Pilot))!);

    [Fact]
    public void TheRegistryHelpAndSearchBuild()
    {
        Assert.NotEmpty(SettingsRegistry.Pages);
        Assert.NotEmpty(SettingsRegistry.Templates);
        Assert.NotNull(SettingsRegistry.Dynamic(CharacterPage.IdFor(Pilot)));
        Assert.NotEmpty(HelpTopics.All);
        string Resolve(string k) => LocalizationService.Str(k, "");
        var index = SearchIndex.Build(SettingsRegistry.Pages, HelpTopics.All, Resolve, LocalizationService.EnglishText,
            extra: CharacterStores.SearchEntries(new[] { Pilot }, Resolve));
        Assert.Contains(index, e => e.Kind == SearchKind.Page && e.PageId == HomePage.Id);
        Assert.Contains(index, e => e.Kind == SearchKind.Character && e.Text == Pilot);
    }

    /// <summary>Every card of every page, as the Linux window reads it while it draws the page.</summary>
    [Fact]
    public void EveryCardOfEveryPageReadsWithoutThrowing()
    {
        var ctx = Context();
        var failures = new List<string>();
        int cards = 0;
        foreach (var page in EveryPage())
        {
            PageVM vm;
            try { vm = new PageVM(page, ctx); }
            catch (Exception ex) { failures.Add($"{page.Id}: PageVM {ex.GetType().Name}: {ex.Message}"); continue; }
            foreach (var section in vm.Sections)
            {
                Try(failures, section.Def.Id, () => section.IsVisible);
                foreach (var item in section.Items)
                {
                    cards++;
                    Try(failures, item.Id, () => item.IsVisible);
                    Try(failures, item.Id, () => item.LabelKey);
                    switch (item)
                    {
                        case SettingVM s:
                            Try(failures, s.Id, () => s.Text);
                            Try(failures, s.Id, () => s.Selected);
                            Try(failures, s.Id, () => s.IsOn);
                            Try(failures, s.Id, () => s.Number);
                            Try(failures, s.Id, () => s.HasValue);
                            Try(failures, s.Id, () => s.HotkeyDisplay);
                            if (s.Kind == SettingKind.Hotkey && s.D.Get(ctx.S) is string { Length: > 0 } key)
                                Try(failures, s.Id, () => HotkeyUses.Clashes(ctx.S, SettingsRegistry.Settings, key, HotkeyUses.IdOf(s.D)));
                            break;
                        case InfoVM i:
                            Try(failures, i.Id, () => i.Text);
                            break;
                        case ActionRowVM a:
                            Assert.NotEmpty(a.Buttons);
                            break;
                        case EditorVM e:
                            Assert.Equal(e.Id, e.Def.Id);
                            break;
                    }
                }
            }
        }
        _out.WriteLine($"{cards} cards read on {EveryPage().Count()} pages");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>The shell's navigation, Simple/Advanced and breadcrumb on every page (the Linux window draws them each time).</summary>
    [Fact]
    public void TheShellShowsEveryPageInBothModes()
    {
        var ctx = Context();
        using var shell = new ShellVM(ctx, SettingsRegistry.Pages, a => a(), SettingsRegistry.Dynamic);
        Assert.Equal(HomePage.Id, shell.Current!.Page.Id);
        shell.IsSimple = true;
        Assert.Empty(shell.VisibleGroups);
        foreach (var id in SettingsRegistry.Pages.Select(p => p.Id).Append(CharacterPage.IdFor(Pilot)))
        {
            shell.Navigate(id);
            Assert.Equal(id, shell.Current!.Page.Id);
            _ = (shell.GroupTitleKey, shell.BreadcrumbTargetId, shell.SheetNumber, shell.InGroupText, shell.PlaceInGroup, shell.Version);
        }
        Assert.False(shell.IsSimple);   // an Advanced page left Simple mode
        Assert.NotEmpty(shell.VisibleGroups);
        shell.IsSimple = true;
        Assert.Equal(HomePage.Id, shell.Current!.Page.Id);
    }

    /// <summary>The editor ids that still show "Not available on Linux yet", and no Linux editor for an id no page has.</summary>
    [Fact]
    public void EveryLinuxEditorIdIsOnAPage_AndTheRestAreListed()
    {
        var ids = EveryPage().SelectMany(p => p.Sections).SelectMany(s => s.Items).OfType<EditorItem>().Select(e => e.Id).Distinct().ToList();
        Assert.Empty(EveMultiPreview.Linux.LinuxEditors.Ids.Except(ids));
        var missing = ids.Except(EveMultiPreview.Linux.LinuxEditors.Ids).OrderBy(i => i, StringComparer.Ordinal).ToList();
        _out.WriteLine($"Linux editors: {EveMultiPreview.Linux.LinuxEditors.Ids.Count} of {ids.Count}. Not available on Linux yet ({missing.Count}):");
        foreach (var id in missing) _out.WriteLine("  " + id);
        Assert.Contains("clients.characters.table", EveMultiPreview.Linux.LinuxEditors.Ids);
    }

    /// <summary>A Linux card's change goes the Windows way: stored, listed in Recently changed (the real SettingChanges, no
    /// longer a stand-in), the apply scope requested; Undo puts it back.</summary>
    [Fact]
    public void ACardChangeIsRecordedAndUndone()
    {
        var ctx = Context();
        var d = SettingsRegistry.Settings.First(x => x.Id == "home.alertSound");
        var vm = new SettingVM(d, ctx);
        bool before = vm.IsOn;
        vm.IsOn = !before;
        Assert.Equal(!before, ctx.S.EnableAlertSounds);
        var change = Assert.Single(ctx.Service.Changes.Items);
        Assert.Equal("home.alertSound", change.Id);
        Assert.True(ctx.Service.Changes.Undo(change, ctx));
        Assert.Equal(before, ctx.S.EnableAlertSounds);
    }

    [Theory]
    [InlineData("de")] [InlineData("fr")] [InlineData("es")] [InlineData("it")] [InlineData("ru")]
    [InlineData("zh")] [InlineData("ja")] [InlineData("ko")]
    public void TheNotYetLineIsInEveryLanguage(string code)
    {
        var english = LocalizationService.Str("L.Linux.NotYet", "");
        LocalizationService.SetLanguage(code);
        var text = LocalizationService.Str("L.Linux.NotYet", "");
        Assert.Contains("{0}", text);
        Assert.NotEqual(english, text);
        Assert.Contains("x.y", string.Format(CultureInfo.InvariantCulture, text, "x.y"));
    }

    [Fact]
    public void TheHotkeyStandInShowsAndComparesAsWindows()
    {
        Assert.Equal("Ctrl + Mouse 4", HotkeyText.ToDisplay("^XButton1"));
        Assert.Equal("Ctrl + Alt + F5", HotkeyText.ToDisplay("^!F5"));
        Assert.Equal("", HotkeyText.ToDisplay(" "));
        Assert.True(HotkeyText.Clashes("^!a", "!^A", wildcard: false));
        Assert.False(HotkeyText.Clashes("a", "^a", wildcard: false));
        Assert.True(HotkeyText.Clashes("a", "^a", wildcard: true));
    }

    private static void Try<T>(List<string> failures, string id, Func<T> read)
    {
        try { _ = read(); }
        catch (Exception ex) { failures.Add($"{id}: {ex.GetType().Name}: {ex.Message}"); }
    }

    private sealed class NoTimer : IDebounceTimer
    {
        public void Restart(Action onElapsed) { }
        public void Stop() { }
    }

    private sealed class FakeHost : EveMultiPreview.SettingsUi.ISettingsHost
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
}
