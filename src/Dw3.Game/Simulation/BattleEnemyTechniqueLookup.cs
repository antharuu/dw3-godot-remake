namespace Dw3Production.Simulation;

/// <summary>Resolves an enemy action without modifying the shared technique catalogue.</summary>
internal static class BattleEnemyTechniqueLookup
{
    /// <summary>Returns the prepared copy for the final action, otherwise the catalogue entry.</summary>
    /// <param name="state">Current battle and its detached final copy.</param>
    /// <param name="decision">Selected enemy action.</param>
    /// <returns>The action technique, or null when absent.</returns>
    internal static TechData? Find(BattleState state, EnemyDecision decision)
    {
        if (decision.IsTechnique && decision.TechId == 440 && state.Kind == 6 && state.FinalCopiedTechnique is { } copy)
        {
            return copy;
        }

        return state.Techs.TryGetValue(decision.TechId, out var tech) ? tech : null;
    }
}
