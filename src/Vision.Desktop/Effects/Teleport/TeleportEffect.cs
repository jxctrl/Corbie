using System.Diagnostics;

using OpenCvSharp;

namespace Vision.Desktop.Effects.Teleport;

public sealed class TeleportEffect(IReadOnlyList<ITeleportStyle> styles, Func<long>? clock = null) : IDisposable
{
    public enum State { Visible, Vanishing, Gone, Appearing }

    private readonly Func<long> _clock = clock ?? Stopwatch.GetTimestamp;
    private readonly Lock _lock = new();
    private ITeleportStyle _selected = styles[0];
    private ITeleportStyle _active = styles[0];
    private State _state = State.Visible;
    private double _progress;
    private long _lastTick = (clock ?? Stopwatch.GetTimestamp)();
    private long _stateSince = (clock ?? Stopwatch.GetTimestamp)();
    private long _lastAnimationEnd = long.MinValue;

    /// <summary>
    /// Raised after every state change with the old state, the new one and why. The only things that change the
    /// state are: a trigger (<see cref="Toggle"/>), the end of a running animation (<see cref="Advance"/>) and an
    /// explicit <see cref="ForceVisible"/>. There is no timer that brings a hidden person back, and nothing that
    /// looks at the video: Gone stays Gone until the next deliberate trigger.
    /// </summary>
    public event Action<State, State, string>? StateChanged;

    public IReadOnlyList<ITeleportStyle> Styles => styles;

    public ITeleportStyle Style
    {
        get { lock (_lock) return _selected; }
        set { lock (_lock) _selected = value; }
    }

    public State Current
    {
        get { lock (_lock) return _state; }
    }

    /// <summary>True from the first frame of the vanish until the person is fully back: the camera must not be shown.</summary>
    public bool IsHiddenOrHiding
    {
        get { lock (_lock) return _state != State.Visible; }
    }

    /// <summary>Seconds since the last vanish/appear animation finished (infinity if none has).</summary>
    public double SecondsSinceAnimationEnd
    {
        get
        {
            lock (_lock)
                return _lastAnimationEnd == long.MinValue
                    ? double.PositiveInfinity
                    : Stopwatch.GetElapsedTime(_lastAnimationEnd, _clock()).TotalSeconds;
        }
    }

    /// <summary>Seconds since the state last changed.</summary>
    public double SecondsInState
    {
        get { lock (_lock) return Stopwatch.GetElapsedTime(_stateSince, _clock()).TotalSeconds; }
    }

    /// <summary>Starts the vanish (when visible) or the reappearance (when gone).</summary>
    /// <param name="reason">Who asked (seal, hotkey, button...), for the log.</param>
    /// <returns>False while a transition is still running.</returns>
    public bool Toggle(string reason = "toggle")
    {
        (State From, State To)? change = null;
        lock (_lock)
        {
            if (_state is not (State.Visible or State.Gone)) return false;

            bool appearing = _state == State.Gone;
            _active = _selected;
            _active.Begin(appearing);
            var from = _state;
            _state = appearing ? State.Appearing : State.Vanishing;
            _progress = 0;
            _lastTick = _clock();
            _stateSince = _lastTick;
            change = (from, _state);
        }

        StateChanged?.Invoke(change.Value.From, change.Value.To, reason);
        return true;
    }

    /// <summary>
    /// Puts the person back at once, without the animation. Only for an explicit decision (the user switched the
    /// effect off, or there is nothing left that could hide them); never called because of a failure.
    /// </summary>
    public void ForceVisible(string reason)
    {
        State from;
        lock (_lock)
        {
            from = _state;
            if (from == State.Visible) return;
            (_state, _progress) = (State.Visible, 0.0);
            _stateSince = _clock();
        }

        StateChanged?.Invoke(from, State.Visible, reason);
    }

    public TeleportFrame Advance()
    {
        (State From, State To)? change = null;
        TeleportFrame frame;
        lock (_lock)
        {
            var now = _clock();
            var elapsed = Math.Min(Stopwatch.GetElapsedTime(_lastTick, now).TotalSeconds, 0.1);
            _lastTick = now;

            if (_state is State.Vanishing or State.Appearing)
            {
                _progress += elapsed / _active.DurationSeconds;
                if (_progress >= 1)
                {
                    _progress = 1;
                    var from = _state;
                    _state = _state == State.Vanishing ? State.Gone : State.Visible;
                    _stateSince = now;
                    _lastAnimationEnd = now;
                    change = (from, _state);
                }
            }

            frame = _state switch
            {
                State.Visible => TeleportFrame.None,
                State.Gone => TeleportFrame.Hidden,
                State.Vanishing => TeleportFrame.Vanishing((float)_progress),
                _ => TeleportFrame.Appearing(1f - (float)_progress),
            };
        }

        if (change is { } c)
            StateChanged?.Invoke(c.From, c.To, "animation finished");
        return frame;
    }

    public void Transform(Mat person, Mat weights, in TeleportFrame frame) => ActiveStyle.Transform(person, weights, frame);

    public void Overlay(Mat output, in TeleportFrame frame) => ActiveStyle.Overlay(output, frame);

    private ITeleportStyle ActiveStyle
    {
        get { lock (_lock) return _active; }
    }

    public void Dispose()
    {
        foreach (var style in styles)
            style.Dispose();
    }
}
