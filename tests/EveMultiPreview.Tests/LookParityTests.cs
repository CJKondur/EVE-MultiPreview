using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;
using Size = System.Windows.Size;

namespace EveMultiPreview.Tests;

/// <summary>Runs only when EMP_PARITY_DIR names a folder: then it is no test of the suite but the parity pass of the UI
/// styles plan S1, which must keep today's look pixel for pixel (spec §2, criterion 5).</summary>
public sealed class ParityFactAttribute : FactAttribute
{
    public ParityFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("EMP_PARITY_DIR")))
            Skip = "set EMP_PARITY_DIR (and EMP_PARITY_BEFORE to compare) to run the look-parity pass";
    }
}

/// <summary>The parity pass of plan S1. Every page of the settings window, every card shown, in English at 1240 px, and
/// 13 surfaces around it, saved as PNGs into EMP_PARITY_DIR. With EMP_PARITY_BEFORE naming the folder of an earlier pass,
/// each picture is compared with the one of the same name there, and the test fails naming every picture that differs,
/// how many pixels differ and where; a picture of the difference (red where they differ) is saved beside it. Settings,
/// the settings folder the pages show and the EVE folder live at fixed paths under %TEMP%, so no random folder name
/// reaches a page's text, and two passes of the same code agree to the pixel (measured).</summary>
public class LookParityTests
{
    [ParityFact]
    public void EveryPage_LooksAsBefore() => Sta.Run(() =>
    {
        var output = Environment.GetEnvironmentVariable("EMP_PARITY_DIR")!;
        var before = Environment.GetEnvironmentVariable("EMP_PARITY_BEFORE");
        Directory.CreateDirectory(output);
        using var look = ParityLook();
        var root = Path.Combine(Path.GetTempPath(), "emp-s1-parity");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        var settingsDir = Directory.CreateDirectory(Path.Combine(root, "settings")).FullName;
        var eve = Directory.CreateDirectory(Path.Combine(root, "eve")).FullName;
        LegacyConfigGuard.ThrowIfPresent();
        var differences = new List<string>();
        var runFolder = AppPaths.ConfigDir;   // the test run's own folder has a random name, and two pages show it
        AppPaths.Use(settingsDir);
        try
        {
            var service = new SettingsService(Path.Combine(settingsDir, "EVE MultiPreview.json"));
            service.Load();
            ShellHarness.ShowEverything(service.Settings, eve, service.ConfigDirectory);
            using var h = new ShellHarness(service, ShellHarness.English(), width: 1240);
            foreach (var id in SettingsRegistry.Pages.Select(p => p.Id).Append(CharacterPage.IdFor("Logi")))
            {
                h.Open(id, pumpMs: 400);   // long enough for a Fluent slider thumb to finish moving
                var name = "page-" + id.Replace('/', '-');
                var saved = Path.Combine(output, name + ".png");
                Write(FullPage(h.Root), saved);
                // Both sides as read back from their files: a PNG keeps a half-transparent pixel un-premultiplied, so the
                // picture in memory and the same picture read back differ (measured).
                if (before != null && Compare(Path.Combine(before, name + ".png"), saved, Path.Combine(output, name + ".diff.png")) is { } difference)
                    differences.Add(name + ": " + difference);
            }
        }
        finally { AppPaths.Use(runFolder); }
        Directory.Delete(root, true);
        Assert.True(differences.Count == 0, string.Join(" | ", differences));
    });

    /// <summary>EMP_PARITY_LOOK names the look the pass draws in (plan S2 Task 15): the owner's sheet of Classic, and the
    /// "before" of a later plan that must keep a look as it is. Unset: Windows 11, as in S1. A name that is no look fails
    /// the pass instead of drawing the default.</summary>
    private static IDisposable? ParityLook()
    {
        var id = Environment.GetEnvironmentVariable("EMP_PARITY_LOOK");
        if (string.IsNullOrEmpty(id)) return null;
        var style = UiStyles.All.SingleOrDefault(s => s.Id == id)
            ?? throw new Xunit.Sdk.XunitException($"EMP_PARITY_LOOK: no look `{id}` (the looks: {string.Join(", ", UiStyles.All.Select(s => s.Id))})");
        return style == UiStyles.Current ? null : TestStyles.Use(style);
    }

    /// <summary>What a dialog's Fx.Dialog frame holds (Task 16): the frame itself draws nothing in Windows 11, and the
    /// test DialogsTests.TheDialogFrame_DrawsNothing_InWindows11 holds that.</summary>
    private static FrameworkElement InTheFrame(Window dialog)
    {
        var frame = Assert.IsType<System.Windows.Controls.Border>(dialog.Content);
        Assert.Same(dialog.FindResource("Fx.Dialog"), frame.Style);
        return (FrameworkElement)frame.Child;
    }

