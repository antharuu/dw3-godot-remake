using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalCopiedAttackLoweringTests
{
    [Fact]
    public void NaturalHitLowersAttackBeforeScriptAndCancellationDoesNotRepeat()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        var stats = new BattleStats();
        stats.Stats[BattleStat.Attack] = 128;
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000, Stats = stats };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, Techs = [440, 0, 0] };
        var rng = new TestRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Effect = 26, EffectPower = 32 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts()) { Confirm = () => false };
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        rng.Set(0, 137);
        flow.EnemyAct(rng);
        Assert.Null(flow.FinalNaturalPreparationFailure);
        Assert.True(Assert.Single(flow.PendingSequenceContext!.HitEvents).Landed);
        Assert.Equal(-32, state.ActivePlayerFighter!.Boosts[0]);
        var expiry = Assert.Single(state.GetTechniqueScheduler().CaptureStamp().Events, item => item is { Kind: BattleScheduledEventKind.AttackBoostEnd, Side: BattleSide.Player });
        Assert.Equal(1137 + (12 * state.ActivePlayerFighter.Stats.Stats[BattleStat.Spirit]), expiry!.Value.Delay);
        Assert.Equal(2, rng.Count);
        int draws = rng.Count;
        runner.Tick();
        runner.Cancel();
        runner.Tick();
        Assert.Equal(-32, state.ActivePlayerFighter.Boosts[0]);
        Assert.Equal(draws, rng.Count);
        runner.Confirm = () => null;
        for (int i = 0; i < 200 && flow.ActionResult?.Page.Key != "lowerAttack" && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            runner.Tick();
        }

        Assert.Equal("lowerAttack", flow.ActionResult?.Page.Key);
        var snapshot = state.GetTechniqueScheduler().CaptureStamp();
        runner.Cancel();
        runner.Tick();
        Assert.Equal("lowerAttack", flow.ActionResult?.Page.Key);
        Assert.Equal(-32, state.ActivePlayerFighter.Boosts[0]);
        Assert.Equal(draws, rng.Count);
        Assert.True(state.GetTechniqueScheduler().MatchesStamp(snapshot));
    }

    [Fact]
    public void NaturalMissDoesNotLowerAttackOrDrawExpiry()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        var stats = new BattleStats();
        stats.Stats[BattleStat.Attack] = 128;
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000, Stats = stats };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, Techs = [440, 0, 0] };
        var rng = new TestRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 0, Power = 40, Effect = 26, EffectPower = 32 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        rng.Set(127, 137);
        flow.EnemyAct(rng);
        Assert.False(Assert.Single(flow.PendingSequenceContext!.HitEvents).Landed);
        Assert.Equal(0, state.ActivePlayerFighter!.Boosts[0]);
        Assert.Equal(1, rng.Count);
        Assert.DoesNotContain(state.GetTechniqueScheduler().CaptureStamp().Events, item => item is { Kind: BattleScheduledEventKind.AttackBoostEnd, Side: BattleSide.Player });
    }

    [Fact]
    public void FullQueueLethalHitReservesLoweringAndKnockout()
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Attack] = 128;
        var attack = new BattleStats();
        attack.Stats[BattleStat.Attack] = 1000;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1, MaxHp = 1000, Stats = stats };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = attack, Techs = [440, 0, 0] };
        var rng = new TestRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 100, Effect = 26, EffectPower = 32 };
        var queue = state.GetTechniqueScheduler();
        queue.EnqueueTurn(BattleSide.Player, 1000000000);
        queue.EnqueueTurn(BattleSide.Enemy, 0);
        for (int slot = 0; slot < 97; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 1500000000 + slot);
        }

        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        rng.Set(0, 137);
        flow.EnemyAct(rng);
        Assert.Null(flow.FinalNaturalPreparationFailure);
        var before = queue.CaptureStamp();
        Assert.True(Assert.Single(flow.PendingSequenceContext!.HitEvents).TargetDefeated);
        Assert.Equal(-32, state.ActivePlayerFighter!.Boosts[0]);
        Assert.Contains(before.Events, item => item is { Kind: BattleScheduledEventKind.AttackBoostEnd, Side: BattleSide.Player });
        runner.Tick();
        Assert.Null(runner.Failure);
        Assert.Equal(0, state.ActivePlayerFighter.Hp);
        var after = queue.CaptureStamp();
        Assert.Contains(after.Events, item => item is { Kind: BattleScheduledEventKind.KnockOut, Side: BattleSide.Player });
        for (int slot = 0; slot < 99; slot++)
        {
            Assert.Equal(before.Events[slot]!.Value with { Delay = before.Events[slot]!.Value.Delay + 2 }, after.Events[slot]);
            Assert.Equal(before.Generations[slot], after.Generations[slot]);
        }
    }

    private sealed class TestRng : IBattleRng
    {
        private readonly Queue<int> _values = new();

        public int Count { get; private set; }

        public void Set(params int[] values)
        {
            _values.Clear();
            Count = 0;
            foreach (int value in values)
            {
                _values.Enqueue(value);
            }
        }

        public int NextValue()
        {
            Count++;
            return _values.Count == 0 ? 0 : _values.Dequeue();
        }
    }

    private sealed class Scripts : IActionScriptProvider
    {
        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) => new(scriptSelector, [new(BattleActionOpcode.End, [])]);
    }
}
