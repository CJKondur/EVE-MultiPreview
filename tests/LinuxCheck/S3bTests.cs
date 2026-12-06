using System.Reflection;
using EveMultiPreview.Linux;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.LinuxChecks;

/// <summary>S3b: the shared ProfileActions on Linux, and the Linux wording overrides.</summary>
public sealed class S3bTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "evemp-linux-s3b-" + Guid.NewGuid().ToString("N"));

    public S3bTests()
    {
        Directory.CreateDirectory(_dir);
        AppPaths.Use(_dir);
        LocalizationService.SetLanguage("en");
    }

    public void Dispose()
    {
        LocalizationService.SetLanguage("en");
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private sealed class NoTimer : IDebounceTimer
    {
        public void Restart(Action onElapsed) { }
        public void Stop() { }
    }

    /// <summary>A host that answers the questions the test sets and records the toasts.</summary>
    private sealed class Host : EveMultiPreview.SettingsUi.ISettingsHost
    {
        public Queue<string?> Texts { get; } = new();
        public bool ConfirmAnswer { get; set; }
        public List<string> Toasts { get; } = new();
        public int Reloads;
        public void Navigate(string pageId, string? itemId = null) { }
        public void Toast(string text) => Toasts.Add(text);
        public bool Confirm(string title, string body, SafeAnswer safe = SafeAnswer.Cancel) => ConfirmAnswer;
        public string? PickFolder(string? initial) => null;
        public string? PickFile(string? initial, string filter) => null;
        public string? PickSaveFile(string defaultName, string filter) => null;
        public string? PickColor(string? initial) => null;
        public string? CaptureHotkey(string settingId, string? current) => null;
        public void Reload() => Reloads++;
        public string? AskText(string title, string prompt, string initial) => Texts.Count > 0 ? Texts.Dequeue() : null;
        public string? PickCharacter(string title, IReadOnlyList<string> names) => null;
        public bool? ConfirmChoice(string title, string body, string yesLabel, string noLabel, SafeAnswer safe = SafeAnswer.Cancel) => null;
        public System.Windows.Window? DialogOwner => null;
    }

    private (SettingsContext Ctx, Host Host) Context()
    {
        var service = new SettingsService(Path.Combine(_dir, "EVE MultiPreview.json"));
        service.Load();
        var host = new Host();
        return (new SettingsContext(service, new SettingsApplier(() => { }, () => { }, () => { }, () => { }, new NoTimer()), new AppServices(), host), host);
    }

    [Fact]
    public void NewProfile_IsMadeAndUsed_AndATakenNameIsRefused()
    {
        var (ctx, host) = Context();
        host.Texts.Enqueue("Fixture Two");
        ProfileActions.NewInteractive(ctx);
        Assert.Equal("Fixture Two", ctx.S.LastUsedProfile);
        Assert.Contains("Fixture Two", ctx.Service.GetProfileNames());
        host.Texts.Enqueue("Fixture Two");
        ProfileActions.NewInteractive(ctx);
        Assert.Equal(string.Format(SettingsContext.Str("L.S.Profile.NameTaken"), "Fixture Two"), host.Toasts.Last());
    }

    [Fact]
    public void DeleteProfile_AsksFirst_AndNeverTheLastOne()
    {
        var (ctx, host) = Context();
        var only = ctx.S.LastUsedProfile;
        ProfileActions.DeleteInteractive(ctx, only);
        Assert.Equal(SettingsContext.Str("L.S.Profile.LastOne"), host.Toasts.Last());
        Assert.True(ProfileActions.New(ctx, "Fixture Other"));
        host.ConfirmAnswer = false;
        ProfileActions.DeleteInteractive(ctx, "Fixture Other");
        Assert.Contains("Fixture Other", ctx.Service.GetProfileNames());   // declined: kept
        host.ConfirmAnswer = true;
        ProfileActions.DeleteInteractive(ctx, "Fixture Other");
        Assert.DoesNotContain("Fixture Other", ctx.Service.GetProfileNames());
        Assert.Equal(only, ctx.S.LastUsedProfile);
    }

    /// <summary>Without the Linux settings window (its dialogs) the copy and mapping dialogs answer "cancelled": nothing is
    /// copied, and a profile code with characters makes no profile.</summary>
    [Fact]
    public void WithoutTheLinuxWindow_TheDialogsCancel_AndNothingChanges()
    {
        var (ctx, host) = Context();
        Assert.True(ProfileActions.New(ctx, "Fixture B"));
        ctx.S.Profiles["Fixture B"].ThumbnailPositions["Fixture Pilot"] = new ThumbnailRect { X = 1, Y = 2, Width = 300, Height = 200 };
        var before = ctx.Service.GetProfileNames().Length;
        ProfileActions.CopyInteractive(ctx);   // two profiles: the copy dialog, which a test host has none of
        Assert.Empty(host.Toasts);
        Assert.Equal(before, ctx.Service.GetProfileNames().Length);
        Assert.Null(ProfileActions.AskMapping(ctx, new[] { "Fixture Pilot" }, new[] { "Fixture Pilot" }));
        Assert.Empty(CharacterDirectory.Running(ctx));
    }

    /// <summary>Every Linux wording override names a key that exists in all nine languages, and says something else.</summary>
    [Fact]
    public void EveryKeyOverride_ResolvesInNineLanguages()
    {
        var field = typeof(LinuxSupport).GetField("KeyOverrides", BindingFlags.NonPublic | BindingFlags.Static)!;
        var overrides = (IReadOnlyDictionary<string, string>)field.GetValue(null)!;
        Assert.Contains("L.S.clients.audio.volume.Desc", overrides.Keys);   // the S3b ones are there
        foreach (var code in new[] { "en", "de", "fr", "es", "it", "ru", "zh", "ja", "ko" })
        {
            LocalizationService.SetLanguage(code);
            foreach (var (from, to) in overrides)
            {
                var text = LocalizationService.Str(to, "");
                Assert.False(string.IsNullOrWhiteSpace(text), $"{code}: {to}");
                if (code != "en") Assert.NotEqual(LocalizationService.EnglishText(to), text);
            }
        }
    }
}