    /// <summary>The surfaces around the settings window, each as it first shows, compared the same way.</summary>
    [ParityFact]
    public void EverySurface_LooksAsBefore() => Sta.Run(() =>
    {
        var output = Environment.GetEnvironmentVariable("EMP_PARITY_DIR")!;
        var before = Environment.GetEnvironmentVariable("EMP_PARITY_BEFORE");
        Directory.CreateDirectory(output);
        using var look = ParityLook();
        var differences = new List<string>();
        void Check(string name, FrameworkElement element)
        {
            ShellHarness.WaitForEveryMiniature(element);
            element.UpdateLayout();
            var saved = Path.Combine(output, "surface-" + name + ".png");
            var bitmap = Snapshot.Render(element);
            bitmap.Freeze();
            Write(bitmap, saved);
            if (before != null && Compare(Path.Combine(before, "surface-" + name + ".png"), saved, Path.Combine(output, "surface-" + name + ".diff.png")) is { } difference)
                differences.Add(name + ": " + difference);
        }
        using var t = new TestSettings();
        using var history = new TempDir();
        using var h = new SurfaceHarness(ShellHarness.English());
        var wizard = h.Show(new Views.SetupWizard(t.Service));
        for (int step = 1; step <= Views.SetupWizard.StepCount; step++)
        {
            wizard.ShowStep(step);
            Check("wizard-" + step, (FrameworkElement)wizard.Content);
        }
        var updates = new UpdateService();
        updates.Select(new UpdateService.ReleaseInfo("1.0.0", "https://example.invalid/EVE.MultiPreview.exe", "- **New:** something", null, false));
        Check("update", InTheFrame(h.Show(new TestUpdateDialog().New(updates, specificVersion: true))));
        var wheel = h.Show(new Views.QuickSwitchWheel());
        wheel.Populate(new List<string> { "Fixture Alpha", "Fixture Bravo Two", "Fixture Delta" }, _ => "Jita");
        Check("wheel", (FrameworkElement)wheel.Content);
        Check("toast", h.Lay(Views.AlertHubVisuals.BuildToast("Fixture Alpha", "attack", System.Windows.Media.Color.FromRgb(0xFF, 0x99, 0xA4), "Jita")));
        var hub = Views.AlertHubVisuals.BuildHub();
        Views.AlertHubVisuals.SetBadge(hub, 3);
        Check("hub", h.Lay(hub.Root));
        Check("startup", InTheFrame(h.Show(new Views.StartupDialog("Fixture title", "Fixture body", new[] { "First", "Second" }))));
        Check("choice", InTheFrame(h.Show(new ChoiceDialog("Delete group", "Delete the group 'Fleet'?", "Delete everywhere", "Only this profile's keys"))));
        Check("hotkey", InTheFrame(h.Show(new HotkeyCaptureDialog("Pause hotkeys", "^F5", _ => new List<HotkeyUse>()))));
        var noon = new DateTime(2026, 10, 10, 12, 0, 0, DateTimeKind.Local).ToUniversalTime();
        using var store = new AlertHistory(history.File("History"), new ErrorLog(() => history.File("errors.txt")), () => noon);
        store.Record(AlertHistory.Entry(noon.AddMinutes(-12), "Fixture Alpha", "attack", "critical", "Jita", AlertOutcome.Shown, null, null));
        store.Record(AlertHistory.Entry(noon.AddMinutes(-50), "Fixture Bravo Two", "mine_cargo_full", "warning", "Perimeter", AlertOutcome.Muted, null, null));
        var actions = new Views.AlertHistoryActions
        {
            SwitchTo = _ => true, PickSaveFile = _ => null, Confirm = (_, _) => false, UtcNow = () => noon,
            ListSeparator = () => ",", HistoryOn = () => true, Synchronous = true,
        };
        Check("history", (FrameworkElement)h.Show(new Views.AlertHistoryWindow(store, new Models.AppSettings(), actions)).Content);
        Assert.True(differences.Count == 0, string.Join(" | ", differences));
    });

    /// <summary>The page at its full height, as ShellHarness.SaveFullPage lays it out, then the window's layout back.</summary>
    private static BitmapSource FullPage(FrameworkElement root)
    {
        var width = root.ActualWidth;
        root.Measure(new Size(width, double.PositiveInfinity));
        root.Arrange(new Rect(0, 0, width, Math.Max(root.DesiredSize.Height, root.ActualHeight)));
        var bitmap = Snapshot.Render(root);
        bitmap.Freeze();
        root.InvalidateMeasure();
        root.UpdateLayout();
        return bitmap;
    }

    private static void Write(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static BitmapSource Read(string path) =>
        new FormatConvertedBitmap(new PngBitmapDecoder(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0],
            PixelFormats.Pbgra32, null, 0);

    /// <summary>Null when the two pictures are the same; else what differs, and the difference saved as a picture.</summary>
    private static string? Compare(string beforePath, string nowPath, string diffPath)
    {
        if (!File.Exists(beforePath)) return "no picture of it in the earlier pass";
        var old = Read(beforePath);
        var now = Read(nowPath);
        if (old.PixelWidth != now.PixelWidth || old.PixelHeight != now.PixelHeight)
            return $"size {old.PixelWidth}x{old.PixelHeight} before, {now.PixelWidth}x{now.PixelHeight} now";
        int w = now.PixelWidth, hgt = now.PixelHeight, stride = w * 4;
        var a = new byte[stride * hgt];
        var b = new byte[stride * hgt];
        old.CopyPixels(a, stride, 0);
        now.CopyPixels(b, stride, 0);
        int count = 0, left = w, top = hgt, right = -1, bottom = -1;
        var diff = new byte[stride * hgt];
        for (int y = 0; y < hgt; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * stride + x * 4;
                bool same = a[i] == b[i] && a[i + 1] == b[i + 1] && a[i + 2] == b[i + 2] && a[i + 3] == b[i + 3];
                diff[i] = (byte)(same ? b[i] / 4 : 0);
                diff[i + 1] = (byte)(same ? b[i + 1] / 4 : 0);
                diff[i + 2] = (byte)(same ? b[i + 2] / 4 : 255);
                diff[i + 3] = 255;
                if (same) continue;
                count++;
                left = Math.Min(left, x); right = Math.Max(right, x);
                top = Math.Min(top, y); bottom = Math.Max(bottom, y);
            }
        if (count == 0) return null;
        Write(BitmapSource.Create(w, hgt, 96, 96, PixelFormats.Pbgra32, null, diff, stride), diffPath);
        return $"{count} pixels differ, within x {left}..{right}, y {top}..{bottom}";
    }
}
