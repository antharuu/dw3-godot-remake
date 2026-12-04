namespace Dw3Production.Simulation;

/// <summary>Stops automatic redispatch after an interrupted final natural preparation.</summary>
internal sealed class BattleFinalNaturalFailureGuard
{
    private BattleState? _state;

    /// <summary>Gets the preparation exception retained for diagnostics.</summary>
    internal Exception? Failure { get; private set; }

    /// <summary>Clears a failure only when a different battle state is started.</summary>
    /// <param name="state">Battle state to guard.</param>
    internal void ResetFor(BattleState state)
    {
        if (!ReferenceEquals(_state, state))
        {
            Failure = null;
            _state = state;
        }
    }

    /// <summary>Retains an exception after an earlier enemy-boundary mutation.</summary>
    /// <param name="error">Failure observed by the flow boundary.</param>
    internal void Record(Exception error) => Failure = error;

    /// <summary>Attempts preparation once and retains a failure instead of retrying an advanced stream.</summary>
    /// <param name="state">Owning battle.</param>
    /// <param name="rng">Action random stream.</param>
    /// <param name="context">Prepared action, when successful.</param>
    /// <param name="blocked">Whether dispatch must remain paused.</param>
    /// <returns>Whether the final action path owns this dispatch.</returns>
    internal bool TryStart(BattleState state, IBattleRng rng, out ActionSequenceContext? context, out bool blocked)
    {
        try
        {
            return BattleFinalNaturalAction.TryStart(state, rng, out context, out blocked);
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException or IOException or ArgumentException or OverflowException)
        {
            Failure = error;
            context = null;
            blocked = true;
            return true;
        }
    }
}
