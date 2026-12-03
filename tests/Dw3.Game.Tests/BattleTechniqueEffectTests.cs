using Dw3Production.Simulation;
using Xunit;

namespace Dw3.Game.Tests;

/// <summary>Verifies that damaging techniques apply their supported status families through the real battle action path.</summary>
public sealed class BattleTechniqueEffectTests
{
    /// <summary>Verifies that a landed poison technique uses its extracted chance and power exactly once.</summary>
    [Fact]
    public void PlayerTechnique_LandedPoisonEffect_InflictsPoisonWithTechniqueFields()
    {
        BattleState state = CreateState();
        var technique = new TechData
        {
            Accuracy = 128,
            Effect = BattleTechniqueEffect.Poison,
            EffectChance = 127,
            EffectPower = 20,
            Power = 1,
        };

        Assert.True(state.PlayerTechnique(technique, new SequenceRng(0, 0)));

        Assert.NotEqual(0, Assert.IsType<BattleFighter>(state.ActiveEnemyFighter).Flags & FighterFlags.Poisoned);
    }

    /// <summary>Verifies that each supported control effect uses its own status rule through the technique path.</summary>
    [Theory]
    [InlineData(BattleTechniqueEffect.Paralysis, FighterFlags.Paralyzed)]
    [InlineData(BattleTechniqueEffect.Confusion, FighterFlags.Confused)]
    [InlineData(BattleTechniqueEffect.Sleep, FighterFlags.Asleep)]
    public void PlayerTechnique_LandedControlEffect_InflictsItsMappedStatus(int effect, int flag)
    {
        BattleState state = CreateState();
        var technique = new TechData
        {
            Accuracy = 128,
            Effect = effect,
            EffectChance = 127,
            EffectPower = 20,
            Power = 1,
        };

        Assert.True(state.PlayerTechnique(technique, new SequenceRng(0, 0, 0)));

        Assert.NotEqual(0, Assert.IsType<BattleFighter>(state.ActiveEnemyFighter).Flags & flag);
    }

    /// <summary>Verifies that encounter blocks reject their matching player-originated control effect through the real technique path.</summary>
    [Theory]
    [InlineData(BattleTechniqueEffect.Paralysis, 1, FighterFlags.Paralyzed)]
    [InlineData(BattleTechniqueEffect.Confusion, 2, FighterFlags.Confused)]
    [InlineData(BattleTechniqueEffect.Sleep, 3, FighterFlags.Asleep)]
    public void PlayerTechnique_BlockedControlEffect_DoesNotApplyTheBlockedStatus(int effect, int block, int flag)
    {
        BattleState state = CreateState();
        state.Blocks[block] = 1;
        var technique = new TechData
        {
            Accuracy = 128,
            Effect = effect,
            EffectChance = 127,
            EffectPower = 20,
            Power = 1,
        };

        Assert.True(state.PlayerTechnique(technique, new SequenceRng(0, 0, 0)));

        Assert.Equal(0, Assert.IsType<BattleFighter>(state.ActiveEnemyFighter).Flags & flag);
    }

    /// <summary>Verifies that an enemy technique uses the same supported control mapping against the active player.</summary>
    [Fact]
    public void EnemyTechnique_LandedSleepEffect_InflictsSleepOnPlayer()
    {
        BattleState state = CreateState(openingRoll: 0);
        var technique = new TechData
        {
            Accuracy = 128,
            Effect = BattleTechniqueEffect.Sleep,
            EffectChance = 127,
            EffectPower = 20,
            Power = 1,
        };

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(technique, new SequenceRng(0, 0, 0)));

