using System.Threading;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

/// <summary>S4's re-review of M-3: a look forgotten on one thread (High contrast in Windows' old colours) is dropped from
/// every thread's cache, and a read after it does not keep it.</summary>
public class UiStyleForgetTests
{
    [Fact]
    public void AForgottenLook_LeavesEveryThread_AndALaterReadDoesNotKeepIt()
    {
        var look = new UiStyle("t-forget-" + Guid.NewGuid().ToString("N"), usesFluent: false, () => new Windows11Style());
        System.Windows.ResourceDictionary? first = null, again = null, second = null;
        using var read = new ManualResetEventSlim();
        using var forgotten = new ManualResetEventSlim();
        Exception? failure = null;
        var other = new Thread(() =>
        {
            try
            {
                first = look.Dictionary;
                again = look.Dictionary;   // kept: the same dictionary
                read.Set();
                forgotten.Wait(10000);
                second = look.Dictionary;  // forgotten on another thread: made anew
            }
            catch (Exception e) { failure = e; read.Set(); }
        });
        other.SetApartmentState(ApartmentState.STA);
        other.Start();
        Assert.True(read.Wait(10000), "the other thread did not read the look");
        Sta.Run(() =>
        {
            look.Forget();   // on a thread that never read it
            var a = look.Dictionary;
            var b = look.Dictionary;
            Assert.NotSame(a, b);   // a forgotten look is not kept by a later read
        });
        forgotten.Set();
        Assert.True(other.Join(10000), "the other thread did not finish");
        Assert.Null(failure);
        Assert.Same(first, again);
        Assert.NotSame(first, second);
    }

    /// <summary>Task 3 review: a look forgotten on another thread is not re-localized by this thread's next change of
    /// language (UiStyles.UseLanguage walks the looks this thread holds, after dropping the forgotten ones).</summary>
    [Fact]
    public void ALookForgottenElsewhere_IsNotRelocalized_ByAChangeOfLanguage() => Sta.Run(() =>
    {
        var look = new UiStyle("t-forget-" + Guid.NewGuid().ToString("N"), usesFluent: false, () => new Windows11Style());
        var held = look.Dictionary;
        var font = held["Fx.Font"];
        var other = new Thread(look.Forget);
        other.Start();
        Assert.True(other.Join(10000), "the other thread did not forget the look");
        try
        {
            UiStyles.UseLanguage("ja");
            Assert.Same(font, held["Fx.Font"]);
        }
        finally { UiStyles.UseLanguage("en"); }
    });
}
