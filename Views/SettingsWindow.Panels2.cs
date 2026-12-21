using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EveMultiPreview.Models;
using EveMultiPreview.Services;
using Microsoft.Win32;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Brushes = System.Windows.Media.Brushes;
using Brush = System.Windows.Media.Brush;
using CheckBox = System.Windows.Controls.CheckBox;
using ColorConverter = System.Windows.Media.ColorConverter;
using MessageBox = System.Windows.MessageBox;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using WinForms = System.Windows.Forms;

namespace EveMultiPreview.Views;

public partial class SettingsWindow
{
    // ═══ COLORS ═══
    private void LoadColorsList()
    {
        LvColors.Items.Clear();
        foreach (var kv in S.CustomColors)
            LvColors.Items.Add(new { Character = kv.Key, ActiveBorder = kv.Value.Border, TextColor = kv.Value.Text, InactiveBorder = kv.Value.InactiveBorder });
    }

    private void OnColorChanged(object s, RoutedEventArgs e) { if (_loading) return; S.CustomColorsActive = ChkCustomColorsActive.IsChecked == true; SaveDelayed(); }

    private void OnColorRowSelected(object s, SelectionChangedEventArgs e)
    {
        if (LvColors.SelectedItem == null) return;
        var t = LvColors.SelectedItem.GetType();
        TrySetPreview(ColorPreviewActive, t.GetProperty("ActiveBorder")?.GetValue(LvColors.SelectedItem) as string);
        TrySetPreview(ColorPreviewText, t.GetProperty("TextColor")?.GetValue(LvColors.SelectedItem) as string);
        TrySetPreview(ColorPreviewInactive, t.GetProperty("InactiveBorder")?.GetValue(LvColors.SelectedItem) as string);
    }

