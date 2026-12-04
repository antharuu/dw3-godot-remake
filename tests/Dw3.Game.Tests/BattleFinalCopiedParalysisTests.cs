using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalCopiedParalysisTests
{
    [Fact]
    public void NaturalCopiedParalysisAppliesOnlyAfterPlaybackWithExpiry()
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Speed] = 100;
        stats.Stats[BattleStat.Attack] = 100;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = stats, Techs = [440, 0, 0] };
        var rng = new CountingRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Effect = BattleTechniqueEffect.Paralysis, EffectChance = 127, EffectPower = 40 };
        var queue = state.GetTechniqueScheduler();
        queue.EnqueueTurn(BattleSide.Player, 100000);
        queue.EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        var player = state.ActivePlayerFighter!;
        int hp = player.Hp;
        flow.EnemyAct(rng);
        Assert.Null(flow.FinalNaturalPreparationFailure);
        Assert.NotNull(flow.PendingSequenceContext);
        Assert.False(flow.PendingSequenceContext.HitEvents.Single().TargetDefeated);
        Assert.Equal(40, flow.PendingSequenceContext.HitEvents.Single().StatusStrength);
        Assert.Equal(hp, player.Hp);
        Assert.Equal(0, player.Flags & FighterFlags.Paralyzed);
        int beforePlayback = rng.Count;
        runner.Tick();
        Assert.Null(runner.Failure);
        Assert.Equal(beforePlayback + 1, rng.Count);
        Assert.True(player.Hp < hp);
        Assert.NotEqual(0, player.Flags & FighterFlags.Paralyzed);
        Assert.Contains(queue.CaptureStamp().Events, item => item is { Kind: BattleScheduledEventKind.ParalysisEnd, Side: BattleSide.Player });
    }

    [Fact]
    public void NaturalCopiedConfusionIsAppliedAfterPlaybackWithExpiry()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, Techs = [440, 0, 0] };
        var rng = new PhaseRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 0, Effect = BattleTechniqueEffect.Confusion, EffectChance = 127, EffectPower = 40 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        Assert.Null(flow.FinalNaturalPreparationFailure);
        var hit = Assert.Single(flow.PendingSequenceContext!.HitEvents);
        Assert.True(hit.Landed && !hit.TargetDefeated);
        Assert.Equal(40, hit.StatusStrength);
        Assert.Equal(0, state.ActivePlayerFighter!.Flags & FighterFlags.Confused);
        rng.Values.Enqueue(101);
        runner.Tick();
        Assert.Empty(rng.Values);
        Assert.NotEqual(0, state.ActivePlayerFighter.Flags & FighterFlags.Confused);
        Assert.Equal(40, state.ActivePlayerFighter.Confusion);
        Assert.Contains(state.GetTechniqueScheduler().CaptureStamp().Events, item => item is { Kind: BattleScheduledEventKind.ConfusionEnd, Side: BattleSide.Player });
    }

    [Fact]
    public void NaturalCopiedSleepIsNotImmediatelyWokenByItsOwnHit()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, Techs = [440, 0, 0] };
        var rng = new PhaseRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 0, Effect = BattleTechniqueEffect.Sleep, EffectChance = 127, EffectPower = 40 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        Assert.Null(flow.FinalNaturalPreparationFailure);
        Assert.Equal(40, Assert.Single(flow.PendingSequenceContext!.HitEvents).StatusStrength);
        rng.Values.Enqueue(101);
        runner.Tick();
        Assert.Empty(rng.Values);
        Assert.NotEqual(0, state.ActivePlayerFighter!.Flags & FighterFlags.Asleep);
        Assert.Equal(40, state.ActivePlayerFighter.Sleep);
        Assert.Contains(state.GetTechniqueScheduler().CaptureStamp().Events, item => item is { Kind: BattleScheduledEventKind.SleepEnd, Side: BattleSide.Player });
    }

    [Fact]
    public void NaturalCopiedPoisonIsAppliedAfterPlaybackWithPeriodicEvent()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, Techs = [440, 0, 0] };
        var rng = new PhaseRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 0, Effect = BattleTechniqueEffect.Poison, EffectChance = 127, EffectPower = 40 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        Assert.Null(flow.FinalNaturalPreparationFailure);
        Assert.Equal(40, Assert.Single(flow.PendingSequenceContext!.HitEvents).StatusStrength);
        Assert.Equal(0, state.ActivePlayerFighter!.Flags & FighterFlags.Poisoned);
        runner.Tick();
        Assert.NotEqual(0, state.ActivePlayerFighter.Flags & FighterFlags.Poisoned);
        Assert.Contains(state.GetTechniqueScheduler().CaptureStamp().Events, item => item is { Kind: BattleScheduledEventKind.PoisonDamage, Side: BattleSide.Player, Value: 40 });
    }

    [Fact]
    public void ParalysisDecisionRollsOnViewsWithoutMutatingFighters()
    {
        var attacker = new BattleFighter();
        var target = new BattleFighter();
        var rng = new CountingRng();
        var tech = new TechData { Effect = BattleTechniqueEffect.Paralysis, EffectChance = 127, EffectPower = 40 };
        var hit = BattleFinalParalysisDecision.Mark(tech, new BattleHitResult(true, 10), attacker, target, rng);
        Assert.Equal(40, hit.StatusStrength);
        Assert.Equal(1, rng.Count);
        Assert.Equal(0, target.Flags & FighterFlags.Paralyzed);
        var miss = BattleFinalParalysisDecision.Mark(tech, new BattleHitResult(false, 10), attacker, target, rng);
        Assert.Equal(0, miss.StatusStrength);
        Assert.Equal(1, rng.Count);
    }

    [Fact]
    public void ZeroDamageLandedFinalParalysisStillApplies()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000, MaxHp = 1000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, Techs = [440, 0, 0] };
        var rng = new CountingRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 0, Effect = BattleTechniqueEffect.Paralysis, EffectChance = 127, EffectPower = 40 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        var hit = Assert.Single(flow.PendingSequenceContext!.HitEvents);
        Assert.True(hit.Landed);
        Assert.Equal(0, hit.Damage);
        Assert.True(hit.StatusStrength > 0);
        runner.Tick();
        Assert.NotEqual(0, state.ActivePlayerFighter!.Flags & FighterFlags.Paralyzed);
    }

    [Fact]
    public void ZeroDamageSleepingTargetRollsExpiryThenWakeAfterPlayback()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000, MaxHp = 1000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, Techs = [440, 0, 0] };
        var rng = new PhaseRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        var player = state.ActivePlayerFighter!;
        player.Flags |= FighterFlags.Asleep;
        player.Sleep = 40;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 0, Effect = BattleTechniqueEffect.Paralysis, EffectChance = 127, EffectPower = 40 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        Assert.Equal(0, Assert.Single(flow.PendingSequenceContext!.HitEvents).Damage);
        rng.Values.Enqueue(101);
        rng.Values.Enqueue(127);
        runner.Tick();
        Assert.Empty(rng.Values);
        Assert.NotEqual(0, player.Flags & FighterFlags.Paralyzed);
        Assert.NotEqual(0, player.Flags & FighterFlags.Asleep);
    }

    [Fact]
    public void ZeroDamageNonParalysisSleepingTargetRollsWakeAfterPlayback()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000, MaxHp = 1000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, Techs = [440, 0, 0] };
        var rng = new PhaseRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        var player = state.ActivePlayerFighter!;
        player.Flags |= FighterFlags.Asleep;
        player.Sleep = 40;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 0, Effect = BattleTechniqueEffect.NoSpecialEffect };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        Assert.True(Assert.Single(flow.PendingSequenceContext!.HitEvents).Landed);
        Assert.Equal(0, Assert.Single(flow.PendingSequenceContext.HitEvents).Damage);
        rng.Values.Enqueue(127);
        runner.Tick();
        Assert.Empty(rng.Values);
        Assert.NotEqual(0, player.Flags & FighterFlags.Asleep);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(127, false)]
    public void NaturalNonParalysisBlastWaitsForWake(int wakeRoll, bool wakes)
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Attack] = 400;
        var setup = new BattleSetup { Battle = 0x144 };
        var targetStats = new BattleStats();
        targetStats.Stats[BattleStat.Defense] = 500;
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 500, MaxHp = 500, Stats = targetStats, Blast = new BattleBlastConfiguration(99, 0, []) };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = stats, Techs = [440, 0, 0] };
        var rng = new PhaseRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        var player = state.ActivePlayerFighter!;
        player.Flags |= FighterFlags.Asleep;
        player.Sleep = 100;
        player.BlastGauge = 999;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Effect = BattleTechniqueEffect.NoSpecialEffect };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        var hit = Assert.Single(flow.PendingSequenceContext!.HitEvents);
        Assert.True(hit.Landed && hit.Damage > 0 && !hit.TargetDefeated, $"landed={hit.Landed} damage={hit.Damage} ko={hit.TargetDefeated}");
        Assert.True(BattleBlastGaugeRules.ComputeGain(hit.Damage, player.MaxHp) > 0, $"damage={hit.Damage} max={player.MaxHp}");
        rng.Values.Enqueue(wakeRoll);
        Assert.Equal(999, player.BlastGauge);
        runner.Tick();
        Assert.Empty(rng.Values);
        Assert.Equal(wakes, (player.Flags & FighterFlags.Asleep) == 0);
        Assert.Equal(wakes ? 1000 : 999, player.BlastGauge);
        Assert.Equal(wakes, state.GetTechniqueScheduler().CaptureStamp().Events.Any(item => item?.Kind == BattleScheduledEventKind.BlastStart));
    }

    [Fact]
    public void FullQueuePreparedHitCommitsParalysisAndBlastWithoutLosingWitnesses()
    {
        var attack = new BattleStats();
        attack.Stats[BattleStat.Attack] = 400;
        var defense = new BattleStats();
        defense.Stats[BattleStat.Defense] = 500;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 500, MaxHp = 500, Stats = defense, Blast = new BattleBlastConfiguration(99, 0, []) };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = attack, Techs = [440, 0, 0] };
        var rng = new PhaseRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        var target = state.ActivePlayerFighter!;
        target.BlastGauge = 999;
        var queue = state.GetTechniqueScheduler();
        for (int slot = 0; slot < 99; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 100000 + slot);
        }

        var token = queue.ReserveFinalReactionSlot();
        Assert.NotNull(token);
        var tech = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Effect = BattleTechniqueEffect.Paralysis, EffectChance = 127, EffectPower = 40 };
        var prepared = new BattlePreparedFinalHit(state, tech, rng, reservation: token);
        Assert.True(prepared.Hit.Landed && prepared.Hit.Damage > 0 && !prepared.Hit.TargetDefeated);
        Assert.True(BattleBlastGaugeRules.ComputeGain(prepared.Hit.Damage, target.MaxHp) > 0);
        var before = queue.CaptureStamp();
        rng.Values.Enqueue(101);
        Assert.True(prepared.Commit(state));
        Assert.True(prepared.Commit(state));
        Assert.Empty(rng.Values);
        Assert.Equal(1000, target.BlastGauge);
        Assert.NotEqual(0, target.Flags & FighterFlags.Paralyzed);
        var after = queue.CaptureStamp();
        Assert.Equal(101, after.Count);
        Assert.Contains(after.Events, item => item is { Kind: BattleScheduledEventKind.ParalysisEnd, Side: BattleSide.Player });
        Assert.Contains(after.Events, item => item is { Kind: BattleScheduledEventKind.BlastStart, Side: BattleSide.Player });
        for (int slot = 0; slot < 99; slot++)
        {
            Assert.Equal(before.Events[slot], after.Events[slot]);
            Assert.Equal(before.Generations[slot], after.Generations[slot]);
        }
    }

    [Fact]
    public void ReservedParalysisAndBlastRetainNinetyNineWitnesses()
    {
        var queue = new BattleTurnScheduler();
        for (int slot = 0; slot < 99; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 100000 + slot);
        }

        var token = queue.ReserveFinalReactionSlot();
        Assert.NotNull(token);
        var before = queue.CaptureStamp();
        queue.BeginFinalCommit(token);
        queue.EnqueueControlExpiry(BattleScheduledEventKind.ParalysisEnd, BattleSide.Player, 0, 4000);
        queue.EnqueueControlExpiry(BattleScheduledEventKind.BlastStart, BattleSide.Player, 0, 0);
        queue.EndFinalCommit(token);
        var after = queue.CaptureStamp();
        Assert.Equal(101, after.Count);
        Assert.Equal(BattleScheduledEventKind.ParalysisEnd, after.Events[99]!.Value.Kind);
        Assert.Equal(BattleScheduledEventKind.BlastStart, after.Events[100]!.Value.Kind);
        for (int slot = 0; slot < 99; slot++)
        {
            Assert.Equal(before.Events[slot], after.Events[slot]);
            Assert.Equal(before.Generations[slot], after.Generations[slot]);
        }
    }

    private sealed class PhaseRng : IBattleRng
    {
        public Queue<int> Values { get; } = new();

        public int NextValue() => Values.TryDequeue(out int value) ? value : 0;
    }

    private sealed class CountingRng : IBattleRng
    {
        public int Count { get; private set; }

        public int NextValue()
        {
            Count++;
            return 0;
        }
    }

    private sealed class Scripts : IActionScriptProvider
    {
        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) =>
            new(scriptSelector, [new(BattleActionOpcode.End, [])]);
    }
}
