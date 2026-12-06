using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using EveMultiPreview.Interop;

namespace EveMultiPreview.Tests;

/// <summary>Owner report, 2026-10-09: the app went "Not responding" for 15–40 s at random. A captured hang showed
/// the UI thread inside User32.GetProcessName for every window another program created, destroyed or renamed:
/// System.Diagnostics.Process takes a snapshot of every process per call, and its exit check waits in a way that
/// lets queued window events run, so the lookup re-entered itself. The name now comes from one cheap call per
/// process and is remembered for a few seconds.</summary>
public class ProcessNamesTests : IDisposable
{
    public ProcessNamesTests() => ProcessNames.Forget();
    public void Dispose() => ProcessNames.Forget();

    [Fact]
    public void AProcess_IsLookedUpOnce_WhileItIsRemembered()
    {
        int reads = 0;
        string? Read(uint pid) { reads++; return "exefile"; }

        for (int i = 0; i < 1000; i++)
            Assert.Equal("exefile", ProcessNames.Get(4242, now: 1000 + i, Read));
        Assert.Equal(1, reads);

        Assert.Equal("exefile", ProcessNames.Get(4242, now: 1000 + ProcessNames.KeepMs, Read));   // forgotten: asked again
        Assert.Equal(2, reads);
    }

    [Fact]
    public void EachProcess_HasItsOwnName()
    {
        string? Read(uint pid) => pid == 1 ? "exefile" : "chrome";
        Assert.Equal("exefile", ProcessNames.Get(1, 0, Read));
        Assert.Equal("chrome", ProcessNames.Get(2, 0, Read));
        Assert.Equal("exefile", ProcessNames.Get(1, 1, Read));
    }

    [Fact]
    public void AProcessThatCantBeRead_IsRememberedToo()
    {
        int reads = 0;
        string? Read(uint pid) { reads++; return null; }
        Assert.Null(ProcessNames.Get(7, 0, Read));
        Assert.Null(ProcessNames.Get(7, 10, Read));
        Assert.Equal(1, reads);   // a burst of events from a protected process costs one failed open, not one each
    }

    [Fact]
    public void TheClock_WrapsWithoutKeepingANameForever()
    {
        int reads = 0;
        string? Read(uint pid) { reads++; return "exefile"; }
        ProcessNames.Get(9, int.MaxValue - 10, Read);
        ProcessNames.Get(9, unchecked(int.MaxValue + 20), Read);                      // 30 ms later, across the wrap: remembered
        Assert.Equal(1, reads);
        ProcessNames.Get(9, unchecked(int.MaxValue + 20 + ProcessNames.KeepMs), Read);
        Assert.Equal(2, reads);
        ProcessNames.Get(9, unchecked(int.MaxValue + 20 + ProcessNames.KeepMs) - 1000, Read);   // a clock that went back: asked again
        Assert.Equal(3, reads);
    }

    [Fact]
    public void TheMemory_IsBounded()
    {
        for (uint pid = 1; pid <= ProcessNames.MaxEntries + 50; pid++)
            ProcessNames.Get(pid, 0, _ => "x");
        Assert.InRange(ProcessNames.Count, 1, ProcessNames.MaxEntries);
    }

    /// <summary>The same answer System.Diagnostics.Process gave: the exe's name without its folder and ".exe".</summary>
    [Fact]
    public void ThisProcess_IsNamedLikeItsExe()
    {
        using var me = Process.GetCurrentProcess();
        Assert.Equal(me.ProcessName, User32.ReadProcessName((uint)Environment.ProcessId));
        Assert.Equal(me.ProcessName, ProcessNames.Get((uint)Environment.ProcessId));
    }

    [Theory]
    [InlineData(@"C:\Games\EVE\bin64\exefile.exe", "exefile")]
    [InlineData(@"C:\Users\x\Desktop\EVE MultiPreview\EVE MultiPreview.exe", "EVE MultiPreview")]
    [InlineData(@"C:\tools\name.with.dots.EXE", "name.with.dots")]
    [InlineData(@"C:\tools\noextension", "noextension")]
    [InlineData(@"C:\tools\data.bin", "data.bin")]
    public void TheName_IsTheFileWithoutExe(string path, string expected) =>
        Assert.Equal(expected, User32.ProcessNameFromPath(path));

    /// <summary>The exe is EVE.MultiPreview.exe as downloaded, EVE MultiPreview.exe once the updater has saved it, and
    /// EveMultiPreview in old builds: MultiPreview knows its own windows under each name.</summary>
    [Theory]
    [InlineData("EVE.MultiPreview")]
    [InlineData("eve.multipreview")]
    [InlineData("EVE MultiPreview")]
    [InlineData("EveMultiPreview")]
    public void TheApp_KnowsItselfUnderEveryNameItsExeHas(string name)
    {
        Assert.True(User32.IsAppProcessName(name));
        Assert.True(User32.IsEveOrAppProcess(name));
    }

