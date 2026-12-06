using System.Reflection;

namespace EveMultiPreview.Tests;

/// <summary>What the memory tests need of WPF's own housekeeping. WPF keeps a view of every list bound as an ItemsSource in a
/// cache and empties it only lazily, when later binding activity triggers a purge, so the last few closed windows can stay in
/// memory for a while (measured 2026-10-24: 0 to 5 of the closed windows, bounded however often Settings is opened, and gone
/// once the purge runs). A test that asks "is a closed window released?" runs the purge first, so what is left is a real leak.</summary>
internal static class WpfInternals
{
    /// <summary>Runs WPF's view-cache purge (MS.Internal.Data.DataBindEngine's ViewManager.Purge). False when this WPF has no
    /// such member: the tests then fall back to waiting, and a leak still fails them.</summary>
    public static bool PurgeViewCache()
    {
        try
        {
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            var engine = typeof(System.Windows.Data.Binding).Assembly.GetType("MS.Internal.Data.DataBindEngine");
            var current = engine?.GetProperty("CurrentDataBindEngine", any)?.GetValue(null);
            var views = engine?.GetProperty("ViewManager", any)?.GetValue(current);
            var purge = views?.GetType().GetMethod("Purge", any);
            if (purge == null) return false;
            purge.Invoke(views, null);
            return true;
        }
        catch (Exception e) when (e is TargetInvocationException or InvalidOperationException or NullReferenceException or AmbiguousMatchException) { return false; }
    }
}
