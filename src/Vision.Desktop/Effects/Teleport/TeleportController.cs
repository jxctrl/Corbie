namespace Vision.Desktop.Effects.Teleport;

/// <summary>What a trigger request led to.</summary>
public enum TeleportOutcome
{
    /// <summary>The vanish or the reappearance started.</summary>
    Started,

    /// <summary>A transition is running, or one has only just finished: the request is dropped.</summary>
    Busy,

    /// <summary>The matting/compositing stage is not loaded.</summary>
    NotReady,

    /// <summary>There is no clean room plate: vanishing would leave a blurred silhouette, so it is refused.</summary>
    NoPlate,

    /// <summary>The empty room is being captured.</summary>
    Calibrating,
}

public readonly record struct TeleportReadiness(bool CompositorReady, bool PlateAvailable, bool Calibrating);

/// <summary>
/// The single place every trigger (hand seal, global hotkey, F11, in-window key, button) goes through, so they all
/// obey the same rules and none of them can restore a hidden person by accident:
/// <list type="bullet">
/// <item>VISIBLE + trigger = vanish, but only with a loaded compositor and a clean plate.</item>
/// <item>HIDDEN + trigger = reappear. HIDDEN is left only this way (or by an explicit switch-off elsewhere).</item>
/// <item>Triggers during a transition, and in the first <see cref="LockoutSeconds"/> after one, are dropped.</item>
/// </list>
/// </summary>
public sealed class TeleportController(TeleportEffect effect, Func<TeleportReadiness> readiness)
{
    /// <summary>A trigger right after an animation ended is almost certainly the same gesture or a double press.</summary>
    public const double LockoutSeconds = 0.5;

    public TeleportOutcome Request(string source)
    {
        var state = effect.Current;
        if (state is TeleportEffect.State.Vanishing or TeleportEffect.State.Appearing)
            return TeleportOutcome.Busy;
        if (effect.SecondsSinceAnimationEnd < LockoutSeconds)
            return TeleportOutcome.Busy;

        var ready = readiness();
        if (ready.Calibrating)
            return TeleportOutcome.Calibrating;

        if (state == TeleportEffect.State.Visible)
        {
            if (!ready.CompositorReady) return TeleportOutcome.NotReady;
            if (!ready.PlateAvailable) return TeleportOutcome.NoPlate;
        }
        else if (!ready.CompositorReady)
        {
            // Hidden, but nothing is left that could play the crows: the person is simply shown again, because
            // the user asked for it (this is the trigger, never a failure).
            effect.ForceVisible($"{source}: appear without compositor");
            return TeleportOutcome.Started;
        }

        return effect.Toggle(source) ? TeleportOutcome.Started : TeleportOutcome.Busy;
    }
}
