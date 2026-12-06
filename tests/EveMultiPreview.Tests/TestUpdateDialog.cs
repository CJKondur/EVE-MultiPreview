using System.Collections.Generic;
using EveMultiPreview.Services;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>Where every update dialog of a test comes from. Its install step is a recorder, never
/// UpdateService.ApplyUpdate (which writes the updater script, starts it and ends the app), and what it reports as an
/// error goes to a list instead of the app's error log. Whatever guard in front of the install regressed, a test could
/// at worst fill these lists. UpdateDialogTests.EveryDialogATestOpens_ComesFromHere keeps it that way.</summary>
public sealed class TestUpdateDialog
{
    /// <summary>Every call of the install step: the file, and the two "anyway" answers it was given.</summary>
    public List<(string Path, bool InstallAnyway, bool AllowUnverified)> Applied { get; } = new();

    /// <summary>Every error a dialog reported.</summary>
    public List<Exception> Logged { get; } = new();

    private HandBackResult Record(string path, bool installAnyway, bool allowUnverified)
    {
        Applied.Add((path, installAnyway, allowUnverified));
        return default;
    }

    public UpdateDialog New(UpdateService service, bool specificVersion = false, Action? beforeApply = null, Action? undoBeforeApply = null,
        TimeSpan? warningPause = null) =>
        new(service, specificVersion, beforeApply, undoBeforeApply)
        {
            ApplyStep = Record,
            ErrorSink = Logged.Add,
            WarningPause = warningPause ?? TimeSpan.FromSeconds(2),
        };

    /// <summary>The dialog the startup update check opens (UpdateDialog.ForStartupCheck), with the same recorders.</summary>
    public UpdateDialog StartupCheck(UpdateService service) => UpdateDialog.ForStartupCheck(service, Record, Logged.Add);
}
