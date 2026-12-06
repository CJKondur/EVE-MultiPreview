using System.IO;
using System.Runtime.CompilerServices;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Points the settings folder at a temp folder for the whole test run, so ErrorLog.Shared (which
/// SettingsService.LogError and App.LogError write through) never writes beside the test host or into the real
/// %APPDATA%. A test that calls AppPaths.Use puts this value back.</summary>
internal static class TestRunSetup
{
    [ModuleInitializer]
    internal static void Init()
    {
        var dir = Path.Combine(Path.GetTempPath(), "emp-tests-run-" + Guid.NewGuid().ToString("N"));
        AppPaths.Use(dir);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(dir, true); } catch { } };
    }
}
