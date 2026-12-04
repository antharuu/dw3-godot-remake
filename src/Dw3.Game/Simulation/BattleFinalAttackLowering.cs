namespace Dw3Production.Simulation;

/// <summary>Applies a final enemy's landed attack reduction at action preparation.</summary>
internal static class BattleFinalAttackLowering
{
    /// <summary>Uses the action's reserved capacity for the reduction expiry before playback.</summary>
    /// <param name="state">Battle owning the affected player.</param>
    /// <param name="technique">Selected source action.</param>
    /// <param name="hit">Calculated hit decision.</param>
    /// <param name="rng">Action random stream.</param>
    /// <param name="reservation">Exclusive final action reservation.</param>
    internal static void Apply(BattleState state, TechData technique, BattleHitResult hit, IBattleRng rng, object? reservation)
    {
        if (technique.Effect != BattleTechniqueEffect.LowerAttack || !hit.Landed)
        {
            return;
        }

        var scheduler = state.GetTechniqueScheduler();
        if (reservation is null)
        {
            throw new InvalidOperationException("final-attack-lowering-reservation-unavailable");
        }

        scheduler.BeginFinalCommit(reservation);
        try
        {
            if (!state.ApplyStatLowering(BattleSide.Enemy, technique.Effect, technique.EffectPower, rng))
            {
                throw new InvalidOperationException("final-attack-lowering-target-unavailable");
            }
        }
        finally
        {
            scheduler.PauseFinalCommit(reservation);
        }
    }
}
