namespace Dw3Production.Simulation;

/// <summary>
/// Applies the supported battle-item families through the established item-tech and status contracts.
/// An unsupported item, invalid target, or item with no possible state change is refused before the
/// flow controller can consume its stock.
/// </summary>
public static class BattleItemEffects
{
    /// <summary>Attempts an item effect without changing inventory or advancing the battle turn.</summary>
    /// <param name="item">Source-classified item selected by the player.</param>
    /// <param name="state">Battle state whose player party receives the item effect.</param>
    /// <param name="rng">Shared battle random source for temporary effect expiry timing.</param>
    /// <returns>Whether the supported item made a valid state change.</returns>
    public static bool TryApply(BattleItem item, BattleState state, IBattleRng rng) => TryApplyCore(item, state, rng, null);

    /// <summary>Applies an item using the action's deferred turn-capture boundary.</summary>
    /// <param name="item">Candidate item.</param>
    /// <param name="state">Battle state receiving the effect.</param>
    /// <param name="rng">Battle random stream.</param>
    /// <param name="beginTurn">Captures the selected turn before an eligible effect.</param>
    /// <returns>Whether the item changed state.</returns>
    internal static bool TryApplyAction(BattleItem item, BattleState state, IBattleRng rng, Func<bool> beginTurn) =>
        TryApplyCore(item, state, rng, beginTurn);

