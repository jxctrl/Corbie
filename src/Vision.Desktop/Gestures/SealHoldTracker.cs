namespace Vision.Desktop.Gestures;

/// <summary>Progress of the seal hold, for the on-screen indicator.</summary>
public readonly record struct SealProgress(bool HandVisible, bool SealPosed, double Held01)
{
    public static readonly SealProgress None = new(false, false, 0);
}

/// <summary>
/// Turns a stream of "is the seal posed right now?" samples into one trigger per deliberate seal.
/// <list type="bullet">
/// <item>The seal must be held for <see cref="HoldSeconds"/>; a brief detector dropout (a blurred frame, up to
/// <see cref="GraceSeconds"/>) does not restart the hold.</item>
/// <item>After a trigger the seal has to be <b>released</b>: gone for <see cref="ReleaseSeconds"/> without a
/// single posed sample. A seal that is simply kept up - or that the detector loses and finds again - can
/// therefore never fire a second time. That is what keeps a hidden person hidden while the hand is still up.</item>
/// <item>While a transition runs (<c>blocked</c>) nothing is counted at all, and after it ended the tracker
/// stays quiet for <see cref="SettleSeconds"/> and needs a fresh release before it arms again.</item>
/// <item>No trigger sooner than <see cref="CooldownSeconds"/> after the previous one.</item>
/// </list>
/// Pure logic with an explicit clock, so it is unit-testable.
/// </summary>
public sealed class SealHoldTracker
{
    private double _holdStart = double.NaN;
    private double _lastPosed = double.NegativeInfinity;
    private double _readyAt = double.NegativeInfinity;
    private bool _armed = true;
    private bool _wasBlocked;

    public double HoldSeconds { get; set; } = 0.6;

    /// <summary>How long the seal may be missed (bad frame, motion blur) without restarting the hold.</summary>
    public double GraceSeconds { get; set; } = 0.25;

    public double CooldownSeconds { get; set; } = 1.2;

    /// <summary>How long the seal must be completely absent after a trigger before the next one can arm.</summary>
    public double ReleaseSeconds { get; set; } = 1.0;

    /// <summary>Quiet time after a transition has finished (the hand is usually still coming down).</summary>
    public double SettleSeconds { get; set; } = 0.8;

    /// <summary>True when the next held seal would fire (the previous one was released).</summary>
    public bool IsArmed => _armed;

    /// <summary>Feeds one sample. Returns true exactly when the trigger fires.</summary>
    /// <param name="blocked">A vanish/appear transition is running (or the trigger is disabled): samples are ignored.</param>
    public bool Update(bool posed, bool handVisible, double now, out SealProgress progress, bool blocked = false)
    {
        if (blocked)
        {
            // Nothing counts while the crows fly. The pose is still remembered, so a hand that stays up until
            // the animation ends has to come down before the next trigger.
            _wasBlocked = true;
            _armed = false;
            _holdStart = double.NaN;
            if (posed) _lastPosed = now;
            progress = new SealProgress(handVisible, posed, 0);
            return false;
        }

        if (_wasBlocked)
        {
            _wasBlocked = false;
            _armed = false;
            _holdStart = double.NaN;
            _readyAt = Math.Max(_readyAt, now + SettleSeconds);
        }

        // Release: the seal has been completely gone for long enough (and the cooldown is over). Judged before this
        // sample, so a seal raised again after a real pause arms - and starts its hold - on its very first sample.
        if (!_armed && now >= _readyAt && now - _lastPosed >= ReleaseSeconds)
            _armed = true;

        if (posed)
        {
            // A new hold starts only after a real gap, not after a single missed sample.
            if (double.IsNaN(_holdStart) || now - _lastPosed > GraceSeconds)
                _holdStart = now;
            _lastPosed = now;

            double held = now - _holdStart;
            progress = new SealProgress(true, true, Math.Clamp(held / HoldSeconds, 0, 1));

            if (_armed && held >= HoldSeconds && now >= _readyAt)
            {
                _armed = false;
                _readyAt = now + CooldownSeconds;
                return true;
            }
            return false;
        }

        if (!double.IsNaN(_holdStart) && now - _lastPosed <= GraceSeconds)
        {
            // Inside the grace window: keep showing the hold, do not restart it.
            double held = _lastPosed - _holdStart;
            progress = new SealProgress(handVisible, false, Math.Clamp(held / HoldSeconds, 0, 1));
            return false;
        }

        _holdStart = double.NaN;
        progress = new SealProgress(handVisible, false, 0);
        return false;
    }

    public void Reset()
    {
        _holdStart = double.NaN;
        _lastPosed = double.NegativeInfinity;
        _readyAt = double.NegativeInfinity;
        _armed = true;
        _wasBlocked = false;
    }
}
