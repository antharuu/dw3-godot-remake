namespace Dw3Production.Simulation;

/// <summary>Enables the copied critical effect without changing ordinary battle settings.</summary>
internal static class BattleFinalCriticalResolver
{
    /// <summary>Selects the hit resolver for a prepared final action.</summary>
    /// <param name="state">Battle containing the current critical policy.</param>
    /// <param name="technique">Selected technique.</param>
    /// <param name="rng">Action random stream.</param>
    /// <returns>Resolver with the copied critical effect enabled.</returns>
    internal static BattleHitResolver For(BattleState state, TechData technique, IBattleRng rng) =>
        new(state.Boost, state.AllowCritical || IsCopiedCritical(state, technique), rng);

    /// <summary>Identifies the copied critical action of the final enemy.</summary>
    /// <param name="state">Current battle.</param>
    /// <param name="technique">Selected technique.</param>
    /// <returns>Whether the source critical roll is required.</returns>
    private static bool IsCopiedCritical(BattleState state, TechData technique) =>
        state.BattleId == 0x144 && state.Kind == 6 && technique.Id == 440 && technique.Effect == BattleConst.TechEffectCritical;
}