    /// <summary>Dispatches an item through its shared effect implementation.</summary>
    /// <param name="item">Candidate item.</param>
    /// <param name="state">Battle state receiving the effect.</param>
    /// <param name="rng">Battle random stream.</param>
    /// <param name="beginTurn">Optional action turn-capture boundary.</param>
    /// <returns>Whether the item changed state.</returns>
    private static bool TryApplyCore(BattleItem item, BattleState state, IBattleRng rng, Func<bool>? beginTurn)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(rng);
        switch (item.Effect)
        {
            case "heal":
                return TryApplyItemTechnique(state, item, HealRequest(item), rng, beginTurn);
            case "cureStatus":
                return TryApplyItemTechnique(state, item, CureRequest(item), rng, beginTurn);
            case "revive":
                return TryApplyItemTechnique(state, item, new(0x64, BattleTechniqueEffect.ItemRevive, 0), rng, beginTurn);
            case "restoreHalfHpMp":
                return TryRestoreHalf(state, item);
            case "boostSpeed":
                return BattlePartnerItemEffects.TryBoostSpeed(state, item, rng);
            case "boostAttack":
                return BattlePartnerItemEffects.TryBoostAttack(state, item, rng);
            case "boostDefense":
                return BattlePartnerItemEffects.TryBoostDefense(state, item, rng);
            case "special":
                return BattlePartnerItemEffects.TrySpecial(state, item, rng);
            case "fillGauge":
                return BattlePartnerItemEffects.TryFillGauge(state, item);
            case "boostElement":
                return TryBoostElement(state, item, rng);
            case "boostRandomElement":
                return TryBoostRandomElement(state, item, rng, beginTurn);
            case "confuse":
                return BattleOffensiveItemEffects.TryConfusionAction(state, item, rng, beginTurn);
            case "drain":
            case "weakenDefense":
            case "lowerStat":
            case "lowerSpeed":
            case "itemTech":
                return BattleOffensiveItemEffects.TryApply(state, item, rng);
            default:
                return false;
        }
    }

    /// <summary>Applies the source item-id-selected elemental field boost when the item targets the field.</summary>
    /// <param name="state">Battle state receiving the temporary field change.</param>
    /// <param name="item">Fixed-element item whose id selects the element.</param>
    /// <param name="rng">Shared battle random source for expiry timing.</param>
    /// <returns>Whether the qualified field boost was scheduled.</returns>
    private static bool TryBoostElement(BattleState state, BattleItem item, IBattleRng rng)
    {
        if (item.Target != "field" || item.Id is < 0x4D or > 0x53)
        {
            return false;
        }

        return state.ApplyElementBoost(new(item.Id - 0x4B, 0x40), rng);
    }

    /// <summary>Randomly selects one source field element before applying its stronger temporary boost.</summary>
    /// <param name="state">Battle state receiving the temporary field change.</param>
    /// <param name="item">Random-element item whose target must be the field.</param>
    /// <param name="rng">Shared battle random source for selection and expiry timing.</param>
    /// <param name="beginTurn">Optional turn capture after validation and before the roll.</param>
    /// <returns>Whether the qualified field boost was scheduled.</returns>
    private static bool TryBoostRandomElement(BattleState state, BattleItem item, IBattleRng rng, Func<bool>? beginTurn)
    {
        if (item.Target != "field" || item.Id != 0x54 || (beginTurn is not null && !beginTurn()))
        {
            return false;
        }

        int element = (rng.NextValue() % BattleConst.ElementCount) + BattleConst.ElementFirst;
        return state.ApplyElementBoost(new(element, 0x7F), rng);
    }

    /// <summary>Builds the verified source item-tech request for one HP recovery item.</summary>
    /// <param name="item">Healing item whose id selects the source action.</param>
    /// <returns>The mapped technique id, effect and decoded HP amount.</returns>
    private static ItemTechniqueRequest HealRequest(BattleItem item) =>
        new(item.Id is >= 0x2B and <= 0x2E ? item.Id + 0x8D : 0xB8, BattleTechniqueEffect.ItemHeal, item.Amount);

    /// <summary>Builds the verified source item-tech request for one status cure item.</summary>
    /// <param name="item">Cure item whose id selects the status action.</param>
    /// <returns>The mapped technique id, effect and zero heal amount.</returns>
    private static ItemTechniqueRequest CureRequest(BattleItem item) => item.Id switch
    {
        0x42 => new(0xBE, BattleTechniqueEffect.ItemCurePoison, 0),
        0x43 => new(0xC0, BattleTechniqueEffect.ItemCureParalysis, 0),
        0x44 => new(0xC2, BattleTechniqueEffect.ItemCureConfusion, 0),
        0x45 => new(0xC4, BattleTechniqueEffect.ItemCureAll, 0),
        _ => ItemTechniqueRequest.Unsupported,
    };

    /// <summary>Applies a mapped item-tech request only when the mapping is supported and beneficial.</summary>
    /// <param name="state">Battle state receiving the request.</param>
    /// <param name="item">Item providing target restrictions.</param>
    /// <param name="request">Mapped source item-tech action.</param>
    /// <param name="rng">Current battle random stream.</param>
    /// <param name="beginTurn">Optional turn capture after eligibility validation.</param>
    /// <returns>Whether the source item-tech consumer applied its effect.</returns>
    private static bool TryApplyItemTechnique(BattleState state, BattleItem item, ItemTechniqueRequest request, IBattleRng rng, Func<bool>? beginTurn)
    {
        if (request == ItemTechniqueRequest.Unsupported || item.Target is not ("partner" or "party"))
        {
            return false;
        }

        BattleItemTechniqueRequest mapped = new(BattleSide.Player, request.TechniqueId, request.Effect, request.HealAmount);
        if (BattleItemTechniqueConsumer.Validate(state, mapped) != BattleItemTechniqueUseResult.Applied || (beginTurn is not null && !beginTurn()))
        {
            return false;
        }

        return BattleItemTechniqueConsumer.Apply(state, mapped, rng) == BattleItemTechniqueUseResult.Applied;
    }

    /// <summary>Recovers half of the active partner's maximum HP and MP, capped at each maximum.</summary>
    /// <param name="state">Battle state supplying the active partner.</param>
    /// <param name="item">Item whose source target must be a partner or party.</param>
    /// <returns>Whether recovery changes at least one active living resource.</returns>
    private static bool TryRestoreHalf(BattleState state, BattleItem item)
    {
        BattleFighter? fighter = state.ActivePlayerFighter;
        if (item.Target is not ("partner" or "party") || fighter is not { IsKnockedOut: false })
        {
            return false;
        }

        int recoveredHp = Math.Min(fighter.Hp + (fighter.MaxHp / 2), fighter.MaxHp);
        int recoveredMp = Math.Min(fighter.Mp + (fighter.MaxMp / 2), fighter.MaxMp);
        if (recoveredHp == fighter.Hp && recoveredMp == fighter.Mp)
        {
            return false;
        }

        fighter.Hp = recoveredHp;
        fighter.Mp = recoveredMp;
        return true;
    }

    /// <summary>Represents one verified item-tech action selected by an item id.</summary>
    /// <param name="TechniqueId">Source item-tech id.</param>
    /// <param name="Effect">Established item-tech effect id.</param>
    /// <param name="HealAmount">Decoded HP recovery amount.</param>
    private readonly record struct ItemTechniqueRequest(int TechniqueId, int Effect, int HealAmount)
    {
        /// <summary>Gets a sentinel for an item with no supported source action.</summary>
        public static ItemTechniqueRequest Unsupported { get; } = new(0, 0, 0);
    }
}
