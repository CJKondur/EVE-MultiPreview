using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using ComboBox = System.Windows.Controls.ComboBox;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace EveMultiPreview.Tests;

/// <summary>S3F-I1: TestKeyboard's keys mean the same while a modifier is held on this PC's keyboard (the owner plays while
/// the suite runs). Alt is written into this thread's key-state table (SetKeyboardState: this thread's own copy, no input
/// is sent to Windows), as a held key would put it there, and the table is given back after.</summary>
public class TestKeyboardTests
{
    [DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] state);

    private const int VkMenu = 0x12, VkLMenu = 0xA4;

    /// <summary>Down on a closed dropdown list with Alt in the table: the list's next choice, not the list opened (WPF's
    /// dropdown reads Alt from the event's keyboard). The control, when the table still holds Alt at the moment the key is
    /// sent (Windows may write the real keyboard over it first): the same key from WPF's own keyboard opens the list.</summary>
    [KeyboardFact]
    public void Down_OnAClosedList_WithAltInTheThreadsTable_IsTheNextChoice() => Sta.Run(() =>
    {
        var results = new List<(bool Open, int Selected, bool AltSeen)>();
        foreach (var wpfsOwn in new[] { false, true })
        {
            var list = new ComboBox { ItemsSource = new[] { "one", "two", "three" }, SelectedIndex = 0 };
            var window = new Window
            {
                Content = list, Width = 200, Height = 80, Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual,
                ShowActivated = false, ShowInTaskbar = false,
            };
            window.Show();
            var saved = new byte[256];
            Assert.True(GetKeyboardState(saved));
            try
            {
                list.Focus();
                Assert.True(list.IsKeyboardFocusWithin, "This test needs keyboard focus in its own off-screen window.");
                var alt = (byte[])saved.Clone();
                alt[VkMenu] = alt[VkLMenu] = 0x80;
                Assert.True(SetKeyboardState(alt));
                bool altSeen = (Keyboard.PrimaryDevice.Modifiers & ModifierKeys.Alt) != 0;
                if (wpfsOwn)
                    list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(list)!, 0, Key.Down) { RoutedEvent = Keyboard.KeyDownEvent });
                else
                    list.RaiseEvent(new KeyEventArgs(TestKeyboard.Device, PresentationSource.FromVisual(list)!, 0, Key.Down) { RoutedEvent = Keyboard.KeyDownEvent });
                results.Add((list.IsDropDownOpen, list.SelectedIndex, altSeen));
            }
            finally
            {
                SetKeyboardState(saved);
                list.IsDropDownOpen = false;
                window.Close();
            }
        }
        Assert.Equal((false, 1), (results[0].Open, results[0].Selected));                          // TestKeyboard: the next choice
        if (results[1].AltSeen) Assert.Equal((true, 0), (results[1].Open, results[1].Selected));   // WPF's own keyboard: Alt+Down
    });
}