        Assert.NotEqual(0, Assert.IsType<BattleFighter>(state.ActivePlayerFighter).Flags & FighterFlags.Asleep);
    }

    /// <summary>Verifies that a missed status technique never retries its status roll or leaves a status behind.</summary>
    [Fact]
    public void PlayerTechnique_MissedPoisonEffect_DoesNotApplyOrRetryPoison()
    {
        BattleState state = CreateState();
        var technique = new TechData
        {
            Accuracy = 0,
            Effect = BattleTechniqueEffect.Poison,
            EffectChance = 127,
            EffectPower = 20,
            Power = 1,
        };

        Assert.True(state.PlayerTechnique(technique, new SequenceRng(127, 0)));

        Assert.Equal(0, Assert.IsType<BattleFighter>(state.ActiveEnemyFighter).Flags & FighterFlags.Poisoned);
    }

    /// <summary>A landed zero-damage hit rolls poison but does not start the action-event task.</summary>
    [Fact]
    public void PlayerTechnique_LandedZeroDamagePoison_IsMarkedButNotApplied()
    {
        BattleState state = CreateStateHighEnemyDefense();
        var technique = new TechData
        {
            Accuracy = 128,
            Effect = BattleTechniqueEffect.Poison,
            EffectChance = 127,
            EffectPower = 20,
            Power = 1,
        };

        Assert.True(state.PlayerTechnique(technique, new SequenceRng(0, 0)));

        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        Assert.Equal(100, enemy.Hp);
        Assert.True(state.LastHitEvents.Count == 1 && state.LastHitEvents[0].Landed, "hit must have landed");
        Assert.Equal(0, state.LastHitEvents[0].Damage);
        Assert.Equal(20, state.LastHitEvents[0].StatusStrength);
        Assert.Equal(0, enemy.Flags & FighterFlags.Poisoned);
    }

    /// <summary>A landed zero-damage hit rolls sleep but does not start the action-event task.</summary>
    [Fact]
    public void EnemyTechnique_LandedZeroDamageSleep_IsMarkedButNotApplied()
    {
        BattleState state = CreateStateHighPlayerDefense(openingRoll: 0);
        var technique = new TechData
        {
            Accuracy = 128,
            Effect = BattleTechniqueEffect.Sleep,
            EffectChance = 127,
            EffectPower = 20,
            Power = 1,
        };

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(technique, new SequenceRng(0, 0, 0)));

        var player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        Assert.Equal(100, player.Hp);
        Assert.True(state.LastHitEvents.Count == 1 && state.LastHitEvents[0].Landed, "hit must have landed");
        Assert.Equal(0, state.LastHitEvents[0].Damage);
        Assert.Equal(20, state.LastHitEvents[0].StatusStrength);
        Assert.Equal(0, player.Flags & FighterFlags.Asleep);
    }

    /// <summary>Verifies that a landed drain technique restores the attacker by its extracted share of actual damage without exceeding maximum HP.</summary>
    [Fact]
    public void PlayerTechnique_LandedDrain_RestoresAttackerByEffectPowerAndCapsAtMaximum()
    {
        BattleState state = CreateState();
        var player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        player.Hp = 90;
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.Drain, EffectChance = 127, EffectPower = 128, Power = 20 };

        Assert.True(state.PlayerTechnique(technique, new SequenceRng(0, 0)));

        Assert.Equal(player.MaxHp, player.Hp);
    }

    /// <summary>Verifies that a player drain blocked by the encounter neither heals nor consumes an effect RNG draw.</summary>
    [Fact]
    public void PlayerTechnique_BlockedDrain_DoesNotHealOrConsumeEffectRandom()
    {
        BattleState state = CreateState();
        state.Blocks[BattleConst.BlockDrain] = 1;
        var player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        player.Hp = 50;
        var rng = new CountingRng(0, 0);
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.Drain, EffectChance = 127, EffectPower = 128, Power = 20 };

        Assert.True(state.PlayerTechnique(technique, rng));

        Assert.Equal(50, player.Hp);
        Assert.Equal(1, rng.CallCount);
    }

    /// <summary>
    /// Verifies that a drain technique that KOs the target still heals the attacker from the
    /// formula-resolved damage, not from the HP actually removed (which is clamped to the target's
    /// remaining HP). With attacker HP=50, resolved damage=20 and EffectPower=128 the heal must be 20
    /// (attacker reaches 70), never 5 (clamped damage) or 0 (guard rejected on KO).
    /// </summary>
    [Fact]
    public void PlayerTechnique_LethalDrainHit_RestoresAttackerUsingResolvedDamage()
    {
        BattleState state = CreateState();
        var player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        player.Hp = 50;
        enemy.Hp = 5;
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.Drain, EffectChance = 127, EffectPower = 128, Power = 20 };

        Assert.True(state.PlayerTechnique(technique, new SequenceRng(0, 0)));

        Assert.Equal(0, enemy.Hp);
        var singleEvent = Assert.Single(state.LastHitEvents); // exactly one hit event
        Assert.Equal(5, singleEvent.Damage); // BattleHitEvent.Damage = HP actually removed (unchanged)
        Assert.Equal(70, player.Hp); // 50 + resolved(20)*128/128 = 70, NOT 50 (guard) or 55 (clamped*factor)
    }

    /// <summary>Verifies that a successful player steal transfers the enemy-held item and clears the source holder.</summary>
    [Fact]
    public void PlayerTechnique_SuccessfulSteal_TransfersTheHeldItem()
    {
        BattleState state = CreateState();
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        enemy.Item = 77;
        enemy.ItemChance = 1024;
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.Steal, EffectChance = 64, Power = 20 };

        Assert.True(state.PlayerTechnique(technique, new SequenceRng(0, 0)));

        Assert.Equal(77, state.PendingStolenItem);
        Assert.Equal(0, enemy.Item);
    }

    /// <summary>Verifies that no item holder makes a steal refusal without an additional effect random draw or state change.</summary>
    [Fact]
    public void PlayerTechnique_StealWithoutHeldItem_DoesNotConsumeEffectRandom()
    {
        BattleState state = CreateState();
        var rng = new CountingRng(0, 0);
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.Steal, EffectChance = 64, Power = 20 };

        Assert.True(state.PlayerTechnique(technique, rng));

        Assert.Null(state.PendingStolenItem);
        Assert.Equal(1, rng.CallCount);
    }

    /// <summary>Verifies that the enemy MP drain takes its extracted maximum-MP share, transfers only the available amount and caps the recipient.</summary>
    [Fact]
    public void EnemyTechnique_DrainMp_TransfersAvailableShareAndCapsRecipient()
    {
        BattleState state = CreateState(openingRoll: 0);
        var player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        player.Mp = 30;
        enemy.Mp = 90;
        var technique = new TechData { Effect = BattleTechniqueEffect.DrainMp, EffectPower = 64 };

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(technique, new SequenceRng()));

        Assert.Equal(0, player.Mp);
        Assert.Equal(enemy.MaxMp, enemy.Mp);
        Assert.Empty(state.LastHitEvents);
    }

    /// <summary>Verifies that a player cannot execute the enemy-targeted MP drain and therefore spends neither MP nor turn RNG.</summary>
    [Fact]
    public void PlayerTechnique_EnemyTargetedDrainMp_IsRefusedBeforeResources()
    {
        BattleState state = CreateState();
        var player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        var rng = new CountingRng(0);
        var technique = new TechData { Mp = 20, Effect = BattleTechniqueEffect.DrainMp, EffectPower = 64 };

        Assert.False(state.PlayerTechnique(technique, rng));

        Assert.Equal(100, player.Mp);
        Assert.Equal(0, rng.CallCount);
    }

    /// <summary>Verifies that an effect resolver refuses an absent target without changing fighters or consuming random input.</summary>
    [Fact]
    public void TechniqueEffect_MissingTarget_IsRefusedWithoutRandomInput()
    {
        var state = new BattleState
        {
            Players = [new BattleFighter { Hp = 100, MaxHp = 100 }],
            ActivePlayer = 0,
            ActiveEnemy = -1,
        };
        var rng = new CountingRng(0);

        Assert.True(BattleTechniqueEffectResolver.ApplyLanded(state, BattleSide.Player, new TechData { Effect = BattleTechniqueEffect.Drain, EffectChance = 127, EffectPower = 128 }, rng, 10));

        Assert.Equal(100, Assert.IsType<BattleFighter>(state.ActivePlayerFighter).Hp);
        Assert.Equal(0, rng.CallCount);
    }

    /// <summary>Verifies that a successful steal via the flow controller adds the item to ItemStock and clears the pending state.</summary>
    [Fact]
    public void ChooseTechnique_SuccessfulSteal_AddsItemToFlowControllerStockAndClearsPending()
    {
        BattleState state = CreateState();
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        enemy.Item = 77;
        enemy.ItemChance = 1024;
        const int techniqueId = 1;
        var stealTech = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.Steal, EffectChance = 64, Power = 20 };
        var flow = new BattleFlowController
        {
            PlayerTechniques = [new BattleTechnique(techniqueId, "Steal", stealTech)],
        };
        flow.Start(state);

        Assert.True(flow.Choose(BattleCommand.Technique, techniqueId, new SequenceRng(0, 0)));

        Assert.Equal(1, flow.ItemStock.GetValueOrDefault(77));
        Assert.Null(state.PendingStolenItem);
    }

    /// <summary>Verifies that a second steal on an item-less enemy adds nothing further to ItemStock.</summary>
    [Fact]
    public void ChooseTechnique_RepeatedStealOnEmptyEnemy_DoesNotIncrementStock()
    {
        BattleState state = CreateState();
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        enemy.Item = 77;
        enemy.ItemChance = 1024;
        const int techniqueId = 1;
        var stealTech = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.Steal, EffectChance = 64, Power = 20 };
        var flow = new BattleFlowController
        {
            PlayerTechniques = [new BattleTechnique(techniqueId, "Steal", stealTech)],
        };
        flow.Start(state);
        Assert.True(flow.Choose(BattleCommand.Technique, techniqueId, new SequenceRng(0, 0)));
        flow.EnemyAct(new SequenceRng());
        Assert.True(flow.Choose(BattleCommand.Technique, techniqueId, new SequenceRng(0, 0)));

        Assert.Equal(1, flow.ItemStock.GetValueOrDefault(77));
    }

    /// <summary>
    /// Verifies that stealing when the player already holds 99 of an item caps the stock at 99,
    /// removes the item from the enemy and clears the pending state — the source contract retires
    /// the enemy item regardless of the receiver stock, and the receiver must not overflow past 99.
    /// </summary>
    [Fact]
    public void ChooseTechnique_StealAtMaxStock_CapsStockAt99AndRemovesEnemyItem()
    {
        BattleState state = CreateState();
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        enemy.Item = 77;
        enemy.ItemChance = 1024;
        const int techniqueId = 1;
        var stealTech = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.Steal, EffectChance = 64, Power = 20 };
        var flow = new BattleFlowController
        {
            PlayerTechniques = [new BattleTechnique(techniqueId, "Steal", stealTech)],
            ItemStock = new Dictionary<int, int> { [77] = 99 },
        };
        flow.Start(state);

        Assert.True(flow.Choose(BattleCommand.Technique, techniqueId, new SequenceRng(0, 0)));

        Assert.Equal(99, flow.ItemStock.GetValueOrDefault(77)); // must NOT go to 100
        Assert.Equal(0, enemy.Item); // item still removed from enemy
        Assert.Null(state.PendingStolenItem); // consumed by flow
    }

    /// <summary>Verifies that TakePendingStolenItem returns the item on the first call and null on the second, proving exactly-once consumption.</summary>
    [Fact]
    public void TakePendingStolenItem_ReturnsItemOnFirstCallAndNullOnSecond()
    {
        BattleState state = CreateState();
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        enemy.Item = 77;
        enemy.ItemChance = 1024;
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.Steal, EffectChance = 64, Power = 20 };

        Assert.True(state.PlayerTechnique(technique, new SequenceRng(0, 0)));

        Assert.Equal(77, state.TakePendingStolenItem());
        Assert.Null(state.TakePendingStolenItem());
    }

    /// <summary>Verifies that a landed enemy NoSwitch technique locks only the active player and spends its exact chance roll.</summary>
    [Fact]
    public void EnemyTechnique_LandedNoSwitch_LocksOnlyActivePlayer()
    {
        BattleState state = CreateState(openingRoll: 0);
        var player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        var rng = new CountingRng(0, 0, 0);
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.NoSwitch, EffectChance = 127, EffectPower = 100, Power = 1 };

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(technique, rng));

        Assert.NotEqual(0, player.Flags & FighterFlags.NoSwitch);
        Assert.Equal(3, rng.CallCount);
    }

    /// <summary>Verifies that a failed NoDigivolve chance consumes no duration random draw and leaves the active player unrestricted.</summary>
    [Fact]
    public void EnemyTechnique_FailedNoDigivolve_DoesNotScheduleOrLock()
    {
        BattleState state = CreateState(openingRoll: 0);
        var player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        var rng = new CountingRng(0, 127);
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.NoDigivolve, EffectChance = 127, EffectPower = 1, Power = 1 };

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(technique, rng));

        Assert.Equal(0, player.Flags & FighterFlags.NoDigivolve);
        Assert.Equal(2, rng.CallCount);
    }

    /// <summary>Verifies that a landed player attack-lowering technique changes only the active enemy by its extracted power.</summary>
    [Fact]
    public void PlayerTechnique_LandedLowerAttack_LowersOnlyTheActiveEnemy()
    {
        BattleState state = CreateState();
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.LowerAttack, EffectPower = 64, Power = 1 };

        Assert.True(state.PlayerTechnique(technique, new CountingRng(0, 0, 0)));

        Assert.Equal(-10, enemy.Boosts[0]);
        Assert.Equal(10, enemy.Stats.Stats[BattleStat.Attack]);
    }

    /// <summary>Verifies that a blocked player attack-lowering technique lands without changing the enemy or consuming an expiry roll.</summary>
    [Fact]
    public void PlayerTechnique_BlockedLowerAttack_DoesNotModifyTheEnemy()
    {
        BattleState state = CreateState();
        state.Blocks[BattleConst.BlockLowerAttack] = 1;
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        var rng = new CountingRng(0, 0);
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.LowerAttack, EffectPower = 64, Power = 1 };

        Assert.True(state.PlayerTechnique(technique, rng));

        Assert.Equal(0, enemy.Boosts[0]);
        Assert.Equal(20, enemy.Stats.Stats[BattleStat.Attack]);
        Assert.Equal(1, rng.CallCount);
    }

    /// <summary>Verifies that restriction expiry clears only its own flag before the next command is exposed.</summary>
    [Fact]
    public void EnemyTechnique_NoSwitch_ExpiresWithoutClearingNoDigivolve()
    {
        BattleState state = CreateState(openingRoll: 0);
        var player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        player.Flags |= FighterFlags.NoDigivolve;
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.NoSwitch, EffectChance = 127, EffectPower = 1, Power = 1 };

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        var rng = new RestrictionTimingRng(player);
        Assert.True(state.EnemyTechnique(technique, rng));
        Assert.True(rng.SawRestrictionBeforeDuration);
        Assert.Equal(3, rng.CallCount);
        Assert.Equal(0, player.Flags & FighterFlags.NoSwitch);
        Assert.NotEqual(0, player.Flags & FighterFlags.NoDigivolve);
        Assert.Equal(BattleSide.Player, state.NextActor);
        Assert.True(state.PlayerAttack(new TechData { Accuracy = 0, Power = 0 }, new SequenceRng(127)));

        Assert.Equal(0, player.Flags & FighterFlags.NoSwitch);
        Assert.NotEqual(0, player.Flags & FighterFlags.NoDigivolve);
    }

    /// <summary>Verifies that one successful status raise uses its selected persistent partner status without changing a reserve.</summary>
    [Fact]
    public void PlayerTechnique_RaiseOneStatus_ChangesSelectedActivePartnerStatusOnly()
    {
        BattleState state = CreateState();
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.RaiseOneStatus, EffectChance = 127, EffectPower = 7, Power = 1 };

        Assert.True(state.PlayerTechnique(technique, new CountingRng(0, 1, 0)));

        Assert.Equal([0, 7, 0], state.Players[0]!.PersistentStatuses);
        Assert.Equal([0, 0, 0], state.Players[1]!.PersistentStatuses);
    }

    /// <summary>Verifies that each-status raises roll independently and leave failed statuses unchanged.</summary>
    [Fact]
    public void PlayerTechnique_RaiseEachStatus_RollsEveryStatusIndependently()
    {
        BattleState state = CreateState();
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.RaiseEachStatus, EffectChance = 64, EffectPower = 5, Power = 1 };

        Assert.True(state.PlayerTechnique(technique, new CountingRng(0, 0, 0, 64, 63)));

        Assert.Equal([5, 5, 0], state.Players[0]!.PersistentStatuses);
    }

    /// <summary>Verifies that an all-status raise has one chance roll and changes every active partner status together.</summary>
    [Fact]
    public void PlayerTechnique_RaiseAllStatus_SuccessRaisesEveryActivePartnerStatus()
    {
        BattleState state = CreateState();
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.RaiseAllStatus, EffectChance = 127, EffectPower = 3, Power = 1 };

        Assert.True(state.PlayerTechnique(technique, new CountingRng(0, 0, 0)));

        Assert.Equal([3, 3, 3], state.Players[0]!.PersistentStatuses);
    }

    /// <summary>Verifies that every landed status-raise family persists on a lethal hit without mutating a reserve partner or enemy.</summary>
    /// <param name="effect">Status-raise family exercised after the hit.</param>
    /// <param name="randomValues">Accuracy, selection when needed, and source chance rolls.</param>
    /// <param name="expectedStatuses">Persistent status values expected on the active partner.</param>
    [Theory]
    [InlineData(BattleTechniqueEffect.RaiseOneStatus, new[] { 0, 1, 0 }, new[] { 0, 3, 0 })]
    [InlineData(BattleTechniqueEffect.RaiseEachStatus, new[] { 0, 0, 0, 0 }, new[] { 3, 3, 3 })]
    [InlineData(BattleTechniqueEffect.RaiseAllStatus, new[] { 0, 0 }, new[] { 3, 3, 3 })]
    public void PlayerTechnique_LethalStatusRaise_PersistsOnlyOnTheActivePartner(int effect, int[] randomValues, int[] expectedStatuses)
    {
        BattleState state = CreateState(enemyHp: 5, includeEnemyReserve: true);
        var technique = new TechData { Accuracy = 128, Effect = effect, EffectChance = 127, EffectPower = 3, Power = 20 };

        Assert.True(state.PlayerTechnique(technique, new SequenceRng(randomValues)));

        Assert.Equal(5, Assert.Single(state.LastHitEvents).Damage);
        Assert.Equal(0, state.Enemies[0]!.Hp);
        Assert.Equal(BattleOutcome.None, state.Outcome);
        Assert.Equal(expectedStatuses, state.Players[0]!.PersistentStatuses);
        Assert.Equal([0, 0, 0], state.Players[1]!.PersistentStatuses);
        Assert.Equal(100, state.Enemies[1]!.Hp);
    }

    /// <summary>Verifies that an all-status raise remains persistent when its one landed hit wins the battle.</summary>
    [Fact]
    public void PlayerTechnique_LethalRaiseAllStatus_WinsAndPreservesTheHitDamage()
    {
        BattleState state = CreateState(enemyHp: 5, includeEnemyReserve: false);
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.RaiseAllStatus, EffectChance = 127, EffectPower = 3, Power = 20 };

        Assert.True(state.PlayerTechnique(technique, new SequenceRng(0, 0)));

        Assert.Equal(5, Assert.Single(state.LastHitEvents).Damage);
        Assert.Equal(BattleOutcome.Won, state.Outcome);
        Assert.Equal([3, 3, 3], state.Players[0]!.PersistentStatuses);
        Assert.Equal([0, 0, 0], state.Players[1]!.PersistentStatuses);
    }

    /// <summary>Verifies that a status raise remains refused before an action when no active enemy exists.</summary>
    [Fact]
    public void PlayerTechnique_StatusRaiseWithoutActiveEnemy_DoesNotSpendOrPersist()
    {
        BattleState state = CreateState();
        state.Enemies[0] = null;
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.RaiseAllStatus, EffectChance = 127, EffectPower = 3, Power = 20 };

        Assert.False(state.PlayerTechnique(technique, new SequenceRng(0, 0)));

        Assert.Equal([0, 0, 0], state.Players[0]!.PersistentStatuses);
    }

    /// <summary>Verifies that an accepted enemy effect-7 action returns the transformed active partner to its base form without changing HP or MP.</summary>
    [Fact]
    public void EnemyTechnique_AcceptedDedigivolve_ReturnsOnlyTheTransformedActivePartnerToBaseForm()
    {
        BattleState state = CreateState(openingRoll: 0);
        BattleFighter player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        player.Id = 99;
        player.Hp = 71;
        player.Mp = 43;
        player.Charge = 32;
        var technique = new TechData { Icon = 2, Accuracy = 128, Effect = BattleTechniqueEffect.Dedigivolve, EffectChance = 127, Power = 0 };

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(technique, new SequenceRng(0, 0)));

        Assert.Equal(1, player.Id);
        Assert.Equal(71, player.Hp);
        Assert.Equal(43, player.Mp);
        Assert.Equal(0, player.Charge);
    }

    /// <summary>Verifies that a rejected effect-7 chance preserves the transformed partner and consumes only the landed-hit and chance draws.</summary>
    [Fact]
    public void EnemyTechnique_RejectedDedigivolveRoll_PreservesTheTransformedPartner()
    {
        BattleState state = CreateState(openingRoll: 0);
        BattleFighter player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        player.Id = 99;
        player.Temporary = true;
        player.Hp = 71;
        player.Mp = 43;
        player.Charge = 32;
        var rng = new CountingRng(0, 1);
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.Dedigivolve, EffectChance = 1, Power = 0 };

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(technique, rng));

        Assert.Equal(99, player.Id);
        Assert.True(player.Temporary);
        Assert.Equal(71, player.Hp);
        Assert.Equal(43, player.Mp);
        Assert.Equal(32, player.Charge);
        Assert.Equal(2, rng.CallCount);
    }

    /// <summary>Verifies that a partner in its base form refuses effect 7 before its chance roll and preserves temporary battle resources.</summary>
    [Fact]
    public void EnemyTechnique_BaseFormDedigivolve_DoesNotConsumeEffectChanceOrMutate()
    {
        BattleState state = CreateState(openingRoll: 0);
        BattleFighter player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        player.Charge = 32;
        var rng = new CountingRng(0, 0);
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.Dedigivolve, EffectChance = 127, Power = 0 };

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(technique, rng));

        Assert.Equal(1, player.Id);
        Assert.Equal(32, player.Charge);
        Assert.Equal(1, rng.CallCount);
    }

    /// <summary>Verifies that every registered base identity refuses enemy effect 7 before its chance roll, even when that base belongs to an absent partner.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(0x17F)]
    public void EnemyTechnique_RegisteredBaseFormDedigivolve_DoesNotConsumeEffectChanceOrMutate(int baseId)
    {
        BattleState state = CreateState(openingRoll: 0);
        state.StarterDigimonIds = [1, 3, 0x17F];
        BattleFighter player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        player.Id = baseId;
        player.Hp = 71;
        player.Mp = 43;
        player.Charge = 32;
        var rng = new CountingRng(0, 0);
        var technique = new TechData { Icon = 2, Accuracy = 128, Effect = BattleTechniqueEffect.Dedigivolve, EffectChance = 127, Power = 0 };

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(technique, rng));

        Assert.Equal(baseId, player.Id);
        Assert.Equal(71, player.Hp);
        Assert.Equal(43, player.Mp);
        Assert.Equal(32, player.Charge);
        Assert.Equal(1, rng.CallCount);
    }

    /// <summary>Verifies that an unregistered non-base form remains eligible for effect 7.</summary>
    [Fact]
    public void EnemyTechnique_UnregisteredFormDedigivolve_ConsumesEffectChanceAndReturnsToOwnerBase()
    {
        BattleState state = CreateState(openingRoll: 0);
        state.StarterDigimonIds = [1, 3, 0x17F];
        BattleFighter player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        player.Id = 99;
        player.Charge = 32;
        var rng = new CountingRng(0, 0);
        var technique = new TechData { Icon = 2, Accuracy = 128, Effect = BattleTechniqueEffect.Dedigivolve, EffectChance = 127, Power = 0 };

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(technique, rng));

        Assert.Equal(1, player.Id);
        Assert.Equal(0, player.Charge);
        Assert.Equal(2, rng.CallCount);
    }

    /// <summary>Verifies that a temporary transformed form follows the same source-form boundary and loses only its temporary form state.</summary>
    [Fact]
    public void EnemyTechnique_TemporaryDedigivolve_ClearsTemporaryFormWithoutChangingHpOrMp()
    {
        BattleState state = CreateState(openingRoll: 0);
        BattleFighter player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        player.Id = 99;
        player.Temporary = true;
        player.Hp = 71;
        player.Mp = 43;
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.Dedigivolve, EffectChance = 127, Power = 0 };

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(technique, new SequenceRng(0, 0)));

        Assert.Equal(1, player.Id);
        Assert.False(player.Temporary);
        Assert.Equal(71, player.Hp);
        Assert.Equal(43, player.Mp);
    }

    /// <summary>Verifies that player-side effect-7 invocation is refused before MP or random input changes.</summary>
    [Fact]
    public void PlayerTechnique_Dedigivolve_IsRefusedBeforeResources()
    {
        BattleState state = CreateState();
        BattleFighter player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        player.Id = 99;
        var rng = new CountingRng(0);
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.Dedigivolve, EffectChance = 127, Mp = 20, Power = 0 };

        Assert.False(state.PlayerTechnique(technique, rng));

        Assert.Equal(100, player.Mp);
        Assert.Equal(99, player.Id);
        Assert.Equal(0, rng.CallCount);
    }

    /// <summary>Verifies that an enemy effect-7 invocation without an active target is refused before resources or random input change.</summary>
    [Fact]
    public void EnemyTechnique_DedigivolveWithoutActivePlayer_IsRefusedBeforeResources()
    {
        BattleState state = CreateState();
        BattleFighter enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        state.Players[0] = null;
        state.ActivePlayer = -1;
        var rng = new CountingRng(0);
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.Dedigivolve, EffectChance = 127, Mp = 20, Power = 0 };

        Assert.False(state.EnemyTechnique(technique, rng));

        Assert.Equal(100, enemy.Mp);
        Assert.Equal(0, rng.CallCount);
    }

    /// <summary>Verifies that an accepted forced return is queued and does not mutate before its priority transition is consumed.</summary>
    [Fact]
    public void DedigivolveTransition_AcceptedEffect_DefersMutationUntilItsPriorityEvent()
    {
        BattleState state = CreateState();
        BattleFighter player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        player.Id = 99;
        var scheduler = new BattleTurnScheduler();

        Assert.True(BattleDedigivolveResolver.TryQueue(BattleSide.Enemy, 0, player, [1, 3, 0x17F], 127, new SequenceRng(0), scheduler));
        Assert.Equal(99, player.Id);
        Assert.Equal(BattleScheduledEventKind.Dedigivolve, scheduler.NextKind);
        Assert.True(BattleDedigivolveResolver.ProcessNext(state, scheduler));
        Assert.Equal(1, player.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void KnockoutEffect_SourceBranchDoesNotApplyHitDamageBeforeSuccessfulEffect(bool playerAttacks)
    {
        BattleState state = CreateState(openingRoll: playerAttacks ? 127 : 0);
        BattleFighter target = Assert.IsType<BattleFighter>(playerAttacks ? state.ActiveEnemyFighter : state.ActivePlayerFighter);
        var rng = new TargetHpRng(target);
        var technique = new TechData { Icon = BattleConst.TechPhysical, Accuracy = 128, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 127, Power = 1 };
        bool accepted = playerAttacks ? state.PlayerTechnique(technique, rng) : state.EnemyTechnique(technique, rng);
        Assert.True(accepted);
        Assert.True(rng.HpAtDraw.Count >= 2);
        Assert.Equal(100, rng.HpAtDraw[1]);
        Assert.Equal(0, target.Hp);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void KnockoutEffect_CriticalAndEffectRollPrecedeApplication(bool playerAttacks)
    {
        BattleState state = CreateState(openingRoll: playerAttacks ? 127 : 0);
        state.AllowCritical = true;
        typeof(BattleState).GetProperty("DeferKnockoutDispatch", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(state, true);
        BattleFighter target = Assert.IsType<BattleFighter>(playerAttacks ? state.ActiveEnemyFighter : state.ActivePlayerFighter);
        target.Flags |= FighterFlags.Asleep;
        target.BlastGauge = 100;
        var rng = new TargetHpRng(target);
        var technique = new TechData { Icon = BattleConst.TechPhysical, Accuracy = 128, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 127, Power = 1 };
        Assert.True(playerAttacks ? state.PlayerTechnique(technique, rng) : state.EnemyTechnique(technique, rng));
        Assert.Equal(4, rng.HpAtDraw.Count);
        Assert.All(rng.HpAtDraw, hp => Assert.Equal(100, hp));
        Assert.Equal(0, target.Hp);
        Assert.Equal(100, target.BlastGauge);
        Assert.NotEqual(0, target.Flags & FighterFlags.Asleep);
        BattleHitEvent hit = Assert.Single(state.LastHitEvents);
        Assert.True(hit.Landed);
        Assert.True(hit.TargetDefeated);
        Assert.Equal(0, hit.Damage);
        Assert.True(hit.FormulaDamage > 0);
    }

    [Fact]
    public void PlayerTechnique_FullQueueAfterPoisonDoesNotThrowWhileRearming()
    {
        BattleState state = CreateState(openingRoll: 127);
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        Assert.Equal(2, scheduler.Count);
        for (int slot = 10; slot < 107; slot++)
        {
            scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, slot, 100000);
        }

        var tech = new TechData { Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 1, Effect = BattleTechniqueEffect.Poison, EffectChance = 127, EffectPower = 20 };
        Assert.True(state.PlayerTechnique(tech, new SequenceRng(0, 0, 0)));
        Assert.True(state.ActiveEnemyFighter!.Hp < 100);
        Assert.NotEqual(0, state.ActiveEnemyFighter.Flags & FighterFlags.Poisoned);
        Assert.Equal(99, scheduler.Count);
        var slots = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.PoisonDamage);
        Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.EnemyTurn);
        Assert.Equal(Enumerable.Range(10, 97), slots.OfType<BattleScheduledEvent>().Where(e => e.Kind == BattleScheduledEventKind.SleepEnd).Select(e => e.FighterSlot).Order());
        Assert.DoesNotContain(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.PlayerTurn);
    }

    [Theory]
    [InlineData(BattleScheduledEventKind.PoisonDamage)]
    [InlineData(BattleScheduledEventKind.ParalysisEnd)]
    [InlineData(BattleScheduledEventKind.ConfusionEnd)]
    [InlineData(BattleScheduledEventKind.SleepEnd)]
    public void StatusQueue_FullQueueRefreshesExistingEntryInPlace(BattleScheduledEventKind kind)
    {
        var scheduler = new BattleTurnScheduler();
        if (kind == BattleScheduledEventKind.PoisonDamage)
        {
            scheduler.EnqueuePoison(BattleSide.Enemy, 0, 3);
        }
        else
        {
            scheduler.EnqueueControlExpiry(kind, BattleSide.Enemy, 0, 500);
        }

        for (int i = 0; i < 98; i++)
        {
            scheduler.EnqueuePriority(BattleScheduledEventKind.Interrupt, BattleSide.Player, 1, i);
        }

        var slots = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        int originalDelay = slots[0]!.Value.Delay;
        if (kind == BattleScheduledEventKind.PoisonDamage)
        {
            scheduler.EnqueuePoison(BattleSide.Enemy, 0, 17);
            Assert.Equal(originalDelay, slots[0]!.Value.Delay);
            Assert.Equal(17, slots[0]!.Value.Value);
        }
        else
        {
            scheduler.EnqueueControlExpiry(kind, BattleSide.Enemy, 0, 777);
            Assert.Equal(777, slots[0]!.Value.Delay);
        }

        Assert.Equal(kind, slots[0]!.Value.Kind);
        Assert.Equal(99, scheduler.Count);
    }

    [Theory]
    [InlineData(BattleTechniqueEffect.Poison, FighterFlags.Poisoned)]
    [InlineData(BattleTechniqueEffect.Paralysis, FighterFlags.Paralyzed)]
    [InlineData(BattleTechniqueEffect.Confusion, FighterFlags.Confused)]
    [InlineData(BattleTechniqueEffect.Sleep, FighterFlags.Asleep)]
    public void MarkedStatus_FullQueueKeepsStatusAndDropsNewEvent(int effect, int flag)
    {
        BattleState state = CreateState(openingRoll: 127);
        var scheduler = new BattleTurnScheduler();
        for (int i = 0; i < 99; i++)
        {
            scheduler.EnqueuePriority(BattleScheduledEventKind.Interrupt, BattleSide.Player, 1, i);
        }

        var coordinator = new BattleStatusCoordinator(state, scheduler);
        coordinator.ApplyMarkedTechniqueStatus(BattleSide.Player, effect, 20, new SequenceRng(0));
        Assert.NotEqual(0, state.ActiveEnemyFighter!.Flags & flag);
        Assert.Equal(99, scheduler.Count);
        for (int i = 0; i < 99; i++)
        {
            Assert.Equal(BattleScheduledEventKind.Interrupt, scheduler.PopNext().Kind);
        }
    }

    [Theory]
    [InlineData(true, BattleTechniqueEffect.Paralysis, BattleScheduledEventKind.ParalysisEnd, Resist.Paralysis, 4, 3000)]
    [InlineData(false, BattleTechniqueEffect.Paralysis, BattleScheduledEventKind.ParalysisEnd, Resist.Paralysis, 4, 3000)]
    [InlineData(true, BattleTechniqueEffect.Confusion, BattleScheduledEventKind.ConfusionEnd, Resist.Confusion, 3, 3000)]
    [InlineData(false, BattleTechniqueEffect.Confusion, BattleScheduledEventKind.ConfusionEnd, Resist.Confusion, 3, 3000)]
    [InlineData(true, BattleTechniqueEffect.Sleep, BattleScheduledEventKind.SleepEnd, Resist.Sleep, 2, 1000)]
    [InlineData(false, BattleTechniqueEffect.Sleep, BattleScheduledEventKind.SleepEnd, Resist.Sleep, 2, 1000)]
    public void MarkedControlExpiry_UsesVictimSpiritAndAttackerResistance(bool playerAttacks, int effect, BattleScheduledEventKind kind, int resist, int element, int baseline)
    {
        BattleState state = CreateState(openingRoll: playerAttacks ? 127 : 0);
        BattleSide side = playerAttacks ? BattleSide.Player : BattleSide.Enemy;
        BattleFighter attacker = (playerAttacks ? state.ActivePlayerFighter : state.ActiveEnemyFighter)!;
        BattleFighter target = (playerAttacks ? state.ActiveEnemyFighter : state.ActivePlayerFighter)!;
        attacker.Stats.Stats[BattleStat.Spirit] = 10;
        target.Stats.Stats[BattleStat.Spirit] = 90;
        attacker.Stats.Resist[resist] = 5;
        attacker.Stats.Resist[element] = 7;
        target.Stats.Resist[resist] = 1;
        target.Stats.Resist[element] = 2;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        var coordinator = new BattleStatusCoordinator(state, scheduler);
        coordinator.ApplyMarkedTechniqueStatus(side, effect, 20, new SequenceRng(0));
        var slots = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        BattleScheduledEvent expiry = Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == kind);
        Assert.Equal(baseline + ((90 + 20 - 5 - 7) * 8), expiry.Delay);
        Assert.Equal(playerAttacks ? BattleSide.Enemy : BattleSide.Player, expiry.Side);
    }

    [Theory]
    [InlineData(true, BattleTechniqueEffect.Poison)]
    [InlineData(false, BattleTechniqueEffect.Poison)]
    [InlineData(true, BattleTechniqueEffect.Paralysis)]
    [InlineData(false, BattleTechniqueEffect.Paralysis)]
    [InlineData(true, BattleTechniqueEffect.Confusion)]
    [InlineData(false, BattleTechniqueEffect.Confusion)]
    [InlineData(true, BattleTechniqueEffect.Sleep)]
    [InlineData(false, BattleTechniqueEffect.Sleep)]
    public void StatusDecisionOnLethalHitConsumesRollBeforeDamage(bool playerAttacks, int effect)
    {
        BattleState state = CreateState(enemyHp: 1, includeEnemyReserve: true, openingRoll: playerAttacks ? 127 : 0);
        typeof(BattleState).GetProperty("DeferKnockoutDispatch", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(state, true);
        BattleFighter target = Assert.IsType<BattleFighter>(playerAttacks ? state.ActiveEnemyFighter : state.ActivePlayerFighter);
        BattleFighter reserve = Assert.IsType<BattleFighter>(playerAttacks ? state.Enemies[1] : state.Players[1]);
        target.Hp = 1;
        var rng = new TargetHpRng(target);
        var tech = new TechData { Icon = BattleConst.TechPhysical, Accuracy = 128, Effect = effect, EffectChance = 127, EffectPower = 10, Power = 1 };
        Assert.True(playerAttacks ? state.PlayerTechnique(tech, rng) : state.EnemyTechnique(tech, rng));
        Assert.Equal(2, rng.HpAtDraw.Count);
        Assert.All(rng.HpAtDraw, hp => Assert.Equal(1, hp));
        Assert.Equal(0, target.Hp);
        Assert.Equal(10, Assert.Single(state.LastHitEvents).StatusStrength);
        Assert.Equal(0, target.Flags & (FighterFlags.Poisoned | FighterFlags.Paralyzed | FighterFlags.Confused | FighterFlags.Asleep));
        Assert.Equal(100, reserve.Hp);
        Assert.Equal(0, reserve.Flags & (FighterFlags.Poisoned | FighterFlags.Paralyzed | FighterFlags.Confused | FighterFlags.Asleep));
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        var slots = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.KnockOut);
        Assert.DoesNotContain(slots.OfType<BattleScheduledEvent>(), e => e.Kind is BattleScheduledEventKind.PoisonDamage or BattleScheduledEventKind.ParalysisEnd or BattleScheduledEventKind.ConfusionEnd or BattleScheduledEventKind.SleepEnd);
    }

    [Theory]
    [InlineData(true, BattleTechniqueEffect.Poison)]
    [InlineData(false, BattleTechniqueEffect.Poison)]
    [InlineData(true, BattleTechniqueEffect.Paralysis)]
    [InlineData(false, BattleTechniqueEffect.Paralysis)]
    [InlineData(true, BattleTechniqueEffect.Confusion)]
    [InlineData(false, BattleTechniqueEffect.Confusion)]
    [InlineData(true, BattleTechniqueEffect.Sleep)]
    [InlineData(false, BattleTechniqueEffect.Sleep)]
    public void StatusAfterLethalHit_ConsumesDecisionButNoExpiry(bool playerAttacks, int effect)
    {
        BattleState state = CreateState(enemyHp: 1, includeEnemyReserve: true, openingRoll: playerAttacks ? 127 : 0);
        typeof(BattleState).GetProperty("DeferKnockoutDispatch", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(state, true);
        BattleFighter target = Assert.IsType<BattleFighter>(playerAttacks ? state.ActiveEnemyFighter : state.ActivePlayerFighter);
        target.Hp = 1;
        var rng = new CountingRng(0, 0);
        var tech = new TechData { Icon = BattleConst.TechPhysical, Accuracy = 128, Effect = effect, EffectChance = 127, EffectPower = 10, Power = 1 };
        Assert.True(playerAttacks ? state.PlayerTechnique(tech, rng) : state.EnemyTechnique(tech, rng));
        Assert.Equal(0, target.Hp);
        Assert.Equal(2, rng.CallCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StatusDecision_IsFrozenIntoActionSequenceContext(bool playerAttacks)
    {
        BattleState state = CreateState(openingRoll: playerAttacks ? 127 : 0);
        var tech = new TechData { Script = 1, Accuracy = 128, Effect = BattleTechniqueEffect.Poison, EffectChance = 127, EffectPower = 10, Power = 1 };
        var rng = new CountingRng(0, 0);
        Assert.True(playerAttacks ? state.PlayerTechnique(tech, rng) : state.EnemyTechnique(tech, rng));
        BattleSide side = playerAttacks ? BattleSide.Player : BattleSide.Enemy;
        var context = Assert.IsType<ActionSequenceContext>(ActionSequenceContext.TryCapture(side, tech, 1, 2, state.LastHitEvents));
        BattleFighter target = Assert.IsType<BattleFighter>(playerAttacks ? state.ActiveEnemyFighter : state.ActivePlayerFighter);
        target.Flags = 0;
        target.Hp = 1;
        Assert.Equal(10, Assert.Single(context.HitEvents).StatusStrength);
        Assert.Equal(1, Assert.Single(context.HitEvents).Damage);
    }

    [Theory]
    [InlineData(BattleTechniqueEffect.Poison)]
    [InlineData(BattleTechniqueEffect.Paralysis)]
    [InlineData(BattleTechniqueEffect.Confusion)]
    [InlineData(BattleTechniqueEffect.Sleep)]
    public void StatusDecision_LethalHitDoesNotAffectIncomingReserve(int effect)
    {
        BattleState state = CreateState(enemyHp: 1, includeEnemyReserve: true);
        var rng = new CountingRng(0, 0, 0);
        var tech = new TechData { Accuracy = 128, Effect = effect, EffectChance = 127, EffectPower = 10, Power = 1 };
        Assert.True(state.PlayerTechnique(tech, rng));
        Assert.Equal(1, state.ActiveEnemy);
        Assert.Equal(2, rng.CallCount);
        Assert.Equal(0, state.Enemies[1]!.Flags & (FighterFlags.Poisoned | FighterFlags.Paralyzed | FighterFlags.Confused | FighterFlags.Asleep));
        Assert.Equal(10, Assert.Single(state.LastHitEvents).StatusStrength);
    }

    [Theory]
    [InlineData(true, BattleTechniqueEffect.Poison, BattleConst.BlockPoison)]
    [InlineData(false, BattleTechniqueEffect.Poison, BattleConst.BlockPoison)]
    [InlineData(true, BattleTechniqueEffect.Paralysis, BattleConst.BlockParalysis)]
    [InlineData(false, BattleTechniqueEffect.Paralysis, BattleConst.BlockParalysis)]
    [InlineData(true, BattleTechniqueEffect.Confusion, BattleConst.BlockConfusion)]
    [InlineData(false, BattleTechniqueEffect.Confusion, BattleConst.BlockConfusion)]
    [InlineData(true, BattleTechniqueEffect.Sleep, BattleConst.BlockSleep)]
    [InlineData(false, BattleTechniqueEffect.Sleep, BattleConst.BlockSleep)]
    public void StatusDecision_MissAndEncounterBlockControlDraws(bool playerAttacks, int effect, int block)
    {
        BattleState missState = CreateState(openingRoll: playerAttacks ? 127 : 0);
        var missRng = new CountingRng(127, 0);
        var miss = new TechData { Accuracy = 0, Effect = effect, EffectChance = 127, EffectPower = 10, Power = 1 };
        Assert.True(playerAttacks ? missState.PlayerTechnique(miss, missRng) : missState.EnemyTechnique(miss, missRng));
        Assert.Equal(1, missRng.CallCount);
        Assert.Equal(0, Assert.Single(missState.LastHitEvents).StatusStrength);

        BattleState blockedState = CreateState(openingRoll: playerAttacks ? 127 : 0);
        blockedState.Blocks[block] = 1;
        var blockedRng = new CountingRng(0, 0, 0);
        var hit = new TechData { Accuracy = 128, Effect = effect, EffectChance = 127, EffectPower = 10, Power = 1 };
        Assert.True(playerAttacks ? blockedState.PlayerTechnique(hit, blockedRng) : blockedState.EnemyTechnique(hit, blockedRng));
        int enemyDraws = effect == BattleTechniqueEffect.Poison ? 2 : 3;
        int expectedDraws = playerAttacks ? 1 : enemyDraws;
        Assert.Equal(expectedDraws, blockedRng.CallCount);
        Assert.Equal(playerAttacks ? 0 : 10, Assert.Single(blockedState.LastHitEvents).StatusStrength);
    }

    [Theory]
    [InlineData(true, "miss")]
    [InlineData(false, "miss")]
    [InlineData(true, "failed")]
    [InlineData(false, "failed")]
    [InlineData(true, "success")]
    [InlineData(false, "success")]
    [InlineData(true, "blocked")]
    public void KnockoutEffect_FrozenResultPagesFollowActualOutcome(bool playerAttacks, string outcome)
    {
        BattleState state = CreateState(openingRoll: playerAttacks ? 127 : 0);
        BattleFighter target = Assert.IsType<BattleFighter>(playerAttacks ? state.ActiveEnemyFighter : state.ActivePlayerFighter);
        state.Blocks[BattleConst.BlockKnockOut] = outcome == "blocked" ? 1 : 0;
        var tech = new TechData { Icon = BattleConst.TechPhysical, Accuracy = outcome == "miss" ? 0 : 128, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 1, Power = 1, Script = 1 };
        var rng = new CountingRng(outcome == "miss" ? 127 : 0, outcome == "failed" ? 127 : 0);
        Assert.True(playerAttacks ? state.PlayerTechnique(tech, rng) : state.EnemyTechnique(tech, rng));
        BattleSide side = playerAttacks ? BattleSide.Player : BattleSide.Enemy;
        var context = Assert.IsType<ActionSequenceContext>(ActionSequenceContext.TryCapture(side, tech, 1, target.Id, state.LastHitEvents));
        target.Hp = 17;
        target.Id = 999;
        var pages = BattleActionResultPages.Build(context);
        if (outcome == "success")
        {
            Assert.Empty(pages);
            return;
        }

        BattleActionResultPage page = Assert.Single(pages);
        Assert.Equal(outcome == "miss" ? "missed" : "damage", page.Key);
        Assert.Equal(playerAttacks ? BattleSide.Enemy : BattleSide.Player, page.TargetSide);
        Assert.NotEqual(999, page.TargetId);
        Assert.Equal(outcome == "miss" ? 0 : 1, page.Amount);
    }

    [Theory]
    [InlineData(true, 128, 0, true)]
    [InlineData(false, 128, 0, true)]
    [InlineData(true, 128, 127, false)]
    [InlineData(false, 128, 127, false)]
    [InlineData(true, 0, 0, false)]
    [InlineData(false, 0, 0, false)]
    public void KnockoutEffect_AccuracyCriticalThenEffectOrMiss(bool playerAttacks, int accuracy, int effectRoll, bool knockOut)
    {
        BattleState state = CreateState(openingRoll: playerAttacks ? 127 : 0);
        state.AllowCritical = true;
        BattleFighter target = Assert.IsType<BattleFighter>(playerAttacks ? state.ActiveEnemyFighter : state.ActivePlayerFighter);
        var rng = new CountingRng(accuracy == 0 ? 127 : 0, 127, effectRoll);
        var tech = new TechData { Icon = BattleConst.TechPhysical, Accuracy = accuracy, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 1, Power = 1 };
        Assert.True(playerAttacks ? state.PlayerTechnique(tech, rng) : state.EnemyTechnique(tech, rng));
        Assert.Equal(accuracy == 0 ? 2 : 3, rng.CallCount);
        int survivingHp = accuracy == 0 ? 100 : 99;
        Assert.Equal(knockOut ? 0 : survivingHp, target.Hp);
        BattleHitEvent hit = Assert.Single(state.LastHitEvents);
        Assert.Equal(accuracy != 0, hit.Landed);
        Assert.Equal(knockOut || accuracy == 0 ? 0 : 1, hit.Damage);
    }

    [Fact]
    public void KnockoutEffect_BlockedStillCalculatesHitWithoutEffectRoll()
    {
        BattleState state = CreateState();
        state.AllowCritical = true;
        state.Blocks[BattleConst.BlockKnockOut] = 1;
        var rng = new CountingRng(0, 127, 0);
        var tech = new TechData { Icon = BattleConst.TechPhysical, Accuracy = 128, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 127, Power = 1 };
        Assert.True(state.PlayerTechnique(tech, rng));
        Assert.Equal(2, rng.CallCount);
        Assert.Equal(99, state.Enemies[0]!.Hp);
        Assert.Equal(1, Assert.Single(state.LastHitEvents).Damage);
    }

    [Theory]
    [InlineData(1, 127, 0)]
    [InlineData(1, 1, 127)]
    [InlineData(100, 127, 0)]
    public void PlayerTechnique_KnockoutEffectQueuesSingleEventForLethalAndNonlethalHit(int hp, int chance, int effectRoll)
    {
        BattleState state = CreateState(enemyHp: hp, includeEnemyReserve: true);
        typeof(BattleState).GetProperty("DeferKnockoutDispatch", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(state, true);
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, 1, 8000);
        var rng = new CountingRng(0, effectRoll);
        var tech = new TechData { Icon = BattleConst.TechPhysical, Accuracy = 128, Effect = BattleTechniqueEffect.KnockOut, EffectChance = chance, Power = 1 };
        Assert.True(state.PlayerTechnique(tech, rng));
        Assert.Equal(2, rng.CallCount);
        Assert.Equal(chance == 127 ? 0 : 1, Assert.Single(state.LastHitEvents).Damage);
        var slots = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.KnockOut && e.Side == BattleSide.Enemy && e.FighterSlot == 0);
        BattleScheduledEvent marker = Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.SleepEnd && e.Side == BattleSide.Player && e.FighterSlot == 1);
        Assert.Equal(8002, marker.Delay + scheduler.Elapsed);
    }

    /// <summary>Verifies that effect 6 immediately knocks out the active enemy at one HP and brings its living reserve into the active slot.</summary>
    [Fact]
    public void PlayerTechnique_LandedImmediateKnockOut_EliminatesOneHpEnemyAndActivatesReserve()
    {
        BattleState state = CreateState(enemyHp: 1, includeEnemyReserve: true);
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 127, Power = 1 };

        Assert.True(state.PlayerTechnique(technique, new SequenceRng(0, 0)));

        Assert.Equal(0, state.Enemies[0]!.Hp);
        Assert.Equal(1, state.ActiveEnemy);
        Assert.Equal(100, state.Enemies[1]!.Hp);
        Assert.Equal(BattleOutcome.None, state.Outcome);
    }

    /// <summary>Verifies that effect 6 immediately knocks out the active player from maximum HP and records defeat with no reserve.</summary>
    [Fact]
    public void EnemyTechnique_LandedImmediateKnockOut_EliminatesMaxHpPlayerAndLosesWithoutReserve()
    {
        BattleState state = CreateState(openingRoll: 0);
        state.Players[1] = null;
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 127, Power = 1 };

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(technique, new SequenceRng(0, 0)));

        Assert.Equal(0, state.Players[0]!.Hp);
        Assert.Equal(BattleOutcome.Lost, state.Outcome);
    }

    /// <summary>Verifies that a failed effect-6 roll after a landed hit keeps the target at maximum HP.</summary>
    [Fact]
    public void PlayerTechnique_FailedImmediateKnockOutRoll_DoesNotMutateTarget()
    {
        BattleState state = CreateState();
        var target = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 1, Power = 0 };

        Assert.True(state.PlayerTechnique(technique, new SequenceRng(0, 1)));

        Assert.Equal(target.MaxHp, target.Hp);
        Assert.Equal(BattleOutcome.None, state.Outcome);
    }

    /// <summary>Verifies that a missed effect-6 technique neither rolls immediate knock-out nor changes its target.</summary>
    [Fact]
    public void PlayerTechnique_MissedImmediateKnockOut_DoesNotMutateTarget()
    {
        BattleState state = CreateState();
        var target = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        var technique = new TechData { Accuracy = 0, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 127, Power = 1 };
        var rng = new CountingRng(127, 0);

        Assert.True(state.PlayerTechnique(technique, rng));

        Assert.Equal(100, target.Hp);
        Assert.Equal(1, rng.CallCount);
    }

    /// <summary>Verifies that the named immediate-knock-out contract rejects absent and already-invalid targets before random input or mutation.</summary>
    [Fact]
    public void TryImmediateKnockOut_InvalidTarget_IsRefusedWithoutRandomInput()
    {
        BattleState absentTargetState = CreateState();
        absentTargetState.Enemies[0] = null;
        absentTargetState.ActiveEnemy = -1;
        var absentRng = new CountingRng(0);

        Assert.False(absentTargetState.TryImmediateKnockOut(BattleSide.Player, 127, absentRng));
        Assert.Equal(0, absentRng.CallCount);

        BattleState knockedOutTargetState = CreateState();
        var target = Assert.IsType<BattleFighter>(knockedOutTargetState.ActiveEnemyFighter);
        target.Hp = 0;
        var knockedOutRng = new CountingRng(0);

        Assert.False(knockedOutTargetState.TryImmediateKnockOut(BattleSide.Player, 127, knockedOutRng));
        Assert.Equal(0, knockedOutRng.CallCount);
        Assert.Equal(0, target.Hp);
    }

    /// <summary>Verifies that effect 6 consumes its source roll after each valid player hit, including an ordinary hit that already knocked the enemy out.</summary>
    /// <param name="enemyHp">HP of the original enemy target before the landed hit.</param>
    /// <param name="includeEnemyReserve">Whether the enemy can relay to a living reserve after the action.</param>
    /// <param name="expectedOutcome">Outcome after the player action.</param>
    [Theory]
    [InlineData(100, false, BattleOutcome.Won)]
    [InlineData(1, true, BattleOutcome.None)]
    public void PlayerTechnique_ImmediateKnockOut_ConsumesEffectRollAfterNonLethalOrLethalHit(int enemyHp, bool includeEnemyReserve, BattleOutcome expectedOutcome)
    {
        BattleState state = CreateState(enemyHp, includeEnemyReserve);
        var rng = new CountingRng(0, 0);
        var technique = new TechData { Icon = BattleConst.TechPhysical, Accuracy = 128, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 127, Power = 1 };

        Assert.True(state.PlayerTechnique(technique, rng));

        Assert.Equal(0, Assert.Single(state.LastHitEvents).Damage);
        Assert.Equal(0, state.Enemies[0]!.Hp);
        Assert.Equal(expectedOutcome, state.Outcome);
        Assert.Equal(2, rng.CallCount);
        Assert.Equal(includeEnemyReserve ? 1 : -1, state.ActiveEnemy);
    }

    /// <summary>Verifies that effect 6 consumes its source roll after each valid enemy hit, including an ordinary hit that already knocked the partner out.</summary>
    /// <param name="playerHp">HP of the original player target before the landed hit.</param>
    /// <param name="includePlayerReserve">Whether the player can relay to a living reserve after the action.</param>
    /// <param name="expectedOutcome">Outcome after the enemy action.</param>
    [Theory]
    [InlineData(100, false, BattleOutcome.Lost)]
    [InlineData(1, true, BattleOutcome.None)]
    public void EnemyTechnique_ImmediateKnockOut_ConsumesEffectRollAfterNonLethalOrLethalHit(int playerHp, bool includePlayerReserve, BattleOutcome expectedOutcome)
    {
        BattleState state = CreateState(openingRoll: 0);
        state.Players[0]!.Hp = playerHp;
        state.Players[1] = includePlayerReserve ? state.Players[1] : null;
        var rng = new CountingRng(0, 0);
        var technique = new TechData { Icon = BattleConst.TechPhysical, Accuracy = 128, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 127, Power = 1 };

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(technique, rng));

        Assert.Equal(0, Assert.Single(state.LastHitEvents).Damage);
        Assert.Equal(0, state.Players[0]!.Hp);
        Assert.Equal(expectedOutcome, state.Outcome);
        Assert.Equal(2, rng.CallCount);
        Assert.Equal(0, state.ActivePlayer);
    }

    /// <summary>Verifies that catalogue effect 1 is explicitly accepted as an ordinary action instead of falling through the unsupported-effect default.</summary>
    [Fact]
    public void TechniqueEffect_ExplicitNoSpecialEffect_IsRecognizedWithoutMutation()
    {
        BattleState state = CreateState();
        var rng = new CountingRng(0);

        Assert.True(BattleTechniqueEffectResolver.ApplyLanded(state, BattleSide.Player, new TechData { Effect = BattleTechniqueEffect.NoSpecialEffect }, rng, 0));

        Assert.Equal(100, Assert.IsType<BattleFighter>(state.ActiveEnemyFighter).Hp);
        Assert.Equal(0, rng.CallCount);
    }

    /// <summary>Verifies that an Icon2 catalogue action follows the player hit path, spends MP, and targets the active enemy without a secondary effect.</summary>
    [Fact]
    public void PlayerTechnique_ExplicitNoSpecialPhysicalHit_ConsumesMpAndDamagesEnemy()
    {
        BattleState state = CreateState();
        var player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);

        Assert.True(state.PlayerTechnique(PlainTechnique(BattleConst.TechPhysical, accuracy: 128, mp: 7), new SequenceRng(0)));

        Assert.Equal(93, player.Mp);
        Assert.Equal(80, enemy.Hp);
        Assert.True(Assert.Single(state.LastHitEvents).Landed);
    }

    /// <summary>Verifies that an Icon3 catalogue action follows the player magic path and spends MP on a miss without applying a secondary effect.</summary>
    [Fact]
    public void PlayerTechnique_ExplicitNoSpecialMagicMiss_ConsumesMpAndLeavesEnemyUnchanged()
    {
        BattleState state = CreateState();
        var player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);

        Assert.True(state.PlayerTechnique(PlainTechnique(BattleConst.TechMagic, accuracy: 0, mp: 9), new SequenceRng(127)));

        Assert.Equal(91, player.Mp);
        Assert.Equal(100, enemy.Hp);
        Assert.False(Assert.Single(state.LastHitEvents).Landed);
    }

    /// <summary>Verifies that an Icon3 catalogue action follows the enemy magic path, spends enemy MP, and targets the active player.</summary>
    [Fact]
    public void EnemyTechnique_ExplicitNoSpecialMagicHit_ConsumesMpAndDamagesPlayer()
    {
        BattleState state = CreateState(openingRoll: 0);
        var player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(PlainTechnique(BattleConst.TechMagic, accuracy: 128, mp: 8), new SequenceRng(0)));

        Assert.Equal(92, enemy.Mp);
        Assert.Equal(80, player.Hp);
        Assert.True(Assert.Single(state.LastHitEvents).Landed);
    }

    /// <summary>Verifies that an Icon2 catalogue action follows the enemy physical path and spends MP on a miss without touching the player.</summary>
    [Fact]
    public void EnemyTechnique_ExplicitNoSpecialPhysicalMiss_ConsumesMpAndLeavesPlayerUnchanged()
    {
        BattleState state = CreateState(openingRoll: 0);
        var player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);

        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.True(state.EnemyTechnique(PlainTechnique(BattleConst.TechPhysical, accuracy: 0, mp: 6), new SequenceRng(127)));

        Assert.Equal(94, enemy.Mp);
        Assert.Equal(100, player.Hp);
        Assert.False(Assert.Single(state.LastHitEvents).Landed);
    }

    /// <summary>Verifies that effect 1 rejects an icon with no source action contract before consuming MP, touching a target, or drawing random input.</summary>
    [Fact]
    public void PlayerTechnique_ExplicitNoSpecialWithUnsupportedIcon_IsRefusedBeforeResources()
    {
        BattleState state = CreateState();
        var player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        var rng = new CountingRng(0);

        Assert.False(state.PlayerTechnique(PlainTechnique(icon: 5, accuracy: 128, mp: 11), rng));

        Assert.Equal(100, player.Mp);
        Assert.Equal(100, enemy.Hp);
        Assert.Equal(0, rng.CallCount);
    }

    /// <summary>Verifies that an enemy effect-1 action is refused without consuming MP or random input when its active player target is absent.</summary>
    [Fact]
    public void EnemyTechnique_ExplicitNoSpecialWithoutTarget_IsRefusedBeforeResources()
    {
        BattleState state = CreateState();
        var enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        state.Players[0] = null;
        state.ActivePlayer = -1;
        var rng = new CountingRng(0);

        Assert.False(state.EnemyTechnique(PlainTechnique(BattleConst.TechPhysical, accuracy: 128, mp: 12), rng));

        Assert.Equal(100, enemy.Mp);
        Assert.Equal(0, rng.CallCount);
    }

    /// <summary>Verifies that an enemy-only effect spends the technique turn without resolving damage for either side.</summary>
    [Fact]
    public void EnemyOnlyTechnique_SkipsTheGenericHitSequence()
    {
        BattleState state = CreateState();
        var technique = new TechData { Accuracy = 128, Effect = BattleTechniqueEffect.EnemyOnly, Mp = 4, Power = 99 };

        Assert.True(state.PlayerTechnique(technique, new CountingRng()));

        Assert.Equal(100, state.Enemies[0]!.Hp);
        Assert.Equal(96, state.Players[0]!.Mp);
    }

    /// <summary>Creates a fabricated effect-1 technique with an explicit source icon and no secondary-effect fields.</summary>
    private static TechData PlainTechnique(int icon, int accuracy, int mp) => new()
    {
        Icon = icon,
        Accuracy = accuracy,
        Effect = BattleTechniqueEffect.NoSpecialEffect,
        Mp = mp,
        Power = 20,
    };

    private static BattleState CreateState(int openingRoll = 127) => CreateState(enemyHp: 100, includeEnemyReserve: false, openingRoll);

    private static BattleState CreateState(int enemyHp, bool includeEnemyReserve, int openingRoll = 127)
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Attack] = 20;
        stats.Stats[BattleStat.Defense] = 20;
        stats.Stats[BattleStat.Spirit] = 20;
        stats.Stats[BattleStat.Speed] = 100;
        var setup = new BattleSetup();
        setup.StarterDigimonIds = [1, 3];
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100, Mp = 100, MaxMp = 100, Stats = stats };
        setup.Partners[1] = new PartnerSeed { Id = 3, Hp = 100, MaxHp = 100, Mp = 100, MaxMp = 100, Stats = stats };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = enemyHp, Mp = 100, Strength = 16, BaseStats = stats };
        setup.Enemies[1] = includeEnemyReserve ? new BattleEnemy { Fighter = 4, Hp = 100, Mp = 100, Strength = 16, BaseStats = stats } : null;
        return BattleState.InitFighters(setup, digimon: 1, new SequenceRng(openingRoll));
    }

    /// <summary>Player Attack=20, enemy Defense=200 — technique with Power=1 lands but deals 1×20/200=0 integer damage.</summary>
    private static BattleState CreateStateHighEnemyDefense()
    {
        var playerStats = new BattleStats();
        playerStats.Stats[BattleStat.Attack] = 20;
        playerStats.Stats[BattleStat.Defense] = 20;
        playerStats.Stats[BattleStat.Speed] = 100;
        var enemyStats = new BattleStats();
        enemyStats.Stats[BattleStat.Attack] = 20;
        enemyStats.Stats[BattleStat.Defense] = 200;
        enemyStats.Stats[BattleStat.Speed] = 100;
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100, Mp = 100, MaxMp = 100, Stats = playerStats };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 100, Mp = 100, Strength = 16, BaseStats = enemyStats };
        return BattleState.InitFighters(setup, digimon: 1, new SequenceRng(127));
    }

    /// <summary>Player Defense=200, enemy BaseStats Attack=5 (Strength=16 → resolved 5×16/16=5) — technique Power=1 lands but deals 1×1×5/200=0 integer damage.</summary>
    private static BattleState CreateStateHighPlayerDefense(int openingRoll = 127)
    {
        var playerStats = new BattleStats();
        playerStats.Stats[BattleStat.Attack] = 20;
        playerStats.Stats[BattleStat.Defense] = 200;
        playerStats.Stats[BattleStat.Speed] = 100;
        var enemyStats = new BattleStats();
        enemyStats.Stats[BattleStat.Attack] = 5;
        enemyStats.Stats[BattleStat.Defense] = 20;
        enemyStats.Stats[BattleStat.Speed] = 100;
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100, Mp = 100, MaxMp = 100, Stats = playerStats };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 100, Mp = 100, Strength = 16, BaseStats = enemyStats };
        return BattleState.InitFighters(setup, digimon: 1, new SequenceRng(openingRoll));
    }

    private sealed class TargetHpRng(BattleFighter target) : IBattleRng
    {
        public List<int> HpAtDraw { get; } = [];

        public int NextValue()
        {
            HpAtDraw.Add(target.Hp);
            return 0;
        }
    }

    private sealed class SequenceRng(params int[] values) : IBattleRng
    {
        private readonly Queue<int> _values = new(values);

        public int NextValue() => _values.Count > 0 ? _values.Dequeue() : 0;
    }

    private sealed class RestrictionTimingRng(BattleFighter player) : IBattleRng
    {
        public int CallCount { get; private set; }

        public bool SawRestrictionBeforeDuration { get; private set; }

        public int NextValue()
        {
            CallCount++;
            if (CallCount == 3)
            {
                SawRestrictionBeforeDuration = (player.Flags & FighterFlags.NoSwitch) != 0;
            }

            return 0;
        }
    }

    private sealed class CountingRng(params int[] values) : IBattleRng
    {
        private readonly Queue<int> _values = new(values);

        public int CallCount { get; private set; }

        public int NextValue()
        {
            CallCount++;
            return _values.Count > 0 ? _values.Dequeue() : 0;
        }
    }
}
