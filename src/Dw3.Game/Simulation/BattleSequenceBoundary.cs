namespace Dw3Production.Simulation;

/// <summary>Protects deferred final actions from premature public completion.</summary>
internal static class BattleSequenceBoundary
{
    /// <summary>Takes an ordinary or committed context; retains an uncommitted final hit.</summary>
    /// <param name="context">Current context.</param>
    /// <param name="remaining">Context that must remain owned by the flow.</param>
    /// <returns>Consumed context, or null when protected.</returns>
    internal static ActionSequenceContext? Take(ActionSequenceContext? context, out ActionSequenceContext? remaining)
    {
        bool held = context?.PreparedFinalHit is { IsCommitted: false };
        remaining = held ? context : null;
        return held ? null : context;
    }

    /// <summary>Invokes completion only after a deferred hit has committed.</summary>
    /// <param name="context">Current context.</param>
    /// <param name="complete">Ordinary completion action.</param>
    internal static void Complete(ActionSequenceContext? context, Action complete)
    {
        if (context?.PreparedFinalHit is not { IsCommitted: false })
        {
            complete();
        }
    }
}
