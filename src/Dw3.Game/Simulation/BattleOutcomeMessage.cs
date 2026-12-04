namespace Dw3Production.Simulation;

/// <summary>Maps terminal outcomes to the existing battle messages.</summary>
internal static class BattleOutcomeMessage
{
    /// <summary>Emits the appropriate message for a win or loss.</summary>
    /// <param name="outcome">Current battle outcome.</param>
    /// <param name="set">Message sink.</param>
    internal static void Apply(BattleOutcome outcome, Action<string> set)
    {
        if (outcome == BattleOutcome.Won)
        {
            set("won");
        }
        else if (outcome == BattleOutcome.Lost)
        {
            set("lost");
        }
    }
}
