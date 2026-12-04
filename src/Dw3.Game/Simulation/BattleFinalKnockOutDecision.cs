namespace Dw3Production.Simulation;

/// <summary>Freezes a copied final technique's knockout decision on detached fighters.</summary>
internal static class BattleFinalKnockOutDecision
{
    /// <summary>Rolls the source knockout marker without mutating battle state.</summary>
    /// <param name="technique">Selected technique.</param>
    /// <param name="hit">Calculated hit.</param>
    /// <param name="attacker">Detached attacker.</param>
    /// <param name="target">Detached target.</param>
    /// <param name="rng">Action random stream.</param>
    /// <returns>Hit with a frozen knockout marker when successful.</returns>
    internal static BattleHitResult Mark(TechData technique, BattleHitResult hit, BattleFighter attacker, BattleFighter target, IBattleRng rng)
    {
        if (technique.Effect != BattleTechniqueEffect.KnockOut || !hit.Landed)
        {
            return hit;
        }

        return BattleControlStatusRules.RollSucceeds(technique.EffectChance, attacker, target, Resist.KnockOut, 6, rng)
            ? hit with { KnockOut = true }
            : hit;
    }
}
