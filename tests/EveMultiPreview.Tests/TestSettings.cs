using System.Collections.Generic;
using EveMultiPreview.Services;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public sealed class FakeTimer : IDebounceTimer
{
    private Action? _pending;
    public void Restart(Action onElapsed) => _pending = onElapsed;
    public void Stop() => _pending = null;
    public void Elapse() { var a = _pending; _pending = null; a?.Invoke(); }
    public bool Armed => _pending != null;
}

public sealed class FakeHost : ISettingsHost
{
    public List<string> Toasts { get; } = new();
    public List<string> Confirms { get; } = new();
    /// <summary>The body of each Confirm / ConfirmChoice, parallel to <see cref="Confirms"/>.</summary>
    public List<string> ConfirmBodies { get; } = new();
    public List<(string Page, string? Item)> Navigations { get; } = new();
    public int Reloads { get; private set; }
    public bool ConfirmAnswer { get; set; } = true;
    public string? FolderAnswer { get; set; }
    public string? FileAnswer { get; set; }
    public string? SaveFileAnswer { get; set; }
    public string? ColorAnswer { get; set; }
    public string? HotkeyAnswer { get; set; }

    public void Navigate(string pageId, string? itemId = null) => Navigations.Add((pageId, itemId));
    public void Toast(string text) => Toasts.Add(text);
    /// <summary>Answers for the next Confirm calls, in order; ConfirmAnswer once it is empty.</summary>
    public Queue<bool> ConfirmAnswers { get; } = new();
    /// <summary>The safe answer each Confirm asked for (IDEAS P92), parallel to <see cref="Confirms"/> (ConfirmChoice questions are not in it).</summary>
    public List<SafeAnswer> ConfirmSafe { get; } = new();
    public bool Confirm(string title, string body, SafeAnswer safe = SafeAnswer.Cancel) { Confirms.Add(title); ConfirmBodies.Add(body); ConfirmSafe.Add(safe); return ConfirmAnswers.Count > 0 ? ConfirmAnswers.Dequeue() : ConfirmAnswer; }
    public string? PickFolder(string? initial) => FolderAnswer;
    public string? PickFile(string? initial, string filter) => FileAnswer;
    /// <summary>The file name each save dialog was offered (IDEAS P18: it must not carry a hidden name).</summary>
    public List<string> SaveDefaults { get; } = new();
    public string? PickSaveFile(string defaultName, string filter) { SaveDefaults.Add(defaultName); return SaveFileAnswer; }
    public string? PickColor(string? initial) => ColorAnswer;
    /// <summary>Every id the code asked to capture a hotkey for, in order.</summary>
    public List<string> Captures { get; } = new();
    public string? CaptureHotkey(string settingId, string? current) { Captures.Add(settingId); return HotkeyAnswer; }
    public string? CharacterAnswer { get; set; }
    public string? PickCharacter(string title, IReadOnlyList<string> names) => CharacterAnswer;
    public bool? ChoiceAnswer { get; set; }
    /// <summary>The two labelled buttons of each ConfirmChoice, in order.</summary>
    public List<(string Yes, string No)> ChoiceButtons { get; } = new();
    /// <summary>What happens while a ConfirmChoice question is open and not answered yet: the real dialog is modal
    /// to its window only, and the settings can change under it (a timer, another window).</summary>
    public Action? WhileAsked { get; set; }
    /// <summary>Answers for the next ConfirmChoice calls, in order; ChoiceAnswer once it is empty.</summary>
    public Queue<bool?> ChoiceAnswers { get; } = new();
    /// <summary>The safe answer each ConfirmChoice asked for (IDEAS P92), parallel to <see cref="ChoiceButtons"/>.</summary>
    public List<SafeAnswer> ChoiceSafe { get; } = new();
    public bool? ConfirmChoice(string title, string body, string yesLabel, string noLabel, SafeAnswer safe = SafeAnswer.Cancel)
    {
        Confirms.Add(title);
        ConfirmBodies.Add(body);
        ChoiceButtons.Add((yesLabel, noLabel));
        ChoiceSafe.Add(safe);
        WhileAsked?.Invoke();
        return ChoiceAnswers.Count > 0 ? ChoiceAnswers.Dequeue() : ChoiceAnswer;
    }
    public void Reload() => Reloads++;
    public string? TextAnswer { get; set; }
    /// <summary>Answers for the next AskText calls, in order; TextAnswer once it is empty.</summary>
    public Queue<string?> TextAnswers { get; } = new();
    public string? AskText(string title, string prompt, string initial) => TextAnswers.Count > 0 ? TextAnswers.Dequeue() : TextAnswer;
    public System.Windows.Window? DialogOwner => null;
}

/// <summary>A loaded SettingsService in a temp folder plus an applier on a fake timer.
/// Calls records "save", "thumbnails", "opacity", "crops" and "applied" in order.</summary>
public sealed class TestSettings : IDisposable
{
    public TempDir Dir { get; } = new();
    public SettingsService Service { get; }
    public FakeTimer Timer { get; } = new();
    public List<string> Calls { get; } = new();
    public SettingsApplier Applier { get; }
    public FakeHost Host { get; } = new();
    public SettingsContext Ctx { get; }

    public TestSettings()
    {
        LegacyConfigGuard.ThrowIfPresent();
        Service = new SettingsService(Dir.File("EVE MultiPreview.json"));
        Service.Load();
        Applier = new SettingsApplier(
            save: () => { Calls.Add("save"); Service.Save(); },
            reapplyThumbnails: () => Calls.Add("thumbnails"),
            reapplyOpacity: () => Calls.Add("opacity"),
            refreshCrops: () => Calls.Add("crops"),
            timer: Timer);
        Applier.Applied += () => Calls.Add("applied");
        Ctx = new SettingsContext(Service, Applier, new AppServices(), Host);
    }

    public void Dispose() => Dir.Dispose();
}
