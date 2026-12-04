namespace Dw3Production.Simulation;

/// <summary>Freezes copied final control-status decisions on detached calculation views.</summary>
internal static class BattleFinalParalysisDecision
{
    /// <summary>Marks a landed supported control technique without mutating either live fighter.</summary>
    /// <param name="technique">Selected copied technique.</param>
    /// <param name="hit">Previously calculated hit.</param>
    /// <param name="attacker">Detached acting fighter with refreshed stats.</param>
    /// <param name="target">Detached target fighter with refreshed stats.</param>
    /// <param name="rng">Action's shared random stream.</param>
    /// <returns>Hit with a frozen status strength when the effect roll succeeds.</returns>
    internal static BattleHitResult Mark(TechData technique, BattleHitResult hit, BattleFighter attacker, BattleFighter target, IBattleRng rng)
    {
        if (technique.Effect is not (BattleTechniqueEffect.Poison or BattleTechniqueEffect.Paralysis or BattleTechniqueEffect.Confusion or BattleTechniqueEffect.Sleep) || !hit.Landed)
        {
            return hit;
        }

        int resistance = technique.Effect switch { BattleTechniqueEffect.Paralysis => Resist.Paralysis, BattleTechniqueEffect.Confusion => Resist.Confusion, _ => Resist.Sleep };
        int element = technique.Effect switch { BattleTechniqueEffect.Paralysis => 4, BattleTechniqueEffect.Confusion => 3, _ => 2 };
        bool succeeds = technique.Effect == BattleTechniqueEffect.Poison
            ? BattlePoisonRules.RollSucceeds(technique.EffectChance, attacker, target, rng)
            : BattleControlStatusRules.RollSucceeds(technique.EffectChance, attacker, target, resistance, element, rng);
        int strength = attacker.Special ? technique.EffectPower * 2 : technique.EffectPower;
        return succeeds ? hit with { StatusStrength = strength } : hit;
    }
}
