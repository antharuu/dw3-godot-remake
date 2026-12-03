namespace Dw3Production.Simulation;

/// <summary>Resolves an ordinary technique's status decision before its damage is applied.</summary>
internal static class BattleTechniqueStatusDecision
{
    /// <summary>Excludes sleeping defenders and nonphysical techniques from the counter branch.</summary>
    /// <param name="sleeping">Whether the sleep branch was selected before waking.</param>
    /// <param name="technique">Whether the action is a technique rather than a basic attack.</param>
    /// <param name="icon">Technique icon identifying its action kind.</param>
    /// <returns>Whether a counter must be suppressed.</returns>
    public static bool SuppressCounter(bool sleeping, bool technique, int icon) =>
        sleeping || (technique && icon != BattleConst.TechPhysical);

    /// <summary>Marks a qualifying landed hit with its precomputed status strength.</summary>
    /// <param name="state">Battle owning encounter restrictions.</param>
    /// <param name="side">Attacking side.</param>
    /// <param name="target">Original target.</param>
    /// <param name="tech">Technique supplying effect parameters.</param>
    /// <param name="hit">Calculated hit.</param>
    /// <param name="rng">Shared battle stream.</param>
    /// <returns>The hit with the frozen status decision.</returns>
    public static BattleHitResult Mark(BattleState state, BattleSide side, BattleFighter target, TechData tech, BattleHitResult hit, IBattleRng rng)
    {
        int block = BlockFor(tech.Effect);
        if (!hit.Landed || block < 0 || (side == BattleSide.Player && state.Blocks[block] != 0))
        {
            return hit;
        }

        BattleFighter? attacker = state.FighterFor(side);
        if (attacker is not { IsKnockedOut: false })
        {
            return hit;
        }

        attacker.RefreshStats();
        target.RefreshStats();
        bool succeeds = Roll(tech, attacker, target, rng);
        int strength = attacker.Special ? tech.EffectPower * 2 : tech.EffectPower;
        return succeeds ? hit with { StatusStrength = strength } : hit;
    }

    /// <summary>Marks a player technique, leaving basic attacks unchanged.</summary>
    /// <param name="state">Battle state.</param>
    /// <param name="tech">Technique used.</param>
    /// <param name="target">Target.</param>
    /// <param name="rng">Battle stream.</param>
    /// <param name="ordinary">Whether this is a technique.</param>
    /// <param name="hit">Calculated hit.</param>
    /// <returns>The calculated hit and optional status marker.</returns>
    public static BattleHitResult MarkPlayer(BattleState state, TechData tech, BattleFighter target, IBattleRng rng, bool ordinary, BattleHitResult hit) =>
        ordinary ? Mark(state, BattleSide.Player, target, tech, hit, rng) : hit;

    /// <summary>Determines whether a pre-existing sleep can react to applied damage.</summary>
    /// <param name="wasAsleep">Whether sleep existed before status application.</param>
    /// <param name="damage">Applied hit damage.</param>
    /// <returns>Whether to attempt waking.</returns>
    public static bool ShouldWake(bool wasAsleep, int damage) => wasAsleep && damage > 0;

    /// <summary>Determines whether another effect still needs its ordinary resolver.</summary>
    /// <param name="landed">Whether the action hit.</param>
    /// <param name="tech">Technique used.</param>
    /// <param name="handled">Whether the marked status path handled it.</param>
    /// <param name="ordinary">Whether this is an ordinary technique.</param>
    /// <returns>Whether to apply the other effect.</returns>
    public static bool ShouldApplyOther(bool landed, TechData tech, bool handled, bool ordinary) =>
        landed && tech.Effect != BattleTechniqueEffect.MultiHit && !handled && !BattleKnockOutResolver.WasResolved(ordinary, tech);

    /// <summary>Returns the encounter restriction index for a supported status.</summary>
    /// <param name="effect">Technique effect.</param>
    /// <returns>The block index, or minus one for another effect.</returns>
    public static int BlockFor(int effect) => effect switch
    {
        BattleTechniqueEffect.Poison => BattleConst.BlockPoison,
        BattleTechniqueEffect.Paralysis => BattleConst.BlockParalysis,
        BattleTechniqueEffect.Confusion => BattleConst.BlockConfusion,
        BattleTechniqueEffect.Sleep => BattleConst.BlockSleep,
        _ => -1,
    };

    /// <summary>Tests the selected status against its matching resistances.</summary>
    /// <param name="tech">Technique parameters.</param>
    /// <param name="attacker">Acting fighter.</param>
    /// <param name="target">Target fighter.</param>
    /// <param name="rng">Battle stream.</param>
    /// <returns>Whether the effect roll succeeded.</returns>
    private static bool Roll(TechData tech, BattleFighter attacker, BattleFighter target, IBattleRng rng) => tech.Effect switch
    {
        BattleTechniqueEffect.Poison => BattlePoisonRules.RollSucceeds(tech.EffectChance, attacker, target, rng),
        BattleTechniqueEffect.Paralysis => BattleControlStatusRules.RollSucceeds(tech.EffectChance, attacker, target, Resist.Paralysis, 4, rng),
        BattleTechniqueEffect.Confusion => BattleControlStatusRules.RollSucceeds(tech.EffectChance, attacker, target, Resist.Confusion, 3, rng),
        BattleTechniqueEffect.Sleep => BattleControlStatusRules.RollSucceeds(tech.EffectChance, attacker, target, Resist.Sleep, 2, rng),
        _ => false,
    };
}