    private static void TrySetPreview(Border b, string? hex)
    {
        try { if (hex != null) { var h = hex.Replace("0x", "#"); if (!h.StartsWith("#")) h = "#" + h; b.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h)); } }
        catch { b.Background = Brushes.Gray; }
    }

    private void OnColorAddAllActive(object s, RoutedEventArgs e)
    {
        // Seeded with the same defaults OnColorAdd falls back to, so rows appear
        // immediately and each character can then be tuned via Edit — far better
        // than opening three colour pickers per client.
        int added = AddAllActiveClients(
            EveMultiPreview.Services.LocalizationService.Str("L.Colors.Header", "Per-Character Colors"),
            n => S.CustomColors.ContainsKey(n),
            n => S.CustomColors[n] = new CustomColorEntry
            {
                Border = "0xe36a0d", Text = "0xfac57a", InactiveBorder = "0x505050"
            });
        if (added > 0) { LoadColorsList(); SaveDelayed(); }
    }

    private void OnColorAdd(object s, RoutedEventArgs e)
    {
        var name = ShowCharacterSearch("Add Custom Color");
        if (name == null) return;
        var border = PickColor() ?? "0xe36a0d";
        var text = PickColor() ?? "0xfac57a";
        var inactive = PickColor() ?? "0x505050";
        S.CustomColors[name] = new CustomColorEntry { Border = border, Text = text, InactiveBorder = inactive };
        LoadColorsList(); SaveDelayed();
    }

    private void OnColorEdit(object s, RoutedEventArgs e)
    {
        if (LvColors.SelectedItem == null) return;
        var charName = (string)LvColors.SelectedItem.GetType().GetProperty("Character")!.GetValue(LvColors.SelectedItem)!;
        if (!S.CustomColors.TryGetValue(charName, out var entry)) return;
        var border = PickColor(entry.Border) ?? entry.Border;
        var text = PickColor(entry.Text) ?? entry.Text;
        var inactive = PickColor(entry.InactiveBorder) ?? entry.InactiveBorder;
        entry.Border = border; entry.Text = text; entry.InactiveBorder = inactive;
        LoadColorsList(); SaveDelayed();
    }

    private void OnColorDelete(object s, RoutedEventArgs e)
    {
        if (LvColors.SelectedItem == null) return;
        var charName = (string)LvColors.SelectedItem.GetType().GetProperty("Character")!.GetValue(LvColors.SelectedItem)!;
        S.CustomColors.Remove(charName);
        LoadColorsList(); SaveDelayed();
    }

    // ═══ GROUPS ═══
    private void LoadGroupDropdown()
    {
        _loadingDepth++;
        CmbGroupSelect.Items.Clear();
        foreach (var g in S.ThumbnailGroups) CmbGroupSelect.Items.Add(g.Name);
        CmbGroupSelect.Items.Add("+ New Group");
        if (S.ThumbnailGroups.Count > 0) CmbGroupSelect.SelectedIndex = 0;
        else CmbGroupSelect.SelectedIndex = CmbGroupSelect.Items.Count - 1;
        _loadingDepth--;
        LoadSelectedGroup();
    }

    private void OnGroupBordersChanged(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        // Write group borders checkbox to the setting
        S.ShowAllColoredBorders = ChkShowGroupBorders.IsChecked == true;
        // Sync the Thumbnails tab checkbox
        _loadingDepth++;
        ChkShowAllBorders.IsChecked = S.ShowAllColoredBorders;
        _loadingDepth--;
        SaveDelayed();
    }

    private void OnGroupSelectChanged(object s, SelectionChangedEventArgs e) { if (!_loading) LoadSelectedGroup(); }

    private void LoadSelectedGroup()
    {
        var idx = CmbGroupSelect.SelectedIndex;
        // Filling the boxes fires OnGroupDataChanged; unguarded, it wrote the previous group's members (still in
        // TxtGroupChars) into the group just selected (RyuChaos).
        _loadingDepth++;
        try
        {
            if (idx >= 0 && idx < S.ThumbnailGroups.Count)
            {
                var g = S.ThumbnailGroups[idx];
                TxtGroupName.Text = g.Name;
                TxtGroupColor.Text = g.Color;
                TxtGroupChars.Text = string.Join("\n", g.Members);
            }
            else { TxtGroupName.Text = ""; TxtGroupColor.Text = "#4fc3f7"; TxtGroupChars.Text = ""; }
        }
        finally { _loadingDepth--; }
        UpdateGroupColorPreview();
    }

    private void OnGroupDataChanged(object s, TextChangedEventArgs e)
    {
        if (_loading) return;
        UpdateGroupColorPreview();
        // Auto-save group data to S.ThumbnailGroups
        var idx = CmbGroupSelect.SelectedIndex;
        if (idx >= 0 && idx < S.ThumbnailGroups.Count)
        {
            var chars = TxtGroupChars.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(c => c.Trim()).Where(c => c.Length > 0).ToList();
            S.ThumbnailGroups[idx].Color = TxtGroupColor.Text;
            S.ThumbnailGroups[idx].Members = chars;
            SaveDelayed();
        }
    }
    private void UpdateGroupColorPreview()
    {
        try { var h = TxtGroupColor.Text.Replace("0x", "#"); if (!h.StartsWith("#")) h = "#" + h; PreviewGroupColor.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h)); }
        catch { PreviewGroupColor.Background = Brushes.Gray; }
    }

    private void OnGroupSave(object s, RoutedEventArgs e)
    {
        var name = TxtGroupName.Text.Trim();
        if (string.IsNullOrEmpty(name)) { MessageBox.Show("Enter a group name."); return; }
        var chars = TxtGroupChars.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(c => c.Trim()).Where(c => c.Length > 0).ToList();
        var idx = CmbGroupSelect.SelectedIndex;
        // IDEAS #31: a renamed group takes its alert choices along (an "on" as an "off") and never inherits what was
        // left under its new name; a group made under a name that was free in every profile starts with none.
        var before = EveMultiPreview.Services.GroupAlertChoices.GroupNames(S);
        string? was = null;
        if (idx >= 0 && idx < S.ThumbnailGroups.Count)
        { was = S.ThumbnailGroups[idx].Name; S.ThumbnailGroups[idx].Name = name; S.ThumbnailGroups[idx].Color = TxtGroupColor.Text; S.ThumbnailGroups[idx].Members = chars; }
        else S.ThumbnailGroups.Add(new ThumbnailGroup { Name = name, Color = TxtGroupColor.Text, Members = chars });
        EveMultiPreview.Services.GroupAlertChoices.Follow(S, before, was, name);
        LoadGroupDropdown(); SaveDelayed();
    }

    private void OnGroupDelete(object s, RoutedEventArgs e)
    {
        var idx = CmbGroupSelect.SelectedIndex;
        if (idx >= 0 && idx < S.ThumbnailGroups.Count)
        {
            // IDEAS #31: once no group of any profile goes by the name, its alert choices are forgotten.
            var before = EveMultiPreview.Services.GroupAlertChoices.GroupNames(S);
            S.ThumbnailGroups.RemoveAt(idx);
            EveMultiPreview.Services.GroupAlertChoices.Follow(S, before);
            LoadGroupDropdown(); SaveDelayed();
        }
    }

    private void OnGroupAddChar(object s, RoutedEventArgs e)
    {
        var name = ShowCharacterSearch("Add Character to Group");
        if (name == null) return;
        if (!string.IsNullOrEmpty(TxtGroupChars.Text) && !TxtGroupChars.Text.EndsWith("\n")) TxtGroupChars.Text += "\n";
        TxtGroupChars.Text += name + "\n";
    }

    private void OnGroupAddAllActive(object s, RoutedEventArgs e)
    {
        // This group's members live in the text box (one per line) until Save Group,
        // so compare against — and append to — the text box, not saved state.
        var existing = TxtGroupChars.Text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(c => c.Trim())
            .Where(c => c.Length > 0)
            .ToList();

        AddAllActiveClients(
            EveMultiPreview.Services.LocalizationService.Str("L.Groups.Header", "Character Groups"),
            n => existing.Any(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)),
            n =>
            {
                if (!string.IsNullOrEmpty(TxtGroupChars.Text) && !TxtGroupChars.Text.EndsWith("\n"))
                    TxtGroupChars.Text += "\n";
                TxtGroupChars.Text += n + "\n";
                existing.Add(n);
            },
            isGroup: true);
        // No SaveDelayed here — TxtGroupChars fires OnGroupDataChanged, and the
        // group is committed by the existing Save Group button.
    }

    // ═══ ALERTS ═══
    private static readonly (string id, string label, string sevKey, string sevEmoji)[] AlertEvents = {
        ("attack","Under Attack","critical","\ud83d\udd34"), ("warp_scramble","Warp Scrambled","critical","\ud83d\udd34"),
        ("decloak","Decloaked","critical","\ud83d\udd34"), ("fleet_invite","Fleet Invite","warning","\ud83d\udfe0"),
        ("convo_request","Convo Request","warning","\ud83d\udfe0"), ("system_change","System Change","info","\ud83d\udd35"),
        ("straggler","Left Behind","warning",char.ConvertFromUtf32(0x1F7E0)),
        ("neutralized","Capacitor Neutralized","critical",char.ConvertFromUtf32(0x1F534)), ("jammed","Jammed","warning",char.ConvertFromUtf32(0x1F7E0)),
        ("dps_high","Incoming DPS High","critical",char.ConvertFromUtf32(0x1F534)), ("reps_stopped","Reps Stopped","critical",char.ConvertFromUtf32(0x1F534)),
        ("stopped_shooting","Stopped Shooting","warning",char.ConvertFromUtf32(0x1F7E0)),
        ("client_memory","Client Memory High","warning",char.ConvertFromUtf32(0x1F7E0)),
        ("client_hung","Client Not Responding","critical",char.ConvertFromUtf32(0x1F534)),
        ("client_closed","Client Closed Unexpectedly","critical",char.ConvertFromUtf32(0x1F534)),
        ("char_idle","Character Idle","warning",char.ConvertFromUtf32(0x1F7E0)),
        ("client_ready","Client Ready","info",char.ConvertFromUtf32(0x1F535)),
        ("mine_cargo_full","Mining: Cargo Full","warning","\ud83d\udfe0"), ("mine_asteroid_depleted","Mining: Depleted","info","\ud83d\udd35"),
        ("mine_crystal_broken","Mining: Crystal Broken","warning","\ud83d\udfe0"), ("mine_module_stopped","Mining: Miner Stopped","info","\ud83d\udd35"),
        ("follow_warp","Fleet Warp","warning","\ud83d\udfe0"), ("regroup","Fleet Regroup","warning","\ud83d\udfe0")
    };

    private string GetSeverityColor(string sevKey) =>
        S.SeverityColors.TryGetValue(sevKey, out var c) ? c : sevKey switch { "critical" => "#FF0000", "warning" => "#FFA500", _ => "#4A9EFF" };

    private void BuildAlertRows()
    {
        AlertEventRows.Children.Clear();
        foreach (var evt in AlertEvents)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };

            // Color swatch + picker BEFORE the event name
            var sevColor = GetSeverityColor(evt.sevKey);
            var swatchHex = S.AlertColors.TryGetValue(evt.id, out var ac) && !string.IsNullOrEmpty(ac) ? ac : sevColor;
            var swatch = new Border { Width = 16, Height = 16, Margin = new Thickness(0, 0, 4, 0), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            // Saved alert colors are stored in "0xRRGGBB" form (PickColor's output
            // format) but ColorConverter only accepts "#RRGGBB". Without the swap,
            // ConvertFromString throws on every restart, the catch silently swallows
            // it, and the swatch falls back to its default grey/black — issue #31.
            try { swatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(swatchHex.Replace("0x", "#"))); } catch { }
            row.Children.Add(swatch);
            var pickBtn = new Button { Content = "\ud83c\udfa8", Style = (Style)FindResource("IconBtn"), Margin = new Thickness(0, 0, 6, 0), Tag = evt.id };
            var capturedSwatch = swatch; var capturedId = evt.id;
            pickBtn.Click += (_, _) => { var c = PickColor(swatchHex); if (c != null) { S.AlertColors[capturedId] = c; try { capturedSwatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c.Replace("0x", "#"))); } catch { } SaveDelayed(); } };
            row.Children.Add(pickBtn);

            // Severity indicator + event name checkbox.
            // TextAlignment.Center keeps the glyph centered inside the 24-px
            // slot regardless of which emoji is rendered — without it, the
            // 🔴/🟠/🔵 emojis sit at slightly different x-offsets because
            // their glyph widths differ in the system emoji font (issue #35).
            var sevLabel = new TextBlock { Text = evt.sevEmoji, Width = 24, VerticalAlignment = VerticalAlignment.Center, FontSize = 12, TextAlignment = TextAlignment.Center };
            try { sevLabel.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(sevColor.Replace("0x", "#"))); } catch { }
            row.Children.Add(sevLabel);
            var isEnabled = SettingsUi.AlertFields.IsOn(S, evt.id);   // one rule for both windows: "Left behind" is off until switched on (IDEAS #5)
            var cb = new CheckBox { Content = evt.label, IsChecked = isEnabled, Tag = evt.id, Margin = new Thickness(0, 0, 8, 0), Width = 200 };
            cb.Foreground = (Brush)FindResource("TextPrimaryBrush");
            cb.Checked += (_, _) => { S.EnabledAlertTypes[evt.id] = true; SaveDelayed(); };
            cb.Unchecked += (_, _) => { S.EnabledAlertTypes[evt.id] = false; SaveDelayed(); };
            row.Children.Add(cb);

            // Per-event "show badge on thumbnail" toggle. Missing key = on
            // (default behavior). Lets the user keep alerts firing for an
            // event while silencing its thumbnail badge — useful for chatty
            // events like System Change. Requested by CJ.
            var badgeOn = !S.BadgeOnThumbnailAlertTypes.TryGetValue(evt.id, out var bo) || bo;
            var badgeCb = new CheckBox {
                Content = "Badge",
                IsChecked = badgeOn,
                Margin = new Thickness(0, 0, 0, 0),
                ToolTip = "Show alert count badge on thumbnail when this event fires"
            };
            badgeCb.Foreground = (Brush)FindResource("TextSecondaryBrush");
            var capturedBadgeId = evt.id;
            badgeCb.Checked += (_, _) => { S.BadgeOnThumbnailAlertTypes[capturedBadgeId] = true; SaveDelayed(); };
            badgeCb.Unchecked += (_, _) => { S.BadgeOnThumbnailAlertTypes[capturedBadgeId] = false; SaveDelayed(); };
            row.Children.Add(badgeCb);

            // Steady border instead of blinking, and how long the alert stays up (#115).
            var steadyCb = new CheckBox
            {
                Content = EveMultiPreview.Services.LocalizationService.Str("L.Alerts.Steady", "Steady"),
                IsChecked = S.AlertSolidBorder.GetValueOrDefault(evt.id),
                Margin = new Thickness(10, 0, 0, 0),
                ToolTip = EveMultiPreview.Services.LocalizationService.Str("L.Alerts.SteadyTip", "Hold the alert border steady instead of blinking"),
                Foreground = (Brush)FindResource("TextSecondaryBrush")
            };
            steadyCb.Checked += (_, _) => { S.AlertSolidBorder[capturedBadgeId] = true; SaveDelayed(); };
            steadyCb.Unchecked += (_, _) => { S.AlertSolidBorder[capturedBadgeId] = false; SaveDelayed(); };
            row.Children.Add(steadyCb);

            var durTip = EveMultiPreview.Services.LocalizationService.Str("L.Alerts.DurationTip",
                "Seconds the alert stays on the thumbnail. Empty = the default for its severity. 0 = until you switch to that client.");
            var durBox = new TextBox
            {
                Text = S.AlertDurations.TryGetValue(evt.id, out var dsec) ? dsec.ToString() : "",
                Width = 36, Margin = new Thickness(10, 0, 2, 0), ToolTip = durTip
            };
            durBox.TextChanged += (_, _) =>
            {
                if (_loading) return;
                if (string.IsNullOrWhiteSpace(durBox.Text)) S.AlertDurations.Remove(capturedBadgeId);
                else if (int.TryParse(durBox.Text, out int d) && d >= 0) S.AlertDurations[capturedBadgeId] = Math.Min(d, 3600);
                else return;
                SaveDelayed();
            };
            row.Children.Add(durBox);
            row.Children.Add(new TextBlock { Text = "s", VerticalAlignment = VerticalAlignment.Center, ToolTip = durTip,
                Foreground = (Brush)FindResource("TextSecondaryBrush") });

            AlertEventRows.Children.Add(row);
        }
        // Severity settings
        BuildSeverityRows();
    }

    private void BuildSeverityRows()
    {
        SeverityRows.Children.Clear();
        var tiers = new[] {
            (id: "critical", emoji: "\ud83d\udd34", name: "Critical", defCool: 5,  defTray: true,  defFlash: 200),
            (id: "warning",  emoji: "\ud83d\udfe0", name: "Warning",  defCool: 15, defTray: false, defFlash: 500),
            (id: "info",     emoji: "\ud83d\udd35", name: "Info",     defCool: 30, defTray: false, defFlash: 1000)
        };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        header.Children.Add(new TextBlock { Text = "Color", Width = 52, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush") });
        header.Children.Add(new TextBlock { Text = "Tier", Width = 110, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush") });
        header.Children.Add(new TextBlock { Text = "Cooldown", Width = 80, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush") });
        header.Children.Add(new TextBlock { Text = "Tray", Width = 40, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush") });
        header.Children.Add(new TextBlock { Text = "Pulse Speed", Width = 200, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("AccentBrush") });
        SeverityRows.Children.Add(header);
        foreach (var (id, emoji, name, defCool, defTray, defFlash) in tiers)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };

            // Color preview swatch + picker button
            var defColor = GetSeverityColor(id);
            var color = S.SeverityColors.TryGetValue(id, out var sc) ? sc : defColor;
            var swatch = new Border { Width = 16, Height = 16, Margin = new Thickness(0, 0, 4, 0), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            // 0x→# normalization, same root cause as issue #31 above.
            try { swatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color.Replace("0x", "#"))); } catch { }
            row.Children.Add(swatch);
            var capturedId = id;
            var capturedSwatch = swatch;
            var pickBtn = new Button { Content = "\ud83c\udfa8", Style = (Style)FindResource("IconBtn"), Margin = new Thickness(0, 0, 6, 0) };
            pickBtn.Click += (_, _) =>
            {
                var c = PickColor(color);
                if (c != null)
                {
                    S.SeverityColors[capturedId] = c;
                    try { capturedSwatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c.Replace("0x", "#"))); } catch { }
                    SaveDelayed();
                }
            };
            row.Children.Add(pickBtn);

            // Emoji + tier name in two separate TextBlocks: the emoji gets a
            // fixed-width slot with centered text alignment so 🔴/🟠/🔵 sit at
            // identical x-offsets across rows (same root cause as the alert
            // events list — issue #35). The tier name then starts at the same
            // x for every row.
            row.Children.Add(new TextBlock { Text = emoji, Width = 24, VerticalAlignment = VerticalAlignment.Center, FontSize = 13, TextAlignment = TextAlignment.Center });
            row.Children.Add(new TextBlock { Text = name, Width = 86, VerticalAlignment = VerticalAlignment.Center, FontSize = 13, Foreground = (Brush)FindResource("TextPrimaryBrush") });

            var cooldown = S.SeverityCooldowns.TryGetValue(id, out var cd) ? cd : defCool;
            var coolBox = new TextBox { Text = cooldown.ToString(), Width = 40, Margin = new Thickness(0, 0, 4, 0) };
            coolBox.TextChanged += (_, _) => { if (!_loading && int.TryParse(coolBox.Text, out int v)) { S.SeverityCooldowns[capturedId] = v; SaveDelayed(); } };
            row.Children.Add(coolBox);
            row.Children.Add(new TextBlock { Text = "sec", Width = 30, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("TextSecondaryBrush") });
            var trayOn = S.SeverityTrayNotify.TryGetValue(id, out var tn) ? tn : defTray;
            var trayCb = new CheckBox { IsChecked = trayOn };
            trayCb.Foreground = (Brush)FindResource("TextPrimaryBrush");
            trayCb.Checked += (_, _) => { S.SeverityTrayNotify[capturedId] = true; SaveDelayed(); };
            trayCb.Unchecked += (_, _) => { S.SeverityTrayNotify[capturedId] = false; SaveDelayed(); };
            row.Children.Add(trayCb);

            // Pulse-speed slider — controls how often the alert border toggles
            // on/off in milliseconds. Lower = faster pulse. Range chosen to
            // span from "very twitchy" (100ms) to "barely pulsing" (2000ms).
            // Drives FlashAlertTick's per-severity rate; defaults preserve
            // the legacy 200/500/1000 ms speeds. Requested by darkscion0 (#38).
            var flashRate = S.SeverityFlashRates.TryGetValue(id, out var fr) ? fr : defFlash;
            var flashSlider = new Slider {
                Minimum = 100, Maximum = 2000,
                Value = flashRate,
                Width = 130,
                IsSnapToTickEnabled = true,
                TickFrequency = 50,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 6, 0)
            };
            var flashLabel = new TextBlock {
                Text = $"{flashRate} ms",
                Width = 60,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("TextSecondaryBrush")
            };
            flashSlider.ValueChanged += (_, e) =>
            {
                int v = (int)e.NewValue;
                flashLabel.Text = $"{v} ms";
                if (_loading) return;
                S.SeverityFlashRates[capturedId] = v;
                SaveDelayed();
            };
            row.Children.Add(flashSlider);
            row.Children.Add(flashLabel);

            SeverityRows.Children.Add(row);
        }
    }

    private void OnAlertChanged(object s, RoutedEventArgs e) { if (_loading) return; SaveAlerts(); }
    private void OnAlertChanged(object s, TextChangedEventArgs e) { if (_loading) return; if (s is TextBox tb && tb == TxtNotLoggedInColor) UpdateColorPreview(TxtNotLoggedInColor, PreviewNotLoggedIn); SaveAlerts(); }
    private void OnAlertChanged(object s, SelectionChangedEventArgs e) { if (_loading) return; SaveAlerts(); }

    private void SaveAlerts()
    {
        S.EnableChatLogMonitoring = ChkChatLogMon.IsChecked == true;
        S.ChatLogDirectory = TxtChatLogDir.Text;
        S.EnableGameLogMonitoring = ChkGameLogMon.IsChecked == true;
        S.GameLogDirectory = TxtGameLogDir.Text;
        S.EnableUnderFireIndicator = ChkUnderFire.IsChecked == true;
        if (int.TryParse(TxtUnderFireTimeout.Text, out int uft) && uft > 0) S.UnderFireTimeoutSeconds = uft;

        S.PveMode = ChkPveMode.IsChecked == true;
        S.AlertOpacityPercent = (int)SliderAlertOpacity.Value;
        if (int.TryParse(TxtAlertBorderThickness.Text, out int abt)) S.AlertBorderThickness = Math.Clamp(abt, 0, 20);
        S.ShowAlertBadgeOnThumbnails = ChkAlertBadgeOnThumbnails.IsChecked == true;
        S.ShowAlertTextOnThumbnails = ChkAlertText.IsChecked == true;
        if (CmbAlertTextPos.SelectedItem is ComboBoxItem posItem && posItem.Tag is string pos) S.AlertTextPosition = pos;
        S.NotLoggedInIndicator = GetNotLoggedInType();
        S.NotLoggedInColor = TxtNotLoggedInColor.Text;
        SaveDelayed();
    }

    private void OnAlertOpacityChanged(object sender, System.Windows.RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtAlertOpacityValue != null)
            TxtAlertOpacityValue.Text = $"{(int)e.NewValue}%";
        if (_loading) return;
        SaveAlerts();
    }

    private void OnBrowseChatLog(object s, RoutedEventArgs e) { var d = BrowseFolder(TxtChatLogDir.Text); if (d != null) TxtChatLogDir.Text = d; }
    private void OnBrowseGameLog(object s, RoutedEventArgs e) { var d = BrowseFolder(TxtGameLogDir.Text); if (d != null) TxtGameLogDir.Text = d; }
    private void OnResetHubPosition(object s, RoutedEventArgs e) { S.AlertHubX = 0; S.AlertHubY = 0; SaveDelayed(); MessageBox.Show("Hub position reset."); }

    private string? BrowseFolder(string initial)
    {
        var dlg = new WinForms.FolderBrowserDialog { SelectedPath = initial };
        return dlg.ShowDialog() == WinForms.DialogResult.OK ? dlg.SelectedPath : null;
    }

    private void SetNotLoggedInDDL(string val)
    {
        var map = new[] { "none", "text", "border", "dim" };
        for (int i = 0; i < map.Length; i++)
            if (map[i] == val) { CmbNotLoggedIn.SelectedIndex = i; return; }
        CmbNotLoggedIn.SelectedIndex = 0;
    }

    private string GetNotLoggedInType()
    {
        var map = new[] { "none", "text", "border", "dim" };
        var idx = CmbNotLoggedIn.SelectedIndex;
        return idx >= 0 && idx < map.Length ? map[idx] : "none";
    }

    // ═══ SOUNDS ═══
    private void OnSoundChanged(object s, RoutedEventArgs e) { if (_loading) return; S.EnableAlertSounds = ChkEnableSounds.IsChecked == true; if (int.TryParse(TxtMasterVolume.Text, out int v)) S.AlertSoundVolume = Math.Clamp(v, 0, 100); SaveDelayed(); }
    private void OnSoundChanged(object s, TextChangedEventArgs e) { if (_loading) return; if (int.TryParse(TxtMasterVolume.Text, out int v)) S.AlertSoundVolume = Math.Clamp(v, 0, 100); SaveDelayed(); }

    private void BuildSoundRows()
    {
        SoundEventRows.Children.Clear();
        foreach (var evt in AlertEvents)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) };

            // Severity color indicator matching Severity Settings
            var sevColor = GetSeverityColor(evt.sevKey);
            Brush sevBrush;
            try { sevBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(sevColor.Replace("0x", "#"))); } catch { sevBrush = Brushes.Gray; }
            var swatch = new Border { Width = 16, Height = 16, Margin = new Thickness(0, 0, 4, 0), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Background = sevBrush, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(swatch);

            var label = new TextBlock { Text = evt.label, Width = 170, VerticalAlignment = VerticalAlignment.Center, Foreground = sevBrush };
            row.Children.Add(label);
            var currentFile = S.AlertSounds.TryGetValue(evt.id, out var sf) ? sf : "";
            var fileTb = new TextBox { Text = currentFile, Width = 160, Tag = evt.id };
            var capturedId = evt.id;
            fileTb.TextChanged += (_, _) => { S.AlertSounds[capturedId] = fileTb.Text; SaveDelayed(); };
            row.Children.Add(fileTb);
            var cooldown = S.SoundCooldowns.TryGetValue(evt.id, out var cd) ? cd : 5;
            var coolTb = new TextBox { Text = cooldown.ToString(), Width = 35, Margin = new Thickness(4, 0, 0, 0) };
            coolTb.TextChanged += (_, _) => { if (int.TryParse(coolTb.Text, out int cv)) { S.SoundCooldowns[capturedId] = cv; SaveDelayed(); } };
            row.Children.Add(coolTb);
            row.Children.Add(new TextBlock { Text = "s", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 4, 0), Foreground = (Brush)FindResource("TextSecondaryBrush") });
            var browseBtn = new Button { Content = "\ud83d\udcc2", Style = (Style)FindResource("IconBtn") };
            browseBtn.Click += (_, _) => { var ofd = new Microsoft.Win32.OpenFileDialog { Filter = "Audio|*.wav;*.mp3" }; if (ofd.ShowDialog() == true) fileTb.Text = ofd.FileName; };
            row.Children.Add(browseBtn);
            var playBtn = new Button { Content = "\u25b6", Style = (Style)FindResource("IconBtn"), Margin = new Thickness(2, 0, 0, 0) };
            playBtn.Click += (_, _) => { if (EveMultiPreview.Services.CustomRuleCheck.LocalSound(fileTb.Text) is { Length: > 0 } local && File.Exists(local)) try { var player = new System.Windows.Media.MediaPlayer(); player.Open(new Uri(local)); player.Play(); } catch { } };
            row.Children.Add(playBtn);
            var clearBtn = new Button { Content = "\u2715", Style = (Style)FindResource("IconBtn"), Margin = new Thickness(2, 0, 0, 0) };
            clearBtn.Click += (_, _) => { fileTb.Text = ""; };
            row.Children.Add(clearBtn);
            SoundEventRows.Children.Add(row);
        }
    }

    private void OnRefreshClientVolumes(object sender, RoutedEventArgs e) => BuildClientVolumeRows();

    private void BuildClientVolumeRows()
    {
        ClientVolumeRows.Children.Clear();

        var names = _thumbnailManager?.GetActiveCharacterNames();
        var chars = new System.Collections.Generic.List<string>();
        if (names != null)
            foreach (var n in names)
                if (!string.IsNullOrWhiteSpace(n)) chars.Add(n);
        chars.Sort(StringComparer.OrdinalIgnoreCase);

        if (chars.Count == 0)
        {
            ClientVolumeRows.Children.Add(new TextBlock
            {
                Text = "No running clients.",
                Foreground = (Brush)FindResource("TextSecondaryBrush"),
                FontStyle = FontStyles.Italic
            });
            return;
        }

        foreach (var name in chars)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(new TextBlock { Text = name, Width = 160, VerticalAlignment = VerticalAlignment.Center });

            int vol = _thumbnailManager!.GetClientVolume(name);
            var slider = new System.Windows.Controls.Slider
            {
                Minimum = 0, Maximum = 100, Width = 180, Value = vol,
                IsSnapToTickEnabled = true, TickFrequency = 5, VerticalAlignment = VerticalAlignment.Center
            };
            var lbl = new TextBlock { Text = $"{vol}%", Width = 42, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            string cap = name;
            slider.ValueChanged += (_, _) =>
            {
                int v = (int)slider.Value;
                lbl.Text = $"{v}%";
                if (_loading) return;
                _thumbnailManager?.SetClientVolume(cap, v);
            };
            row.Children.Add(slider);
            row.Children.Add(lbl);
            ClientVolumeRows.Children.Add(row);
        }
    }

    // ═══ HOTKEY CONFLICT AUDIT ═══

    private void OnRefreshHotkeyAudit(object sender, RoutedEventArgs e) => BuildHotkeyAudit();

    private void BuildHotkeyAudit()
    {
        HotkeyAuditRows.Children.Clear();
        var bindings = CollectBindings();

        if (bindings.Count == 0)
        {
            HotkeyAuditRows.Children.Add(new TextBlock
            {
                Text = "No hotkeys bound.",
                Foreground = (Brush)FindResource("TextSecondaryBrush"),
                FontStyle = FontStyles.Italic
            });
            return;
        }

        // Count normalized keys → anything used more than once is a conflict.
        var counts = new System.Collections.Generic.Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in bindings)
        {
            var k = NormalizeHotkey(b.key);
            if (k.Length == 0) continue;
            counts[k] = counts.TryGetValue(k, out var c) ? c + 1 : 1;
        }

        int conflicts = 0;
        foreach (var b in bindings)
        {
            var k = NormalizeHotkey(b.key);
            bool conflict = k.Length > 0 && counts.TryGetValue(k, out var c) && c > 1;
            if (conflict) conflicts++;

            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
            row.Children.Add(new TextBlock
            {
                Text = b.action, Width = 240,
                Foreground = conflict ? Brushes.IndianRed : (Brush)FindResource("TextPrimaryBrush")
            });
            row.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(b.key) ? "(unbound)" : b.key, Width = 140,
                Foreground = conflict ? Brushes.IndianRed : (Brush)FindResource("TextSecondaryBrush")
            });
            if (conflict)
                row.Children.Add(new TextBlock { Text = "⚠ conflict", Foreground = Brushes.IndianRed, FontWeight = FontWeights.SemiBold });
            HotkeyAuditRows.Children.Add(row);
        }

        HotkeyAuditRows.Children.Insert(0, new TextBlock
        {
            Text = conflicts == 0 ? "✅ No conflicts." : $"⚠ {conflicts} binding(s) share a key with another.",
            Foreground = conflicts == 0 ? Brushes.MediumSeaGreen : Brushes.IndianRed,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6)
        });
    }

    private static string NormalizeHotkey(string key)
        => (key ?? "").Trim().Replace(" ", "").ToLowerInvariant();

    private System.Collections.Generic.List<(string action, string key)> CollectBindings()
    {
        var list = new System.Collections.Generic.List<(string action, string key)>();
        void Add(string action, string key) { if (!string.IsNullOrWhiteSpace(key)) list.Add((action, key)); }

        // Global hotkeys
        Add("Suspend", S.SuspendHotkey);
        Add("Click-through toggle", S.ClickThroughHotkey);
        Add("Hide/Show thumbnails", S.HideShowThumbnailsHotkey);
        Add("Hide/Show primary", S.HidePrimaryHotkey);
        Add("Hide/Show secondary", S.HideSecondaryHotkey);
        Add("Hide/Show crops", S.HideShowCropsHotkey);
        Add("Profile cycle forward", S.ProfileCycleForwardHotkey);
        Add("Profile cycle backward", S.ProfileCycleBackwardHotkey);
        Add("Quick-switch wheel", S.QuickSwitchHotkey);
        Add("Lock positions", S.LockPositionsHotkey);
        Add("Global cycle forward", S.GlobalCycleForwardHotkey);
        Add("Global cycle backward", S.GlobalCycleBackwardHotkey);
        Add("Layout undo", S.UndoLayoutHotkey);
        Add("Layout redo", S.RedoLayoutHotkey);
        Add("Close all clients", S.CloseAllClientsHotkey);
        // The hotkeys of IDEAS batch 5, under the names their cards have in the new window.
        Add(EveMultiPreview.Services.LocalizationService.Str("L.S.clients.hotkeys.backToPrevious", "Back to the client before this one"), S.PreviousClientHotkey);
        Add(EveMultiPreview.Services.LocalizationService.Str("L.S.clients.hotkeys.lastAlert", "Go to the last alert"), S.GoToLastAlertHotkey);
        Add(EveMultiPreview.Services.LocalizationService.Str("L.S.alerts.sounds.dndHotkey", "Do not disturb on or off"), S.DoNotDisturbHotkey);
        Add(EveMultiPreview.Services.LocalizationService.Str("L.S.clients.hotkeys.sheet", "Show the hotkey cheat sheet"), S.HotkeySheetHotkey);
        Add(EveMultiPreview.Services.LocalizationService.Str("L.S.clients.groups.focusKey", "Focus mode on or off"), S.FocusModeHotkey);
        Add(EveMultiPreview.Services.LocalizationService.Str("L.S.clients.hotkeys.openSettings", "Open settings"), S.OpenSettingsHotkey);
        Add(EveMultiPreview.Services.LocalizationService.Str("L.S.clients.hotkeys.commandPalette", "Open the command palette"), S.CommandPaletteHotkey);

        // Per-character switch hotkeys
        foreach (var (chr, hk) in _svc.CurrentProfile.Hotkeys)
            Add($"Switch → {chr}", hk.Key ?? "");

        // Group cycle hotkeys
        foreach (var (grp, g) in _svc.CurrentProfile.HotkeyGroups)
        {
            Add($"Group '{grp}' forward", g.ForwardsHotkey);
            Add($"Group '{grp}' backward", g.BackwardsHotkey);
        }

        return list;
    }

    // ═══ VISIBILITY ═══
    // Issue #21: union currently-tracked characters with the saved visibility
    // dict so users who have never hidden anyone still see a populated list. The
    // list now holds a typed row bound to an interactive checkbox.
    private void LoadVisibilityList()
    {
        LvVisibility.Items.Clear();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<VisibilityRow>();

        if (_thumbnailManager != null)
        {
            foreach (var name in _thumbnailManager.GetActiveCharacterNames())
            {
                if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                bool hidden = S.ThumbnailVisibility.TryGetValue(name, out var v) && v != 0;
                string label = S.ThumbnailAnnotations.GetValueOrDefault(name, "");
                rows.Add(new VisibilityRow(name, hidden, label));
            }
        }
        foreach (var kv in S.ThumbnailVisibility)
        {
            if (!seen.Add(kv.Key)) continue;
            string label = S.ThumbnailAnnotations.GetValueOrDefault(kv.Key, "");
            rows.Add(new VisibilityRow(kv.Key, kv.Value != 0, label));
        }

        foreach (var row in rows.OrderBy(r => r.Character, StringComparer.OrdinalIgnoreCase))
            LvVisibility.Items.Add(row);
    }

    public class VisibilityRow
    {
        public string Character { get; set; }
        public bool Hidden { get; set; }
        public string Label { get; set; }
        public VisibilityRow(string character, bool hidden, string label)
        {
            Character = character;
            Hidden = hidden;
            Label = label;
        }
    }

    private void OnRefreshVisibility(object s, RoutedEventArgs e) => LoadVisibilityList();

    private void OnVisibilityRowToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is not System.Windows.Controls.CheckBox cb) return;
        if (cb.DataContext is not VisibilityRow row) return;

        bool hidden = cb.IsChecked == true;
        row.Hidden = hidden;
        S.ThumbnailVisibility[row.Character] = hidden ? 1 : 0;
        // Apply the visibility change directly and persist the setting — but
        // do NOT route through the SettingsWindow SaveDelayed(), which arms
        // the 1s auto-apply → ReapplySettings(). That global re-apply resized
        // every thumbnail and re-showed the just-hidden thumbnail's text
        // overlay (issues #50 / #51). A visibility toggle only needs to hide
        // one thumbnail and persist one flag.
        _thumbnailManager?.SetCharacterVisibility(row.Character, !hidden);
        _svc.SaveDelayed();
    }

    // Visibility row "Edit Label" button handler — opens LabelEditorWindow,
    // refreshes the row's Label cell after save, and persists via SaveDelayed.
    private void OnEditVisibilityLabel(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn) return;
        if (btn.DataContext is not VisibilityRow row) return;

        var editor = new LabelEditorWindow(row.Character, S, _thumbnailManager,
            onSaved: () =>
            {
                row.Label = S.ThumbnailAnnotations.GetValueOrDefault(row.Character, "");
                // Rebind the row so the Label cell's DisplayMemberBinding refreshes
                int idx = LvVisibility.Items.IndexOf(row);
                if (idx >= 0)
                {
                    LvVisibility.Items.RemoveAt(idx);
                    LvVisibility.Items.Insert(idx, row);
                }
                SaveDelayed();
            }) { Owner = this };
        editor.ShowDialog();
    }

    private void LoadSecondaryThumbnails()
    {
        LvSecondaryThumbnails.Items.Clear();
        foreach (var kv in S.SecondaryThumbnails)
            LvSecondaryThumbnails.Items.Add(new { Character = kv.Key, Enabled = kv.Value.Enabled != 0 ? "\u2714" : "", Opacity = kv.Value.Opacity });
    }

    private void OnSecThumbSelected(object s, SelectionChangedEventArgs e)
    {
        if (_loading || LvSecondaryThumbnails.SelectedItem == null) return;
        var opacity = (int)LvSecondaryThumbnails.SelectedItem.GetType().GetProperty("Opacity")!.GetValue(LvSecondaryThumbnails.SelectedItem)!;
        SliderSecOpacity.Value = opacity;
    }

    private void OnSecThumbAdd(object s, RoutedEventArgs e)
    {
        var name = ShowCharacterSearch("Add Secondary Thumbnail");
        if (name == null || S.SecondaryThumbnails.ContainsKey(name)) return;
        S.SecondaryThumbnails[name] = new SecondaryThumbnailSettings();
        LoadSecondaryThumbnails(); SaveDelayed();
        _thumbnailManager?.CreateSecondaryForCharacter(name);
    }

    private void OnSecThumbRemove(object s, RoutedEventArgs e)
    {
        if (LvSecondaryThumbnails.SelectedItem == null) return;
        var charName = (string)LvSecondaryThumbnails.SelectedItem.GetType().GetProperty("Character")!.GetValue(LvSecondaryThumbnails.SelectedItem)!;
        S.SecondaryThumbnails.Remove(charName);
        LoadSecondaryThumbnails(); SaveDelayed();
        _thumbnailManager?.DestroySecondaryForCharacter(charName);
    }

    private void OnSecThumbOpacityChanged(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || LvSecondaryThumbnails.SelectedItem == null) return;
        var charName = (string)LvSecondaryThumbnails.SelectedItem.GetType().GetProperty("Character")!.GetValue(LvSecondaryThumbnails.SelectedItem)!;
        if (S.SecondaryThumbnails.TryGetValue(charName, out var settings))
        {
            settings.Opacity = (int)SliderSecOpacity.Value;
            _loadingDepth++;
            LoadSecondaryThumbnails();
            foreach (var item in LvSecondaryThumbnails.Items)
            {
                if ((string)item.GetType().GetProperty("Character")!.GetValue(item)! == charName)
                {
                    LvSecondaryThumbnails.SelectedItem = item;
                    break;
                }
            }
            _loadingDepth--;
            SaveDelayed();
        }
    }

    // ═══ CLIENT ═══
    private void OnClientChanged(object s, RoutedEventArgs e) { if (_loading) return; SaveClient(); }
    private void OnClientChanged(object s, TextChangedEventArgs e) { if (_loading) return; SaveClient(); }

    private void SaveClient()
    {
        S.CharSelectCyclingEnabled = ChkCharSelectCycle.IsChecked == true;
        S.CharSelectForwardHotkey = TxtCharSelectFwd.Text;
        S.CharSelectBackwardHotkey = TxtCharSelectBwd.Text;
        S.MinimizeInactiveClients = ChkMinimizeInactive.IsChecked == true;
        S.AlwaysMaximize = ChkAlwaysMaximize.IsChecked == true;
        S.TrackClientPositions = ChkTrackClientPositions.IsChecked == true;
        S.ClientCoverTaskbar = ChkClientCoverTaskbar.IsChecked == true;
        S.ClientPositionMode = CmbClientPosition.SelectedIndex < 0 ? 0 : CmbClientPosition.SelectedIndex;
        if (int.TryParse(TxtClientPositionX.Text, out var cpx)) S.ClientPositionX = cpx;
        if (int.TryParse(TxtClientPositionY.Text, out var cpy)) S.ClientPositionY = cpy;
        SaveDelayed();
    }

    // Fixed client spawn position (issue #85). Toggles the X/Y row for Custom mode,
    // then persists via the shared SaveClient path.
    private void OnClientPositionModeChanged(object s, SelectionChangedEventArgs e)
    {
        UpdateClientPositionXYVisibility();
        if (_loading) return;
        SaveClient();
    }

    private void UpdateClientPositionXYVisibility()
    {
        if (PanelClientPositionXY == null || CmbClientPosition == null) return;
        PanelClientPositionXY.Visibility = CmbClientPosition.SelectedIndex == 2
            ? System.Windows.Visibility.Visible
            : System.Windows.Visibility.Collapsed;

        // Fixed slots (3) own the client rect: show the slot editor, and grey out
        // the two options the slots override (they're ignored while it's on).
        bool slots = CmbClientPosition.SelectedIndex == 3;
        if (PanelClientSlots != null)
            PanelClientSlots.Visibility = slots ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        if (ChkTrackClientPositions != null) ChkTrackClientPositions.IsEnabled = !slots;
        if (ChkAlwaysMaximize != null) ChkAlwaysMaximize.IsEnabled = !slots;
    }

    // One-click low-GPU preset (issue #85): enable the two modes that stop idle
    // clients from rendering. Setting IsChecked fires each checkbox's existing
    // persist handler (SaveClient / OnPerformanceChanged), so no extra save here.
    private void OnLowGpuPreset(object sender, RoutedEventArgs e)
    {
        ChkMinimizeInactive.IsChecked = true;         // per-profile, Clients panel
        ChkSuspendThumbsBackground.IsChecked = true;  // global, Performance panel
        System.Windows.MessageBox.Show(
            "Low-GPU mode enabled:\n\n" +
            "• Inactive clients are minimized on switch (they stop rendering)\n" +
            "• Thumbnails freeze when EVE / MultiPreview isn't focused\n\n" +
            "Tip: also set an in-game max FPS limit and enable vsync on each client.",
            "Optimize for Low GPU",
            System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Information);
    }

    private void LoadDontMinimizeList()
    {
        LvDontMinimize.Items.Clear();
        foreach (var name in _svc.CurrentProfile.DontMinimizeClients)
            LvDontMinimize.Items.Add(new { CharacterName = name });
    }

    private void OnDontMinAddAllActive(object s, RoutedEventArgs e)
    {
        var list = _svc.CurrentProfile.DontMinimizeClients;
        int added = AddAllActiveClients(
            EveMultiPreview.Services.LocalizationService.Str("L.Client.DontMinimize", "Don't Minimize Clients"),
            n => list.Any(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)),
            n => list.Add(n));
        if (added > 0) { LoadDontMinimizeList(); SaveDelayed(); }
    }

    private void OnDontMinAdd(object s, RoutedEventArgs e)
    {
        var name = ShowCharacterSearch("Add Don't Minimize");
        if (name == null) return;
        _svc.CurrentProfile.DontMinimizeClients.Add(name);
        LoadDontMinimizeList(); SaveDelayed();
    }

    private void OnDontMinDelete(object s, RoutedEventArgs e)
    {
        if (LvDontMinimize.SelectedItem == null) return;
        var charName = (string)LvDontMinimize.SelectedItem.GetType().GetProperty("CharacterName")!.GetValue(LvDontMinimize.SelectedItem)!;
        _svc.CurrentProfile.DontMinimizeClients.Remove(charName);
        LoadDontMinimizeList(); SaveDelayed();
    }

    // ═══ FPS LIMITER ═══
    private void OnShowFpsChanged(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        S.ShowRtssFps = ChkShowFps.IsChecked == true;
        SaveDelayed();
    }

    // Blank or partly-typed input ("-", "") simply leaves the stored value
    // alone rather than resetting it to 0 mid-keystroke.
    private void OnFpsOverlayLayoutChanged(object s, TextChangedEventArgs e)
    {
        if (_loading) return;
        if (int.TryParse(TxtFpsMarginX.Text, out int fmx)) S.FpsOverlayMarginX = fmx;
        if (int.TryParse(TxtFpsMarginY.Text, out int fmy)) S.FpsOverlayMarginY = fmy;
        if (int.TryParse(TxtFpsTextSize.Text, out int fts)) S.FpsOverlayTextSize = fts;
        SaveDelayed();
    }

    private void OnFpsLimiterChanged(object s, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (CmbFpsLimit.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int fps))
            S.RtssFpsLimit = fps;
        SaveDelayed();
    }

    private void SelectFpsLimit(int fps)
    {
        foreach (ComboBoxItem item in CmbFpsLimit.Items)
            if (item.Tag?.ToString() == fps.ToString()) { CmbFpsLimit.SelectedItem = item; return; }
    }

    private void DetectRtss()
    {
        var paths = new[] { @"C:\Program Files (x86)\RivaTuner Statistics Server\RTSS.exe", @"C:\Program Files\RivaTuner Statistics Server\RTSS.exe" };
        bool found = paths.Any(File.Exists);
        TxtRtssStatus.Text = found ? "\u2714 RTSS detected" : "\u26a0 RTSS not detected";
        TxtRtssStatus.Foreground = found ? Brushes.LimeGreen : Brushes.Orange;

        // Show auto-detected profile path for manual install
        var profilePath = RtssProfileService.GetProfilePath();
        if (profilePath != null)
            TxtRtssProfilePath.Text = System.IO.Path.GetDirectoryName(profilePath)!;
        else
            TxtRtssProfilePath.Text = "RTSS not detected — install RTSS first";
    }

    private void OnApplyRtssProfile(object s, RoutedEventArgs e)
    {
        int fpsLimit = 15;
        if (CmbFpsLimit.SelectedItem is System.Windows.Controls.ComboBoxItem item && item.Tag is string tag)
            int.TryParse(tag, out fpsLimit);

        var (success, message) = RtssProfileService.GenerateProfile(fpsLimit);
        MessageBox.Show(message, success ? "RTSS Profile Created" : "RTSS Error",
            MessageBoxButton.OK, success ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void OnCopyRtssProfile(object s, RoutedEventArgs e)
    {
        int fpsLimit = 15;
        if (CmbFpsLimit.SelectedItem is System.Windows.Controls.ComboBoxItem item && item.Tag is string tag)
            int.TryParse(tag, out fpsLimit);

        var content = RtssProfileService.GenerateProfileContent(fpsLimit);

        // Write to temp as the correct filename, then put the file on the clipboard
        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "EVEMultiPreview");
        System.IO.Directory.CreateDirectory(tempDir);
        var tempFile = System.IO.Path.Combine(tempDir, "exefile.exe.cfg");
        System.IO.File.WriteAllText(tempFile, content);

        var fileList = new System.Collections.Specialized.StringCollection();
        fileList.Add(tempFile);
        System.Windows.Clipboard.SetFileDropList(fileList);

        MessageBox.Show(
            $"Profile file copied to clipboard!\n\n" +
            $"Paste it into:\n{TxtRtssProfilePath.Text}\n\n" +
            $"Then restart RTSS to apply.",
            "File Copied", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnOpenRtssFolder(object s, RoutedEventArgs e)
    {
        var profilePath = RtssProfileService.GetProfilePath();
        if (profilePath == null)
        {
            MessageBox.Show("RTSS is not installed. Cannot open folder.", "RTSS Not Found",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var dir = System.IO.Path.GetDirectoryName(profilePath)!;
        if (!System.IO.Directory.Exists(dir))
        {
            // Try to create the directory without admin (may fail)
            try { System.IO.Directory.CreateDirectory(dir); }
            catch { /* ignore — user will see the parent folder */ }
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = System.IO.Directory.Exists(dir) ? dir : System.IO.Path.GetDirectoryName(dir)!,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not open folder: {ex.Message}", "Error",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ═══ STATS OVERLAY ═══
    private void OnStatsChanged(object s, RoutedEventArgs e) { if (_loading) return; SaveStats(); }
    private void OnStatsChanged(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || TxtStatFontValue == null || TxtStatOpacityValue == null) return;
        TxtStatFontValue.Text = ((int)SliderStatFont.Value).ToString();
        TxtStatOpacityValue.Text = ((int)SliderStatOpacity.Value).ToString();
        UpdateStatColorPreviews();
        SaveStats();
    }
    private void OnStatsChanged(object s, TextChangedEventArgs e) { if (_loading) return; SaveStats(); }

    private void SaveStats()
    {
        S.StatOverlayEnabled = ChkStatsOverlayEnabled.IsChecked == true;
        S.StatOverlayFontSize = (int)SliderStatFont.Value;
        S.StatOverlayOpacity = (int)SliderStatOpacity.Value;
        S.StatOverlayBgColor = TxtStatBgColor.Text;
        S.StatOverlayTextColor = TxtStatTextColor.Text;
        S.StatLoggingEnabled = ChkStatLogging.IsChecked == true;
        S.StatLogDirectory = TxtStatLogDir.Text;
        if (int.TryParse(TxtStatLogRetention.Text, out int ret)) S.StatLogRetentionDays = ret;
        SaveDelayed();
    }

    private void UpdateStatColorPreviews()
    {
        try { PreviewStatBg.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(TxtStatBgColor.Text)); } catch { }
        try { PreviewStatText.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(TxtStatTextColor.Text)); } catch { }
    }

    private void OnBrowseStatLog(object s, RoutedEventArgs e) { var d = BrowseFolder(TxtStatLogDir.Text); if (d != null) TxtStatLogDir.Text = d; }

    // ── Per-character stat toggle grid ──
    private readonly System.Collections.ObjectModel.ObservableCollection<StatCharacterRow> _statCharRows = new();

    private void LoadStatCharacters()
    {
        _statCharRows.Clear();
        var onlineChars = _thumbnailManager?.GetActiveCharacterNames()?.ToHashSet(StringComparer.OrdinalIgnoreCase)
            ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, stats) in S.PerCharacterStats)
        {
            if (!onlineChars.Contains(name)) continue;
            _statCharRows.Add(new StatCharacterRow
            {
                Name = name,
                ForcedOn = stats.ForcedOn,
                ForcedOff = stats.ForcedOff,
            });
        }
        LvStatCharacters.ItemsSource = _statCharRows;
    }

    private void OnRefreshStatCharacters(object s, RoutedEventArgs e)
    {
        if (_thumbnailManager != null)
        {
            foreach (var name in _thumbnailManager.GetActiveCharacterNames())
            {
                if (!S.PerCharacterStats.ContainsKey(name))
                {
                    S.PerCharacterStats[name] = new CharacterStatSettings();
                }
            }
        }
        LoadStatCharacters();
    }

    /// <summary>Double-click a row → open the per-character stat editor.</summary>
    private void OnStatCharRowDoubleClick(object s, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (LvStatCharacters.SelectedItem is StatCharacterRow row)
            OpenStatEditor(row);
    }

    /// <summary>Inline Edit button → open editor for this row (bypasses selection).</summary>
    private void OnStatCharEditClick(object s, RoutedEventArgs e)
    {
        if (s is FrameworkElement fe && fe.DataContext is StatCharacterRow row)
            OpenStatEditor(row);
    }

    private void OpenStatEditor(StatCharacterRow row)
    {
        // Pull the latest persisted settings for this character (or a blank = all inherit).
        if (!S.PerCharacterStats.TryGetValue(row.Name, out var current))
            current = new CharacterStatSettings();

        var dlg = new CharacterStatEditorWindow(row.Name, current, S) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            S.PerCharacterStats[row.Name] = dlg.Result;
            row.ForcedOn  = dlg.Result.ForcedOn;
            row.ForcedOff = dlg.Result.ForcedOff;
            SaveDelayed();
        }
    }

    /// <summary>Maps each Global-Defaults CheckBox to the <see cref="StatMetrics"/> bit it owns.
    /// Single source of truth for both load (bits → IsChecked) and save (IsChecked → bits).</summary>
    private (System.Windows.Controls.CheckBox Cb, StatMetrics Bit)[] StatGlobalBindings() => new[]
    {
        (ChkGmDpsOut,      StatMetrics.DpsOut),
        (ChkGmDpsIn,       StatMetrics.DpsIn),
        (ChkGmTdi,         StatMetrics.Tdi),
        (ChkGmTdo,         StatMetrics.Tdo),
        (ChkGmIncludeNpc,  StatMetrics.IncludeNpc),
        (ChkGmArps,        StatMetrics.Arps),
        (ChkGmSrps,        StatMetrics.Srps),
        (ChkGmCtps,        StatMetrics.Ctps),
        (ChkGmTaro,        StatMetrics.Taro),
        (ChkGmTari,        StatMetrics.Tari),
        (ChkGmTsro,        StatMetrics.Tsro),
        (ChkGmTsri,        StatMetrics.Tsri),
        (ChkGmOmpc,        StatMetrics.Ompc),
        (ChkGmOmph,        StatMetrics.Omph),
        (ChkGmGmpc,        StatMetrics.Gmpc),
        (ChkGmGmph,        StatMetrics.Gmph),
        (ChkGmImph,        StatMetrics.Imph),
        (ChkGmTipt,        StatMetrics.Tipt),
        (ChkGmTiph,        StatMetrics.Tiph),
        (ChkGmTips,        StatMetrics.Tips),
    };

    /// <summary>Populate the Global-Defaults checkboxes from the currently loaded <see cref="AppSettings.GlobalStatMetrics"/>.</summary>
    private void LoadStatGlobalCheckboxes()
    {
        var bits = S.GlobalStatMetrics;
        foreach (var (cb, bit) in StatGlobalBindings())
            cb.IsChecked = (bits & bit) != 0;
    }

    /// <summary>Persist the global master switches. These act as defaults — a character with
    /// no explicit per-character override inherits them.</summary>
    private void OnStatGlobalChanged(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        // A number no box here owns (the all-accounts ISK, #134) is kept as it is: it has a switch in the new window only.
        var owned = StatMetrics.None;
        foreach (var (_, bit) in StatGlobalBindings()) owned |= bit;
        var bits = S.GlobalStatMetrics & ~owned;
        foreach (var (cb, bit) in StatGlobalBindings())
            if (cb.IsChecked == true) bits |= bit;
        S.GlobalStatMetrics = bits;
        SaveDelayed();
    }

    private void OnManagerChanged(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        S.AlertHubEnabled = ChkAlertHub.IsChecked == true;
        S.AlertHubAutoHide = ChkAlertHubAutoHide?.IsChecked == true;
        S.SuppressAlertHubToastForActiveClient = ChkSuppressToastActive?.IsChecked == true;
        SaveDelayed();
    }
    private void OnManagerChanged(object s, TextChangedEventArgs e)
    {
        if (_loading) return;
        if (int.TryParse(TxtToastDuration.Text, out int d)) S.AlertToastDuration = d;
        if (TxtAlertHubAutoHideSeconds != null && int.TryParse(TxtAlertHubAutoHideSeconds.Text, out int ah) && ah > 0)
            S.AlertHubAutoHideSeconds = ah;
        SaveDelayed();
    }

    // ═══ EVE MANAGER ═══
    private Dictionary<string, string> _charNameMap = new();
    private List<(string Name, string Path, int CharCount)> _eveProfiles = new();
    private string _eveMgrMode = "profile"; // "profile", "char", or "account"
    private System.Collections.ObjectModel.ObservableCollection<ProfileItem> _srcProfiles = new();
    private System.Collections.ObjectModel.ObservableCollection<ProfileItem> _tgtProfiles = new();
    private List<CharItem> _allSrcChars = new();
    private List<CharItem> _allTgtChars = new();
    private List<CharItem> _allSrcAccounts = new();
    private List<CharItem> _allTgtAccounts = new();

    private void OnEveManagerDirChanged(object s, TextChangedEventArgs e)
    {
        if (_loading) return;
        S.EveSettingsDir = TxtEveSettingsDir.Text;
        S.EveBackupDir = TxtEveBackupDir.Text;
        SaveDelayed();
    }

    private void OnBrowseEveDir(object s, RoutedEventArgs e)
    {
        var d = BrowseFolder(TxtEveSettingsDir.Text);
        if (d != null) { TxtEveSettingsDir.Text = d; RefreshEveProfiles(); }
    }

    private void OnBrowseBackupDir(object s, RoutedEventArgs e)
    {
        var d = BrowseFolder(TxtEveBackupDir.Text);
        if (d != null) TxtEveBackupDir.Text = d;
    }

    private void OnResetBackupDir(object s, RoutedEventArgs e)
    {
        var defaultDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CCP", "EVE", "EVEMPBackups");
        TxtEveBackupDir.Text = defaultDir;
    }

    private void OnAutoDetectEveDir(object s, RoutedEventArgs e)
    {
        var dir = EveManagerService.FindEveDir();
        if (!string.IsNullOrEmpty(dir))
        {
            TxtEveSettingsDir.Text = dir;
            RefreshEveProfiles();
        }
        else
        {
            MessageBox.Show("Could not auto-detect EVE settings directory.\nLookup path: %LOCALAPPDATA%\\CCP\\EVE", "Auto-Detect");
        }
    }

    // ── MODE TOGGLE ──
    private void OnEveMgrProfileMode(object s, RoutedEventArgs e) => SetEveMgrMode("profile");
    private void OnEveMgrCharMode(object s, RoutedEventArgs e) => SetEveMgrMode("char");
    private void OnEveMgrAccountMode(object s, RoutedEventArgs e) => SetEveMgrMode("account");

    private void SetEveMgrMode(string mode)
    {
        _eveMgrMode = mode;
        EveMgrProfileGroup.Visibility = mode == "profile" ? Visibility.Visible : Visibility.Collapsed;
        EveMgrCharGroup.Visibility = mode == "char" ? Visibility.Visible : Visibility.Collapsed;
        EveMgrAccountGroup.Visibility = mode == "account" ? Visibility.Visible : Visibility.Collapsed;

        var activeBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4a9eff"));
        var activeFg = new SolidColorBrush(Colors.White);
        var normalBg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#e0e0e0"));
        var normalFg = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1a1a2e"));

        BtnProfileCopyMode.Background = mode == "profile" ? activeBg : normalBg;
        BtnProfileCopyMode.Foreground = mode == "profile" ? activeFg : normalFg;
        BtnCharCopyMode.Background = mode == "char" ? activeBg : normalBg;
        BtnCharCopyMode.Foreground = mode == "char" ? activeFg : normalFg;
        BtnAccountCopyMode.Background = mode == "account" ? activeBg : normalBg;
        BtnAccountCopyMode.Foreground = mode == "account" ? activeFg : normalFg;

        if (mode == "char" && _eveProfiles.Count > 0)
        {
            PopulateCharCopyDropdowns();
        }
        else if (mode == "account" && _eveProfiles.Count > 0)
        {
            PopulateAccountCopyDropdowns();
        }
    }

    // ── PROFILE COPY MODE ──
    private void OnRefreshProfiles(object s, RoutedEventArgs e) => RefreshEveProfiles();

    private void RefreshEveProfiles()
    {
        LvEveMgrSource.ItemsSource = null;
        LvEveMgrTarget.ItemsSource = null;

        var eveDir = EveManagerService.FindEveDir(S.EveSettingsDir);
        if (string.IsNullOrEmpty(eveDir)) return;

        _eveProfiles = EveManagerService.ListProfiles(eveDir);

        // Populate both lists with data-bound ProfileItem collections
        _srcProfiles = new(EveProfileItems());
        _tgtProfiles = new(EveProfileItems());
        LvEveMgrSource.ItemsSource = _srcProfiles;
        LvEveMgrTarget.ItemsSource = _tgtProfiles;

        TxtEveMgrStatus.Text = EveManagerService.IsEveRunning()
            ? "\u26a0 EVE is running \u2014 close clients before copying"
            : $"\u2713 EVE is not running \u00b7 Found {_eveProfiles.Count} profile(s)";

        // Rebuild the Char/Account dropdowns against the freshly-scanned profile
        // list. Without this, Refresh updated only the profile-copy lists while the
        // Char/Account source/target dropdowns stayed empty or stale \u2014 so they
        // showed nothing until a full restart, and their SelectedIndex pointed into
        // a different _eveProfiles than the copy read, resolving to the wrong
        // profile path and reporting "0 files copied". Repopulating re-selects and
        // re-loads the character lists from the current paths.
        PopulateCharCopyDropdowns();
        PopulateAccountCopyDropdowns();
    }

    private List<ProfileItem> EveProfileItems()
    {
        return _eveProfiles.Select(p => new ProfileItem
        {
            Name = p.Name, Path = p.Path, CharCount = p.CharCount
        }).ToList();
    }

    private void OnBackupCheckedTargets(object s, RoutedEventArgs e)
    {
        var checkedTargets = GetCheckedTargets();
        if (checkedTargets.Count == 0)
        {
            MessageBox.Show("Check at least one target profile to back up.", "EVE Manager \u2014 Backup");
            return;
        }

        var backupRoot = GetBackupRoot();
        int backed = 0;
        foreach (var target in checkedTargets)
        {
            var result = EveManagerService.BackupProfile(target.Path, backupRoot);
            if (!string.IsNullOrEmpty(result)) backed++;
        }

        MessageBox.Show($"Backed up {backed} profile(s) to:\n{backupRoot}", "Backup Complete");
    }

    private void OnCopyToCheckedTargets(object s, RoutedEventArgs e)
    {
        var src = GetCheckedSource();
        if (src == null)
        {
            MessageBox.Show("Check a source profile first.", "EVE Manager \u2014 Copy");
            return;
        }

        var checkedTargets = GetCheckedTargets();
        if (checkedTargets.Count == 0)
        {
            MessageBox.Show("Check at least one target profile.", "EVE Manager \u2014 Copy");
            return;
        }

        var srcVal = src.Value;
        checkedTargets = checkedTargets.Where(t => t.Path != srcVal.Path).ToList();
        if (checkedTargets.Count == 0)
        {
            MessageBox.Show("Source and target are the same profile.", "EVE Manager \u2014 Copy");
            return;
        }

        if (EveManagerService.IsEveRunning())
        {
            if (MessageBox.Show("EVE is running. Copying while running may corrupt settings. Continue?",
                "Warning", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        }

        var targetNames = string.Join("\n", checkedTargets.Select(t => $"  \u2022 {t.Name}"));
        if (MessageBox.Show($"Copy ALL settings from:\n  {srcVal.Name}\n\nTo:\n{targetNames}\n\nContinue?",
            "EVE Manager \u2014 Confirm Copy", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        var backupRoot = GetBackupRoot();
        int total = 0;
        foreach (var target in checkedTargets)
        {
            EveManagerService.BackupProfile(target.Path, backupRoot);
            var count = EveManagerService.CopyProfile(srcVal.Path, target.Path);
            if (count >= 0) total += count;
        }

        TxtEveMgrStatus.Text = $"Copied {total} file(s) to {checkedTargets.Count} profile(s).";
        MessageBox.Show($"Copied {total} file(s) to {checkedTargets.Count} target profile(s).", "Copy Complete");
        RefreshEveProfiles();
    }

    private (string Name, string Path, int CharCount)? GetCheckedSource()
    {
        var item = _srcProfiles.FirstOrDefault(p => p.IsChecked);
        return item != null ? (item.Name, item.Path, item.CharCount) : null;
    }

    private List<(string Name, string Path, int CharCount)> GetCheckedTargets()
    {
        return _tgtProfiles.Where(p => p.IsChecked)
            .Select(p => (p.Name, p.Path, p.CharCount)).ToList();
    }

    private string GetBackupRoot()
    {
        if (!string.IsNullOrEmpty(S.EveBackupDir)) return S.EveBackupDir;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CCP", "EVE", "EVEMPBackups");
    }

    // ── CHAR COPY MODE ──
    private void PopulateCharCopyDropdowns()
    {
        CmbCharSrcProfile.Items.Clear();
        CmbCharTgtProfile.Items.Clear();
        foreach (var p in _eveProfiles)
        {
            CmbCharSrcProfile.Items.Add(p.Name);
            CmbCharTgtProfile.Items.Add(p.Name);
        }
        if (_eveProfiles.Count > 0)
        {
            CmbCharSrcProfile.SelectedIndex = 0;
            CmbCharTgtProfile.SelectedIndex = _eveProfiles.Count > 1 ? 1 : 0;
        }
    }

    private void OnCharSrcProfileChanged(object s, SelectionChangedEventArgs e)
    {
        var idx = CmbCharSrcProfile.SelectedIndex;
        if (idx < 0 || idx >= _eveProfiles.Count) return;
        var chars = EveManagerService.ListCharacters(_eveProfiles[idx].Path, _charNameMap);
        _allSrcChars = chars.Select(c => new CharItem { Id = c.Id, Label = c.Label, CharName = c.CharName }).ToList();
        // Source is copy-FROM: exactly one char makes sense (#91). Enforce single-select —
        // checking one unchecks the rest, so the UI can't offer an ambiguous multi-source.
        foreach (var c in _allSrcChars) c.PropertyChanged += OnSrcCharChecked;
        TxtCharSrcSearch.Text = "";
        LvCharSrcChars.ItemsSource = _allSrcChars;
    }

    private bool _suppressSrcCheck;
    private void OnSrcCharChecked(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_suppressSrcCheck || e.PropertyName != nameof(CharItem.IsChecked)) return;
        if (sender is not CharItem changed || !changed.IsChecked) return;
        _suppressSrcCheck = true;
        foreach (var c in _allSrcChars)
            if (!ReferenceEquals(c, changed) && c.IsChecked) c.IsChecked = false;
        _suppressSrcCheck = false;
    }

    private void OnCharTgtProfileChanged(object s, SelectionChangedEventArgs e)
    {
        var idx = CmbCharTgtProfile.SelectedIndex;
        if (idx < 0 || idx >= _eveProfiles.Count) return;
        var chars = EveManagerService.ListCharacters(_eveProfiles[idx].Path, _charNameMap);
        _allTgtChars = chars.Select(c => new CharItem { Id = c.Id, Label = c.Label, CharName = c.CharName }).ToList();
        TxtCharTgtSearch.Text = "";
        LvCharTgtChars.ItemsSource = _allTgtChars;
    }

    private void OnCharSrcSearchChanged(object s, TextChangedEventArgs e)
    {
        var filter = TxtCharSrcSearch.Text.Trim();
        if (string.IsNullOrEmpty(filter))
            LvCharSrcChars.ItemsSource = _allSrcChars;
        else
            LvCharSrcChars.ItemsSource = _allSrcChars.Where(c =>
                c.Label.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                c.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void OnCharTgtSearchChanged(object s, TextChangedEventArgs e)
    {
        var filter = TxtCharTgtSearch.Text.Trim();
        if (string.IsNullOrEmpty(filter))
            LvCharTgtChars.ItemsSource = _allTgtChars;
        else
            LvCharTgtChars.ItemsSource = _allTgtChars.Where(c =>
                c.Label.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                c.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void OnCharCopyExecute(object s, RoutedEventArgs e)
    {
        var srcProfIdx = CmbCharSrcProfile.SelectedIndex;
        if (srcProfIdx < 0 || srcProfIdx >= _eveProfiles.Count)
        { MessageBox.Show("Select a source profile.", "EVE Manager \u2014 Char Copy"); return; }

        var srcCharItem = _allSrcChars.FirstOrDefault(c => c.IsChecked);
        if (srcCharItem == null)
        { MessageBox.Show("Check a source character.", "EVE Manager \u2014 Char Copy"); return; }

        string srcCharId = srcCharItem.Id;

        var tgtProfIdx = CmbCharTgtProfile.SelectedIndex;
        if (tgtProfIdx < 0 || tgtProfIdx >= _eveProfiles.Count)
        { MessageBox.Show("Select a target profile.", "EVE Manager \u2014 Char Copy"); return; }

        var srcProfile = _eveProfiles[srcProfIdx];
        var tgtProfile = _eveProfiles[tgtProfIdx];
        var copyAll = ChkCopyAllChars.IsChecked == true;
        var backupRoot = GetBackupRoot();

        if (copyAll)
        {
            var tgtChars = EveManagerService.ListCharacters(tgtProfile.Path, _charNameMap);
            if (tgtChars.Count == 0)
            { MessageBox.Show("No characters in target profile.", "EVE Manager \u2014 Char Copy"); return; }

            if (MessageBox.Show($"Copy settings from char {srcCharId} to ALL {tgtChars.Count} character(s) in '{tgtProfile.Name}'?",
                "Confirm Char Copy", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            int total = 0;
            foreach (var tc in tgtChars)
            {
                var cnt = EveManagerService.CopyCharacterSettings(srcProfile.Path, srcCharId, tgtProfile.Path, tc.Id, backupRoot);
                if (cnt >= 0) total += cnt;
            }
            MessageBox.Show($"Copied {total} file(s) to {tgtChars.Count} character(s).", "Char Copy Complete");
        }
        else
        {
            // Copy to EVERY checked target, not just the first (#91). The target pane
            // is a multi-select checkbox list, so honour every ticked character.
            var tgtCharItems = _allTgtChars.Where(c => c.IsChecked).ToList();
            if (tgtCharItems.Count == 0)
            { MessageBox.Show("Check a target character (or check 'Copy to ALL').", "EVE Manager \u2014 Char Copy"); return; }

            string targetList = string.Join("\n", tgtCharItems.Select(t => $"  \u2192 {t.Id} ({tgtProfile.Name})"));
            if (MessageBox.Show($"Copy char settings from {srcCharId} ({srcProfile.Name}) to {tgtCharItems.Count} character(s):\n{targetList}\n\nContinue?",
                "Confirm Char Copy", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            int total = 0, ok = 0;
            foreach (var t in tgtCharItems)
            {
                var count = EveManagerService.CopyCharacterSettings(srcProfile.Path, srcCharId, tgtProfile.Path, t.Id, backupRoot);
                if (count >= 0) { total += count; ok++; }
            }
            MessageBox.Show(ok > 0 ? $"Copied {total} file(s) to {ok} character(s)." : "Copy failed.", "Char Copy");
        }
    }

    private static string GetCharId(object item)
    {
        var prop = item.GetType().GetProperty("Id");
        return prop?.GetValue(item)?.ToString() ?? "";
    }

    // ── ACCOUNT COPY MODE ──
    // Copies core_user_<id>.dat — the per-account ESC settings (display,
    // video, audio, keybinds). Mirrors Char Copy but with no name resolution
    // (ESI has no user-id endpoint), so accounts are labelled by raw id.
    private void PopulateAccountCopyDropdowns()
    {
        CmbAcctSrcProfile.Items.Clear();
        CmbAcctTgtProfile.Items.Clear();
        foreach (var p in _eveProfiles)
        {
            CmbAcctSrcProfile.Items.Add(p.Name);
            CmbAcctTgtProfile.Items.Add(p.Name);
        }
        if (_eveProfiles.Count > 0)
        {
            CmbAcctSrcProfile.SelectedIndex = 0;
            CmbAcctTgtProfile.SelectedIndex = _eveProfiles.Count > 1 ? 1 : 0;
        }
    }

    /// <summary>Builds a human-recognisable label for an EVE account id.
    /// Priority: user-assigned label → auto-learned character names → raw id.
    /// The character names come from the accounts Detect Account linked,
    /// resolved through the same name map Char Copy uses.</summary>
    private string AccountLabel(string accountId)
    {
        if (S.AccountLabels.TryGetValue(accountId, out var manual) && !string.IsNullOrWhiteSpace(manual))
            return $"{manual} (Acct {accountId})";

        if (S.AccountCharacterMap.TryGetValue(accountId, out var charIds) && charIds.Count > 0)
        {
            var names = charIds
                .Select(cid => _charNameMap.TryGetValue(cid, out var n) && !string.IsNullOrEmpty(n) ? n : null)
                .Where(n => n != null)
                .Cast<string>()
                .ToList();
            if (names.Count > 0)
            {
                var shown = string.Join(", ", names.Take(3));
                if (names.Count > 3) shown += $" +{names.Count - 3}";
                return $"{shown} (Acct {accountId})";
            }
        }
        return $"Account {accountId}";
    }

    private void OnAcctSrcProfileChanged(object s, SelectionChangedEventArgs e)
    {
        var idx = CmbAcctSrcProfile.SelectedIndex;
        if (idx < 0 || idx >= _eveProfiles.Count) return;
        var accts = EveManagerService.ListAccounts(_eveProfiles[idx].Path);
        _allSrcAccounts = accts.Select(a => new CharItem { Id = a.Id, Label = AccountLabel(a.Id) }).ToList();
        TxtAcctSrcSearch.Text = "";
        LvAcctSrcAccounts.ItemsSource = _allSrcAccounts;
    }

    private void OnAcctTgtProfileChanged(object s, SelectionChangedEventArgs e)
    {
        var idx = CmbAcctTgtProfile.SelectedIndex;
        if (idx < 0 || idx >= _eveProfiles.Count) return;
        var accts = EveManagerService.ListAccounts(_eveProfiles[idx].Path);
        _allTgtAccounts = accts.Select(a => new CharItem { Id = a.Id, Label = AccountLabel(a.Id) }).ToList();
        TxtAcctTgtSearch.Text = "";
        LvAcctTgtAccounts.ItemsSource = _allTgtAccounts;
    }

    /// <summary>Guided account-detection wizard (issue #46). Walks the user
    /// through logging in one character at a time so each can be matched to
    /// its account from the freshly-written .dat timestamps — reliable, unlike
    /// the passive watcher which mis-paired when multiple accounts were logged
    /// in at once.</summary>
    private void OnAcctDetectWizard(object s, RoutedEventArgs e)
    {
        var eveDir = EveManagerService.FindEveDir(S.EveSettingsDir);
        if (string.IsNullOrEmpty(eveDir))
        {
            MessageBox.Show("EVE settings folder not found. Set or auto-detect it first.",
                "EVE Manager — Detect Account");
            return;
        }

        if (MessageBox.Show(
                "Account Detection\n\n" +
                "This matches each character to its EVE account by watching which " +
                "settings files EVE writes when you log in.\n\n" +
                "Step 1: Log OUT of every EVE character (return all clients to the " +
                "login screen or close them).\n\n" +
                "Click OK once all characters are logged out.",
                "Detect Account — Step 1", MessageBoxButton.OKCancel,
                MessageBoxImage.Information) != MessageBoxResult.OK)
            return;

        // Run detection rounds until the user stops.
        while (true)
        {
            // Baseline: only .dat files written AFTER this point count as a
            // fresh login, so stale files can't be mistaken for the new pair.
            var baseline = DateTime.UtcNow;

            if (MessageBox.Show(
                    "Step 2: Log IN exactly ONE character now and wait for it to " +
                    "fully load into space or station.\n\n" +
                    "Click OK once that character is fully logged in.",
                    "Detect Account — Step 2", MessageBoxButton.OKCancel,
                    MessageBoxImage.Information) != MessageBoxResult.OK)
                break;

            var (charId, userId, _) = EveManagerService.DetectNewestCharAccountPair(eveDir);
            if (charId == null || userId == null)
            {
                if (MessageBox.Show("No character/account settings files were found. Try again?",
                        "Detect Account", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    break;
                continue;
            }

            // Verify the detected char file is genuinely fresh (written after
            // the baseline) — guards against the user clicking OK without
            // actually logging anyone in.
            bool freshLogin = false;
            foreach (var dir in System.IO.Directory.EnumerateDirectories(eveDir, "settings*"))
            {
                var f = System.IO.Path.Combine(dir, $"core_char_{charId}.dat");
                if (System.IO.File.Exists(f) && System.IO.File.GetLastWriteTimeUtc(f) >= baseline)
                { freshLogin = true; break; }
            }
            if (!freshLogin)
            {
                if (MessageBox.Show(
                        "No fresh character login was detected since Step 1.\n\n" +
                        "Make sure you actually logged a character in and waited for it " +
                        "to load. Try again?",
                        "Detect Account", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    break;
                continue;
            }

            string charName = _charNameMap.TryGetValue(charId, out var n) && !string.IsNullOrEmpty(n)
                ? n : $"character {charId}";

            if (MessageBox.Show(
                    $"Detected: {charName}\non account {userId}.\n\nIs that correct?",
                    "Detect Account — Confirm", MessageBoxButton.YesNo,
                    MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                // Correct any stale association — remove this char from every
                // other account before assigning it to the confirmed one.
                foreach (var kv in S.AccountCharacterMap)
                    kv.Value.RemoveAll(c => c == charId);

                if (!S.AccountCharacterMap.TryGetValue(userId, out var chars))
                {
                    chars = new List<string>();
                    S.AccountCharacterMap[userId] = chars;
                }
                if (!chars.Contains(charId)) chars.Add(charId);
                SaveDelayed();

                TxtEveMgrStatus.Text = $"Linked {charName} → account {userId}.";

                // Refresh the account lists so the new label appears.
                if (CmbAcctSrcProfile.SelectedIndex >= 0) OnAcctSrcProfileChanged(this, null!);
                if (CmbAcctTgtProfile.SelectedIndex >= 0) OnAcctTgtProfileChanged(this, null!);
            }
            // else: not correct — fall through to the "detect another?" prompt
            //       so the user can retry from Step 2.

            if (MessageBox.Show(
                    "Detect another character?\n\n" +
                    "Log the current character OUT first, then click Yes and log in " +
                    "the next one.",
                    "Detect Account", MessageBoxButton.YesNo,
                    MessageBoxImage.Question) != MessageBoxResult.Yes)
                break;
        }

        MessageBox.Show("Account detection finished.", "Detect Account");
    }

    private void OnAcctSetLabel(object s, RoutedEventArgs e)
    {
        var srcAcct = _allSrcAccounts.FirstOrDefault(a => a.IsChecked);
        if (srcAcct == null)
        { MessageBox.Show("Check a source account to name.", "EVE Manager — Account Label"); return; }

        var label = TxtAcctLabel.Text.Trim();
        if (string.IsNullOrEmpty(label))
            S.AccountLabels.Remove(srcAcct.Id);
        else
            S.AccountLabels[srcAcct.Id] = label;
        SaveDelayed();

        // Re-render both lists so the new label shows immediately.
        TxtAcctLabel.Text = "";
        OnAcctSrcProfileChanged(this, null!);
        OnAcctTgtProfileChanged(this, null!);
        TxtEveMgrStatus.Text = string.IsNullOrEmpty(label)
            ? $"Cleared label for account {srcAcct.Id}."
            : $"Account {srcAcct.Id} labelled '{label}'.";
    }

    private void OnAcctSrcSearchChanged(object s, TextChangedEventArgs e)
    {
        var filter = TxtAcctSrcSearch.Text.Trim();
        if (string.IsNullOrEmpty(filter))
            LvAcctSrcAccounts.ItemsSource = _allSrcAccounts;
        else
            LvAcctSrcAccounts.ItemsSource = _allSrcAccounts.Where(a =>
                a.Label.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                a.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void OnAcctTgtSearchChanged(object s, TextChangedEventArgs e)
    {
        var filter = TxtAcctTgtSearch.Text.Trim();
        if (string.IsNullOrEmpty(filter))
            LvAcctTgtAccounts.ItemsSource = _allTgtAccounts;
        else
            LvAcctTgtAccounts.ItemsSource = _allTgtAccounts.Where(a =>
                a.Label.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                a.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void OnAcctCopyExecute(object s, RoutedEventArgs e)
    {
        var srcProfIdx = CmbAcctSrcProfile.SelectedIndex;
        if (srcProfIdx < 0 || srcProfIdx >= _eveProfiles.Count)
        { MessageBox.Show("Select a source profile.", "EVE Manager — Account Copy"); return; }

        var srcAcctItem = _allSrcAccounts.FirstOrDefault(a => a.IsChecked);
        if (srcAcctItem == null)
        { MessageBox.Show("Check a source account.", "EVE Manager — Account Copy"); return; }

        string srcUserId = srcAcctItem.Id;

        var tgtProfIdx = CmbAcctTgtProfile.SelectedIndex;
        if (tgtProfIdx < 0 || tgtProfIdx >= _eveProfiles.Count)
        { MessageBox.Show("Select a target profile.", "EVE Manager — Account Copy"); return; }

        var srcProfile = _eveProfiles[srcProfIdx];
        var tgtProfile = _eveProfiles[tgtProfIdx];
        var copyAll = ChkCopyAllAccounts.IsChecked == true;
        var backupRoot = GetBackupRoot();

        if (EveManagerService.IsEveRunning())
        {
            if (MessageBox.Show("EVE is running. Copying while running may corrupt settings. Continue?",
                "Warning", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        }

        if (copyAll)
        {
            var tgtAccts = EveManagerService.ListAccounts(tgtProfile.Path);
            if (tgtAccts.Count == 0)
            { MessageBox.Show("No accounts in target profile.", "EVE Manager — Account Copy"); return; }

            if (MessageBox.Show($"Copy ESC settings from account {srcUserId} to ALL {tgtAccts.Count} account(s) in '{tgtProfile.Name}'?",
                "Confirm Account Copy", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            int total = 0;
            foreach (var ta in tgtAccts)
            {
                var cnt = EveManagerService.CopyAccountSettings(srcProfile.Path, srcUserId, tgtProfile.Path, ta.Id, backupRoot);
                if (cnt >= 0) total += cnt;
            }
            TxtEveMgrStatus.Text = $"Copied account settings to {tgtAccts.Count} account(s).";
            MessageBox.Show($"Copied {total} file(s) to {tgtAccts.Count} account(s).", "Account Copy Complete");
        }
        else
        {
            var tgtAcctItem = _allTgtAccounts.FirstOrDefault(a => a.IsChecked);
            if (tgtAcctItem == null)
            { MessageBox.Show("Check a target account (or check 'Copy to ALL').", "EVE Manager — Account Copy"); return; }

            string tgtUserId = tgtAcctItem.Id;

            if (MessageBox.Show($"Copy account ESC settings:\n  {srcUserId} ({srcProfile.Name})\n→ {tgtUserId} ({tgtProfile.Name})\n\nContinue?",
                "Confirm Account Copy", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            var count = EveManagerService.CopyAccountSettings(srcProfile.Path, srcUserId, tgtProfile.Path, tgtUserId, backupRoot);
            TxtEveMgrStatus.Text = count >= 0 ? $"Copied {count} account file(s)." : "Account copy failed.";
            MessageBox.Show(count >= 0 ? $"Copied {count} file(s)." : "Copy failed.", "Account Copy");
        }
    }

    // ── SHARED: ESI & NAME RESOLUTION ──
    private async void OnFetchESI(object s, RoutedEventArgs e)
    {
        if (_eveProfiles.Count == 0)
        { MessageBox.Show("No profiles loaded. Refresh first.", "ESI Fetch"); return; }

        var allIds = new HashSet<string>();
        foreach (var p in _eveProfiles)
        {
            var chars = EveManagerService.ListCharacters(p.Path, _charNameMap);
            foreach (var c in chars) allIds.Add(c.Id);
        }

        var unresolvedIds = allIds.Where(id => !_charNameMap.ContainsKey(id)).ToList();
        if (unresolvedIds.Count == 0)
        { MessageBox.Show("All character names already resolved.", "ESI Fetch"); return; }

        TxtCharNameStatus.Text = $"Fetching {unresolvedIds.Count} name(s) from ESI...";
        try
        {
            await EveManagerService.EnrichWithESI(_charNameMap, unresolvedIds);
            TxtCharNameStatus.Text = $"Resolved {_charNameMap.Count} total character name(s).";
            RefreshEveProfiles();
        }
        catch (Exception ex) { TxtCharNameStatus.Text = $"ESI error: {ex.Message}"; }
    }

    private void LoadEveManagerPanel()
    {
        _loadingDepth++;
        TxtEveSettingsDir.Text = S.EveSettingsDir;
        var defaultBackup = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CCP", "EVE", "EVEMPBackups");
        TxtEveBackupDir.Text = !string.IsNullOrEmpty(S.EveBackupDir) ? S.EveBackupDir : defaultBackup;
        _loadingDepth--;

        // Load char name cache
        Dictionary<string, Dictionary<string, string>>? cache = null;
        if (S.EveManager?.CharNameCache != null)
        {
            cache = new Dictionary<string, Dictionary<string, string>>();
            foreach (var (id, entry) in S.EveManager.CharNameCache)
            {
                var d = new Dictionary<string, string>();
                if (!string.IsNullOrEmpty(entry.Name)) d["name"] = entry.Name;
                if (!string.IsNullOrEmpty(entry.Fetched)) d["fetched"] = entry.Fetched;
                if (!string.IsNullOrEmpty(entry.Method)) d["method"] = entry.Method;
                cache[id] = d;
            }
        }
        _charNameMap = EveManagerService.LoadCharNameCache(S.ChatLogDirectory, cache);

        if (!string.IsNullOrEmpty(S.EveSettingsDir))
            RefreshEveProfiles();

        SetEveMgrMode("profile");
    }

    private void OnCopyLayout(object s, RoutedEventArgs e)
    {
        var profileNames = S.Profiles.Keys.ToList();
        if (profileNames.Count < 2)
        {
            // #58: with only one profile there's nothing to copy to — offer to
            // create a second profile and copy the existing one straight into it,
            // instead of just warning the user.
            var newName = Microsoft.VisualBasic.Interaction.InputBox(
                "You only have one profile. Enter a name for a new profile to copy it into:",
                "Copy Profile", "").Trim();
            if (string.IsNullOrWhiteSpace(newName)) return;
            if (S.Profiles.ContainsKey(newName))
            {
                MessageBox.Show($"A profile named '{newName}' already exists.", "Copy Profile");
                return;
            }

            var onlyName = profileNames[0];
            var onlyProfile = S.Profiles[onlyName];
            _svc.CreateProfile(newName);                 // creates the profile and makes it active
            CopyProfileFull(onlyProfile, S.Profiles[newName]);
            LoadSettings();                              // refresh dropdown + bound controls
            // After LoadSettings: it can queue a debounced apply; ApplyNow clears it.
            // Saves, reapplies thumbnails, refreshes crops, raises SettingsApplied.
            _applier.ApplyNow(ApplyScope.Thumbnails | ApplyScope.Crops);
            MessageBox.Show($"Created profile '{newName}' and copied '{onlyName}' into it.", "Copy Profile");
            return;
        }

        var dlg = new CopyLayoutDialog(profileNames, S.LastUsedProfile) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.SelectedFrom == null) return;

        var srcProfile = S.Profiles[dlg.SelectedFrom];
        int count = 0;

        if (dlg.IsAllProfiles)
        {
            foreach (var kv in S.Profiles)
            {
                if (kv.Key == dlg.SelectedFrom) continue;
                if (dlg.FullProfileCopy)
                    CopyProfileFull(srcProfile, kv.Value);
                else
                    kv.Value.ThumbnailPositions = new Dictionary<string, ThumbnailRect>(srcProfile.ThumbnailPositions);
                count++;
            }
        }
        else if (dlg.SelectedTo != null && S.Profiles.TryGetValue(dlg.SelectedTo, out var tgtProfile))
        {
            if (dlg.FullProfileCopy)
                CopyProfileFull(srcProfile, tgtProfile);
            else
                tgtProfile.ThumbnailPositions = new Dictionary<string, ThumbnailRect>(srcProfile.ThumbnailPositions);
            count = 1;
        }

        _svc.Save();

        // If the copy touched the profile currently in use, refresh the settings
        // UI so the new values are visible without a manual profile reswitch.
        bool affectedCurrent = dlg.IsAllProfiles
            ? S.LastUsedProfile != dlg.SelectedFrom
            : dlg.SelectedTo == S.LastUsedProfile;
        if (dlg.FullProfileCopy && affectedCurrent)
            LoadSettings();

        var what = dlg.FullProfileCopy ? "Profile" : "Layout";
        var tail = dlg.FullProfileCopy
            ? "\n\nSwitch profiles to apply the copied settings to live thumbnails."
            : "";
        MessageBox.Show($"{what} copied from '{dlg.SelectedFrom}' to {(dlg.IsAllProfiles ? "all profiles" : $"'{dlg.SelectedTo}'")} ({count} profile{(count != 1 ? "s" : "")}).{tail}",
            $"Copy {what}");
    }

    /// <summary>
    /// Replace every per-profile setting in <paramref name="dst"/> with a deep
    /// copy of <paramref name="src"/>. Uses a JSON round-trip so all nested
    /// dictionaries/lists are independent, then assigns each property in place
    /// (the target Profile reference is kept so live bindings stay valid).
    /// </summary>
    private void CopyProfileFull(Profile src, Profile dst) => ProfileCopy.CopyFull(S, src, dst);

    private void OnBackupConfig(object s, RoutedEventArgs e)
    {
        try
        {
            // The settings folder (IDEAS #57): after the move, the file beside the exe is the old copy.
            var configPath = _svc.SettingsPath;
            if (!File.Exists(configPath)) { MessageBox.Show("Config file not found.", "Backup"); return; }

            var backupDir = SettingsHome.BackupsFolder(_svc.ConfigDirectory);   // refuses a Backups folder that is a link

            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
            var backupPath = Path.Combine(backupDir, $"EVE MultiPreview_{timestamp}.json");
            File.Copy(configPath, backupPath, true);
            MessageBox.Show($"Config backed up to:\nBackups\\{Path.GetFileName(backupPath)}", "Backup");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Backup failed: {ex.Message}", "Backup");
        }
    }

    private void OnExportSettings(object s, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "JSON|*.json", FileName = "EVE MultiPreview.json" };
        if (dlg.ShowDialog() == true)
        {
            // The settings folder's file (IDEAS #57), with the Discord webhook written empty (IDEAS #2).
            EveMultiPreview.SettingsUi.SettingsBackup.CopyWithoutWebhook(_svc.SettingsPath, dlg.FileName);
            MessageBox.Show("Settings exported.");
        }
    }

    private void OnImportSettings(object s, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "JSON|*.json" };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                var json = File.ReadAllText(dlg.FileName);
                AppSettings? newSettings = null;

                // Try AHK nested format first (has "_Profiles" and "global_Settings" keys)
                if (json.Contains("\"_Profiles\"") || json.Contains("\"global_Settings\""))
                {
                    try
                    {
                        var ahkRoot = System.Text.Json.JsonSerializer.Deserialize<AhkConfigRoot>(json);
                        if (ahkRoot != null)
                            newSettings = ahkRoot.ToAppSettings();
                    }
                    catch { /* Fall through to C# format */ }
                }

                // Fall back to C# flat format
                newSettings ??= System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json);

                if (newSettings != null)
                {
                    // P112: copied into the object the whole app holds; then applied as a settings change is (after
                    // LoadSettings, which can queue a debounced apply that ApplyNow clears), language included.
                    var language = S.Language;
                    _svc.ReplaceSettings(newSettings);
                    if (S.Language != language) LocalizationService.SetLanguage(S.Language);
                    LoadSettings(); _applier.ApplyNow(ApplyScope.Thumbnails | ApplyScope.Crops);
                    MessageBox.Show("Settings imported.");
                }
            }
            catch (Exception ex) { MessageBox.Show($"Import error: {ex.Message}"); }
        }
    }

    // ═══ ABOUT ═══
    private static readonly string CURRENT_VERSION =
        typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    private static readonly System.Net.Http.HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(10) };

    private void OnAboutLoaded(object s, RoutedEventArgs e)
    {
        TxtAppVersion.Text = $"EVE MultiPreview v{CURRENT_VERSION}";
        ChkCheckUpdatesOnStartup.IsChecked = _svc.Settings.CheckForUpdatesOnStartup;
        ChkPreReleaseUpdates.IsChecked = _svc.Settings.ReceivePreReleaseUpdates;
        ChkUseNewSettingsWindow.IsChecked = !_svc.Settings.UseLegacySettingsWindow;
    }

    private void OnCheckUpdatesOnStartupChanged(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        _svc.Settings.CheckForUpdatesOnStartup = ChkCheckUpdatesOnStartup.IsChecked == true;
        SaveDelayed();
    }

    private void OnPreReleaseChanged(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        _svc.Settings.ReceivePreReleaseUpdates = ChkPreReleaseUpdates.IsChecked == true;
        SaveDelayed();
    }

    private void OnUseNewSettingsWindowChanged(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        _svc.Settings.UseLegacySettingsWindow = ChkUseNewSettingsWindow.IsChecked != true;
        SaveDelayed();
    }

    private void OnOpenGitHub(object s, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://github.com/CJKondur/EVE-MultiPreview") { UseShellExecute = true }); } catch { }
    }

    private async void OnCheckVersion(object s, RoutedEventArgs e)
    {
        BtnCheckVersion.IsEnabled = false;
        BtnCheckVersion.Content = "⏳ Checking...";
        TxtVersionResult.Text = "";

        try
        {
            var updateService = new Services.UpdateService();
            bool hasUpdate = await updateService.CheckForUpdateAsync(_svc.Settings.ReceivePreReleaseUpdates);

            if (hasUpdate)
            {
                TxtVersionResult.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFA500"));
                TxtVersionResult.Text = $"⬆ Update available: v{updateService.LatestVersion} (you have v{CURRENT_VERSION})";

                // Open the update dialog for one-click install
                var dialog = new UpdateDialog(updateService) { Owner = this };
                dialog.ShowDialog();
            }
            else
            {
                TxtVersionResult.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4AFF4A"));
                TxtVersionResult.Text = $"✅ You are up to date (v{CURRENT_VERSION})";
            }
        }
        catch (Exception ex)
        {
            TxtVersionResult.Foreground = new SolidColorBrush(Colors.IndianRed);
            TxtVersionResult.Text = $"❌ Check failed: {ex.Message}";
        }
        finally
        {
            BtnCheckVersion.IsEnabled = true;
            BtnCheckVersion.Content = "🔄 Check for Updates";
        }
    }

    // ── Install a specific version (upgrade or downgrade) ──
    // The list is fetched only when the user opens the dropdown, so opening Settings or
    // the About tab never makes a network call on its own.
    private bool _versionsLoaded;

    private async void OnOtherVersionsOpened(object? s, EventArgs e)
    {
        if (_versionsLoaded) return;
        _versionsLoaded = true;
        CmbOtherVersion.Items.Clear();
        CmbOtherVersion.Items.Add(new ComboBoxItem
        {
            Content = EveMultiPreview.Services.LocalizationService.Str("L.About.LoadingVersions", "Loading…"),
            IsEnabled = false
        });
        try
        {
            var releases = await new Services.UpdateService().ListReleasesAsync(_svc.Settings.ReceivePreReleaseUpdates);
            CmbOtherVersion.Items.Clear();
            foreach (var r in releases)
            {
                bool installed = r.Version == CURRENT_VERSION;
                string label = "v" + r.Version
                    + (installed ? " " + EveMultiPreview.Services.LocalizationService.Str("L.About.Installed", "(installed)") : "")
                    + (r.PreRelease ? " " + EveMultiPreview.Services.LocalizationService.Str("L.About.PreReleaseTag", "(pre-release)") : "");
                CmbOtherVersion.Items.Add(new ComboBoxItem { Content = label, Tag = r, IsEnabled = !installed });
            }
        }
        catch (Exception ex)
        {
            _versionsLoaded = false;   // let the next open retry
            CmbOtherVersion.Items.Clear();
            TxtVersionResult.Foreground = new SolidColorBrush(Colors.IndianRed);
            TxtVersionResult.Text = string.Format(
                EveMultiPreview.Services.LocalizationService.Str("L.About.VersionsFailed", "❌ Could not load the version list: {0}"), ex.Message);
        }
    }

    private void OnInstallVersion(object s, RoutedEventArgs e)
    {
        if (CmbOtherVersion.SelectedItem is not ComboBoxItem { Tag: Services.UpdateService.ReleaseInfo release }) return;

        var updateService = new Services.UpdateService();
        updateService.Select(release);
        bool older = Version.Parse(release.Version) < Version.Parse(CURRENT_VERSION);

        // A downgrade turns off the startup update check, or the older version would offer
        // to update straight back on every launch. Saved synchronously: the app exits next.
        bool checkWas = _svc.Settings.CheckForUpdatesOnStartup;
        updateService.CheckWas = checkWas;   // the install leaves it in a marker: a downgrade that fails gives the check back at the next start (IDEAS P60)
        Action? beforeApply = older
            ? () => { _svc.Settings.CheckForUpdatesOnStartup = false; _svc.Save(); }
            : null;
        // A downgrade that is cancelled or fails leaves the check as the player had it.
        Action? undo = older
            ? () => { _svc.Settings.CheckForUpdatesOnStartup = checkWas; _svc.Save(); }
            : null;
        new UpdateDialog(updateService, specificVersion: true, beforeApply, undo) { Owner = this }.ShowDialog();
    }
}
