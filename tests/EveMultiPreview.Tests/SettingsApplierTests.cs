using System;
using System.Collections.Generic;
using System.Linq;
using EveMultiPreview.Services;

namespace EveMultiPreview.Tests;

public class SettingsApplierTests
{
    private sealed class FakeTimer : IDebounceTimer
    {
        private Action? _pending;
        public int Restarts { get; private set; }
        public int Stops { get; private set; }
        public void Restart(Action onElapsed) { Restarts++; _pending = onElapsed; }
        public void Stop() { Stops++; _pending = null; }
        public void Elapse() { var a = _pending; _pending = null; a?.Invoke(); }
        public bool Armed => _pending != null;
    }

    private readonly List<string> _calls = new();
    private readonly FakeTimer _timer = new();
    private SettingsApplier NewApplier()
    {
        var a = new SettingsApplier(
            save: () => _calls.Add("save"),
            reapplyThumbnails: () => _calls.Add("thumbnails"),
            reapplyOpacity: () => _calls.Add("opacity"),
            refreshCrops: () => _calls.Add("crops"),
            timer: _timer);
        a.Applied += () => _calls.Add("applied");
        return a;
    }

    [Fact]
    public void FullChange_SavesReappliesAndRaisesApplied()
    {
        var a = NewApplier();
        a.Request(ApplyScope.Thumbnails);
        Assert.True(a.HasPending);
        Assert.Empty(_calls);
        _timer.Elapse();
        Assert.Equal(new[] { "save", "thumbnails", "applied" }, _calls);
        Assert.False(a.HasPending);
    }

    [Fact]
    public void OpacityOnly_ReappliesOpacityOnly()
    {
        var a = NewApplier();
        a.Request(ApplyScope.Opacity);
        _timer.Elapse();
        Assert.Equal(new[] { "save", "opacity", "applied" }, _calls);
    }

    [Fact]
    public void OpacityAfterFullChange_StillReappliesEverything()
    {
        var a = NewApplier();
        a.Request(ApplyScope.Thumbnails);
        a.Request(ApplyScope.Opacity);
        _timer.Elapse();
        Assert.Equal(new[] { "save", "thumbnails", "applied" }, _calls);
    }

    [Fact]
    public void FullChangeAfterOpacity_ReappliesEverything()
    {
        var a = NewApplier();
        a.Request(ApplyScope.Opacity);
        a.Request(ApplyScope.Thumbnails);
        _timer.Elapse();
        Assert.Equal(new[] { "save", "thumbnails", "applied" }, _calls);
    }

    [Fact]
    public void CropsScope_RefreshesCropsWithoutReapply()
    {
        var a = NewApplier();
        a.Request(ApplyScope.Crops);
        _timer.Elapse();
        Assert.Equal(new[] { "save", "crops", "applied" }, _calls);
    }

    [Fact]
    public void EveryRequest_RestartsTheDebounce()
    {
        var a = NewApplier();
        a.Request(ApplyScope.Thumbnails);
        a.Request(ApplyScope.Thumbnails);
        a.Request(ApplyScope.Opacity);
        Assert.Equal(3, _timer.Restarts);
        _timer.Elapse();
        Assert.Single(_calls, c => c == "save");
    }

    [Fact]
    public void ApplyNow_RunsPendingImmediately()
    {
        var a = NewApplier();
        a.Request(ApplyScope.Thumbnails);
        a.ApplyNow(ApplyScope.Crops);
        Assert.Equal(new[] { "save", "thumbnails", "crops", "applied" }, _calls);
        Assert.False(_timer.Armed);
        Assert.False(a.HasPending);
    }

    [Fact]
    public void ApplyNow_WithNothingPending_StillSaves()
    {
        var a = NewApplier();
        a.ApplyNow();
        Assert.Equal(new[] { "save", "applied" }, _calls);
    }

    [Fact]
    public void NoneScope_DoesNothing()
    {
        var a = NewApplier();
        a.Request(ApplyScope.None);
        Assert.False(a.HasPending);
        Assert.Equal(0, _timer.Restarts);
    }

    [Fact]
    public void SaveOnly_SavesAndRaisesAppliedWithoutReapply()
    {
        var a = NewApplier();
        a.Request(ApplyScope.Save);
        Assert.True(a.HasPending);
        _timer.Elapse();
        Assert.Equal(new[] { "save", "applied" }, _calls);
    }
}
