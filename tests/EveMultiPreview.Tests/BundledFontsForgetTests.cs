using System.Runtime.InteropServices;
using EveMultiPreview.SettingsUi;
using EveMultiPreview.Views;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS P107: a forgotten family's collection is disposed at once, not by the finalizer while a later load
/// of the same family runs; and a refusal says what GDI+ answered.</summary>
public class BundledFontsForgetTests
{
    // Not the Neon look's menu font (Rubik): FluentMenu caches that, and disposing its collection would leave the cache
    // pointing at a deleted one. Each Forget below is preceded by FluentMenu.ForgetMenuFont all the same.
    private const string Family = "Saira Condensed";

    private static void Forget()
    {
        FluentMenu.ForgetMenuFont(Family);
        BundledFonts.Forget(Family);
    }

    [Fact]
    public void Forget_DisposesTheCollectionItDrops()
    {
        Forget();
        try
        {
            using (var font = BundledFonts.MenuFont(Family, 9f))
                Assert.True(font != null, "GDI+ refused the family: " + BundledFonts.LastRefusal);
            var kept = BundledFonts.Kept(Family);
            Assert.NotNull(kept);
            Assert.Contains(kept!.Families, f => f.Name == Family);

            Forget();
            Assert.Null(BundledFonts.Kept(Family));
            // A disposed collection has no native handle left: GDI+ answers InvalidParameter, which .NET throws as this.
            Assert.Throws<ArgumentException>(() => kept.Families);
        }
        finally { Forget(); }
    }

    [Fact]
    public void ARefusal_NamesTheTypeAndTheErrorCode()
    {
        Forget();
        BundledFonts.Loading = _ => throw new ExternalException("refused for the test", unchecked((int)0x80004005));
        try
        {
            Assert.Null(BundledFonts.MenuFont(Family, 9f));
            Assert.Contains("ExternalException", BundledFonts.LastRefusal);
            Assert.Contains("0x80004005", BundledFonts.LastRefusal);
            Assert.Null(BundledFonts.Kept(Family));
        }
        finally
        {
            BundledFonts.Loading = null;
            Forget();
        }
    }
}
