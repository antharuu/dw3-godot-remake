namespace Dw3Production.Simulation;

/// <summary>Checks an enemy final hit while preserving its script-qualified knockout rule.</summary>
internal static class BattlePreparedFinalOutcome
{
    /// <summary>Checks the target and battle outcome.</summary>
    /// <param name="state">Owning battle.</param>
    /// <param name="target">Original player target.</param>
    /// <param name="suppressKnockout">Whether to omit knockout event insertion.</param>
    /// <returns>Whether the battle ended.</returns>
    internal static bool Check(BattleState state, BattleFighter target, bool suppressKnockout)
    {
        if (!suppressKnockout)
        {
            state.QueueKnockout(BattleSide.Player, target);
        }

        state.CheckOutcome();
        return state.Outcome != BattleOutcome.None;
    }
}
