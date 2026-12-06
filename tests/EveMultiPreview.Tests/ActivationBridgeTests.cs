using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Interop;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

/// <summary>Plan 35 review M1: the vk0xE8 foreground-lock bridge is registered under every mix of Ctrl, Shift, Alt and
/// Win, as EVE-X-Preview registers it (src/Main_Class.ahk lines 54-56). RegisterHotKey matches modifiers exactly, so
/// with only the bare key registered a held modifier let the bridge key reach the game, and the bridge's activation never
/// fired. No hotkey is registered here: the registration is handed in.</summary>
public class ActivationBridgeTests
{
    /// <summary>Every subset of the four modifiers, the empty one included: 16.</summary>
    private static readonly uint[] EveryCombination =
        (from alt in new[] { 0u, User32.MOD_ALT }
         from ctrl in new[] { 0u, User32.MOD_CONTROL }
         from shift in new[] { 0u, User32.MOD_SHIFT }
         from win in new[] { 0u, User32.MOD_WIN }
         select alt | ctrl | shift | win).ToArray();

    [Fact]
    public void TheBridge_IsRegisteredUnderAll16ModifierCombinations_EachToTheSameHandler()
    {
        var calls = new List<(uint Mods, Action Action)>();
        Action bridge = () => { };
        var ids = HotkeyService.RegisterUnderEveryModifier((mods, action) => { calls.Add((mods, action)); return 100 + calls.Count; }, bridge);

        Assert.Equal(16, calls.Count);
        Assert.Equal(EveryCombination.OrderBy(m => m), calls.Select(c => c.Mods).OrderBy(m => m));
        Assert.All(calls, c => Assert.Same(bridge, c.Action));
        Assert.Equal(Enumerable.Range(101, 16), ids);
    }

    /// <summary>A combination Windows refuses is left out of the ids (they are what shutdown unregisters); the rest stay.</summary>
    [Fact]
    public void ARefusedCombination_IsLeftOut()
    {
        int next = 0;
        var ids = HotkeyService.RegisterUnderEveryModifier((mods, _) => mods == (User32.MOD_WIN | User32.MOD_ALT) ? -1 : ++next, () => { });
        Assert.Equal(Enumerable.Range(1, 15), ids);
    }

    /// <summary>The service registers the bridge through that method and keeps every id it returns as a bridge id (kept
    /// through capture, suspend and reloads, released at shutdown); the bare-key-only registration is gone.</summary>
    [Fact]
    public void TheService_KeepsEveryBridgeId()
    {
        var code = SourceText.Code("Services", "HotkeyService.cs");
        Assert.Contains("_activationHotkeyIds.AddRange(RegisterUnderEveryModifier(", code);
        Assert.DoesNotContain("Register(0, User32.VK_ACTIVATION", code);
    }
}
