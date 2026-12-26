namespace Kadr;

internal sealed class TrimSelection
{
    private readonly TimeSpan duration;
    private readonly VideoTiming timing;
    private TimeSpan[] starts = [], ends = [];

    public TrimSelection(TimeSpan duration, VideoTiming timing)
    {
        this.duration = End = duration;
        this.timing = timing;
    }

    public TimeSpan Start { get; private set; }
    public TimeSpan End { get; private set; }
    public TimeSpan Length => End - Start;
    public bool Changed => Start > TimeSpan.Zero || End < duration;
    public bool CanMoveStart => starts.Length != 1;
    public bool SnapsToKeyframes { get; private set; }
    public TimeSpan LastPicture => End - TimeSpan.FromTicks(Math.Min(timing.FrameDuration.Ticks, Length.Ticks) / 2);

    public void SetCutPoints(TimeSpan[] startPoints, TimeSpan[] endPoints, bool keyframesOnly)
    {
        starts = startPoints.Where(at => at < duration).ToArray();
        ends = [.. endPoints.Where(at => at < duration), duration];
        SnapsToKeyframes = keyframesOnly;
    }

    public TimeSpan Clamp(TimeSpan position) => position < Start ? Start : position > End ? End : position;

    public TimeSpan Move(bool left, TimeSpan requested)
    {
        var choices = left ? starts : ends;
        var at = choices.Length == 0 ? SnapToFrame(requested) : Nearest(choices, requested, left);
        if (left)
        {
            if (at >= End) at = SnapToFrame(End - timing.FrameDuration);
            if (at >= TimeSpan.Zero && at < End) Start = at;
            return Start;
        }
        if (at <= Start) at = SnapToFrame(Start + timing.FrameDuration);
        if (at <= duration && at > Start) End = at;
        return End;
    }

    private TimeSpan SnapToFrame(TimeSpan at)
    {
        if (at <= TimeSpan.Zero) return TimeSpan.Zero;
        if (at >= duration) return duration;
        var snapped = TimeSpan.FromSeconds(Math.Round(at.TotalSeconds * timing.FrameRate) / timing.FrameRate);
        return duration - snapped < timing.FrameDuration / 2 ? duration : snapped;
    }

    private TimeSpan Nearest(TimeSpan[] choices, TimeSpan at, bool left)
    {
        var index = Array.BinarySearch(choices, at);
        if (index < 0)
        {
            index = ~index;
            if (index == choices.Length || (index > 0 && at - choices[index - 1] < choices[index] - at))
                index--;
        }
        if (left && choices[index] >= End)
        {
            var upper = Array.BinarySearch(choices, End);
            index = (upper >= 0 ? upper : ~upper) - 1;
        }
        if (!left && choices[index] <= Start)
        {
            var lower = Array.BinarySearch(choices, Start);
            index = lower >= 0 ? lower + 1 : ~lower;
        }
        return choices[index];
    }
}
