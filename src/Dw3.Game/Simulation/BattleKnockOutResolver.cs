namespace Dw3Production.Simulation;

/// <summary>Applies the source immediate-knock-out effect without coupling its roll to a damage formula.</summary>
public static class BattleKnockOutResolver
{
    /// <summary>Attempts the effect-6 roll against the opposing active fighter and commits its knock-out transition on success.</summary>
    /// <param name="state">Battle containing the source and target fighters.</param>
    /// <param name="attackerSide">Side that landed the effect-6 technique.</param>
    /// <param name="chance">Extracted base application chance.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns><see langword="true"/> when the target is immediately knocked out, otherwise <see langword="false"/> without mutation.</returns>
    public static bool TryApply(BattleState state, BattleSide attackerSide, int chance, IBattleRng rng)
    {
        BattleSide targetSide = BattlePoisonRules.Opposite(attackerSide);
        return TryApply(state, attackerSide, state.FighterFor(targetSide), chance, rng, requireLivingTarget: true);
    }

    /// <summary>Attempts the effect-6 roll for the original target of a valid landed hit, retaining that action's target after ordinary damage knocked it out.</summary>
    /// <param name="state">Battle containing the source and target fighters.</param>
    /// <param name="attackerSide">Side that landed the effect-6 technique.</param>
    /// <param name="target">Original target captured before the landed hit sequence.</param>
    /// <param name="chance">Extracted base application chance.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns><see langword="true"/> when the source roll succeeds for the original target, otherwise <see langword="false"/>.</returns>
    public static bool TryApplyAfterLandedHit(BattleState state, BattleSide attackerSide, BattleFighter target, int chance, IBattleRng rng) =>
        TryApply(state, attackerSide, target, chance, rng, requireLivingTarget: false);

    /// <summary>Marks a player hit only when it belongs to an ordinary effect-6 technique.</summary>
    /// <param name="state">Battle.</param>
    /// <param name="tech">Technique.</param>
    /// <param name="target">Target.</param>
    /// <param name="rng">Random stream.</param>
    /// <param name="ordinary">Whether this is a technique rather than a basic attack.</param>
    /// <param name="hit">Calculated hit.</param>
    /// <returns>The hit and optional effect result.</returns>
    internal static BattleHitResult MarkPlayer(BattleState state, TechData tech, BattleFighter target, IBattleRng rng, bool ordinary, BattleHitResult hit) =>
        ordinary && tech.Effect == BattleTechniqueEffect.KnockOut
            ? Mark(state, BattleSide.Player, target, tech, hit, rng)
            : hit;

    /// <summary>Whether the ordinary path has already resolved this effect.</summary>
    /// <param name="ordinary">Whether the action is an ordinary technique.</param>
    /// <param name="tech">Technique used.</param>
    /// <returns>Whether effect 6 was resolved before hit application.</returns>
    internal static bool WasResolved(bool ordinary, TechData tech) => ordinary && tech.Effect == BattleTechniqueEffect.KnockOut;

    /// <summary>Marks a landed ordinary technique's knockout result without applying it.</summary>
    /// <param name="state">Current battle.</param>
    /// <param name="side">Attacker side.</param>
    /// <param name="target">Original target.</param>
    /// <param name="tech">Technique supplying the effect chance.</param>
    /// <param name="hit">Previously calculated accuracy and damage.</param>
    /// <param name="rng">Shared battle stream after damage calculation.</param>
    /// <returns>The hit with its knockout result recorded.</returns>
    internal static BattleHitResult Mark(BattleState state, BattleSide side, BattleFighter target, TechData tech, BattleHitResult hit, IBattleRng rng)
    {
        if (!hit.Landed || (side == BattleSide.Player && state.Blocks[BattleConst.BlockKnockOut] != 0))
        {
            return hit;
        }

        BattleFighter? attacker = state.FighterFor(side);
        return attacker is { IsKnockedOut: false } && Roll(attacker, target, tech.EffectChance, rng)
            ? hit with { KnockOut = true }
            : hit;
    }

    /// <summary>Rolls the knockout resistance without applying any action result.</summary>
    /// <param name="attacker">Attacking fighter.</param>
    /// <param name="target">Defending fighter.</param>
    /// <param name="chance">Effect chance.</param>
    /// <param name="rng">Battle stream.</param>
    /// <returns>Whether the effect succeeds.</returns>
    private static bool Roll(BattleFighter attacker, BattleFighter target, int chance, IBattleRng rng)
    {
        attacker.RefreshStats();
        target.RefreshStats();
        return BattleControlStatusRules.RollSucceeds(chance, attacker, target, Resist.KnockOut, elementResistance: 6, rng);
    }

    /// <summary>Rolls and commits the effect only when the caller's target contract permits it.</summary>
    /// <param name="state">Battle containing the source and target fighters.</param>
    /// <param name="attackerSide">Side that landed the effect-6 technique.</param>
    /// <param name="target">Target selected by the caller's contract.</param>
    /// <param name="chance">Extracted base application chance.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <param name="requireLivingTarget">Whether the direct public contract rejects an already knocked-out target.</param>
    /// <returns><see langword="true"/> when the source roll succeeds, otherwise <see langword="false"/>.</returns>
    private static bool TryApply(BattleState state, BattleSide attackerSide, BattleFighter? target, int chance, IBattleRng rng, bool requireLivingTarget)
    {
        if (attackerSide == BattleSide.Player && state.Blocks[BattleConst.BlockKnockOut] != 0)
        {
            return false;
        }

        BattleFighter? attacker = state.FighterFor(attackerSide);
        if (attacker is not { IsKnockedOut: false } || target is null || (requireLivingTarget && target.IsKnockedOut))
        {
            return false;
        }

        if (!Roll(attacker, target, chance, rng))
        {
            return false;
        }

        if (!target.IsKnockedOut)
        {
            target.Hp = 0;
            state.QueueKnockout(BattlePoisonRules.Opposite(attackerSide), target);
        }

        return true;
    }
}
