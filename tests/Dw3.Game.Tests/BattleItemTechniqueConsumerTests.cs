using Dw3Production.Simulation;
using Xunit;

namespace Dw3.Game.Tests;

/// <summary>Verifies the simulation contract for item-tech effects before session inventory owns their stock.</summary>
public sealed class BattleItemTechniqueConsumerTests
{
    private static readonly int[] ExpectedRefreshDraws = [500, 800, 8, 4];
    private static readonly BattleScheduledEventKind[] StatusExpiryKinds = [BattleScheduledEventKind.ParalysisEnd, BattleScheduledEventKind.ConfusionEnd, BattleScheduledEventKind.SleepEnd, BattleScheduledEventKind.NoSwitchEnd, BattleScheduledEventKind.NoDigivolveEnd];

    /// <summary>Verifies that active-only item healing caps at the maximum and skips a knocked-out target.</summary>
    [Fact]
    public void Apply_ActiveHeal_CapsLivingActiveTarget()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        active.Hp = 95;

        BattleItemTechniqueUseResult result = BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xB8, 15, 20));

        Assert.Equal(BattleItemTechniqueUseResult.Applied, result);
        Assert.Equal(100, active.Hp);
    }

    /// <summary>Verifies that side healing changes living existing partners but never revives a knocked-out or empty slot.</summary>
    [Fact]
    public void Apply_SideHeal_ChangesOnlyLivingExistingPartners()
    {
        BattleState state = CreateState();
        Assert.IsType<BattleFighter>(state.Players[0]).Hp = 80;
        Assert.IsType<BattleFighter>(state.Players[1]).Hp = 0;
        state.Players[2] = null;

        BattleItemTechniqueUseResult result = BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBB, 15, 30));

        Assert.Equal(BattleItemTechniqueUseResult.Applied, result);
        Assert.Equal(100, Assert.IsType<BattleFighter>(state.Players[0]).Hp);
        Assert.Equal(0, Assert.IsType<BattleFighter>(state.Players[1]).Hp);
        Assert.Null(state.Players[2]);
    }

    /// <summary>Verifies that each even cure clears only the selected active status.</summary>
    [Theory]
    [InlineData(0xBE, FighterFlags.Poisoned)]
    [InlineData(0xC0, FighterFlags.Paralyzed)]
    [InlineData(0xC2, FighterFlags.Confused)]
    [InlineData(0xC4, FighterFlags.Asleep)]
    public void Apply_ActiveCure_ClearsItsMappedStatus(int techniqueId, int flag)
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        active.Flags |= flag;
        active.Paralysis = 5;
        active.Confusion = 6;
        active.Sleep = 7;

        BattleItemTechniqueUseResult result = BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, techniqueId, EffectForCure(techniqueId), 0));

        Assert.Equal(BattleItemTechniqueUseResult.Applied, result);
        Assert.Equal(0, active.Flags & flag);
    }

    /// <summary>Verifies that an odd cure clears its mapped status from the whole living party.</summary>
    [Fact]
    public void Apply_SideCure_ClearsMappedStatusFromEveryLivingPartner()
    {
        BattleState state = CreateState();
        foreach (BattleFighter fighter in state.Players.OfType<BattleFighter>())
        {
            fighter.Flags |= FighterFlags.Confused;
            fighter.Confusion = 10;
        }

        BattleItemTechniqueUseResult result = BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xC3, 19, 0));

        Assert.Equal(BattleItemTechniqueUseResult.Applied, result);
        Assert.All(state.Players.OfType<BattleFighter>(), fighter => Assert.Equal(0, fighter.Flags & FighterFlags.Confused));
    }

    [Fact]
    public void ItemTechConsumer_OddCureCurrentlyRefusesWhenOnlyReserveKoHasStatus()
    {
        BattleState state = CreateState();
        BattleFighter reserve = Assert.IsType<BattleFighter>(state.Players[1]);
        reserve.Hp = 0;
        reserve.Flags = FighterFlags.Poisoned;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueuePoison(BattleSide.Player, 1, 40);
        var rng = new CountingRng();
        Assert.Equal(BattleItemTechniqueUseResult.NoBenefit, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBF, 17, 0), rng));
        Assert.Equal(FighterFlags.Poisoned, reserve.Flags);
        Assert.Equal(0, rng.Draws);
        var slots = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.PoisonDamage && e.Side == BattleSide.Player && e.FighterSlot == 1);
    }

    [Fact]
    public void ItemCure_ActiveSecondSlotDoesNotApplyTechniqueSlotZeroQuirk()
    {
        BattleState state = CreateState();
        state.ActivePlayer = 1;
        BattleFighter first = Assert.IsType<BattleFighter>(state.Players[0]);
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[1]);
        first.Flags = FighterFlags.Poisoned;
        active.Flags = FighterFlags.Poisoned;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueuePoison(BattleSide.Player, 0, 12);
        scheduler.EnqueuePoison(BattleSide.Player, 1, 33);
        var rng = new CountingRng();
        Assert.True(BattleItemEffects.TryApply(new BattleItem(0x42, "cureStatus", "partner", 0), state, rng));
        Assert.Equal(0, rng.Draws);
        Assert.Equal(FighterFlags.Poisoned, first.Flags);
        Assert.Equal(0, active.Flags & FighterFlags.Poisoned);
        var slots = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.PoisonDamage && e.Side == BattleSide.Player && e.FighterSlot == 0);
        Assert.DoesNotContain(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.PoisonDamage && e.Side == BattleSide.Player && e.FighterSlot == 1);
    }

    [Fact]
    public void CurePoison_ReapplicationStartsNewTickAndLeavesOtherSlotUntouched()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        active.Flags = FighterFlags.Poisoned;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueuePoison(BattleSide.Player, 0, 12);
        scheduler.EnqueuePoison(BattleSide.Player, 1, 33);
        _ = scheduler.PopNext();
        _ = scheduler.PopNext();
        Assert.Equal(500, scheduler.Elapsed);
        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBE, 17, 0)));
        scheduler.EnqueuePoison(BattleSide.Player, 0, 21);
        var slots = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        BattleScheduledEvent reapplied = Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.PoisonDamage && e.Side == BattleSide.Player && e.FighterSlot == 0);
        BattleScheduledEvent other = Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.PoisonDamage && e.Side == BattleSide.Player && e.FighterSlot == 1);
        Assert.Equal(1000, reapplied.Delay);
        Assert.Equal(21, reapplied.Value);
        Assert.Equal(500, other.Delay);
        Assert.Equal(33, other.Value);
    }

    [Fact]
    public void CureAll_ClearsRestrictionsAndTheirEventsOnlyForTargetSlot()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        active.Flags = FighterFlags.NoSwitch | FighterFlags.NoDigivolve;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.NoSwitchEnd, BattleSide.Player, 0, 3000);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.NoDigivolveEnd, BattleSide.Player, 0, 3000);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.NoSwitchEnd, BattleSide.Player, 1, 4000);
        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xC4, 20, 0)));
        Assert.Equal(0, active.Flags & (FighterFlags.NoSwitch | FighterFlags.NoDigivolve));
        var slots = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        Assert.DoesNotContain(slots.OfType<BattleScheduledEvent>(), e => e.Side == BattleSide.Player && e.FighterSlot == 0 && e.Kind is BattleScheduledEventKind.NoSwitchEnd or BattleScheduledEventKind.NoDigivolveEnd);
        Assert.Contains(slots.OfType<BattleScheduledEvent>(), e => e.Side == BattleSide.Player && e.FighterSlot == 1 && e.Kind == BattleScheduledEventKind.NoSwitchEnd && e.Delay == 4000);
    }

    [Fact]
    public void CureAll_LeavesStatusCountersUnchanged()
    {
        BattleState state = CreateState();
        BattleFighter fighter = Assert.IsType<BattleFighter>(state.Players[0]);
        fighter.Flags = FighterFlags.Paralyzed | FighterFlags.Confused | FighterFlags.Asleep;
        fighter.Paralysis = 11;
        fighter.Confusion = 12;
        fighter.Sleep = 13;
        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xC4, 20, 0)));
        Assert.Equal(11, fighter.Paralysis);
        Assert.Equal(12, fighter.Confusion);
        Assert.Equal(13, fighter.Sleep);
    }

    /// <summary>Verifies that revive restores every knocked-out existing partner but does not modify living members.</summary>
    [Fact]
    public void Apply_Revive_RestoresKnockedOutExistingPartners()
    {
        BattleState state = CreateState();
        Assert.IsType<BattleFighter>(state.Players[0]).Hp = 60;
        Assert.IsType<BattleFighter>(state.Players[1]).Hp = 0;
        state.Players[2] = null;

        BattleItemTechniqueUseResult result = BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0x64, 21, 0));

        Assert.Equal(BattleItemTechniqueUseResult.Applied, result);
        Assert.Equal(60, Assert.IsType<BattleFighter>(state.Players[0]).Hp);
        Assert.Equal(100, Assert.IsType<BattleFighter>(state.Players[1]).Hp);
        Assert.Null(state.Players[2]);
    }

    /// <summary>Verifies that EU full restore revives, refills HP and clears flags without restoring MP.</summary>
    [Fact]
    public void Apply_FullRestore_RefreshesEveryExistingPartner()
    {
        BattleState state = CreateState();
        BattleFighter first = Assert.IsType<BattleFighter>(state.Players[0]);
        first.Hp = 20;
        first.Mp = 10;
        first.Flags = FighterFlags.Poisoned | FighterFlags.Asleep;
        Assert.IsType<BattleFighter>(state.Players[1]).Hp = 0;
        state.Players[2] = null;

        BattleItemTechniqueUseResult result = BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0x177, 36, 0));

        Assert.Equal(BattleItemTechniqueUseResult.Applied, result);
        Assert.Equal(100, first.Hp);
        Assert.Equal(10, first.Mp);
        Assert.Equal(0, first.Flags & FighterFlags.Poisoned);
        Assert.Equal(0, first.Flags & FighterFlags.Asleep);
        Assert.Equal(100, Assert.IsType<BattleFighter>(state.Players[1]).Hp);
    }

    /// <summary>Verifies that auto recovery registers one deferred active-partner recovery without applying an invented immediate heal.</summary>
    [Fact]
    public void Apply_AutoRecovery_QueuesDeferredRecoveryWithoutImmediateHeal()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        active.Hp = 50;

        BattleItemTechniqueUseResult result = BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0));

        Assert.Equal(BattleItemTechniqueUseResult.Applied, result);
        Assert.Equal(50, active.Hp);
        Assert.Equal(new BattleAutoRecovery(BattleSide.Player, state.ActivePlayer, 0xBD), state.PendingAutoRecovery);
    }

    /// <summary>Verifies that auto recovery ticks through the normal time queue and does not heal when it is armed.</summary>
    [Fact]
    public void Apply_AutoRecovery_HealsOnItsScheduledTick()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        active.Hp = 50;
        active.Stats.Stats[BattleStat.Spirit] = 100;

        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0)));
        Assert.Equal(50, active.Hp);

        for (var count = 0; count < 5 && active.Hp == 50; count++)
        {
            DispatchEnemyIfDue(state, new SequenceRng(0, 0));
            Assert.True(state.PlayerAttack(new TechData { Accuracy = 128, Power = 1 }, new SequenceRng(0, 0)));
        }

        Assert.InRange(active.Hp, 56, 62);
    }

    /// <summary>Verifies that a nonpositive healing amount is refused without changing the target.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void Apply_NonpositiveHeal_IsRefusedWithoutMutation(int amount)
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        active.Hp = 50;

        BattleItemTechniqueUseResult result = BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xB8, 15, amount));

        Assert.Equal(BattleItemTechniqueUseResult.NoBenefit, result);
        Assert.Equal(50, active.Hp);
        Assert.Null(state.PendingAutoRecovery);
    }

    /// <summary>Verifies that named refusals leave all fighter resources and deferred recovery unchanged.</summary>
    [Fact]
    public void Apply_RefusedRequest_DoesNotMutateState()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        int hp = active.Hp;
        int mp = active.Mp;

        Assert.Equal(BattleItemTechniqueUseResult.InvalidTarget, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xB8, 15, 10), activeSlot: 2));
        Assert.Equal(BattleItemTechniqueUseResult.UnknownEffect, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xB8, 99, 10)));
        Assert.Equal(BattleItemTechniqueUseResult.OwnerNotPlayer, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Enemy, 0xB8, 15, 10)));
        Assert.Equal(BattleItemTechniqueUseResult.NoBenefit, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xB8, 15, 10)));
        Assert.Equal(hp, active.Hp);
        Assert.Equal(mp, active.Mp);
        Assert.Null(state.PendingAutoRecovery);
    }

    /// <summary>Verifies that an all-knocked-out party rejects item-tech use instead of fabricating a target.</summary>
    [Fact]
    public void Apply_AllPartnersKnockedOut_IsRefusedWithoutMutation()
    {
        BattleState state = CreateState();
        foreach (BattleFighter fighter in state.Players.OfType<BattleFighter>())
        {
            fighter.Hp = 0;
        }

        BattleItemTechniqueUseResult result = BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xB8, 15, 10));

        Assert.Equal(BattleItemTechniqueUseResult.InvalidTarget, result);
        Assert.All(state.Players.OfType<BattleFighter>(), fighter => Assert.Equal(0, fighter.Hp));
    }

    [Fact]
    public void Apply_AutoRecovery_ConsumesNextBattleRandomDrawForExpiry()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = Partner(1);
        setup.Enemies[0] = new BattleEnemy { Fighter = 3, Hp = 100, Mp = 100, Strength = 16, BaseStats = new BattleStats() };
        var rng = new CountingRng();
        BattleState state = BattleState.InitFighters(setup, 1, rng);
        int openingDraws = rng.Draws;

        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0)));
        Assert.Equal(openingDraws + 1, rng.Draws);
    }

    [Fact]
    public void Apply_AutoRecovery_TickConsumesActionStreamRatherThanOpeningStream()
    {
        var opening = new CountingRng();
        var action = new FixedCountingRng();
        var setup = new BattleSetup();
        setup.Partners[0] = Partner(1);
        setup.Enemies[0] = new BattleEnemy { Fighter = 3, Hp = 10000, Mp = 100, Strength = 16, BaseStats = new BattleStats() };
        BattleState state = BattleState.InitFighters(setup, 1, opening);
        BattleFighter active = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        active.Hp = 50;
        active.Stats.Stats[BattleStat.Spirit] = 200;
        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0)));
        int openingAfterArm = opening.Draws;

        for (var count = 0; count < 5 && active.Hp == 50; count++)
        {
            DispatchEnemyIfDue(state, action);
            if (active.Hp != 50)
            {
                break;
            }

            Assert.True(state.PlayerAttack(new TechData { Accuracy = 128, Power = 1 }, action));
        }

        Assert.NotEqual(50, active.Hp);
        Assert.Equal(openingAfterArm, opening.Draws);
        Assert.True(action.Draws >= 2);
        Assert.Equal(62, active.Hp);
    }

    [Fact]
    public void Apply_AutoRecovery_UsesProvidedActionStreamForExpiry()
    {
        BattleState state = CreateState();
        var action = new FixedCountingRng();

        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0), rng: action));
        Assert.Equal(1, action.Draws);
    }

    [Fact]
    public void AutoRecovery_RefreshKeepsTickAndRestoresEquipmentUsingOrderedStream()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        active.Hp = 50;
        active.Stats.Stats[BattleStat.Spirit] = 100;
        active.HasRecoveryEquipment = true;
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueTurn(BattleSide.Player, 2500);
        scheduler.EnqueueEquipmentRecovery(BattleSide.Player, 0);
        var coordinator = new BattleAutoRecoveryCoordinator(state, scheduler);
        var rng = new TracedRng(500, 800, 8, 4);
        var recovery = new BattleAutoRecovery(BattleSide.Player, 0, 0xBD);

        coordinator.Arm(recovery, rng);
        coordinator.Arm(recovery, rng);
        Assert.Equal(3, scheduler.Count);
        Assert.Equal(50, active.Hp);
        Assert.True(coordinator.ProcessDueEvents(rng));

        Assert.Equal(ExpectedRefreshDraws, rng.Drawn);
        Assert.Equal(68, active.Hp);
        Assert.Null(state.PendingAutoRecovery);
        Assert.Equal(2000, scheduler.Elapsed);
        Assert.Equal(2, scheduler.Count);
        Assert.Equal(BattleScheduledEventKind.PlayerTurn, scheduler.NextKind);
        Assert.Equal(500, scheduler.NextDueDelay);
    }

    [Fact]
    public void PrematureEnemyAttackDoesNotMutateClockFightersOrRandomStream()
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Player, 10);
        scheduler.EnqueueTurn(BattleSide.Enemy, 20);
        BattleFighter player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        int hp = player.Hp;
        var rng = new FixedCountingRng();

        state.EnemyAttack(new TechData { Accuracy = 128, Power = 10 }, rng);

        Assert.Equal(hp, player.Hp);
        Assert.Equal(0, rng.Draws);
        Assert.Equal(0, scheduler.Elapsed);
        Assert.Equal(BattleScheduledEventKind.PlayerTurn, scheduler.NextKind);
        Assert.Equal(10, scheduler.NextDueDelay);
        Assert.Equal(20, scheduler.RemainingTurnDelay(BattleSide.Enemy));

        Assert.True(state.PlayerAttack(new TechData { Accuracy = 0, Power = 0 }, new FixedCountingRng()));
        Assert.Equal(10, scheduler.Elapsed);
        Assert.Equal(BattleScheduledEventKind.EnemyTurn, scheduler.NextKind);
        Assert.Equal(10, scheduler.NextDueDelay);
        state.EnemyAttack(new TechData { Accuracy = 0, Power = 0 }, new FixedCountingRng());
        Assert.Equal(20, scheduler.Elapsed);
        Assert.Equal(hp, player.Hp);
    }

    [Fact]
    public void ReentrantEnemyAttackCannotReuseConsumedTurn()
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Enemy, 10);
        scheduler.EnqueueTurn(BattleSide.Player, 20);
        int nestedDraws = -1;
        var tech = new TechData { Accuracy = 0, Power = 0 };
        var rng = new CallbackRng(() =>
        {
            var nested = new FixedCountingRng();
            state.EnemyAttack(tech, nested);
            nestedDraws = nested.Draws;
        });

        state.EnemyAttack(tech, rng);

        Assert.True(rng.Invoked);
        Assert.Equal(0, nestedDraws);
        Assert.Equal(1, state.ActiveEnemyFighter!.Turns);
    }

    [Fact]
    public void ReentrantPlayerAttackCannotReuseConsumedTurn()
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Player, 10);
        scheduler.EnqueueTurn(BattleSide.Enemy, 20);
        bool? nested = null;
        var tech = new TechData { Accuracy = 0, Power = 0 };
        var rng = new CallbackRng(() => nested = state.PlayerAttack(tech, new FixedCountingRng()));

        Assert.True(state.PlayerAttack(tech, rng));

        Assert.True(rng.Invoked);
        Assert.False(nested);
    }

    [Fact]
    public void PrematurePlayerAttackDoesNotMutateClockFightersOrRandomStream()
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Enemy, 10);
        scheduler.EnqueueTurn(BattleSide.Player, 20);
        BattleFighter enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        int hp = enemy.Hp;
        var rng = new FixedCountingRng();

        Assert.False(state.PlayerAttack(new TechData { Accuracy = 128, Power = 10 }, rng));

        Assert.Equal(hp, enemy.Hp);
        Assert.Equal(0, rng.Draws);
        Assert.Equal(0, scheduler.Elapsed);
        Assert.Equal(BattleScheduledEventKind.EnemyTurn, scheduler.NextKind);
        Assert.Equal(20, scheduler.RemainingTurnDelay(BattleSide.Player));
    }

    [Theory]
    [InlineData("technique")]
    [InlineData("switch")]
    [InlineData("flee")]
    [InlineData("turn")]
    public void PrematureEnemyCommandDoesNotMutateClockFightersOrRng(string command)
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Player, 10);
        scheduler.EnqueueTurn(BattleSide.Enemy, 20);
        BattleFighter player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        BattleFighter enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        int hp = player.Hp;
        int mp = enemy.Mp;
        int turns = enemy.Turns;
        var rng = new FixedCountingRng();

        switch (command)
        {
            case "technique": _ = state.EnemyTechnique(new TechData { Accuracy = 128, Power = 10, Mp = 1 }, rng); break;
            case "switch": _ = state.EnemySwitch(EnemyDecision.None, rng); break;
            case "flee": _ = state.EnemyRunAway(rng); break;
            case "turn": _ = state.RunEnemyTurn(rng); break;
        }

        Assert.Equal(hp, player.Hp);
        Assert.Equal(mp, enemy.Mp);
        Assert.Equal(turns, enemy.Turns);
        Assert.Equal(0, rng.Draws);
        Assert.Equal(BattleOutcome.None, state.Outcome);
        Assert.Equal(0, scheduler.Elapsed);
        Assert.Equal(BattleScheduledEventKind.PlayerTurn, scheduler.NextKind);
        Assert.Equal(20, scheduler.RemainingTurnDelay(BattleSide.Enemy));
    }

    [Theory]
    [InlineData("technique")]
    [InlineData("item")]
    [InlineData("switch")]
    [InlineData("digivolve")]
    [InlineData("flee")]
    public void PrematurePlayerCommandIsRefusedWithoutMutationOrDraw(string command)
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Enemy, 10);
        scheduler.EnqueueTurn(BattleSide.Player, 20);
        BattleFighter player = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        player.Hp = 50;
        int originalId = player.Id;
        int originalMp = player.Mp;
        var rng = new FixedCountingRng();

        bool result = command switch
        {
            "technique" => state.PlayerTechnique(new TechData { Accuracy = 128, Power = 10, Mp = 1 }, rng),
            "item" => state.PlayerItem(new BattleItem(0x2B, "heal", "partner", 1), rng),
            "switch" => state.PlayerSwitch(1, rng),
            "digivolve" => state.PlayerDigivolve(99, rng),
            "flee" => state.PlayerFlee(rng),
            _ => throw new InvalidOperationException(),
        };

        Assert.False(result);
        Assert.Equal(0, rng.Draws);
        Assert.Equal(50, player.Hp);
        Assert.Equal(originalMp, player.Mp);
        Assert.Equal(originalId, player.Id);
        Assert.Equal(0, state.ActivePlayer);
        Assert.Equal(0, state.RunAttempts);
        Assert.Equal(BattleOutcome.None, state.Outcome);
        Assert.Equal(0, scheduler.Elapsed);
        Assert.Equal(BattleScheduledEventKind.EnemyTurn, scheduler.NextKind);
        Assert.Equal(20, scheduler.RemainingTurnDelay(BattleSide.Player));
    }

    [Fact]
    public void AutoRecovery_SwitchUsesActionStreamForOriginalTarget()
    {
        BattleState state = CreateState();
        BattleFighter original = Assert.IsType<BattleFighter>(state.Players[0]);
        original.Hp = 50;
        original.Stats.Stats[BattleStat.Spirit] = 200;
        var action = new FixedCountingRng();
        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0), action));

        for (var count = 0; count < 5 && original.Hp == 50; count++)
        {
            DispatchEnemyIfDue(state, action);
            if (original.Hp != 50)
            {
                break;
            }

            Assert.True(state.PlayerSwitch(state.ActivePlayer == 0 ? 1 : 0, action));
        }

        Assert.Equal(62, original.Hp);
        Assert.Equal(2, action.Draws);
    }

    [Fact]
    public void AutoRecovery_DigivolveUsesActionStreamForTick()
    {
        BattleState state = CreateState();
        BattleFighter original = Assert.IsType<BattleFighter>(state.Players[0]);
        original.Hp = 50;
        original.Stats.Stats[BattleStat.Spirit] = 200;
        var action = new FixedCountingRng();
        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0), action));

        for (var count = 0; count < 5 && original.Hp == 50; count++)
        {
            DispatchEnemyIfDue(state, action);
            if (original.Hp != 50)
            {
                break;
            }

            Assert.True(state.PlayerDigivolve(original.Id == 1 ? 2 : 1, action));
        }

        Assert.Equal(62, original.Hp);
        Assert.Equal(2, action.Draws);
    }

    [Fact]
    public void AutoRecovery_LegacyItemUsesRetainedStreamForScheduledTick()
    {
        var opening = new FixedCountingRng();
        var setup = new BattleSetup();
        setup.Partners[0] = Partner(1);
        setup.Enemies[0] = new BattleEnemy { Fighter = 3, Hp = 100, Mp = 100, Strength = 16, BaseStats = new BattleStats() };
        BattleState state = BattleState.InitFighters(setup, 1, opening);
        BattleFighter active = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        active.Hp = 50;
        active.Stats.Stats[BattleStat.Spirit] = 200;
        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0)));
        int drawsBeforeTick = opening.Draws;
        int used = 0;
        while (used < 5 && active.Hp == 50 + used)
        {
            DispatchEnemyIfDue(state, opening);
            if (active.Hp != 50 + used)
            {
                break;
            }

            Assert.True(state.PlayerItem(new BattleItem(0x2B, "heal", "partner", 1)));
            used++;
        }

        Assert.Equal(50 + used + 12, active.Hp);
        Assert.Equal(drawsBeforeTick + 1, opening.Draws);
    }

    [Fact]
    public void AutoRecovery_TwoSlots_RearmIndependentlyAfterAsymmetricExpiryRefresh()
    {
        BattleState state = CreateState();
        BattleFighter first = Assert.IsType<BattleFighter>(state.Players[0]);
        BattleFighter second = Assert.IsType<BattleFighter>(state.Players[1]);
        first.Hp = second.Hp = 50;
        first.Stats.Stats[BattleStat.Spirit] = 100;
        second.Stats.Stats[BattleStat.Spirit] = 200;
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueTurn(BattleSide.Player, 2500);
        var coordinator = new BattleAutoRecoveryCoordinator(state, scheduler);
        var rng = new TracedRng(500, 800, 0, 0, 0, 0, 0);
        var firstRecovery = new BattleAutoRecovery(BattleSide.Player, 0, 0xBD);
        var secondRecovery = new BattleAutoRecovery(BattleSide.Player, 1, 0xBD);
        coordinator.Arm(firstRecovery, rng);
        state.ActivePlayer = 1;
        coordinator.Arm(secondRecovery, rng);
        Assert.Equal(4, scheduler.Count);
        Assert.Equal(secondRecovery, state.PendingAutoRecovery);

        Assert.True(coordinator.ProcessDueEvents(rng));

        Assert.Equal(62, first.Hp);
        Assert.Equal(62, second.Hp);
        Assert.Equal(secondRecovery, state.PendingAutoRecovery);
        Assert.Equal(2000, scheduler.Elapsed);
        Assert.Equal(4, scheduler.Count);
        Assert.Equal(6, rng.Drawn.Count);
        Assert.Equal(BattleScheduledEventKind.PlayerTurn, scheduler.NextKind);
        _ = scheduler.PopNext();
        scheduler.EnqueueTurn(BattleSide.Player, 1000);
        Assert.True(coordinator.ProcessDueEvents(rng));
        Assert.Equal(3000, scheduler.Elapsed);
        Assert.Equal(secondRecovery, state.PendingAutoRecovery);
        Assert.Equal(2, scheduler.Count);
        Assert.Equal(62, first.Hp);
        Assert.Equal(68, second.Hp);
        Assert.Equal(7, rng.Drawn.Count);
    }

    [Fact]
    public void AutoRecovery_FullHpTickConsumesRandomDraw()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        active.Stats.Stats[BattleStat.Spirit] = 200;
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueTurn(BattleSide.Player, 1500);
        var coordinator = new BattleAutoRecoveryCoordinator(state, scheduler);
        var rng = new TracedRng(8, 9);
        coordinator.Arm(new BattleAutoRecovery(BattleSide.Player, 0, 0xBD), rng);

        Assert.True(coordinator.ProcessDueEvents(rng));
        Assert.Equal(100, active.Hp);
        Assert.Equal(2, rng.Drawn.Count);
        Assert.Equal(3, scheduler.Count);
        Assert.Equal(1000, scheduler.Elapsed);
        Assert.NotNull(state.PendingAutoRecovery);
    }

    [Fact]
    public void AutoRecovery_MissingTargetConsumesNoTickDraw()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        active.Stats.Stats[BattleStat.Spirit] = 200;
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueTurn(BattleSide.Player, 1500);
        var coordinator = new BattleAutoRecoveryCoordinator(state, scheduler);
        var rng = new TracedRng(8);
        coordinator.Arm(new BattleAutoRecovery(BattleSide.Player, 0, 0xBD), rng);
        state.Players[0] = null;

        Assert.True(coordinator.ProcessDueEvents(rng));
        Assert.Single(rng.Drawn);
        Assert.Null(state.PendingAutoRecovery);
        Assert.Equal(2, scheduler.Count);
        Assert.Equal(1000, scheduler.Elapsed);
    }

    [Fact]
    public void AutoRecovery_RefreshPreservesUnrelatedScheduledEvent()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        active.Stats.Stats[BattleStat.Spirit] = 200;
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueTurn(BattleSide.Player, 1500);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, 1, 500);
        var coordinator = new BattleAutoRecoveryCoordinator(state, scheduler);
        var rng = new TracedRng(8, 9, 10);
        var recovery = new BattleAutoRecovery(BattleSide.Player, 0, 0xBD);
        coordinator.Arm(recovery, rng);
        coordinator.Arm(recovery, rng);

        Assert.Equal(4, scheduler.Count);
        Assert.False(coordinator.ProcessDueEvents(rng));
        BattleScheduledEvent unrelated = scheduler.PopNext();
        Assert.Equal(BattleScheduledEventKind.SleepEnd, unrelated.Kind);
        Assert.Equal(1, unrelated.FighterSlot);
        Assert.Equal(500, unrelated.Delay);
        Assert.Equal(2, rng.Drawn.Count);
        Assert.True(coordinator.ProcessDueEvents(rng));
        Assert.Equal(1000, scheduler.Elapsed);
        Assert.Equal(3, scheduler.Count);
    }

    [Fact]
    public void AutoRecovery_RefusedRequestsDoNotDrawOrChangeFighters()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        active.Hp = 50;
        active.Mp = 40;
        active.Flags = FighterFlags.Poisoned;
        var rng = new TracedRng(8);

        Assert.Equal(BattleItemTechniqueUseResult.OwnerNotPlayer, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Enemy, 0xBD, 16, 0), rng));
        Assert.Equal(BattleItemTechniqueUseResult.InvalidTarget, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0), rng, 2));
        Assert.Equal(BattleItemTechniqueUseResult.NoBenefit, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xB8, 15, 0), rng));
        Assert.Empty(rng.Drawn);
        Assert.Equal(50, active.Hp);
        Assert.Equal(40, active.Mp);
        Assert.Equal(FighterFlags.Poisoned, active.Flags);
        Assert.Null(state.PendingAutoRecovery);
    }

    [Fact]
    public void AutoRecovery_EnemyActionsConsumeDistinctStreamInOrderBeforeTick()
    {
        var opening = new FixedCountingRng();
        var setup = new BattleSetup();
        setup.Partners[0] = Partner(1);
        setup.Enemies[0] = new BattleEnemy { Fighter = 3, Hp = 100, Mp = 100, Strength = 16, BaseStats = new BattleStats() };
        BattleState state = BattleState.InitFighters(setup, 1, opening);
        BattleFighter active = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        active.Hp = 50;
        active.Stats.Stats[BattleStat.Spirit] = 200;
        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0)));
        int openingDraws = opening.Draws;
        var action = new TracedRng(127, 44, 125, 124, 123);
        var tech = new TechData { Accuracy = 0, Power = 0 };

        for (var count = 0; count < 5 && active.Hp == 50; count++)
        {
            if (state.NextActor == BattleSide.Player)
            {
                Assert.True(state.PlayerDigivolve(active.Id == 1 ? 2 : 1, action));
            }

            if (active.Hp != 50)
            {
                break;
            }

            state.EnemyAttack(tech, action);
        }

        Assert.Equal(62, active.Hp);
        Assert.Equal(2, action.Drawn.Count);
        Assert.Equal(127, action.Drawn[0]);
        Assert.Equal(44, action.Drawn[1]);
        Assert.Equal(openingDraws, opening.Draws);
    }

    [Fact]
    public void Item_ConfusionRefreshPreservesPhysicalSlotAndUsesNewDeadline()
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Player, 10);
        scheduler.EnqueueTurn(BattleSide.Enemy, 20);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.ConfusionEnd, BattleSide.Enemy, 0, 1400);
        state.ActiveEnemyFighter!.Flags |= FighterFlags.Confused;
        var events = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        int originalSlot = Array.FindIndex(events, e => e is { Kind: BattleScheduledEventKind.ConfusionEnd, Side: BattleSide.Enemy, FighterSlot: 0 });
        Assert.True(originalSlot >= 0);
        var rng = new TracedRng(1, 2500, 1);

        Assert.True(state.PlayerItem(new BattleItem(0x56, "confuse", "enemy", 96), rng));

        BattleScheduledEvent refreshed = Assert.IsType<BattleScheduledEvent>(events[originalSlot]);
        Assert.Equal(BattleScheduledEventKind.ConfusionEnd, refreshed.Kind);
        Assert.Single(events.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.ConfusionEnd && e.Side == BattleSide.Enemy);
        Assert.Equal(2510, scheduler.Elapsed + refreshed.Delay);
        Assert.Equal([1, 2500, 1], rng.Drawn);
        Assert.Equal(96, state.ActiveEnemyFighter.Confusion);
    }

    [Fact]
    public void Item_ConfusionExpiryUsesSelectedTurnAndSharedDurationDraw()
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Player, 10);
        scheduler.EnqueueTurn(BattleSide.Enemy, 20);
        var rng = new TracedRng(1, 2500, 1);

        Assert.True(state.PlayerItem(new BattleItem(0x56, "confuse", "enemy", 96), rng));

        var events = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        BattleScheduledEvent expiry = Assert.Single(events.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.ConfusionEnd && e.Side == BattleSide.Enemy);
        Assert.Equal([1, 2500, 1], rng.Drawn);
        Assert.Equal(2510, scheduler.Elapsed + expiry.Delay);
        Assert.Equal(96, state.ActiveEnemyFighter!.Confusion);
    }

    [Fact]
    public void Item_OffensiveConfusionRollOccursAtSelectedTurn()
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Player, 10);
        scheduler.EnqueueTurn(BattleSide.Enemy, 20);
        int? clockAtFirstDraw = null;
        var rng = new ObservingRng(() => clockAtFirstDraw ??= scheduler.Elapsed, 1);

        Assert.True(state.PlayerItem(new BattleItem(0x56, "confuse", "enemy", 100), rng));

        Assert.Equal(10, clockAtFirstDraw);
        Assert.True((state.ActiveEnemyFighter!.Flags & FighterFlags.Confused) != 0);
    }

    [Fact]
    public void Item_RevivalEquipmentTickIsScheduledFromActionTime()
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Player, 10);
        scheduler.EnqueueTurn(BattleSide.Enemy, 20);
        BattleFighter reserve = Assert.IsType<BattleFighter>(state.Players[1]);
        reserve.Hp = 0;
        reserve.HasRecoveryEquipment = true;
        var events = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;

        Assert.True(state.PlayerItem(new BattleItem(0x40, "revive", "party", 0), new FixedCountingRng()));

        Assert.Equal(reserve.MaxHp, reserve.Hp);
        BattleScheduledEvent tick = Assert.Single(events.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.AutoRecovery && e.FighterSlot == 1);
        Assert.Equal(1010, scheduler.Elapsed + tick.Delay);
    }

    [Fact]
    public void Item_InvalidRandomElementRefusesBeforeClockOrRng()
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Player, 10);
        scheduler.EnqueueTurn(BattleSide.Enemy, 20);
        var rng = new FixedCountingRng();

        Assert.False(state.PlayerItem(new BattleItem(0x54, "boostRandomElement", "enemy", 0), rng));

        Assert.Equal(0, rng.Draws);
        Assert.Equal(0, scheduler.Elapsed);
        Assert.Equal(BattleScheduledEventKind.PlayerTurn, scheduler.NextKind);
        Assert.Equal(10, scheduler.NextDueDelay);
    }

    [Fact]
    public void Item_RandomDrawOccursAfterSelectedTurnIsConsumed()
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Player, 10);
        scheduler.EnqueueTurn(BattleSide.Enemy, 20);
        int? clockAtFirstDraw = null;
        var rng = new ObservingRng(() => clockAtFirstDraw ??= scheduler.Elapsed);

        Assert.True(state.PlayerItem(new BattleItem(0x54, "boostRandomElement", "field", 0), rng));

        Assert.True(rng.Draws > 0);
        Assert.Equal(10, clockAtFirstDraw);
    }

    [Fact]
    public void LegacyItem_RetainsFixedItemRollWithoutSpendingOpeningStream()
    {
        var opening = new FixedCountingRng();
        var setup = new BattleSetup();
        setup.Partners[0] = Partner(1);
        setup.Enemies[0] = new BattleEnemy { Fighter = 3, Hp = 100, Mp = 100, Strength = 16, BaseStats = new BattleStats() };
        BattleState legacy = BattleState.InitFighters(setup, 1, opening);
        BattleState explicitState = BattleState.InitFighters(setup, 1, new SequenceRng(8));
        int openingDraws = opening.Draws;
        var item = new BattleItem(0x54, "boostRandomElement", "field", 0);

        Assert.True(legacy.PlayerItem(item));
        Assert.True(explicitState.PlayerItem(item, new SequenceRng(127, 127)));
        Assert.Equal(explicitState.Boost, legacy.Boost);
        Assert.Equal(openingDraws, opening.Draws);
    }

    [Fact]
    public void AutoRecovery_PlayerActionsConsumeDistinctStreamInOrderBeforeTick()
    {
        var opening = new FixedCountingRng();
        var setup = new BattleSetup();
        setup.Partners[0] = Partner(1);
        setup.Enemies[0] = new BattleEnemy { Fighter = 3, Hp = 10000, Mp = 100, Strength = 16, BaseStats = new BattleStats() };
        BattleState state = BattleState.InitFighters(setup, 1, opening);
        BattleFighter active = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        active.Hp = 50;
        active.Stats.Stats[BattleStat.Spirit] = 200;
        active.Stats.Stats[BattleStat.Speed] = 200;
        state.ActiveEnemyFighter!.Stats.Stats[BattleStat.Speed] = 100;
        Assert.Equal(709, DamageCalculator.GetTurnDelay(200, 100));
        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0)));
        int openingDraws = opening.Draws;
        var action = new TracedRng(127, 126, 44, 125, 124, 123);
        var tech = new TechData { Accuracy = 0, Power = 0 };

        for (var count = 0; count < 5 && active.Hp == 50; count++)
        {
            DispatchEnemyIfDue(state, action);
            if (active.Hp != 50)
            {
                break;
            }

            Assert.True(state.PlayerAttack(tech, action));
        }

        Assert.Equal(62, active.Hp);
        Assert.Equal(3, action.Drawn.Count);
        Assert.Equal(127, action.Drawn[0]);
        Assert.Equal(126, action.Drawn[1]);
        Assert.Equal(44, action.Drawn[2]);
        Assert.Equal(openingDraws, opening.Draws);
    }

    [Fact]
    public void AutoRecovery_ExpiryHasSourceMinimumAfterFirstTick()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        active.Stats.Stats[BattleStat.Spirit] = 0;
        var scheduler = new BattleTurnScheduler();
        var rng = new TracedRng(0);
        new BattleAutoRecoveryCoordinator(state, scheduler).Arm(new BattleAutoRecovery(BattleSide.Player, 0, 0xBD), rng);

        Assert.Equal(BattleScheduledEventKind.AutoRecovery, scheduler.NextKind);
        Assert.Equal(1000, scheduler.NextDueDelay);
        _ = scheduler.PopNext();
        Assert.Equal(BattleScheduledEventKind.AutoRecoveryEnd, scheduler.NextKind);
        Assert.Equal(1, scheduler.NextDueDelay);
        Assert.Single(rng.Drawn);
    }

    [Fact]
    public void AutoRecovery_ExpiryLookupRefreshesPlayerSlotZeroInsteadOfActiveSlot()
    {
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueAutoRecoveryEnd(BattleSide.Player, 0, 1500);
        scheduler.EnqueueAutoRecoveryEnd(BattleSide.Player, 2, 2300);

        Assert.Equal(1, scheduler.Count);
        BattleScheduledEvent end = scheduler.PopNext();
        Assert.Equal(0, end.FighterSlot);
        Assert.Equal(2300, end.Delay);
    }

    [Fact]
    public void AutoRecovery_ExpiryLookupCreatesAnotherWhenOnlyNonzeroPlayerSlotExists()
    {
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueAutoRecoveryEnd(BattleSide.Player, 2, 1500);
        scheduler.EnqueueAutoRecoveryEnd(BattleSide.Player, 2, 2300);

        Assert.Equal(2, scheduler.Count);
        Assert.Equal(1500, scheduler.PopNext().Delay);
        Assert.Equal(800, scheduler.PopNext().Delay);
    }

    [Fact]
    public void AutoRecovery_ExpiryDoesNotCreateMissingEquipmentTick()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        active.Stats.Stats[BattleStat.Spirit] = 200;
        active.HasRecoveryEquipment = true;
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueTurn(BattleSide.Player, 3000);
        var coordinator = new BattleAutoRecoveryCoordinator(state, scheduler);
        coordinator.Arm(new BattleAutoRecovery(BattleSide.Player, 0, 0xBD), new TracedRng(8));
        scheduler.RemoveAutoRecovery(BattleSide.Player, 0);

        Assert.True(coordinator.ProcessDueEvents(new TracedRng()));
        Assert.Equal(2008, scheduler.Elapsed);
        Assert.Equal(1, scheduler.Count);
        Assert.Equal(BattleScheduledEventKind.PlayerTurn, scheduler.NextKind);
    }

    [Fact]
    public void AutoRecovery_OneFreeQueueSlotIsUsedForExpiryBeforeTick()
    {
        BattleState state = CreateState();
        var scheduler = new BattleTurnScheduler();
        for (int slot = 0; slot < 98; slot++)
        {
            scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, slot, 5000);
        }

        var coordinator = new BattleAutoRecoveryCoordinator(state, scheduler);
        coordinator.Arm(new BattleAutoRecovery(BattleSide.Player, 0, 0xBD), new TracedRng(0));

        Assert.Equal(99, scheduler.Count);
        Assert.Equal(BattleScheduledEventKind.AutoRecoveryEnd, scheduler.NextKind);
        Assert.Equal(1001, scheduler.NextDueDelay);
    }

    [Fact]
    public void AutoRecovery_LegacyActivationKeepsOpeningStreamAfterExplicitAction()
    {
        var opening = new FixedCountingRng();
        var setup = new BattleSetup();
        setup.Partners[0] = Partner(1);
        setup.Enemies[0] = new BattleEnemy { Fighter = 3, Hp = 10000, Mp = 100, Strength = 16, BaseStats = new BattleStats() };
        BattleState state = BattleState.InitFighters(setup, 1, opening);
        var action = new TracedRng(127);
        int initialOpeningDraws = opening.Draws;
        Assert.True(state.PlayerAttack(new TechData { Accuracy = 0, Power = 0 }, action));
        Assert.Single(action.Drawn);
        Assert.Equal(initialOpeningDraws, opening.Draws);

        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0)));
        Assert.Equal(initialOpeningDraws + 1, opening.Draws);
        Assert.Single(action.Drawn);
    }

    [Fact]
    public void AutoRecovery_EnemyExpiryLookupUsesSlotOne()
    {
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueAutoRecoveryEnd(BattleSide.Enemy, 1, 1500);
        scheduler.EnqueueAutoRecoveryEnd(BattleSide.Enemy, 2, 2300);
        Assert.Equal(1, scheduler.Count);
        BattleScheduledEvent end = scheduler.PopNext();
        Assert.Equal(1, end.FighterSlot);
        Assert.Equal(2300, end.Delay);
    }

    [Fact]
    public void AutoRecovery_ExpiryUsesFullTwoThousandRange()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        active.Stats.Stats[BattleStat.Spirit] = 0;
        var scheduler = new BattleTurnScheduler();
        new BattleAutoRecoveryCoordinator(state, scheduler).Arm(new BattleAutoRecovery(BattleSide.Player, 0, 0xBD), new TracedRng(1500));
        _ = scheduler.PopNext();
        Assert.Equal(BattleScheduledEventKind.AutoRecoveryEnd, scheduler.NextKind);
        Assert.Equal(510, scheduler.NextDueDelay);
    }

    [Fact]
    public void AutoRecovery_RefreshOfEquipmentKeepsRemainingTickDelay()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        active.Stats.Stats[BattleStat.Spirit] = 200;
        active.HasRecoveryEquipment = true;
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueEquipmentRecovery(BattleSide.Player, 0);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, 1, 500);
        _ = scheduler.PopNext();
        new BattleAutoRecoveryCoordinator(state, scheduler).Arm(new BattleAutoRecovery(BattleSide.Player, 0, 0xBD), new TracedRng(8));

        Assert.Equal(500, scheduler.NextDueDelay);
        BattleScheduledEvent tick = scheduler.PopNext();
        Assert.Equal(BattleScheduledEventKind.AutoRecovery, tick.Kind);
        Assert.Equal(0xBD, tick.Value);
    }

    [Fact]
    public void AutoRecovery_FullQueueRefreshesExistingExpiryWithoutAddingTick()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        active.Stats.Stats[BattleStat.Spirit] = 100;
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueAutoRecoveryEnd(BattleSide.Player, 0, 1500);
        for (int slot = 0; slot < 98; slot++)
        {
            scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, slot, 5000);
        }

        new BattleAutoRecoveryCoordinator(state, scheduler).Arm(new BattleAutoRecovery(BattleSide.Player, 0, 0xBD), new TracedRng(800));
        Assert.Equal(99, scheduler.Count);
        Assert.Equal(BattleScheduledEventKind.AutoRecoveryEnd, scheduler.NextKind);
        Assert.Equal(1800, scheduler.NextDueDelay);
    }

    [Fact]
    public void AutoRecovery_TickRetainsQueueSlotAcrossEarlierHoleAndExpiryTie()
    {
        BattleState state = CreateState();
        BattleFighter fighter = Assert.IsType<BattleFighter>(state.Players[0]);
        fighter.Hp = 50;
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, 1, 500);
        scheduler.EnqueueAutoRecoveryEnd(BattleSide.Player, 0, 2000);
        scheduler.EnqueueAutoRecovery(BattleSide.Player, 0);
        scheduler.EnqueueTurn(BattleSide.Player, 2500);
        _ = scheduler.PopNext();
        var rng = new TracedRng(0, 8);

        Assert.True(new BattleAutoRecoveryCoordinator(state, scheduler).ProcessDueEvents(rng));
        Assert.Equal(56, fighter.Hp);
        Assert.Single(rng.Drawn);
        Assert.Equal(2000, scheduler.Elapsed);
        Assert.Equal(1, scheduler.Count);
    }

    [Fact]
    public void AutoRecovery_RejectsInactiveLivingSlotWithoutDrawing()
    {
        BattleState state = CreateState();
        var rng = new TracedRng(17);

        Assert.Equal(BattleItemTechniqueUseResult.InvalidTarget, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0), rng, 1));
        Assert.Empty(rng.Drawn);
        Assert.Null(state.PendingAutoRecovery);
    }

    [Fact]
    public void AutoRecovery_KnockoutClearsRecoveryBeforeRevivalAndReactivation()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = Partner(1);
        setup.Partners[1] = Partner(2);
        setup.Enemies[0] = new BattleEnemy { Fighter = 3, Hp = 100, Mp = 100, Strength = 16, BaseStats = new BattleStats() };
        BattleState state = BattleState.InitFighters(setup, 1, new SequenceRng(0));
        BattleFighter original = Assert.IsType<BattleFighter>(state.Players[0]);
        original.Stats.Stats[BattleStat.Spirit] = 200;
        original.Hp = 1;
        original.Flags = FighterFlags.Poisoned | FighterFlags.Paralyzed | FighterFlags.NoSwitch;
        original.Paralysis = 27;
        original.Charge = 64;
        original.Boosts[0] = 13;
        original.HasRecoveryEquipment = true;
        var rng = new FixedCountingRng();
        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0), rng));

        state.EnemyAttack(new TechData { Accuracy = 128, Power = 1000 }, rng);
        Assert.True(original.IsKnockedOut);
        Assert.Equal(0, original.Flags);
        Assert.Equal(0, original.Paralysis);
        Assert.Equal(0, original.Charge);
        Assert.Equal(13, original.Boosts[0]);
        Assert.Null(state.PendingAutoRecovery);
        Assert.True(state.PlayerSwitch(1, rng));
        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0x64, 21, 0), rng));
        Assert.False(original.IsKnockedOut);
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        var queued = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        Assert.Single(queued.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.AutoRecovery && e.Side == BattleSide.Player && e.FighterSlot == 0 && e.Value == 0);
        DispatchEnemyIfDue(state, rng);
        Assert.True(state.PlayerSwitch(0, rng));
        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0), rng));
        Assert.NotNull(state.PendingAutoRecovery);
    }

    [Fact]
    public void AutoRecovery_ObservableFallsBackToRemainingSlotWhenLatestExpires()
    {
        BattleState state = CreateState();
        BattleFighter first = Assert.IsType<BattleFighter>(state.Players[0]);
        BattleFighter second = Assert.IsType<BattleFighter>(state.Players[1]);
        first.Hp = second.Hp = 50;
        first.Stats.Stats[BattleStat.Spirit] = 100;
        second.Stats.Stats[BattleStat.Spirit] = 300;
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueTurn(BattleSide.Player, 2500);
        var coordinator = new BattleAutoRecoveryCoordinator(state, scheduler);
        var rng = new TracedRng(500, 500, 0, 0, 0);
        var remaining = new BattleAutoRecovery(BattleSide.Player, 1, 0xBD);
        coordinator.Arm(remaining, rng);
        coordinator.Arm(new BattleAutoRecovery(BattleSide.Player, 0, 0xBD), rng);

        Assert.True(coordinator.ProcessDueEvents(rng));
        Assert.Equal(remaining, state.PendingAutoRecovery);
        Assert.Equal(56, first.Hp);
        Assert.Equal(62, second.Hp);
    }

    [Fact]
    public void AutoRecovery_FullQueueStillAcceptsActionAndConsumesExpiryDraw()
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        while (scheduler.Count < 99)
        {
            scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, scheduler.Count + 10, 5000);
        }

        var rng = new TracedRng(37);
        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0xBD, 16, 0), rng));
        Assert.Equal([37], rng.Drawn);
        Assert.Equal(99, scheduler.Count);
        Assert.Null(state.PendingAutoRecovery);
    }

    [Fact]
    public void EquipmentTick_HealsPreviouslyKnockedOutReserveAndConsumesDraw()
    {
        BattleState state = CreateState();
        BattleFighter reserve = Assert.IsType<BattleFighter>(state.Players[1]);
        reserve.Hp = 0;
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueEquipmentRecovery(BattleSide.Player, 1);
        scheduler.EnqueueTurn(BattleSide.Player, 1500);
        var rng = new TracedRng(0);

        Assert.True(new BattleAutoRecoveryCoordinator(state, scheduler).ProcessDueEvents(rng));
        Assert.Equal([0], rng.Drawn);
        Assert.Equal(3, reserve.Hp);
        Assert.Equal(BattleScheduledEventKind.PlayerTurn, scheduler.NextKind);
        Assert.Equal(2, scheduler.Count);
    }

    [Fact]
    public void EquipmentRefresh_UpdatesExistingEventInFullQueueWithoutMovingDeadline()
    {
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueEquipmentRecovery(BattleSide.Player, 1);
        for (int slot = 0; slot < 98; slot++)
        {
            scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 5000);
        }

        scheduler.EnqueueEquipmentRecovery(BattleSide.Player, 1);
        BattleScheduledEvent recovery = scheduler.PopNext();
        Assert.Equal(99 - 1, scheduler.Count);
        Assert.Equal(1000, recovery.Delay);
        Assert.Equal(0xBD, recovery.Value);
    }

    [Fact]
    public void AutoRecovery_ObservableIsNullWhenQueueRejectsBothEvents()
    {
        BattleState state = CreateState();
        var scheduler = new BattleTurnScheduler();
        for (int slot = 0; slot < 99; slot++)
        {
            scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, slot, 5000);
        }

        new BattleAutoRecoveryCoordinator(state, scheduler).Arm(new BattleAutoRecovery(BattleSide.Player, 0, 0xBD), new TracedRng(8));
        Assert.Equal(99, scheduler.Count);
        Assert.Null(state.PendingAutoRecovery);
    }

    [Fact]
    public void PriorityQueue_EuInsertionShiftsEventsAndConsumesOneUnitBeforeTie()
    {
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, 0, 0);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.ConfusionEnd, BattleSide.Player, 0, 0);
        scheduler.EnqueuePriority(BattleScheduledEventKind.Interrupt, BattleSide.Player, 1, 0);

        Assert.Equal(BattleScheduledEventKind.Interrupt, scheduler.PopNext().Kind);
        Assert.Equal(1, scheduler.NextDueDelay);
        Assert.Equal(BattleScheduledEventKind.SleepEnd, scheduler.PopNext().Kind);
        Assert.Equal(0, scheduler.NextDueDelay);
        Assert.Equal(BattleScheduledEventKind.ConfusionEnd, scheduler.PopNext().Kind);
    }

    [Fact]
    public void PriorityQueue_FullQueueStillShiftsEventsWhenInsertionFails()
    {
        var scheduler = new BattleTurnScheduler();
        for (int slot = 0; slot < 99; slot++)
        {
            scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 1000);
        }

        scheduler.EnqueuePriority(BattleScheduledEventKind.Interrupt, BattleSide.Player, 1, 0);
        Assert.Equal(99, scheduler.Count);
        Assert.Equal(1002, scheduler.NextDueDelay);
        Assert.Equal(BattleScheduledEventKind.SleepEnd, scheduler.NextKind);
    }

    [Fact]
    public void FullRestore_QualifiedExpiryUsesActiveSpiritAndOneOrderedDrawPerOccupiedSlotIncludingRefresh()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        BattleFighter reserve = Assert.IsType<BattleFighter>(state.Players[1]);
        active.Hp = 40;
        active.Stats.Stats[BattleStat.Spirit] = 17;
        reserve.Stats.Stats[BattleStat.Spirit] = 90;
        state.Players[2] = null;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.DefenseBoostEnd, BattleSide.Player, 1, 9999);
        var rng = new TracedRng(111, 222);

        ApplyFullRestoreTechnique(state, new TechData { Id = 0x177, EffectPower = 64 }, rng);
        Assert.Equal(2, rng.Drawn.Count);
        Assert.Equal(111, rng.Drawn[0]);
        Assert.Equal(222, rng.Drawn[1]);
        var slots = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        BattleScheduledEvent first = Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.DefenseBoostEnd && e.Side == BattleSide.Player && e.FighterSlot == 0);
        BattleScheduledEvent second = Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.DefenseBoostEnd && e.Side == BattleSide.Player && e.FighterSlot == 1);
        Assert.Equal(2000 + 111 + (10 * 17), first.Delay);
        Assert.Equal(2000 + 222 + (10 * 17), second.Delay);
        Assert.DoesNotContain(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.DefenseBoostEnd && e.FighterSlot == 2 && e.Side == BattleSide.Player);
    }

    [Theory]
    [InlineData(100, 20, 64, 70)]
    [InlineData(100, 80, 128, 100)]
    [InlineData(100, -20, -128, -50)]
    [InlineData(0, 0, 128, 1)]
    [InlineData(3, 0, -63, -1)]
    public void FullRestore_TechniqueDefenseUsesComputedStatBoundsAndTruncation(int baseDefense, int initial, int power, int expected)
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        state.Players[1] = null;
        active.Hp = 50;
        active.Stats.Stats[BattleStat.Defense] = baseDefense;
        active.Boosts[1] = initial;
        active.Mp = 13;
        ApplyFullRestoreTechnique(state, new TechData { Id = 0x177, EffectPower = power }, new TracedRng(7));
        Assert.Equal(expected, active.Boosts[1]);
        Assert.Equal(13, active.Mp);
        Assert.Equal(active.MaxHp, active.Hp);
    }

    [Fact]
    public void FullRestore_ZeroMaximumHpKeepsBoostButStillSchedulesExpiryAndDraws()
    {
        BattleState state = CreateState();
        BattleFighter reserve = Assert.IsType<BattleFighter>(state.Players[1]);
        reserve.Hp = 0;
        reserve.MaxHp = 0;
        reserve.Stats.Stats[BattleStat.Defense] = 100;
        reserve.Boosts[1] = 20;
        var rng = new TracedRng(111, 222);
        BattleFullRestoreTechnique.Apply(state, new TechData { Id = 0x177, EffectPower = 64 }, rng);
        Assert.Equal(2, rng.Drawn.Count);
        Assert.Equal(111, rng.Drawn[0]);
        Assert.Equal(222, rng.Drawn[1]);
        Assert.Equal(0, reserve.Hp);
        Assert.Equal(20, reserve.Boosts[1]);
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        var slots = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        BattleScheduledEvent expiry = Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.DefenseBoostEnd && e.Side == BattleSide.Player && e.FighterSlot == 1);
        Assert.Equal(2000 + 222 + 10, expiry.Delay);
    }

    [Fact]
    public void FullRestore_NegativeBoostIsSubtractedAfterComputedDefenseIsClamped()
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        state.Players[1] = null;
        active.Stats.Stats[BattleStat.Defense] = 3;
        active.Boosts[1] = -10;
        var rng = new TracedRng(7);
        BattleFullRestoreTechnique.Apply(state, new TechData { Id = 0x177, EffectPower = 128 }, rng);
        Assert.Equal(1, active.Boosts[1]);
        Assert.Single(rng.Drawn);
    }

    [Fact]
    public void FullRestore_TechniqueRestoresThreeSlotsAndDrawsForEverySlot()
    {
        BattleState state = CreateState();
        state.Players[2] = BattleFighter.FromPartner(Partner(5), 5);
        BattleFighter knockedOut = Assert.IsType<BattleFighter>(state.Players[1]);
        knockedOut.Hp = 0;
        knockedOut.Mp = 23;
        var rng = new TracedRng(11, 22, 33);
        ApplyFullRestoreTechnique(state, new TechData { Id = 0x177, EffectPower = 128 }, rng);
        Assert.Equal(3, rng.Drawn.Count);
        Assert.Equal(11, rng.Drawn[0]);
        Assert.Equal(22, rng.Drawn[1]);
        Assert.Equal(33, rng.Drawn[2]);
        Assert.Equal(knockedOut.MaxHp, knockedOut.Hp);
        Assert.Equal(23, knockedOut.Mp);
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        var slots = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        for (int slot = 0; slot < 3; slot++)
        {
            Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.DefenseBoostEnd && e.Side == BattleSide.Player && e.FighterSlot == slot);
        }
    }

    [Fact]
    public void FullRestore_TechniqueRefreshesAtCapacityAndStillDrawsWhenInsertionFails()
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.DefenseBoostEnd, BattleSide.Player, 0, 9000);
        var add = typeof(BattleTurnScheduler).GetMethod("Add", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var slots = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        while (scheduler.Count < slots.Length)
        {
            _ = add.Invoke(scheduler, [new BattleScheduledEvent(BattleScheduledEventKind.AttackBoostEnd, BattleSide.Enemy, 4000, scheduler.Count)]);
        }

        BattleScheduledEvent?[] before = (BattleScheduledEvent?[])slots.Clone();
        var rng = new TracedRng(111, 222);
        ApplyFullRestoreTechnique(state, new TechData { Id = 0x177, EffectPower = 64 }, rng);
        Assert.Equal(2, rng.Drawn.Count);
        Assert.Equal(111, rng.Drawn[0]);
        Assert.Equal(222, rng.Drawn[1]);
        Assert.Equal(slots.Length, scheduler.Count);
        BattleScheduledEvent refresh = Assert.Single(slots.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.DefenseBoostEnd && e.Side == BattleSide.Player);
        Assert.Equal(0, refresh.FighterSlot);
        Assert.Equal(2000 + 111 + 10, refresh.Delay);
        AssertUnrelatedSlotsUnchanged(before, slots);
    }

    [Theory]
    [InlineData("mp", BattleItemTechniqueUseResult.Applied)]
    [InlineData("counter", BattleItemTechniqueUseResult.Applied)]
    [InlineData("stale-event", BattleItemTechniqueUseResult.NoBenefit)]
    [InlineData("empty-id", BattleItemTechniqueUseResult.Applied)]
    public void FullRestore_CurrentConsumerEligibilityIsNotAnEuAcceptanceOracle(string condition, BattleItemTechniqueUseResult expected)
    {
        BattleState state = CreateState();
        BattleFighter active = Assert.IsType<BattleFighter>(state.Players[0]);
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        if (condition == "mp")
        {
            active.Mp--;
        }
        else if (condition == "counter")
        {
            active.Sleep = 9;
        }
        else if (condition == "stale-event")
        {
            scheduler.EnqueuePoison(BattleSide.Player, 0, 12);
        }
        else
        {
            state.Players[2] = BattleFighter.FromPartner(Partner(5), 0);
            Assert.IsType<BattleFighter>(state.Players[2]).Hp = 10;
        }

        int count = scheduler.Count;
        var rng = new CountingRng();
        Assert.Equal(expected, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0x177, 36, 0), rng));
        Assert.Equal(0, rng.Draws);
        Assert.Equal(count, scheduler.Count);
        Assert.Equal(condition == "mp" ? active.MaxMp - 1 : active.MaxMp, active.Mp);
        Assert.Equal(condition == "counter" ? 9 : 0, active.Sleep);
        if (condition == "empty-id")
        {
            Assert.Equal(10, Assert.IsType<BattleFighter>(state.Players[2]).Hp);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FullRestore_VisitsOccupiedSlotsAndLeavesAbsentSlotUntouched(bool thirdOccupied)
    {
        BattleState state = CreateState();
        state.Players[2] = BattleFighter.FromPartner(Partner(5), thirdOccupied ? 5 : 0);
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        for (int slot = 0; slot < 3; slot++)
        {
            BattleFighter fighter = Assert.IsType<BattleFighter>(state.Players[slot]);
            fighter.Hp = 10;
            fighter.Flags = FighterFlags.Poisoned;
            scheduler.EnqueuePoison(BattleSide.Player, slot, 12);
        }

        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0x177, 36, 0)));

        var events = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        for (int slot = 0; slot < 3; slot++)
        {
            BattleFighter fighter = Assert.IsType<BattleFighter>(state.Players[slot]);
            bool occupied = slot < 2 || thirdOccupied;
            Assert.Equal(occupied ? fighter.MaxHp : 10, fighter.Hp);
            Assert.Equal(occupied ? 0 : FighterFlags.Poisoned, fighter.Flags);
            Assert.Equal(occupied ? 0 : 1, events.OfType<BattleScheduledEvent>().Count(e => e.Kind == BattleScheduledEventKind.PoisonDamage && e.Side == BattleSide.Player && e.FighterSlot == slot));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FullRestore_SaturatedQueueRemovesOnePerKindAndPreservesOtherEntries(bool insertStatuses)
    {
        BattleState state = CreateState();
        BattleFighter reserve = Assert.IsType<BattleFighter>(state.Players[1]);
        reserve.Hp = 0;
        reserve.HasRecoveryEquipment = true;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        var add = typeof(BattleTurnScheduler).GetMethod("Add", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var slots = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        BattleScheduledEventKind[] kinds = [BattleScheduledEventKind.PoisonDamage, BattleScheduledEventKind.ParalysisEnd, BattleScheduledEventKind.ConfusionEnd, BattleScheduledEventKind.SleepEnd, BattleScheduledEventKind.NoSwitchEnd, BattleScheduledEventKind.NoDigivolveEnd];
        if (insertStatuses)
        {
            foreach (BattleScheduledEventKind kind in kinds)
            {
                _ = add.Invoke(scheduler, [new BattleScheduledEvent(kind, BattleSide.Player, 3000, 1)]);
                _ = add.Invoke(scheduler, [new BattleScheduledEvent(kind, BattleSide.Player, 3500, 1)]);
            }
        }

        while (scheduler.Count < slots.Length)
        {
            _ = add.Invoke(scheduler, [new BattleScheduledEvent(BattleScheduledEventKind.AttackBoostEnd, BattleSide.Enemy, 4000, scheduler.Count)]);
        }

        BattleScheduledEvent?[] before = (BattleScheduledEvent?[])slots.Clone();
        Assert.Equal(slots.Length, scheduler.Count);
        foreach (BattleScheduledEventKind kind in kinds)
        {
            Assert.Equal(insertStatuses ? 2 : 0, before.OfType<BattleScheduledEvent>().Count(e => e.Kind == kind && e.Side == BattleSide.Player && e.FighterSlot == 1));
        }

        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0x177, 36, 0)));
        AssertFullRestoreDuplicates(slots, kinds, insertStatuses);

        AssertUnrelatedSlotsUnchanged(before, slots);

        Assert.Equal(slots.Length - (insertStatuses ? kinds.Length - 1 : 0), scheduler.Count);
        Assert.Equal(insertStatuses ? 1 : 0, slots.OfType<BattleScheduledEvent>().Count(e => e.Kind == BattleScheduledEventKind.AutoRecovery && e.Side == BattleSide.Player && e.FighterSlot == 1));
        Assert.Equal(reserve.MaxHp, reserve.Hp);
    }

    [Fact]
    public void FullRestore_RearmsKnockedOutEquipmentWithoutTouchingLivePartnerEquipment()
    {
        BattleState state = CreateState();
        BattleFighter live = Assert.IsType<BattleFighter>(state.Players[0]);
        BattleFighter knockedOut = Assert.IsType<BattleFighter>(state.Players[1]);
        live.Hp = 50;
        live.HasRecoveryEquipment = true;
        knockedOut.Hp = 0;
        knockedOut.HasRecoveryEquipment = true;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;

        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0x177, 36, 0)));

        var events = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        Assert.Single(events.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.AutoRecovery && e.FighterSlot == 1 && e.Side == BattleSide.Player);
        Assert.DoesNotContain(events.OfType<BattleScheduledEvent>(), e => e.Kind == BattleScheduledEventKind.AutoRecovery && e.FighterSlot == 0 && e.Side == BattleSide.Player);
        Assert.Equal(knockedOut.MaxHp, knockedOut.Hp);
    }

    [Fact]
    public void FullRestore_RestoresPresentHpAndFlagsWithoutChangingMpOrCounters()
    {
        BattleState state = CreateState();
        BattleFighter first = Assert.IsType<BattleFighter>(state.Players[0]);
        BattleFighter second = Assert.IsType<BattleFighter>(state.Players[1]);
        first.Hp = 10;
        first.Mp = 7;
        first.Flags = FighterFlags.Poisoned | FighterFlags.Asleep;
        first.Sleep = 9;
        first.Charge = 12;
        second.Hp = 0;
        second.Mp = 3;
        second.Flags = FighterFlags.NoSwitch;
        state.Players[2] = null;

        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0x177, 36, 0)));

        Assert.Equal(first.MaxHp, first.Hp);
        Assert.Equal(second.MaxHp, second.Hp);
        Assert.Equal(0, first.Flags);
        Assert.Equal(0, second.Flags);
        Assert.Equal(7, first.Mp);
        Assert.Equal(3, second.Mp);
        Assert.Equal(9, first.Sleep);
        Assert.Equal(12, first.Charge);
        Assert.Null(state.Players[2]);
    }

    [Fact]
    public void FullRestore_RemovesSixStatusEventsButPreservesOtherFightersAndKinds()
    {
        BattleState state = CreateState();
        BattleFighter first = Assert.IsType<BattleFighter>(state.Players[0]);
        first.Flags = FighterFlags.Poisoned | FighterFlags.Asleep | FighterFlags.NoSwitch;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueuePoison(BattleSide.Player, 0, 40);
        foreach (BattleScheduledEventKind kind in StatusExpiryKinds)
        {
            scheduler.EnqueueControlExpiry(kind, BattleSide.Player, 0, 3000);
        }

        var add = typeof(BattleTurnScheduler).GetMethod("Add", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        _ = add.Invoke(scheduler, [new BattleScheduledEvent(BattleScheduledEventKind.NoSwitchEnd, BattleSide.Player, 3500, 0)]);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, 0, 3000);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.AttackBoostEnd, BattleSide.Player, 0, 3000);
        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(state, new(BattleSide.Player, 0x177, 36, 0)));
        var queued = (BattleScheduledEvent?[])typeof(BattleTurnScheduler).GetField("_events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(scheduler)!;
        BattleScheduledEvent[] events = [.. queued.OfType<BattleScheduledEvent>()];
        Assert.DoesNotContain(events, e => e.Side == BattleSide.Player && e.FighterSlot == 0 && e.Kind is BattleScheduledEventKind.PoisonDamage or BattleScheduledEventKind.ParalysisEnd or BattleScheduledEventKind.ConfusionEnd or BattleScheduledEventKind.SleepEnd or BattleScheduledEventKind.NoDigivolveEnd);
        BattleScheduledEvent duplicate = Assert.Single(events, e => e.Side == BattleSide.Player && e.FighterSlot == 0 && e.Kind == BattleScheduledEventKind.NoSwitchEnd);
        Assert.Equal(3500, duplicate.Delay);
        Assert.Contains(events, e => e.Kind == BattleScheduledEventKind.SleepEnd && e.Side == BattleSide.Enemy && e.FighterSlot == 0);
        Assert.Contains(events, e => e.Kind == BattleScheduledEventKind.AttackBoostEnd && e.Side == BattleSide.Player && e.FighterSlot == 0);
    }

    [Fact]
    public void TurnCompletion_DoesNotConsumePriorityEventInsertedDuringAttack()
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        var rng = new CallbackRng(() => scheduler.EnqueuePriority(BattleScheduledEventKind.Interrupt, BattleSide.Enemy, 1, 0));

        Assert.True(state.PlayerAttack(new TechData { Accuracy = 128, Power = 1 }, rng));
        Assert.True(rng.Invoked);
        Assert.Equal(BattleScheduledEventKind.Interrupt, scheduler.NextKind);
    }

    [Fact]
    public void TurnCompletion_DoesNotConsumePriorityEventInsertedDuringTechnique()
    {
        BattleState state = CreateState();
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        var rng = new CallbackRng(() => scheduler.EnqueuePriority(BattleScheduledEventKind.Interrupt, BattleSide.Enemy, 1, 0));

        Assert.True(state.PlayerTechnique(new TechData { Accuracy = 128, Power = 1 }, rng));
        Assert.True(rng.Invoked);
        Assert.Equal(BattleScheduledEventKind.Interrupt, scheduler.NextKind);
    }

    [Fact]
    public void Knockout_QueuesPriorityBeforeAnnouncementAndPreservesStateUntilConsumed()
    {
        BattleState state = CreateState();
        BattleFighter victim = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        victim.Flags = FighterFlags.NoSwitch;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        int before = scheduler.RemainingTurnDelay(BattleSide.Player);

        Assert.True(state.TryImmediateKnockOut(BattleSide.Enemy, 127, new TracedRng(0)));
        Assert.Equal(0, victim.Hp);
        Assert.Equal(FighterFlags.NoSwitch, victim.Flags);
        Assert.Equal("KnockOut", scheduler.NextKind.ToString());
        Assert.Equal(1, scheduler.NextDueDelay);
        Assert.Equal(before + 2, scheduler.RemainingTurnDelay(BattleSide.Player));
    }

    [Fact]
    public void Knockout_ConsumedEventCleansOnlyTargetAndAdvancesClockOnce()
    {
        BattleState state = CreateState();
        BattleFighter victim = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        victim.Flags = FighterFlags.NoSwitch;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, 1, 4000);
        int before = scheduler.RemainingTurnDelay(BattleSide.Player);
        Assert.True(state.TryImmediateKnockOut(BattleSide.Enemy, 127, new TracedRng(0)));
        var consume = typeof(BattleState).GetMethod("ProcessPendingKnockout", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(consume);

        Assert.True(Assert.IsType<bool>(consume.Invoke(state, null)));
        Assert.Equal(0, victim.Flags);
        Assert.Equal(before + 1, scheduler.RemainingTurnDelay(BattleSide.Player));
        Assert.Equal(1, scheduler.Elapsed);
        Assert.Equal(3, scheduler.Count);
    }

    [Fact]
    public void Knockout_FinalFirstEnemyIsNotAnnouncedAsOrdinaryKnockout()
    {
        BattleState state = CreateState();
        state.Kind = 4;
        BattleFighter enemy = Assert.IsType<BattleFighter>(state.ActiveEnemyFighter);
        enemy.Flags = FighterFlags.NoSwitch;
        Assert.True(state.TryImmediateKnockOut(BattleSide.Player, 127, new TracedRng(0)));
        var consume = typeof(BattleState).GetMethod("ProcessPendingKnockout", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(consume);

        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            Assert.Equal(BattleScheduledEventKind.KnockOut, scheduler.NextKind);
            Assert.False(Assert.IsType<bool>(consume.Invoke(state, null)));
            Assert.Equal(0, scheduler.Elapsed);
        }

        Assert.Equal(FighterFlags.NoSwitch, enemy.Flags);
        Assert.Equal(BattleOutcome.None, state.Outcome);
        Assert.Equal(0, state.ActiveEnemy);
    }

    [Fact]
    public void Knockout_FullQueueRefusesAnnouncementButStillShiftsExistingEvents()
    {
        BattleState state = CreateState();
        BattleFighter victim = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        victim.Flags = FighterFlags.NoSwitch;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        while (scheduler.Count < 99)
        {
            scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, scheduler.Count + 10, 5000);
        }

        int before = scheduler.RemainingTurnDelay(BattleSide.Player);
        Assert.True(state.TryImmediateKnockOut(BattleSide.Enemy, 127, new TracedRng(0)));
        Assert.Equal(0, victim.Hp);
        Assert.Equal(FighterFlags.NoSwitch, victim.Flags);
        Assert.Equal(99, scheduler.Count);
        Assert.Equal(before + 2, scheduler.RemainingTurnDelay(BattleSide.Player));
    }

    [Fact]
    public void Knockout_PlayerSpecialEndsAndSchedulesPriorityNotification()
    {
        BattleState state = CreateState();
        BattleFighter fighter = Assert.IsType<BattleFighter>(state.Players[0]);
        fighter.Hp = 0;
        fighter.Special = true;
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SpecialEnd, BattleSide.Player, 0, 3000);
        scheduler.EnqueueTurn(BattleSide.Enemy, 5);

        new BattleAutoRecoveryCoordinator(state, scheduler).AnnounceKnockout(BattleSide.Player, fighter);
        Assert.False(fighter.Special);
        BattleScheduledEvent priority = scheduler.PopNext();
        Assert.Equal(BattleScheduledEventKind.SpecialEnd, priority.Kind);
        Assert.Equal(1, priority.Delay);
        Assert.Equal(6, scheduler.NextDueDelay);
        Assert.Equal(1, scheduler.Count);
    }

    [Fact]
    public void Knockout_PlayerSpecialFullQueueClearsStateAndShiftsOthersWithoutInsertion()
    {
        BattleState state = CreateState();
        BattleFighter fighter = Assert.IsType<BattleFighter>(state.Players[0]);
        fighter.Hp = 0;
        fighter.Special = true;
        var scheduler = new BattleTurnScheduler();
        for (int slot = 0; slot < 99; slot++)
        {
            scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 1000);
        }

        new BattleAutoRecoveryCoordinator(state, scheduler).AnnounceKnockout(BattleSide.Player, fighter);
        Assert.False(fighter.Special);
        Assert.Equal(99, scheduler.Count);
        Assert.Equal(1002, scheduler.NextDueDelay);
        Assert.Equal(BattleScheduledEventKind.SleepEnd, scheduler.NextKind);
    }

    [Fact]
    public void Knockout_EnemySpecialDoesNotQueuePlayerSpecialEnd()
    {
        BattleState state = CreateState();
        BattleFighter enemy = Assert.IsType<BattleFighter>(state.Enemies[0]);
        enemy.Hp = 0;
        enemy.Special = true;
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueTurn(BattleSide.Player, 5);

        new BattleAutoRecoveryCoordinator(state, scheduler).AnnounceKnockout(BattleSide.Enemy, enemy);
        Assert.True(enemy.Special);
        Assert.Equal(1, scheduler.Count);
        Assert.Equal(5, scheduler.NextDueDelay);
        Assert.Equal(BattleScheduledEventKind.PlayerTurn, scheduler.NextKind);
    }

    [Fact]
    public void AutoRecovery_KnockoutCleanupPreservesOtherSlotsAndSideWideEvents()
    {
        BattleState state = CreateState();
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, 0, 3000);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, 1, 4000);
        scheduler.EnqueueElementBoostExpiry(ElementBoost.None, 4500);
        scheduler.EnqueueTurn(BattleSide.Enemy, 5000);
        var coordinator = new BattleAutoRecoveryCoordinator(state, scheduler);
        var rng = new TracedRng(500, 500);
        coordinator.Arm(new BattleAutoRecovery(BattleSide.Player, 1, 0xBD), rng);
        coordinator.Arm(new BattleAutoRecovery(BattleSide.Player, 0, 0xBD), rng);
        Assert.IsType<BattleFighter>(state.Players[0]).Hp = 0;

        coordinator.AnnounceKnockout(BattleSide.Player, state.Players[0]!);
        Assert.Equal(new BattleAutoRecovery(BattleSide.Player, 1, 0xBD), state.PendingAutoRecovery);
        Assert.Equal(5, scheduler.Count);
        BattleScheduledEvent first = scheduler.PopNext();
        BattleScheduledEvent second = scheduler.PopNext();
        BattleScheduledEvent third = scheduler.PopNext();
        BattleScheduledEvent fourth = scheduler.PopNext();
        BattleScheduledEvent fifth = scheduler.PopNext();
        Assert.Equal(BattleScheduledEventKind.AutoRecovery, first.Kind);
        Assert.Equal(1, first.FighterSlot);
        Assert.Equal(BattleScheduledEventKind.AutoRecoveryEnd, second.Kind);
        Assert.Equal(1, second.FighterSlot);
        Assert.Equal(BattleScheduledEventKind.SleepEnd, third.Kind);
        Assert.Equal(1, third.FighterSlot);
        Assert.Equal(BattleScheduledEventKind.ElementBoostEnd, fourth.Kind);
        Assert.Equal(BattleSide.Player, fourth.Side);
        Assert.Equal(-1, fourth.FighterSlot);
        Assert.Equal(BattleScheduledEventKind.EnemyTurn, fifth.Kind);
    }

    [Fact]
    public void Poison_LethalTickQueuesKnockoutBeforeClearingTargetStatus()
    {
        BattleState state = CreateState();
        BattleFighter fighter = Assert.IsType<BattleFighter>(state.ActivePlayerFighter);
        fighter.Hp = 1;
        fighter.Flags = FighterFlags.Poisoned | FighterFlags.NoSwitch;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Player, 2000);
        scheduler.EnqueueTurn(BattleSide.Enemy, 3000);
        scheduler.EnqueuePoison(BattleSide.Player, 0, 40);

        Assert.True(new BattleStatusCoordinator(state, scheduler).ProcessDueEvents());
        Assert.Equal(0, fighter.Hp);
        Assert.Equal(FighterFlags.Poisoned | FighterFlags.NoSwitch, fighter.Flags);
        Assert.Equal(BattleScheduledEventKind.KnockOut, scheduler.NextKind);
        Assert.Equal(1, scheduler.NextDueDelay);
    }

    [Fact]
    public void Poison_TickKeepsSlotSoSleepWinsNextTie()
    {
        BattleState state = CreateState();
        BattleFighter fighter = Assert.IsType<BattleFighter>(state.Players[0]);
        fighter.Hp = 40;
        fighter.Flags = FighterFlags.Poisoned | FighterFlags.Asleep;
        fighter.Sleep = 9;
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.ConfusionEnd, BattleSide.Player, 1, 500);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, 0, 2000);
        scheduler.EnqueuePoison(BattleSide.Player, 0, 40);
        scheduler.EnqueueTurn(BattleSide.Player, 1500);
        _ = scheduler.PopNext();

        Assert.True(new BattleStatusCoordinator(state, scheduler).ProcessDueEvents());
        Assert.Equal(20, fighter.Hp);
        Assert.Equal(BattleScheduledEventKind.PlayerTurn, scheduler.PopNext().Kind);
        Assert.Equal(BattleScheduledEventKind.SleepEnd, scheduler.NextKind);
        Assert.Equal(500, scheduler.NextDueDelay);
    }

    [Theory]
    [InlineData(BattleScheduledEventKind.ParalysisEnd)]
    [InlineData(BattleScheduledEventKind.ConfusionEnd)]
    [InlineData(BattleScheduledEventKind.SleepEnd)]
    [InlineData(BattleScheduledEventKind.AttackBoostEnd)]
    [InlineData(BattleScheduledEventKind.DefenseBoostEnd)]
    [InlineData(BattleScheduledEventKind.SpeedBoostEnd)]
    public void StatusExpiry_RefreshPreservesOriginalSlotAcrossHoleAndTie(BattleScheduledEventKind refreshed)
    {
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, 2, 500);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.NoSwitchEnd, BattleSide.Player, 1, 3000);
        scheduler.EnqueueControlExpiry(refreshed, BattleSide.Player, 0, 3000);
        _ = scheduler.PopNext();
        scheduler.EnqueueControlExpiry(refreshed, BattleSide.Player, 0, 2500);

        Assert.Equal(BattleScheduledEventKind.NoSwitchEnd, scheduler.PopNext().Kind);
        Assert.Equal(refreshed, scheduler.PopNext().Kind);
    }

    [Fact]
    public void AutoRecovery_RejectedThirdSlotKeepsLastValidPreference()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = Partner(1);
        setup.Partners[1] = Partner(2);
        setup.Partners[2] = Partner(3);
        setup.Enemies[0] = new BattleEnemy { Fighter = 4, Hp = 100, Mp = 100, Strength = 16, BaseStats = new BattleStats() };
        BattleState state = BattleState.InitFighters(setup, 1);
        var scheduler = new BattleTurnScheduler();
        var coordinator = new BattleAutoRecoveryCoordinator(state, scheduler);
        var rng = new TracedRng(8, 9, 10);
        var preferred = new BattleAutoRecovery(BattleSide.Player, 1, 0xBD);
        coordinator.Arm(new BattleAutoRecovery(BattleSide.Player, 0, 0xBD), rng);
        coordinator.Arm(preferred, rng);
        for (int slot = 0; slot < 96; slot++)
        {
            scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, slot, 5000);
        }

        Assert.Equal(99, scheduler.Count);
        Assert.Equal(preferred, state.PendingAutoRecovery);
        coordinator.Arm(new BattleAutoRecovery(BattleSide.Player, 2, 0xBD), rng);
        Assert.Equal(99, scheduler.Count);
        Assert.Equal(preferred, state.PendingAutoRecovery);
        Assert.Equal(3, rng.Drawn.Count);
    }

    [Fact]
    public void Poison_RefreshUpdatesPowerWithoutResettingRemainingDelay()
    {
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, 1, 500);
        scheduler.EnqueuePoison(BattleSide.Player, 0, 10);
        _ = scheduler.PopNext();
        scheduler.EnqueuePoison(BattleSide.Player, 0, 30);

        Assert.Equal(500, scheduler.NextDueDelay);
        BattleScheduledEvent tick = scheduler.PopNext();
        Assert.Equal(BattleScheduledEventKind.PoisonDamage, tick.Kind);
        Assert.Equal(30, tick.Value);
    }

    private static void ApplyFullRestoreTechnique(BattleState state, TechData tech, IBattleRng rng) =>
        BattleFullRestoreTechnique.Apply(state, tech, rng);

    private static void AssertUnrelatedSlotsUnchanged(BattleScheduledEvent?[] before, BattleScheduledEvent?[] after)
    {
        for (int index = 0; index < before.Length; index++)
        {
            if (before[index] is { Kind: BattleScheduledEventKind.AttackBoostEnd } original)
            {
                Assert.Equal(original, after[index]);
            }
        }
    }

    private static void AssertFullRestoreDuplicates(BattleScheduledEvent?[] slots, BattleScheduledEventKind[] kinds, bool inserted)
    {
        foreach (BattleScheduledEventKind kind in kinds)
        {
            BattleScheduledEvent[] remaining = [.. slots.OfType<BattleScheduledEvent>().Where(e => e.Kind == kind && e.Side == BattleSide.Player && e.FighterSlot == 1)];
            Assert.Equal(inserted ? 1 : 0, remaining.Length);
            if (inserted)
            {
                Assert.Equal(3500, remaining[0].Delay);
            }
        }
    }

    private static int EffectForCure(int techniqueId) => techniqueId switch
    {
        0xBE => 17,
        0xC0 => 18,
        0xC2 => 19,
        _ => 20,
    };

    private static void DispatchEnemyIfDue(BattleState state, IBattleRng rng)
    {
        if (state.NextActor == BattleSide.Enemy)
        {
            Assert.Equal(EnemyDecision.None, state.RunEnemyTurn(rng));
        }
    }

    private static BattleState CreateState()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = Partner(1);
        setup.Partners[1] = Partner(2);
        setup.Enemies[0] = new BattleEnemy { Fighter = 3, Hp = 100, Mp = 100, Strength = 16, BaseStats = new BattleStats() };
        return BattleState.InitFighters(setup, 1, new SequenceRng(127));
    }

    private static PartnerSeed Partner(int id) => new()
    {
        Id = id,
        Hp = 100,
        MaxHp = 100,
        Mp = 100,
        MaxMp = 100,
        Stats = new BattleStats(),
    };

    private sealed class ObservingRng(Action observe, int value = 0) : IBattleRng
    {
        public int Draws { get; private set; }

        public int NextValue()
        {
            Draws++;
            observe();
            return value;
        }
    }

    private sealed class CallbackRng(Action callback) : IBattleRng
    {
        public bool Invoked { get; private set; }

        public int NextValue()
        {
            if (!Invoked)
            {
                Invoked = true;
                callback();
            }

            return 0;
        }
    }

    private sealed class CountingRng : IBattleRng
    {
        public int Draws { get; private set; }

        public int NextValue() => ++Draws * 37;
    }

    private sealed class FixedCountingRng : IBattleRng
    {
        public int Draws { get; private set; }

        public int NextValue()
        {
            Draws++;
            return 8;
        }
    }

    private sealed class TracedRng(params int[] values) : IBattleRng
    {
        private readonly Queue<int> _values = new(values);

        public List<int> Drawn { get; } = [];

        public int NextValue()
        {
            int value = _values.Dequeue();
            Drawn.Add(value);
            return value;
        }
    }

    private sealed class SequenceRng(params int[] values) : IBattleRng
    {
        private readonly Queue<int> _values = new(values);

        public int NextValue() => _values.Count > 0 ? _values.Dequeue() : 0;
    }
}
