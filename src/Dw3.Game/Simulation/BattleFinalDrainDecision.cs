namespace Dw3Production.Simulation;

/// <summary>Freezes a final enemy's copied drain roll before its script.</summary>
internal static class BattleFinalDrainDecision
{
    /// <summary>Calculates the unbounded transfer using the retained action stream.</summary>
    /// <param name="technique">Selected technique.</param>
    /// <param name="hit">Prepared hit.</param>
    /// <param name="attacker">Acting fighter.</param>
    /// <param name="rng">Action stream.</param>
    /// <returns>Amount to transfer after the script.</returns>
    internal static int? Calculate(TechData technique, BattleHitResult hit, BattleFighter attacker, IBattleRng rng)
    {
        if (technique.Effect != BattleTechniqueEffect.Drain || !hit.Landed || (rng.NextValue() & 127) >= technique.EffectChance)
        {
            return null;
        }

        int power = attacker.Special ? technique.EffectPower * 2 : technique.EffectPower;
        return hit.Damage * power / 128;
    }
}
