using Dw3Production.Simulation;
using Xunit;

namespace Dw3.Game.Tests;

public sealed class BattleFinalRestorationCapacityNewTests
{
    [Fact]
    public void FullQueueCommitsLethalRestorationWithoutLosingExistingEvents()
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Attack] = 1000;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1, MaxHp = 1000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = stats, Techs = [0, 0, 77] };
        var rng = new ZeroRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.Techs = new Dictionary<int, TechData> { [77] = new() { Id = 77, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 100 } };
        var queue = state.GetTechniqueScheduler();
        queue.EnqueueTurn(BattleSide.Player, 1000000000);
        queue.EnqueueTurn(BattleSide.Enemy, 1000000000);
        for (int slot = 0; slot < 97; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 1500000000 + slot);
        }

        var context = BattleFinalRestorationAction.Start(state, rng)!;
        var before = queue.CaptureStamp();
        Assert.Equal(99, before.Count);
        Assert.True(context.HitEvents.Single().TargetDefeated);
        Assert.True(context.PreparedFinalHit!.Commit(state));
        Assert.Equal(0, state.ActivePlayerFighter!.Hp);
        var after = queue.CaptureStamp();
        Assert.Equal(100, after.Count);
        Assert.Equal(BattleScheduledEventKind.KnockOut, after.Events[99]!.Value.Kind);
        for (int slot = 0; slot < 99; slot++)
        {
            Assert.Equal(before.Events[slot]!.Value with { Delay = before.Events[slot]!.Value.Delay + 2 }, after.Events[slot]);
            Assert.Equal(before.Generations[slot], after.Generations[slot]);
        }
    }

    [Fact]
    public void FullQueueRestorationMissDefersBlastWithoutLosingWitnesses()
    {
        var attack = new BattleStats();
        attack.Stats[BattleStat.Attack] = 400;
        var defense = new BattleStats();
        defense.Stats[BattleStat.Defense] = 500;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 500, MaxHp = 500, Stats = defense, Blast = new BattleBlastConfiguration(99, 0, []) };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = attack, Techs = [0, 0, 77] };
        var state = BattleState.InitFighters(setup, 1, new ZeroRng());
        state.Kind = 6;
        state.AllowCritical = true;
        state.ActivePlayerFighter!.BlastGauge = 999;
        state.Techs = new Dictionary<int, TechData> { [77] = new() { Id = 77, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 0, Power = 40 } };
        var queue = state.GetTechniqueScheduler();
        queue.EnqueueTurn(BattleSide.Player, 1000000000);
        queue.EnqueueTurn(BattleSide.Enemy, 1000000000);
        for (int slot = 0; slot < 97; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 1500000000 + slot);
        }

        var rng = new MissRng();
        var context = BattleFinalRestorationAction.Start(state, rng)!;
        Assert.False(Assert.Single(context.HitEvents).Landed);
        Assert.Equal(99, queue.Count);
        var before = queue.CaptureStamp();
        Assert.True(context.PreparedFinalHit!.Commit(state));
        Assert.Equal(500, state.ActivePlayerFighter.Hp);
        Assert.Equal(999, state.ActivePlayerFighter.BlastGauge);
        Assert.True(queue.MatchesStamp(before));
        Assert.True(context.PreparedFinalHit.FinishDrainTail());
        Assert.Equal(1000, state.ActivePlayerFighter.BlastGauge);
        var after = queue.CaptureStamp();
        Assert.Equal(BattleScheduledEventKind.BlastStart, after.Events[99]!.Value.Kind);
        for (int slot = 0; slot < 99; slot++)
        {
            Assert.Equal(before.Events[slot], after.Events[slot]);
            Assert.Equal(before.Generations[slot], after.Generations[slot]);
        }

        Assert.True(rng.Draws.Count >= 2);
        Assert.Equal(127, rng.Draws[0]);
        Assert.Equal(63, rng.Draws[1]);
        Assert.True(context.PreparedFinalHit.FinishDrainTail());
        Assert.True(queue.MatchesStamp(after));
    }

    [Fact]
    public void ResetInvalidatesRetainedRestorationTokenBeforeHitRolls()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 100, Techs = [0, 0, 77] };
        var rng = new CountingRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.Techs = new Dictionary<int, TechData> { [77] = new() { Id = 77, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40 } };
        var queue = state.GetTechniqueScheduler();
        object token = queue.ReserveFinalReactionSlot()!;
        queue.InitializeOpening(100, 1, 0, new ZeroRng());
        int before = rng.Draws;
        Assert.Null(BattleFinalRestorationAction.Start(state, rng, reservation: token));
        Assert.Equal(before, rng.Draws);
    }

    private sealed class MissRng : IBattleRng
    {
        public List<int> Draws { get; } = [];

        public int NextValue()
        {
            int value = Draws.Count switch { 0 => 127, 1 => 63, _ => 23 };
            Draws.Add(value);
            return value;
        }
    }

    private sealed class CountingRng : IBattleRng
    {
        public int Draws { get; private set; }

        public int NextValue()
        {
            Draws++;
            return 0;
        }
    }

    private sealed class ZeroRng : IBattleRng
    {
        public int NextValue() => 0;
    }
}
