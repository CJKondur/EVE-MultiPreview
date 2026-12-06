using System.IO;

namespace EveMultiPreview.Tests;

/// <summary>The test run's own temp folders (T5-x1). Every test that made a junction left an empty folder behind in
/// %TEMP%: deleting a folder with everything in it removes a junction too, but fails at it (Windows refuses what
/// .NET asks of a junction first) and then leaves the folder that held it. And nobody saw it, because a delete that
/// failed was swallowed.</summary>
public class TempDirTests
{
    /// <summary>A temp folder that has become a link itself is removed as a link: nothing behind it is looked at,
    /// so a link that lies in the folder it leads to stays.</summary>
    [Fact]
    public void AFolderThatIsALinkItself_IsRemovedAsALink_AndNothingBehindItIsTouched()
    {
        using var third = new TempDir();
        using var elsewhere = new TempDir();
        File.WriteAllText(elsewhere.File("kept.txt"), "kept");
        SettingsHomeTests.Junction(elsewhere.File("inner link"), third.Path);
        var dir = new TempDir();
        Directory.Delete(dir.Path);
        SettingsHomeTests.Junction(dir.Path, elsewhere.Path);
        int before = TempDir.FailedDeletes;

        dir.Dispose();

        Assert.False(Directory.Exists(dir.Path), "the link is still in %TEMP%");
        Assert.Equal(before, TempDir.FailedDeletes);
        Assert.Equal("kept", File.ReadAllText(elsewhere.File("kept.txt")));
        Assert.True(Directory.Exists(elsewhere.File("inner link")), "a link behind the link was removed");
    }

    [Theory]
    [InlineData("")]        // the junction lies in the folder itself (a settings folder that is a link)
    [InlineData("exe")]     // or one folder down (a Backups folder, or a file's name, that is a link)
    public void AFolderThatHoldsAJunction_IsGoneAfterwards_AndWhatTheJunctionLedToIsUntouched(string under)
    {
        using var third = new TempDir();
        using var elsewhere = new TempDir();
        File.WriteAllText(elsewhere.File("kept.txt"), "kept");
        // RA-I2: what the junction leads to has a junction of its own and a folder with a file. The delete removes
        // the junction and never looks behind it, so both are still there afterwards.
        SettingsHomeTests.Junction(elsewhere.File("inner link"), third.Path);
        var innerFile = Path.Combine(Directory.CreateDirectory(elsewhere.File("inner folder")).FullName, "kept too.txt");
        File.WriteAllText(innerFile, "kept too");
        var dir = new TempDir();
        var holder = Directory.CreateDirectory(Path.Combine(dir.Path, under)).FullName;
        File.WriteAllText(Path.Combine(holder, "a file.txt"), "");
        SettingsHomeTests.Junction(Path.Combine(holder, "link"), elsewhere.Path);
        int before = TempDir.FailedDeletes;

        dir.Dispose();

        Assert.False(Directory.Exists(dir.Path), "the folder is still in %TEMP%");
        Assert.Equal(before, TempDir.FailedDeletes);
        Assert.Equal("kept", File.ReadAllText(elsewhere.File("kept.txt")));     // the link went, not what it led to
        Assert.True(Directory.Exists(elsewhere.File("inner link")), "a junction behind the junction was removed");
        Assert.Equal("kept too", File.ReadAllText(innerFile));
    }

    /// <summary>A delete that fails is counted, so a test whose folder must be gone can say so. A folder that is
    /// gone already is no failure.</summary>
    [Fact]
    public void ADeleteThatFails_IsCounted_AndAFolderThatIsGoneAlreadyIsNot()
    {
        var dir = new TempDir();
        int before = TempDir.FailedDeletes;
        using (new FileStream(dir.File("held.txt"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))   // someone else's for now
        {
            dir.Dispose();
            Assert.True(Directory.Exists(dir.Path));
            Assert.Equal(before + 1, TempDir.FailedDeletes);
        }

        dir.Dispose();                                      // the file is free now
        Assert.False(Directory.Exists(dir.Path));
        Assert.Equal(before + 1, TempDir.FailedDeletes);

        dir.Dispose();                                      // gone already
        Assert.Equal(before + 1, TempDir.FailedDeletes);
    }
}
