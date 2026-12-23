using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace EveMultiPreview.Services;

/// <summary>Plays a sound file (alerts, their preview, the wrap-around sound) through Windows' own media engine. WPF's player
/// needs the old Windows Media Player, an optional part of Windows 11: without it no sound was heard at all (#138).</summary>
public static class SoundPlayback
{
    /// <summary>The players at work, held until each ends so that none is collected in the middle of its sound.</summary>
    private static readonly HashSet<MediaPlayer> Playing = new();

    /// <summary>Starts <paramref name="file"/> at <paramref name="volume"/> (0 to 1), beside whatever else is playing.
    /// <paramref name="failed"/> is told why a file could not be played, on a thread of the player's. Returns what stops it.</summary>
    public static Action Play(string file, double volume, Action<string>? failed = null)
    {
        var player = new MediaPlayer { AutoPlay = false, Volume = Math.Clamp(volume, 0, 1) };
        player.CommandManager.IsEnabled = false;   // an alert is not a song: no media keys, no entry in Windows' media controls
        void Stop()
        {
            lock (Playing) if (!Playing.Remove(player)) return;
            var source = player.Source as IDisposable;
            player.Dispose();
            source?.Dispose();
        }
        // Off the player's own event thread: it is not closed from inside one of its events.
        player.MediaEnded += (_, _) => Task.Run(Stop);
        player.MediaFailed += (_, e) =>
        {
            failed?.Invoke($"{e.Error} 0x{e.ExtendedErrorCode?.HResult ?? 0:X8}");
            Task.Run(Stop);
        };
        lock (Playing) Playing.Add(player);
        try
        {
            player.Source = MediaSource.CreateFromUri(new Uri(file));
            player.Play();
        }
        catch { Stop(); throw; }
        return Stop;
    }
}
