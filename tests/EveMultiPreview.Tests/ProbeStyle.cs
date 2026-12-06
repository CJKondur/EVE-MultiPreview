using System.Windows;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>Looks for one test each (plan S1, Task 17): Windows 11's dictionary with a change made to it, never registered.
/// The test-only look that changed all 47 colours is gone (plan S5): the live switch is proven on the twelve registered
/// looks (LookRowsTests.ALiveSwitch_ThroughEveryLook_EqualsAFreshOpen).</summary>
public static class ProbeStyle
{
    /// <summary>A look for one test: Windows 11's dictionary with <paramref name="change"/> made to it. With Fluent it
    /// shares Windows 11's slot 0 and keyed buttons; without, its windows take the kit. Each id is a look of its own: the
    /// dictionaries are cached by id.</summary>
    public static UiStyle Like(string id, bool usesFluent, Action<ResourceDictionary> change) =>
        new(id, usesFluent, () =>
            {
                var windows11 = new Windows11Style();
                var look = new ResourceDictionary();
                foreach (var key in windows11.Keys) look[key] = windows11[key];
                change(look);
                UiStyles.Prepare(look);
                return look;
            },
            usesFluent ? () => UiStyles.Windows11.Controls! : null,
            usesFluent ? () => UiStyles.Windows11.Keyed! : null);
}
