namespace EveMultiPreview.Tests;

/// <summary>Fights dropped EVE clients' frame rate while MultiPreview ran: every thumbnail repaint makes DWM recompose
/// that layered window over the clients, and the flash tick (every 50 ms) repainted each flashing thumbnail whether or
/// not anything changed, while the under-fire pulse repainted each thumbnail under fire 20 times a second. These pin the
/// repaint budget in the source.</summary>
public class ThumbnailRepaintBudgetTests
{
    private static string Body(string code, string signature)
    {
        int start = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        return code[start..code.IndexOf("\n    }", start, StringComparison.Ordinal)];
    }

    [Fact]
    public void AnUnchangedBorder_DoesNotRepaint()
    {
        var body = Body(SourceText.Code("Views", "ThumbnailWindow.cs"), "public void SetBorder(WpfColor color, int thickness)");
        int guard = body.IndexOf("was == color && _borderThickness == thickness) return;", StringComparison.Ordinal);
        Assert.True(guard >= 0 && guard < body.IndexOf("Invalidate()", StringComparison.Ordinal));
    }

    [Fact]
    public void AnUnchangedAlertBorder_DoesNotRepaint()
    {
        var body = Body(SourceText.Code("Views", "ThumbnailWindow.cs"), "public void SetAlertBorder(WpfColor? color, int thickness)");
        int guard = body.IndexOf("Nullable.Equals(color, _alertBorderColor) && thickness == _alertBorderThickness) return;", StringComparison.Ordinal);
        Assert.True(guard >= 0 && guard < body.IndexOf("Invalidate()", StringComparison.Ordinal));
    }

    [Fact]
    public void TheUnderFirePulse_RepaintsAtMostFourTimesASecond()
    {
        Assert.True(EveMultiPreview.Views.ThumbnailWindow.UnderFirePulseMs >= 250);
        var code = SourceText.Code("Views", "ThumbnailWindow.cs");
        Assert.Contains("new System.Windows.Forms.Timer { Interval = UnderFirePulseMs }", code);
    }
}
