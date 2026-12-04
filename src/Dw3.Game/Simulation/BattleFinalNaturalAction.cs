namespace Dw3Production.Simulation;

/// <summary>Prepares the last final fighter's natural action without applying its hit.</summary>
internal static class BattleFinalNaturalAction
{
    /// <summary>Starts a supported natural turn, leaving its decision for playback commit.</summary>
    /// <param name="state">Current battle.</param>
    /// <param name="rng">Action random stream.</param>
    /// <param name="context">Prepared presentation, or null for a skipped sleeping turn.</param>
    /// <returns>Whether this is the final natural turn.</returns>
    /// <param name="blocked">Whether another final action owns the emergency slot.</param>
    internal static bool TryStart(BattleState state, IBattleRng rng, out ActionSequenceContext? context, out bool blocked)
    {
        blocked = false;
        context = null;
        if (state.BattleId != 0x144 || state.Kind != 6)
        {
            return false;
        }

        var actor = state.ActiveEnemyFighter;
        var target = state.ActivePlayerFighter;
        if (actor is not { IsKnockedOut: false } || target is not { IsKnockedOut: false } || actor.Techs.Length == 0)
        {
            throw new InvalidOperationException("final-natural-fighter-unavailable");
        }

        var tech = BattleEnemyTechniqueLookup.Find(state, new EnemyDecision(EnemyActionKind.Technique1, actor.Techs[0], -1));
        bool sleeping = (actor.Flags & FighterFlags.Asleep) != 0;
        if (!sleeping && !Supported(actor, tech))
        {
            throw new InvalidOperationException("final-natural-technique-unsupported");
        }

        object? reservation = sleeping ? null : state.GetTechniqueScheduler().ReserveFinalReactionSlot();
        if (!sleeping && reservation is null)
        {
            blocked = true;
            return true;
        }

        context = Prepare(state, rng, tech, actor, target, reservation);
        return true;
    }

    /// <summary>Transfers an acquired token to the frozen hit or releases it on failure.</summary>
    /// <param name="state">Battle owning the scheduled turn.</param>
    /// <param name="rng">Action random stream.</param>
    /// <param name="tech">Selected technique, absent for sleep.</param>
    /// <param name="actor">Acting fighter.</param>
    /// <param name="target">Target fighter.</param>
    /// <param name="reservation">Exclusive token, absent for sleep.</param>
    /// <returns>Prepared hit or null for a skipped turn.</returns>
    private static ActionSequenceContext? Prepare(BattleState state, IBattleRng rng, TechData? tech, BattleFighter actor, BattleFighter target, object? reservation)
    {
        bool transferred = false;
        try
        {
            if (!state.BeginEnemyTurn())
            {
                return null;
            }

            state.AdvanceEnemyTurn(rng);
            if (reservation is null)
            {
                return null;
            }

            var prepared = new BattlePreparedFinalHit(state, tech ?? throw new InvalidOperationException("final-natural-technique-unavailable"), rng, reservation: reservation);
            var context = ActionSequenceContext.TryCapture(BattleSide.Enemy, tech, actor.Id, target.Id, [prepared.Hit])!
                with
            { PreparedFinalHit = prepared };
            transferred = true;
            return context;
        }
        finally
        {
            if (!transferred && reservation is not null)
            {
                state.GetTechniqueScheduler().EndFinalCommit(reservation);
            }
        }
    }

    /// <summary>Checks the subset representable by a deferred single-hit transaction.</summary>
    /// <param name="actor">Acting final fighter.</param>
    /// <param name="tech">Selected source technique.</param>
    /// <returns>Whether preparation can safely defer all represented effects.</returns>
    private static bool Supported(BattleFighter actor, TechData? tech)
    {
        if (tech is null || tech.Script <= 0 || tech.Effect is not (0 or BattleTechniqueEffect.NoSpecialEffect or BattleTechniqueEffect.Poison or BattleTechniqueEffect.Paralysis or BattleTechniqueEffect.Confusion or BattleTechniqueEffect.Sleep or BattleTechniqueEffect.KnockOut or BattleTechniqueEffect.Drain or BattleConst.TechEffectCritical or BattleTechniqueEffect.LowerAttack)
            || tech.Kind == 3 || tech.Icon is not (BattleConst.TechPhysical or BattleConst.TechMagic))
        {
            return false;
        }

        var view = actor.CalculationView();
        view.RefreshStats();
        return view.Stats.TripleHit == 0 || tech.Script is >= 11 and <= 12;
    }
}
