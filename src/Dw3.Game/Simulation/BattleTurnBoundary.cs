namespace Dw3Production.Simulation;

/// <summary>Dispatches due events before a controller accepts a side's action.</summary>
internal static class BattleTurnBoundary
{
    /// <summary>Resolves due effects and reports whether the requested side still acts.</summary>
    /// <param name="state">Battle state and its queue.</param>
    /// <param name="side">Requested side.</param>
    /// <param name="rng">Battle random stream.</param>
    /// <param name="onEnd">Updates presentation after an outcome.</param>
    /// <param name="onTransition">Updates presentation when the other side is selected.</param>
    /// <returns>Whether the requested side owns the selected turn.</returns>
    internal static bool Prepare(BattleState state, BattleSide side, IBattleRng rng, Action onEnd, Action onTransition)
    {
        state.DispatchDueEvents(rng);
        while (state.ProcessPendingKnockout())
        {
            state.DispatchDueEvents(rng);
        }

        if (state.Outcome != BattleOutcome.None)
        {
            onEnd();
            return false;
        }

        if (state.HasSelectedTurn(side))
        {
            return true;
        }

        if (state.HasSelectedTurn(BattlePoisonRules.Opposite(side)))
        {
            onTransition();
        }

        return false;
    }
}
