namespace Dw3Production.Simulation;

/// <summary>Starts the final enemy's already scheduled restoration action.</summary>
internal static class BattleFinalRestorationAction
{
    /// <summary>Resolves the source technique without a second turn or MP debit.</summary>
    /// <param name="state">Active battle state.</param>
    /// <param name="rng">Shared random stream.</param>
    /// <param name="techniqueSlot">Source technique slot; restoration uses slot two.</param>
    /// <param name="suppressKnockout">Whether the triggering action suppresses knockout insertion.</param>
    /// <param name="reservation">Already held restoration token, if any.</param>
    /// <returns>Frozen action context, or null when the required technique is unavailable.</returns>
    internal static ActionSequenceContext? Start(BattleState state, IBattleRng rng, int techniqueSlot = 2, bool suppressKnockout = false, object? reservation = null)
    {
        var attacker = state.ActiveEnemyFighter;
        var target = state.ActivePlayerFighter;
        if (attacker is not { IsKnockedOut: false } || target is not { IsKnockedOut: false }
            || techniqueSlot < 0 || attacker.Techs.Length <= techniqueSlot
            || !state.Techs.TryGetValue(attacker.Techs[techniqueSlot], out TechData? tech) || tech.Script <= 0
            || tech.Effect is not (0 or BattleTechniqueEffect.NoSpecialEffect) || tech.Kind == 3
            || tech.Icon is not (BattleConst.TechPhysical or BattleConst.TechMagic))
        {
            return null;
        }

        var view = attacker.CalculationView();
        view.RefreshStats();
        if (view.Stats.TripleHit != 0 && tech.Script is not (>= 11 and <= 12))
        {
            return null;
        }

        bool needsReservation = NeedsReservation(state, techniqueSlot);
        reservation ??= needsReservation ? state.GetTechniqueScheduler().ReserveFinalReactionSlot() : null;
        if (!ReservationReady(state, needsReservation, reservation))
        {
            return null;
        }

        try
        {
            var prepared = new BattlePreparedFinalHit(state, tech, rng, suppressKnockout, reservation, retaliation: techniqueSlot == 1);
            var context = ActionSequenceContext.TryCapture(BattleSide.Enemy, tech, attacker.Id, target.Id, [prepared.Hit]);
            return context! with { PreparedFinalHit = prepared };
        }
        catch
        {
            if (reservation is not null)
            {
                state.GetTechniqueScheduler().EndFinalCommit(reservation);
            }

            throw;
        }
    }

    /// <summary>Checks an optional reservation without consuming the action RNG.</summary>
    /// <param name="state">Owning battle.</param>
    /// <param name="required">Whether this action requires a reservation.</param>
    /// <param name="reservation">Current token, if present.</param>
    /// <returns>Whether preparation may proceed.</returns>
    private static bool ReservationReady(BattleState state, bool required, object? reservation) =>
        !required || (reservation is not null && state.GetTechniqueScheduler().OwnsFinalReservation(reservation));

    /// <summary>Limits the extra slot to final reaction and restoration actions.</summary>
    /// <param name="state">Owning battle.</param>
    /// <param name="slot">Enemy technique slot.</param>
    /// <returns>Whether this action needs exclusive capacity.</returns>
    private static bool NeedsReservation(BattleState state, int slot) =>
        slot == 1 || (slot == 2 && state.BattleId == 0x144 && state.Kind == 6);
}
