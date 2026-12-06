using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Enforces the rule of the UI styles plan S3 (Task 1 review, Important): a trigger that is true when its
/// template is made must not set a {DynamicResource}. In a scoped miniature (off the window, no resource chain) WPF then
/// throws a NullReferenceException in a later layout pass, which no try can catch and which kills the test host. The
/// miniature guard cannot see it (the sample's switch is off, so such a trigger is never true there), so this scan reads
/// every Style and template of every look, the base and the kit, and fails on a trigger that could be true at creation.
///
/// What is safe: a Trigger (or a MultiTrigger with one such condition) on IsMouseOver, IsMouseDirectlyOver, IsPressed,
/// IsKeyboardFocused, IsKeyboardFocusWithin or IsMouseCaptured with Value True: no pointer, press or focus exists when a
/// template is made. NOT safe: IsChecked, IsSelected, IsEnabled=False, IsDefaulted, any "= False" and every DataTrigger
/// or MultiDataTrigger (a binding can be true at once). A violation that cannot be moved goes in <see cref="Allowed"/>
/// with the reason; each key there must still be a real violation (a stale entry fails).</summary>
public class LookTriggerRuleTests
{
    private const string Off = "a state trigger (IsChecked, IsSelected, IsEnabled=False): the pages make these controls in either state, "
        + "but WPF throws only inside a subtree scoped by UiStyles.Scope, and the only scoped subtree is a gallery card's miniature, whose "
        + "sample makes this control in its off state (LookSample); a live switch of look needs the DynamicResource, and moving it to an "
        + "overlay element is not pixel-checkable in the on state (parity covers the off state only)";
    private const string Shell = "the Simple / All pill: the picked segment is checked when its template is made, in the real settings window only "
        + "(the pill is not in LookSample, so no scoped miniature has one); measured safe in that window, live-switched through every look and back, "
        + "by ModePillTests.ThePill_IsCheckedAtCreation_AndSurvivesALiveSwitchThroughEveryLook";
    private const string Data = "a DataTrigger of a DataTemplate (Binding): measured safe, the sample's open navigation entry is true at creation "
        + "in every look and LookMiniatureTests lays it out; the crash was in a ControlTemplate trigger";

