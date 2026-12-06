using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using EveMultiPreview.Models;
using EveMultiPreview.Views;
using Button = System.Windows.Controls.Button;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBox = System.Windows.Controls.TextBox;

namespace EveMultiPreview.Tests;

/// <summary>Plan 4 Task 6: the first-run setup wizard in the F2 look. The steps, the size presets and what Done saves are
/// the old wizard's; only the look, the translated code-built text and the language picker (spec §10) are new. Shown
/// off-screen without focus; never ShowDialog.</summary>
public class SetupWizardTests : IDisposable
{
    private readonly TestSettings _t = new();
    public void Dispose() => _t.Dispose();

    private static T Find<T>(Window w, string name) where T : class => (T)w.FindName(name);

    private static void Click(Window w, string name) =>
        Find<Button>(w, name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void Wizard_HasItsSixSteps_AndTheirButtons() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service));
        Assert.Equal((1, Visibility.Collapsed, Visibility.Visible), (wizard.CurrentStep, Find<Button>(wizard, "BtnBack").Visibility, Find<Button>(wizard, "BtnSkip").Visibility));
        Assert.Equal("Next", Find<Button>(wizard, "BtnNext").Content);
        Assert.Equal("Step 1 of 6", Find<TextBlock>(wizard, "TxtStep").Text);
        Click(wizard, "BtnSkip");                                     // Skip skips this step, not the whole setup
        Assert.Equal(2, wizard.CurrentStep);
        Click(wizard, "BtnNext");
        Click(wizard, "BtnBack");
        Assert.Equal(2, wizard.CurrentStep);
        wizard.ShowStep(6);
        Assert.Equal(("Done", Visibility.Collapsed), (Find<Button>(wizard, "BtnNext").Content, Find<Button>(wizard, "BtnSkip").Visibility));
        Assert.Equal("Step 6 of 6", Find<TextBlock>(wizard, "TxtStep").Text);
    });

    /// <summary>The app's presets win over the reference's sample numbers.</summary>
    [Fact]
    public void SizePresets_AreTheAppsOwn() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service));
        Assert.Equal(new[] { "300,200", "200,150", "150,100" },
            new[] { "CardDual", "CardMulti", "CardFleet" }.Select(n => (string)Find<RadioButton>(wizard, n).Tag));
        Assert.All(new[] { "CardDual", "CardMulti", "CardFleet" }, n => Assert.False(Find<RadioButton>(wizard, n).IsChecked));   // 280 × 180 is no preset
        Find<RadioButton>(wizard, "CardMulti").IsChecked = true;
        Assert.Equal("Selected: 200 × 150", Find<TextBlock>(wizard, "TxtSelectedSize").Text);
    });

    [Fact]
    public void ACurrentPresetSize_StartsPicked() => Sta.Run(() =>
    {
        _t.Service.Settings.ThumbnailStartLocation = new ThumbnailRect { X = 5, Y = 6, Width = 150, Height = 100 };
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service));
        Assert.True(Find<RadioButton>(wizard, "CardFleet").IsChecked);
    });

    /// <summary>Done saves exactly what the old wizard saved.</summary>
    [Fact]
    public void Done_SavesSizeHotkeysAndCycling() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service));
        Find<RadioButton>(wizard, "CardDual").IsChecked = true;
        Find<TextBox>(wizard, "TxtWizChar1").Text = "Logi";
        Find<TextBox>(wizard, "TxtWizKey1").Text = "F1";
        Find<CheckBox>(wizard, "ChkWizCharCycle").IsChecked = true;   // the default is off, so the saved flag pins something
        wizard.ShowStep(6);
        Assert.Equal("Thumbnail size: 300 × 200\nLogi → F1\nCharacter-select cycling: on (forward F11, backward F12)", Find<TextBlock>(wizard, "TxtSummary").Text);
        Click(wizard, "BtnNext");

        var s = _t.Service.Settings;
        Assert.Equal((300.0, 200.0, 20.0, 20.0), (s.ThumbnailStartLocation.Width, s.ThumbnailStartLocation.Height, s.ThumbnailStartLocation.X, s.ThumbnailStartLocation.Y));
        Assert.Equal("F1", _t.Service.CurrentProfile.Hotkeys["Logi"].Key);
        Assert.Equal((true, "F11", "F12", true), (s.CharSelectCyclingEnabled, s.CharSelectForwardHotkey, s.CharSelectBackwardHotkey, s.SetupCompleted));
        Assert.False(wizard.IsVisible);
    });

    /// <summary>Spec §10: the language picker in step 1 makes the same choice as App › General › Language.</summary>
    [Fact]
    public void LanguagePicker_SetsTheLanguage() => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog("en"));
        var wizard = h.Show(new SetupWizard(_t.Service));
        var picker = Find<ComboBox>(wizard, "CmbLanguage");
        Assert.Equal(10, picker.Items.Count);                         // Automatic, then the nine languages
        Assert.Equal(0, picker.SelectedIndex);                        // a new player: Automatic (Windows language)
        picker.SelectedItem = picker.Items.OfType<ComboBoxItem>().Single(i => (string)i.Tag == "de");
        Assert.Equal("de", _t.Service.Settings.Language);
    });

    /// <summary>Review Focus 5: the old wizard wrote English over its translated buttons and summary.</summary>
    [Fact]
    public void CodeBuiltText_IsTranslated() => Sta.Run(() =>
    {
        var de = SurfaceHarness.Catalog("de");
        using var h = new SurfaceHarness(de);
        var wizard = h.Show(new SetupWizard(_t.Service));
        Assert.Equal(de["L.Wiz.Next"], Find<Button>(wizard, "BtnNext").Content);
        Assert.Equal(string.Format(de["L.Wiz.StepFmt"], 1, 6), Find<TextBlock>(wizard, "TxtStep").Text);
        wizard.ShowStep(6);
        Assert.Equal(de["L.Wiz.Done"], Find<Button>(wizard, "BtnNext").Content);
        Assert.StartsWith(string.Format(de["L.Wiz.SumSize"], 280, 180), Find<TextBlock>(wizard, "TxtSummary").Text);
    });

    /// <summary>Compare snapshots/phase2-wizard-en-step2.png with the reference's setup dialog.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("pseudo")]
    [InlineData("de")]
    [InlineData("ja")]
    public void EveryStep_FitsInEveryLanguage(string lang) => Sta.Run(() =>
    {
        using var h = new SurfaceHarness(SurfaceHarness.Catalog(lang), lang is "ja" or "zh" or "ko" ? lang : null);
        var wizard = h.Show(new SetupWizard(_t.Service));
        var problems = new List<string>();
        for (int step = 1; step <= SetupWizard.StepCount; step++)
        {
            wizard.ShowStep(step);
            wizard.UpdateLayout();
            problems.AddRange(SurfaceHarness.CutOff(wizard).Concat(SurfaceHarness.RawKeys(wizard)).Select(p => $"step {step}: {p}"));
            if (lang is "en" or "pseudo") Snapshot.Save((FrameworkElement)wizard.Content, $"phase2-wizard-{lang}-step{step}");
        }
        Assert.True(problems.Count == 0, string.Join(" | ", problems));
    });

    /// <summary>L.Wiz.HkSub names the ⌨ capture button, which still shows that symbol.</summary>
    [Fact]
    public void WizardStrings_HaveNoEmoji() =>
        Assert.True(SurfaceHarness.SymbolsIn("L.Wiz.", "L.Wiz.HkSub").Count == 0, string.Join(", ", SurfaceHarness.SymbolsIn("L.Wiz.", "L.Wiz.HkSub")));
}
