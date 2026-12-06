namespace EveMultiPreview.Tests;

/// <summary>IDEAS #11: App follows who is logged in on its half-second timer while the switch is on, switches, or asks
/// when the player switched profiles himself a short while ago.</summary>
public class AutoProfileAppTests
{
    private static string Body(string code, string signature)
    {
        int at = code.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, signature);
        return code[at..code.IndexOf("\n    }", at, StringComparison.Ordinal)];
    }

    [Fact]
    public void App_FollowsWhoIsLoggedIn_OnlyWhileTheSwitchIsOn()
    {
        var app = SourceText.Code("App.xaml.cs");
        int timer = app.IndexOf("hotkeyToggleTimer.Tick += (_, _) =>", StringComparison.Ordinal);
        Assert.Contains("FollowAutoProfile();", app[timer..app.IndexOf("hotkeyToggleTimer.Start();", timer, StringComparison.Ordinal)]);
        var follow = Body(app, "private void FollowAutoProfile()");
        int on = follow.IndexOf("if (!AutoProfile.IsOn(s)) { _autoProfile.Forget(); CloseAutoProfileQuestion(); return; }", StringComparison.Ordinal);
        int look = follow.IndexOf("_autoProfile.Look(DateTime.UtcNow, _thumbnailManager.GetActiveCharacterNames(), AutoProfile.Candidates(s), s.LastUsedProfile)", StringComparison.Ordinal);
        Assert.True(on > 0 && look > on, "nothing is weighed while the switch is off");
        Assert.Contains("if (choice.Ask) AskAutoProfile(choice.Profile);", follow);
        Assert.Contains("else SwitchProfileAutomatically(choice.Profile);", follow);
    }

    [Fact]
    public void ASwitchThePlayerMade_MakesItAsk_AndItsOwnIsNoSuchSwitch()
    {
        var app = SourceText.Code("App.xaml.cs");
        Assert.Contains("_settings.ProfileSwitched += _ => { if (!_switchingProfileAutomatically) _autoProfile.ManualSwitch(DateTime.UtcNow); };", app);
        var own = Body(app, "private void SwitchProfileAutomatically(string profile)");
        int set = own.IndexOf("_switchingProfileAutomatically = true;", StringComparison.Ordinal);
        int switched = own.IndexOf("_settings.SwitchProfile(profile);", StringComparison.Ordinal);
        Assert.True(set >= 0 && switched > set);
        Assert.Contains("finally { _switchingProfileAutomatically = false; }", own);
        var ask = Body(app, "private void AskAutoProfile(string profile)");
        Assert.Contains("{ ShowActivated = false }", ask);
        Assert.Contains("_autoProfileQuestion?.Close();", ask);
    }

    [Fact]
    public void AnOpenQuestion_IsClosedWithNoChoice_WhenTheSwitchGoesOff()
    {
        var app = SourceText.Code("App.xaml.cs");
        var follow = Body(app, "private void FollowAutoProfile()");
        int off = follow.IndexOf("if (!AutoProfile.IsOn(s)) {", StringComparison.Ordinal);
        int close = follow.IndexOf("CloseAutoProfileQuestion();", off, StringComparison.Ordinal);
        int ret = follow.IndexOf("return;", off, StringComparison.Ordinal);
        Assert.True(off >= 0 && close > off && close < ret, "the off branch closes the open question before it returns");
        var close_ = Body(app, "private void CloseAutoProfileQuestion()");
        int none = close_.IndexOf("_autoProfileQuestion = null;", StringComparison.Ordinal);
        int shut = close_.IndexOf(".Close();", StringComparison.Ordinal);
        Assert.True(none >= 0 && shut > none, "the field is cleared first, so the Closed handler sees no current question and nothing switches");
    }

    [Fact]
    public void ASwitchClickedLater_NeedsTheSwitchOnAndTheProfile_AndNeverThrowsOutOfTheHandler()
    {
        var app = SourceText.Code("App.xaml.cs");
        var ask = Body(app, "private void AskAutoProfile(string profile)");
        int closed = ask.IndexOf("question.Closed +=", StringComparison.Ordinal);
        var handler = ask[closed..ask.IndexOf("_autoProfileQuestion = question;", closed, StringComparison.Ordinal)];
        int attempt = handler.IndexOf("try", StringComparison.Ordinal);
        int on = handler.IndexOf("AutoProfile.IsOn(_settings.Settings)", StringComparison.Ordinal);
        int exists = handler.IndexOf("Profiles.ContainsKey(profile)", StringComparison.Ordinal);
        int choice = handler.IndexOf("question.Choice == 0", StringComparison.Ordinal);
        int @switch = handler.IndexOf("SwitchProfileAutomatically(profile);", StringComparison.Ordinal);
        Assert.True(attempt >= 0 && choice > attempt && on > attempt && exists > attempt && @switch > on && @switch > exists, "the switch is made inside the try only when the switch is still on and the profile still exists");
        Assert.Contains("catch (Exception ex) { LogError(ex); }", handler);
    }

    [Fact]
    public void TheQuestion_NamesBothProfiles()
    {
        var en = TestStrings.English();
        Assert.Contains("{0}", en["L.AutoProfile.Body"]);
        Assert.Contains("{1}", en["L.AutoProfile.Body"]);
        foreach (var key in new[] { "L.AutoProfile.Switch", "L.AutoProfile.Stay", "L.AutoProfile.Switched" }) Assert.Contains("{0}", en[key]);
        NewKeys.InNineLanguages("L.AutoProfile.Title", "L.AutoProfile.Body", "L.AutoProfile.Switch", "L.AutoProfile.Stay", "L.AutoProfile.Switched");
    }
}
