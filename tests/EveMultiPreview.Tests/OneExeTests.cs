using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>One exe (owner 2026-11-01): the Stream Deck plugin is packed inside it and installed from the Commands for buttons
/// card, and a button's command goes to the exe itself, which hands it over in Program.Main before WPF loads.</summary>
public class OneExeTests
{
    private static Stream Manifest(string json) => new MemoryStream(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void TheOffer_FollowsThePackedAndTheInstalledVersion()
    {
        var packed = new Version(3, 0, 0, 0);
        Assert.Equal(PluginOffer.None, StreamDeckPluginPackage.Offer(null, packed));
        Assert.Equal(PluginOffer.Install, StreamDeckPluginPackage.Offer(packed, null));
        Assert.Equal(PluginOffer.Update, StreamDeckPluginPackage.Offer(packed, new Version(2, 9, 0, 0)));
        Assert.Equal(PluginOffer.Reinstall, StreamDeckPluginPackage.Offer(packed, packed));
        Assert.Equal(PluginOffer.Reinstall, StreamDeckPluginPackage.Offer(packed, new Version(3, 1, 0, 0)));
    }

    [Fact]
    public void AManifestsVersion_IsItsTopLevelVersion_OrNull()
    {
        Assert.Equal(new Version(3, 0, 0, 0), StreamDeckPluginPackage.VersionOf(Manifest("{\"Version\":\"3.0.0.0\",\"SDKVersion\":2,\"OS\":[{\"Version\":\"10\"}]}")));
        Assert.Null(StreamDeckPluginPackage.VersionOf(Manifest("{\"Name\":\"x\"}")));
        Assert.Null(StreamDeckPluginPackage.VersionOf(Manifest("{\"Version\":3}")));
        Assert.Null(StreamDeckPluginPackage.VersionOf(Manifest("{\"Version\":\"not a version\"}")));
    }

    [Fact]
    public void TheExe_CarriesThePlugin_AtTheAppsVersion()
    {
        var packed = StreamDeckPluginPackage.PackedVersion();
        Assert.NotNull(packed);
        var app = typeof(StreamDeckPluginPackage).Assembly.GetName().Version!;
        Assert.Equal((app.Major, app.Minor, app.Build), (packed!.Major, packed.Minor, packed.Build));
    }

    [Fact]
    public void ThePluginButton_SaysWhatItOffers_AndHidesWithoutAPlugin() => Sta.Run(() =>
    {
        using var t = new TestSettings();
        var offer = PluginOffer.Install;
        int installs = 0;
        bool works = true;
        var editor = new CommandButtonsEditor(t.Ctx, () => @"C:\Fixture\EVE MultiPreview.exe", _ => true, (_, _, _, _) => true,
            _ => Task.FromResult(RemoteOutcome.Done), pluginOffer: () => offer, installPlugin: () => { installs++; return works; });
        Assert.Equal(PluginOffer.Install, editor.PluginButtonOffer);
        editor.InstallPlugin();
        Assert.Equal(1, installs);
        Assert.Equal(SettingsContext.Str("L.S.Cmd.Plugin.Opened"), t.Host.Toasts.Last());
        works = false;
        editor.InstallPlugin();
        Assert.Equal(SettingsContext.Str("L.S.Cmd.Plugin.Failed"), t.Host.Toasts.Last());
        offer = PluginOffer.Update;
        editor.Refresh();
        Assert.Equal(PluginOffer.Update, editor.PluginButtonOffer);
        offer = PluginOffer.None;
        editor.Refresh();
        Assert.Equal(PluginOffer.None, editor.PluginButtonOffer);
    });

    [Fact]
    public void EveryPluginString_IsInEveryLanguage()
    {
        foreach (var key in new[] { "Install", "Update", "Reinstall", "Desc", "Opened", "Failed" })
            foreach (var lang in new[] { "en", "de", "fr", "es", "it", "ru", "zh", "ja", "ko" })
                Assert.Contains($"x:Key=\"L.S.Cmd.Plugin.{key}\"", SourceText.Code("Resources", $"Strings.{lang}.xaml"));
    }

    /// <summary>Program.Main is the entry point; it forwards before anything of WPF is touched, keeps App's start in a method of
    /// its own (so Main's compile loads no WPF), and App.OnStartup never sends a command Main already sent.</summary>
    [Fact]
    public void ASecondStartsCommand_IsHandedOverBeforeWpf()
    {
        Assert.Contains("<StartupObject>EveMultiPreview.Program</StartupObject>", SourceText.Code("EveMultiPreview.csproj"));
        var program = SourceText.Code("Program.cs");
        Assert.Contains("[MethodImpl(MethodImplOptions.NoInlining)]", program);
        var main = program[program.IndexOf("public static int Main", StringComparison.Ordinal)..program.IndexOf("private static bool AnotherInstanceRuns", StringComparison.Ordinal)];
        Assert.Contains("CommandPipe.Send(", main);
        Assert.DoesNotContain("new App", main);
        Assert.DoesNotContain("System.Windows", main);
        Assert.Contains("internal const string SingleInstanceMutexName", SourceText.Code("App.xaml.cs"));
        Assert.Contains("Program.Forwarded ?? RemoteCommandLine.Forward(e.Args", SourceText.Code("App.xaml.cs"));
    }

    [Fact]
    public void TheRelease_IsOneExe()
    {
        var release = SourceText.Code(".github", "workflows", "release.yml");
        Assert.DoesNotContain("Send.exe", release);
        Assert.DoesNotContain("EveMultiPreviewSend.csproj", release);
        // The Windows release is the exe and its pdb; the Linux app's tar is attached beside them (it is never the Windows updater's).
        Assert.Contains("release/EVE.MultiPreview.exe release/EVE.MultiPreview.pdb release/EVE.MultiPreview-linux-x64.tar.gz `", release);
    }
}
