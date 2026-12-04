using Dw3.Data.Battle;

namespace Dw3Production.Simulation;

/// <summary>Validates restoration resources before the flow can prepare an action.</summary>
internal static class BattleFinalAcknowledgement
{
    /// <summary>Validates a detached script and binds it to the resulting prepared action.</summary>
    /// <param name="flow">Pending battle flow.</param>
    /// <param name="script">Detached script supplied by the presentation owner.</param>
    /// <param name="begin">Attempts the restoration boundary.</param>
    /// <returns>Whether the action was prepared.</returns>
    internal static bool TryStart(BattleFlowController flow, BattleActionScript script, Func<bool> begin)
    {
        try
        {
            BattleActionValidation.Validate(script);
        }
        catch (FormatException)
        {
            return false;
        }

        if (!begin())
        {
            return false;
        }

        flow.AttachFinalRestorationScript(script);
        return true;
    }
}
