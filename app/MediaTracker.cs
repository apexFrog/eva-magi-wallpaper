using Windows.Media.Control;

namespace EvaMagiWallpaper;

internal sealed record MediaSnapshot(
    string Title,
    string Artist,
    bool Playing,
    double Position,
    double Duration);

internal static class MediaTracker
{
    private static GlobalSystemMediaTransportControlsSessionManager? _manager;

    public static async Task<MediaSnapshot> GetCurrentAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager?.GetCurrentSession();
            if (session == null)
                return new MediaSnapshot("", "", false, 0, 0);

            var props = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();

            string title = props?.Title?.Trim() ?? "";
            string artist = props?.Artist?.Trim() ?? "";
            bool playing = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            double duration = timeline != null ? Math.Max(0, (timeline.EndTime - timeline.StartTime).TotalSeconds) : 0;
            double pos = timeline != null ? Math.Max(0, (timeline.Position - timeline.StartTime).TotalSeconds) : 0;
            if (playing && timeline != null && timeline.LastUpdatedTime != DateTimeOffset.MinValue)
            {
                double delta = (DateTimeOffset.UtcNow - timeline.LastUpdatedTime.ToUniversalTime()).TotalSeconds;
                if (delta > 0 && delta < 300)
                    pos = Math.Min(duration > 0 ? duration : pos + delta, pos + delta);
            }

            return new MediaSnapshot(title, artist, playing, pos, duration);
        }
        catch
        {
            return new MediaSnapshot("", "", false, 0, 0);
        }
    }
}