    /// <summary>"dictionary|key" -> why that style or template may keep a trigger that sets a live resource. The scan ignores
    /// the property: a new look's template, or a new template of the kit, is not on the list and fails until it is moved or
    /// listed here with its reason (plan S3 fix round A). The entries are the shipped templates' (final at plan S5). A look's part taken
    /// from the base by alias is the base's own template, judged once under "base" (the scan reads the base and the kit
    /// first, with one set of what it has seen).</summary>
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.Ordinal)
    {
        ["kit|Kit.Check.Tick"] = Off,
        ["kit|Kit.Check.Switch"] = Off + " (the sample's switch is off on purpose: LookSample)",
        ["kit|Kit.Check.RoundTick"] = Off,
        ["kit|Kit.Radio.Fill"] = Off,
        ["kit|Kit.Toggle.Round"] = Off,
        ["kit|Kit.Toggle.Box"] = Off,
        ["kit|Kit.Segment"] = Shell,
        ["kit|Kit.Help.Box"] = Off,
        ["kit|Kit.Help.Round"] = Off,
        // Carbon's slanted "?" and Simple / All tabs: checked at creation like their round and pill kin.
        ["kit|Kit.Help.Slant"] = Off,
        ["kit|Kit.Segment.Slant"] = Shell,
        ["kit|Kit.List.Item"] = Off,
        ["kit|Kit.Row.Item"] = Off,
        ["kit|Kit.Menu.Row"] = Off,
        ["kit|Kit.Dropdown.Item"] = Off,
        ["base|Fx.ToggleSwitch"] = Off + " (the sample's switch is off on purpose: LookSample)",
        ["base|Look.Card"] = Off,
        ["base|Fx.CardHost"] = Data,
        ["base|Fx.Info"] = Data,
        ["base|Fx.Nav.Page"] = Data,
        ["base|Base.Nav.Page"] = Data,
        ["base|Base.Card.CheckFirst"] = Data,
        // Plan S4: a severity's word and colour by its id (Look.Severity), a DataTrigger as the cards' are.
        ["base|Look.Severity"] = Data,
        // Plan S5: the action button, taken out of Fx.Card.Actions so a look redefines only it (Neon): the same DataTrigger it
        // had inside the card's inline template, which the keyed-resource scan never reached. Newly visible to the scan once
        // keyed, not a new risk (Task 4 review).
        ["base|Look.Action"] = Data,
        ["classic|Fx.Card.Toggle"] = Data,
        ["classic|Fx.CardHost"] = Data,
        ["classic|Fx.Nav.Page"] = Data,
        // Compact's own row (Fx.CardHost) keeps Classic's DataTrigger on IsHighlighted, and its own on/off row (Fx.Card.Toggle, the
        // 14 px box before the label) has the base's DataTrigger shape.
        ["compact|Fx.Card.Toggle"] = Data,
        ["compact|Fx.CardHost"] = Data,
        // Neon's Simple / All settings pill (Neon.Segment) is a pair of radio buttons whose picked one is checked at creation in the real
        // window (the same pill as the kit's). Its number box (Neon.NumberBox) sets the disabled text colour from IsEnabled=False.
        ["neon|Neon.Segment"] = Shell,
        ["neon|Neon.NumberBox"] = "a Style trigger (IsEnabled=False) setting the disabled text colour, true at creation only for a box made "
            + "switched off: no miniature makes one (the sample's number box is on, LookSample), and outside a scoped subtree WPF resolves it",
        // Carbon's own navigation page (the red slanted bar): the same DataTrigger shape as the "base" entries.
        ["carbon|Fx.Nav.Page"] = Data,
        // Plan S4. The row on a grid of columns lights its label on a search hit (a DataTrigger, as the cards' do). Capsule takes
        // it and the base's navigation page by alias, so the scan judges them once, as the base's.
        ["base|Base.Card.Columns"] = Data,
        ["base|Base.Card.ColumnsToggle"] = Data,
        ["capsule|Capsule.Tab"] = Shell,
        // High contrast: its copy of the base's switch (to give it the 2 px focus outline), and
        // its text box, whose IsEnabled=False trigger sets the switched-off green, true at creation when a box is made
        // switched off (as Neon.NumberBox: LookMiniatureTests builds and lays out every look's miniature).
        ["contrast|Fx.ToggleSwitch"] = Off + " (the sample's switch is off on purpose: LookSample)",
        ["contrast|TextBox"] = "a Style trigger (IsEnabled=False) setting the switched-off colour, true at creation when the box is made switched off; "
            + "measured safe: LookMiniatureTests builds and lays out every look's miniature, High contrast's included",
        ["capsule|Look.Severity"] = Data,
        ["capsule|Fx.Nav.Page"] = Data,
        ["contrast|Look.Severity"] = Data,
        // Blueprint: its numbered navigation page (the inverted open page) is a DataTrigger as the base's.
        ["blueprint|Fx.Nav.Page"] = Data,
        ["blueprint|Look.Severity"] = Data,
        ["ink|Fx.Nav.Page"] = Data,
        ["ink|Look.Severity"] = Data,
        ["ink|Ink.Word"] = Shell,
        // Terminal: its text check and radio button show the mark colour when on (as the kit's other boxes do); its severity's
        // tag is a DataTrigger.
        ["kit|Kit.Check.Text"] = Off,
        ["kit|Kit.Radio.Text"] = Off,
        ["terminal|Look.Severity"] = Data,
        ["dusk|Look.Severity"] = Data,
        ["neon|Look.Severity"] = Data,
        ["carbon|Look.Severity"] = Data,
        // Terminal's own copies: its dropdown item and menu item (the pointed one inverted; switched off = Fx.TextDisabled), its row
        // of choices (the picked one's mark colour), and the gallery card (picked = the amber edge), as High contrast's.
        ["terminal|ComboBoxItem"] = Off,
        ["terminal|MenuItem"] = Off,
        ["terminal|Terminal.Choice"] = Off,
        ["terminal|Look.Card"] = Off,
        ["terminal|ListBoxItem"] = Off,
        // The final wave (I-2): High contrast's inverted dropdown item and menu item moved into the kit, picked by High
        // contrast, Blueprint and Ink (the pointed one inverted; switched off = Fx.TextDisabled).
        ["kit|Kit.Dropdown.Item.Invert"] = Off,
        ["kit|Kit.Menu.Row.Invert"] = Off,
        // High contrast's fix round B: its own copies of the kit's toggle button (held in = filled cyan) and list item
        // (switched off = the green), the gallery card (picked = the cyan edge) and the mode buttons.
        ["contrast|ToggleButton"] = Off,
        ["contrast|ListBoxItem"] = Off,
        ["contrast|Look.Card"] = Off,
        ["contrast|Contrast.Segment"] = Shell,
    };

    private static readonly HashSet<string> FalseAtCreation = new(StringComparer.Ordinal)
    {
        "IsMouseOver", "IsMouseDirectlyOver", "IsPressed", "IsKeyboardFocused", "IsKeyboardFocusWithin", "IsMouseCaptured", "IsHighlighted", "IsDragging",
    };

    /// <summary>Every look's dictionaries, the base and the kit, scanned: no unsafe trigger sets a live resource.</summary>
    [Fact]
    public void NoLook_SetsALiveColourFromATriggerThatIsAlreadyTrue() => Sta.Run(() =>
    {
        var found = new List<string>();
        // The base and the kit first, and one set of what has been seen: a look's part that is the base's own (ReadLook puts
        // Base[part] itself under the look's key) is judged once, as the base's (S3F-m1).
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        ScanDictionary(UiStyles.Base, "base", found, seen);
        ScanDictionary(UiStyles.Kit, "kit", found, seen);
        foreach (var style in UiStyles.All)
        {
            ScanDictionary(style.Dictionary, style.Id, found, seen);
            if (style.Keyed != null) ScanDictionary(style.Keyed, style.Id + "#keyed", found, seen);
        }
        var stale = Allowed.Keys.Where(k => !found.Any(f => f.StartsWith(k + "|", StringComparison.Ordinal))).ToList();
        Assert.True(stale.Count == 0, "allowed but no longer a violation (remove from Allowed): " + string.Join(", ", stale));
        found.RemoveAll(f => Allowed.ContainsKey(string.Join("|", f.Split('|').Take(2))));
        Assert.True(found.Count == 0,
            "a trigger true at creation sets a {DynamicResource} (dictionary|key|property trigger): " + string.Join("; ", found));
    });

    /// <summary>The guard of the scan: a deliberately wrong dictionary is caught, the safe ones are not.</summary>
    [Fact]
    public void TheScan_FlagsAnUnsafeTrigger_AndPassesTheSafeOnes() => Sta.Run(() =>
    {
        const string xaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
  <SolidColorBrush x:Key=""Brush"" Color=""Red""/>
  <Style x:Key=""Checked"" TargetType=""CheckBox"">
    <Setter Property=""Template""><Setter.Value><ControlTemplate TargetType=""CheckBox""><Border x:Name=""b"" Background=""Gray""/>
      <ControlTemplate.Triggers><Trigger Property=""IsChecked"" Value=""True""><Setter TargetName=""b"" Property=""Background"" Value=""{DynamicResource Brush}""/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key=""Disabled"" TargetType=""Button"">
    <Style.Triggers><Trigger Property=""IsMouseOver"" Value=""False""><Setter Property=""Background"" Value=""{DynamicResource Brush}""/></Trigger></Style.Triggers>
  </Style>
  <Style x:Key=""Data"" TargetType=""Button"">
    <Style.Triggers><DataTrigger Binding=""{Binding Tag}"" Value=""1""><Setter Property=""Background"" Value=""{DynamicResource Brush}""/></DataTrigger></Style.Triggers>
  </Style>
  <Style x:Key=""Multi"" TargetType=""ToggleButton"">
    <Style.Triggers><MultiTrigger><MultiTrigger.Conditions><Condition Property=""IsEnabled"" Value=""True""/><Condition Property=""IsChecked"" Value=""True""/></MultiTrigger.Conditions>
      <Setter Property=""Background"" Value=""{DynamicResource Brush}""/></MultiTrigger></Style.Triggers>
  </Style>
  <Style x:Key=""Hover"" TargetType=""ToggleButton"">
    <Style.Triggers><Trigger Property=""IsMouseOver"" Value=""True""><Setter Property=""Background"" Value=""{DynamicResource Brush}""/></Trigger>
      <Trigger Property=""IsChecked"" Value=""True""><Setter Property=""Background"" Value=""{StaticResource Brush}""/></Trigger></Style.Triggers>
  </Style>
  <Style x:Key=""HoverAndFocus"" TargetType=""ToggleButton"">
    <Style.Triggers><MultiTrigger><MultiTrigger.Conditions><Condition Property=""IsEnabled"" Value=""True""/><Condition Property=""IsKeyboardFocusWithin"" Value=""True""/></MultiTrigger.Conditions>
      <Setter Property=""Background"" Value=""{DynamicResource Brush}""/></MultiTrigger></Style.Triggers>
  </Style>
</ResourceDictionary>";
        var found = new List<string>();
        Scan((ResourceDictionary)XamlReader.Parse(xaml), "test", found);
        Assert.Equal(new[] { "test|Checked|Background", "test|Data|Background", "test|Disabled|Background", "test|Multi|Background" },
            found.Select(f => f.Split(' ')[0]).OrderBy(f => f, StringComparer.Ordinal).ToArray());
    });

    private static void Scan(ResourceDictionary dictionary, string name, List<string> found) =>
        ScanDictionary(dictionary, name, found, new HashSet<object>(ReferenceEqualityComparer.Instance));

    private static void ScanDictionary(ResourceDictionary dictionary, string name, List<string> found, HashSet<object> seen)
    {
        foreach (var key in dictionary.Keys.Cast<object>().ToList())
            Visit(dictionary[key], name + "|" + (key is Type t ? t.Name : key), found, seen);
        foreach (var merged in dictionary.MergedDictionaries)
            if (merged.Source == null || !merged.Source.ToString().Contains("Fluent", StringComparison.OrdinalIgnoreCase))
                ScanDictionary(merged, name, found, seen);
    }

    private static void Visit(object? value, string where, List<string> found, HashSet<object> seen)
    {
        if (value == null || !seen.Add(value)) return;
        switch (value)
        {
            case Style style:
                foreach (var setter in style.Setters.OfType<Setter>()) Visit(setter.Value, where, found, seen);
                foreach (var trigger in style.Triggers) Check(trigger, where, "Style", found);
                foreach (var key in style.Resources.Keys.Cast<object>().ToList()) Visit(style.Resources[key], where, found, seen);
                break;
            case ControlTemplate control:
                foreach (var trigger in control.Triggers) Check(trigger, where, "ControlTemplate", found);
                foreach (var key in control.Resources.Keys.Cast<object>().ToList()) Visit(control.Resources[key], where, found, seen);
                break;
            case DataTemplate data:
                foreach (var trigger in data.Triggers) Check(trigger, where, "DataTemplate", found);
                break;
        }
    }

    private static void Check(TriggerBase trigger, string where, string container, List<string> found)
    {
        if (IsFalseAtCreation(trigger)) return;
        var setters = trigger switch
        {
            Trigger t => t.Setters,
            DataTrigger d => d.Setters,
            MultiTrigger m => m.Setters,
            MultiDataTrigger md => md.Setters,
            _ => null,
        };
        if (setters == null) return;
        foreach (var setter in setters.OfType<Setter>())
            if (IsLive(setter.Value)) found.Add($"{where}|{setter.Property.Name} ({container} {Describe(trigger)})");
    }

    private static string Describe(TriggerBase trigger) => trigger switch
    {
        Trigger t => $"{t.Property?.Name}={t.Value}",
        MultiTrigger m => string.Join("&", m.Conditions.Select(c => $"{c.Property?.Name}={c.Value}")),
        DataTrigger d => $"data {d.Value}",
        _ => "multi-data",
    };

    private static bool IsFalseAtCreation(TriggerBase trigger) => trigger switch
    {
        Trigger t => Safe(t.Property, t.Value),
        MultiTrigger m => m.Conditions.Any(c => Safe(c.Property, c.Value)),
        _ => false,
    };

    private static bool Safe(DependencyProperty property, object? value) =>
        property != null && FalseAtCreation.Contains(property.Name) && value is true or "True";

    /// <summary>How WPF holds a {DynamicResource} in a Setter: the markup extension, or (once sealed) the internal
    /// ResourceReferenceExpression / DeferredReference.</summary>
    private static bool IsLive(object? value) =>
        value is DynamicResourceExtension || value?.GetType().Name is "ResourceReferenceExpression" or "DeferredReference";
}
