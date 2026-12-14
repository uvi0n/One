using System;

namespace DynamicIsland.Services;

/// <summary>Keeps one stable Windows media timeline per track. Call under the media service lock.</summary>
internal sealed class MediaTimeline
{
    internal TimeSpan Position { get; private set; }
    internal TimeSpan Duration { get; private set; }
    internal DateTimeOffset UpdatedAt { get; private set; }

    private (TimeSpan Position, TimeSpan Duration, DateTimeOffset ReportedAt)? _lastReport;
    private DateTimeOffset _seekUntil;

    internal void Reset()
    {
        _lastReport = null;
        ClearAnchor();
    }

    private void ClearAnchor()
    {
        Position = Duration = TimeSpan.Zero;
        UpdatedAt = _seekUntil = default;
    }

    internal void TrackChanged(DateTimeOffset now)
    {
        // A provider can publish the new song's initial timeline just before its title.
        // Keep a fresh, near-start anchor; otherwise reject repeated samples from the old song.
        if (UpdatedAt != default && now - UpdatedAt <= TimeSpan.FromSeconds(2)
            && Position <= TimeSpan.FromSeconds(3))
        {
            _seekUntil = default;
            return;
        }
        ClearAnchor();
    }

    internal bool Observe(TimeSpan position, TimeSpan duration, DateTimeOffset reportedAt, DateTimeOffset now, bool playing)
    {
        if (position < TimeSpan.Zero) position = TimeSpan.Zero;
        if (duration < TimeSpan.Zero) duration = TimeSpan.Zero;
        // An unknown duration must not wipe out a valid seek bar for the same track.
        if (duration == TimeSpan.Zero && (Duration > TimeSpan.Zero ||
            position == TimeSpan.Zero && Position > TimeSpan.Zero)) return false;

        bool stamped = reportedAt.Year >= 2000 && reportedAt <= now + TimeSpan.FromSeconds(5);
        var report = (position, duration, stamped ? reportedAt : default);
        if (_lastReport == report) return false;
        if (stamped && _lastReport is { ReportedAt: var previous } && previous != default &&
            reportedAt < previous && UpdatedAt != default) return false;

        var at = stamped && reportedAt <= now ? reportedAt : now;
        if (now < _seekUntil)
        {
            var actual = playing ? position + (now - at) : position;
            if ((actual - At(now, playing)).Duration() > TimeSpan.FromSeconds(2)) return false;
            _seekUntil = default;
        }

        _lastReport = report;
        Position = duration > TimeSpan.Zero && position > duration ? duration : position;
        Duration = duration;
        UpdatedAt = at;
        return true;
    }

    internal void PlaybackChanged(bool wasPlaying, DateTimeOffset now)
    {
        Position = At(now, wasPlaying);
        if (UpdatedAt != default) UpdatedAt = now;
    }

    internal void Seeked(TimeSpan position, DateTimeOffset now)
    {
        Position = Duration > TimeSpan.Zero && position > Duration ? Duration : position;
        UpdatedAt = now;
        _seekUntil = now + TimeSpan.FromSeconds(2);
    }

    internal TimeSpan At(DateTimeOffset now, bool playing)
    {
        var position = Position;
        if (playing && UpdatedAt != default && now > UpdatedAt) position += now - UpdatedAt;
        return Duration > TimeSpan.Zero && position > Duration ? Duration : position;
    }
}
