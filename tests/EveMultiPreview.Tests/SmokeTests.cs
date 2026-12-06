using EveMultiPreview.Models;

namespace EveMultiPreview.Tests;

public class SmokeTests
{
    [Fact]
    public void AppAssemblyIsReferenced()
    {
        var settings = new AppSettings();
        Assert.Equal("Default", settings.LastUsedProfile);
    }

    [Fact]
    public void RepoRootIsFound()
    {
        Assert.True(System.IO.File.Exists(RepoPaths.File("Views", "SettingsWindow.xaml")));
    }
}