    /// <summary>A renamed exe is still the app: the running process's own name counts (here that is the test host).
    /// No other program does.</summary>
    [Fact]
    public void TheApp_KnowsItsOwnProcess_AndNoOther()
    {
        using var me = Process.GetCurrentProcess();
        Assert.True(User32.IsAppProcessName(me.ProcessName));
        Assert.False(User32.IsAppProcessName("exefile"));
        Assert.False(User32.IsAppProcessName("chrome"));
        Assert.False(User32.IsAppProcessName("EVE"));
        Assert.False(User32.IsAppProcessName(""));
        Assert.False(User32.IsAppProcessName(null));
        Assert.False(User32.IsAppProcessName(User32.ProtectedProcess));
    }

    /// <summary>Only the whole name counts. A name that contains one of MultiPreview's, starts or ends with one, or is
    /// one with ".exe" or a space behind it, is another program: its windows are not MultiPreview's. (With "contains"
    /// instead of "equals" in IsAppProcessName every other test here still passed.)</summary>
    [Theory]
    [InlineData("EVE MultiPreview Helper")]
    [InlineData("EVE.MultiPreview.Updater")]
    [InlineData("NotEVE MultiPreview")]
    [InlineData("EVE.MultiPreview.exe")]
    [InlineData("EVE MultiPreview.exe")]
    [InlineData("EVE MultiPreview ")]
    [InlineData(" EVE MultiPreview")]
    [InlineData("EveMultiPreview2")]
    [InlineData("MultiPreview")]
    public void TheApp_DoesNotTakeANearMissForItself(string name)
    {
        Assert.False(User32.IsAppProcessName(name));
        Assert.False(User32.IsEveOrAppProcess(name));
    }

    /// <summary>The same for the running process's own name (a renamed exe): the name itself counts, a longer one
    /// that holds it does not.</summary>
    [Fact]
    public void TheApp_DoesNotTakeANearMissOfItsOwnProcessNameForItself()
    {
        using var me = Process.GetCurrentProcess();
        Assert.True(User32.IsAppProcessName(me.ProcessName));
        Assert.False(User32.IsAppProcessName(me.ProcessName + " Helper"));
        Assert.False(User32.IsAppProcessName("Not" + me.ProcessName));
        Assert.False(User32.IsAppProcessName(me.ProcessName + ".exe"));
        Assert.False(User32.IsAppProcessName(me.ProcessName + " "));
    }

    /// <summary>The callers decide by the answer, so the special cases answer as the process class did. A window that
    /// is already gone reports process 0, which Windows names Idle. A process that exists but won't say (a system
    /// process) still gets a name, so it is known not to be EVE. Only a process that is gone has none.</summary>
    [Fact]
    public void SpecialProcesses_AnswerAsBefore()
    {
        using (var idle = Process.GetProcessById(0)) Assert.Equal(idle.ProcessName, User32.ReadProcessName(0));
        Assert.Equal("Idle", User32.GetProcessName(IntPtr.Zero));           // no window: process 0
        Assert.NotNull(User32.ReadProcessName(4));                          // the System process: protected, but it exists
        Assert.False(User32.IsEveOrAppProcess(User32.ReadProcessName(4)));
        Assert.False(User32.IsEveOrAppProcess(User32.ProtectedProcess));
        Assert.Null(User32.ReadProcessName(0xFFFFFFF0));                    // no such process
    }

    /// <summary>The lookups that run per window event never go back to System.Diagnostics.Process.</summary>
    [Fact]
    public void WindowLookups_NeverUseTheProcessClass()
    {
        var user32 = File.ReadAllText(RepoPaths.File("Interop", "User32.cs"));
        var body = Regex.Match(user32, @"public static string\? GetProcessName\(IntPtr hWnd\)\s*\{(?<b>.*?)\n    \}", RegexOptions.Singleline);
        Assert.True(body.Success, "User32.GetProcessName not found");
        Assert.Contains("ProcessNames.Get(pid)", body.Groups["b"].Value);
        Assert.DoesNotContain("Process.", body.Groups["b"].Value.Replace("ProcessNames.", ""));

        var names = File.ReadAllText(RepoPaths.File("Interop", "ProcessNames.cs"));
        Assert.DoesNotContain("System.Diagnostics", names);
        Assert.DoesNotContain("GetProcessById", names);

        var discovery = File.ReadAllText(RepoPaths.File("Services", "WindowDiscoveryService.cs"));
        var onEvent = Regex.Match(discovery, @"private void OnWindowEvent\(IntPtr hwnd\)\s*\{(?<b>.*?)\n    \}", RegexOptions.Singleline);
        Assert.True(onEvent.Success, "WindowDiscoveryService.OnWindowEvent not found");
        Assert.Contains("User32.GetProcessName(hwnd)", onEvent.Groups["b"].Value);
        Assert.DoesNotContain("GetProcessById", onEvent.Groups["b"].Value);
    }
}
