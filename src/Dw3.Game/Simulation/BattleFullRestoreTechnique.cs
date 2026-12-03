namespace Dw3Production.Simulation;

/// <summary>Applies the qualified party restoration and defense effect of technique 0x177.</summary>
/// <remarks>The caller owns command eligibility, turn, MP cost and presentation.</remarks>
public static class BattleFullRestoreTechnique
{
    /// <summary>Applies a supplied technique record using the active battle random stream.</summary>
    /// <param name="state">Battle containing the player party.</param>
    /// <param name="technique">Decoded technique whose effect power supplies the defense change.</param>
    /// <param name="rng">Battle stream used for each occupied slot's expiry.</param>
    public static void Apply(BattleState state, TechData technique, IBattleRng rng)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(technique);
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentOutOfRangeException.ThrowIfNotEqual(technique.Id, 0x177);
        if (state.ActivePlayerFighter is null)
        {
            throw new InvalidOperationException("Technique 0x177 requires an active player fighter.");
        }

        for (int slot = 0; slot < state.Players.Length; slot++)
        {
            if (BattleFullRestore.ApplySlot(state, slot))
            {
                ApplyDefense(state, slot, technique.EffectPower, rng);
            }
        }
    }

    /// <summary>Changes defense and schedules its independently drawn expiry.</summary>
    /// <param name="state">Battle containing the player party.</param>
    /// <param name="slot">Occupied stable slot.</param>
    /// <param name="power">Technique effect power in 128ths.</param>
    /// <param name="rng">Battle random stream.</param>
    private static void ApplyDefense(BattleState state, int slot, int power, IBattleRng rng)
    {
        BattleFighter fighter = state.Players[slot]!;
        fighter.RefreshStats();
        if (fighter.Hp != 0)
        {
            ChangeDefense(fighter, power);
        }

        int spirit = state.ActivePlayerFighter!.GetPlayerSourceSpirit();
        int delay = BattleActionDelay.Calculate(BattleActionDelayKind.BoostExpiry, 0, 0, spirit, rng);
        BattleTurnScheduler scheduler = state.GetTechniqueScheduler();
        if (scheduler.CanScheduleDefenseExpiry(slot))
        {
            scheduler.EnqueueControlExpiry(BattleScheduledEventKind.DefenseBoostEnd, BattleSide.Player, slot, delay);
        }
    }

    /// <summary>Changes the resolved defense boost for a nonzero-HP fighter.</summary>
    /// <param name="fighter">Fighter with a freshly resolved defense.</param>
    /// <param name="power">Technique effect power in 128ths.</param>
    private static void ChangeDefense(BattleFighter fighter, int power)
    {
        int previous = fighter.Boosts[1];
        int basis = fighter.Stats.Stats[BattleStat.Defense] - previous;
        int changed = previous + ((basis * power) / 128);
        changed = Math.Max(changed, -(basis / 2));
        fighter.Boosts[1] = Math.Min(changed, basis);
        fighter.RefreshStats();
    }
}
