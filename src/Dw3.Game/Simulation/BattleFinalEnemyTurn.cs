namespace Dw3Production.Simulation;

/// <summary>Dispatches the last final fighter's scheduled attack independently of ordinary AI rows.</summary>
internal static class BattleFinalEnemyTurn
{
    /// <summary>Selects the final-specific dispatcher only for the final encounter.</summary>
    /// <param name="state">Owning state.</param>
    /// <param name="ordinary">Ordinary enemy turn resolver.</param>
    /// <param name="rng">Shared random stream.</param>
    /// <returns>Resolved action.</returns>
    internal static EnemyDecision Dispatch(BattleState state, EnemyTurnResolver ordinary, IBattleRng rng) =>
        state.BattleId == 0x144 && state.Kind == 6 ? Run(state, rng) : ordinary.RunTurn(rng);

    /// <summary>Validates the supported hit path before consuming a scheduled turn.</summary>
    /// <param name="state">Owning battle state.</param>
    /// <param name="tech">Selected action.</param>
    /// <returns>Whether the action can be resolved without a resource rejection.</returns>
    private static bool CanResolve(BattleState state, TechData tech) =>
        state.ActivePlayerFighter is { IsKnockedOut: false }
        && BattleTechniqueEffectResolver.RequiresHitSequence(tech)
        && BattleTechniqueEffectResolver.CanExecute(BattleSide.Enemy, tech)
        && DoubleMagicTechniqueSelector.HasRequiredDamageEntries(tech, state.Techs);

    /// <summary>Rearms the selected turn, then executes the fighter's first technique without MP cost.</summary>
    /// <param name="state">Owning battle state.</param>
    /// <param name="rng">Shared battle random stream.</param>
    /// <returns>Selected technique decision, or no action when the turn cannot be taken.</returns>
    private static EnemyDecision Run(BattleState state, IBattleRng rng)
    {
        var enemy = state.ActiveEnemyFighter;
        if (enemy is not { IsKnockedOut: false } || enemy.Techs.Length == 0)
        {
            return EnemyDecision.None;
        }

        var decision = new EnemyDecision(EnemyActionKind.Technique1, enemy.Techs[0], -1);
        var tech = BattleEnemyTechniqueLookup.Find(state, decision)
            ?? throw new InvalidOperationException($"final-enemy-technique-not-found technique={decision.TechId}");
        if (!CanResolve(state, tech))
        {
            throw new InvalidOperationException("final-enemy-technique-unsupported");
        }

        if (!state.BeginEnemyTurn())
        {
            return EnemyDecision.None;
        }

        state.AdvanceEnemyTurn(rng);
        if ((enemy.Flags & FighterFlags.Asleep) != 0)
        {
            return EnemyDecision.None;
        }

        if (!new EnemyTurnResolver(state).ResolveFinalRestoration(tech, rng))
        {
            throw new InvalidOperationException("final-enemy-technique-unsupported");
        }

        state.CheckOutcome();
        return decision;
    }
}
