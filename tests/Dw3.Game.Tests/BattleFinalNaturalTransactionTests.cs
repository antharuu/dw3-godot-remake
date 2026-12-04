using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalNaturalTransactionTests
{
    [Fact]
    public void NaturalActionDefersDamageUntilScriptCompletes()
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Speed] = 100;
        stats.Stats[BattleStat.Attack] = 50;
        stats.Stats[BattleStat.Defense] = 20;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000, MaxHp = 1000, Stats = stats };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Mp = 0, Strength = 16, BaseStats = stats, Techs = [440, 0, 0] };
        var rng = new ZeroRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40 };
        state.GetTechniqueScheduler().EnqueuePriority(BattleScheduledEventKind.EnemyTurn, BattleSide.Enemy, 1);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        int before = state.ActivePlayerFighter!.Hp;
        flow.EnemyAct(rng);
        Assert.Equal(BattleFlowPhase.ActionSequence, flow.Phase);
        Assert.Equal(before, state.ActivePlayerFighter.Hp);
        runner.Tick();
        Assert.True(state.ActivePlayerFighter.Hp < before);
        Assert.Equal(0, state.ActiveEnemyFighter!.Mp);
        Assert.Equal(0, state.ActiveEnemyFighter.Turns);
    }

    [Fact]
    public void FullQueueBlocksUnreservedLethalHitWithoutMutatingHpOrEvents()
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Speed] = 100;
        stats.Stats[BattleStat.Attack] = 1000;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1, MaxHp = 1000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = stats, Techs = [440, 0, 0] };
        var rng = new ZeroRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 100 };
        var queue = state.GetTechniqueScheduler();
        queue.EnqueueTurn(BattleSide.Player, 1000000000);
        queue.EnqueueTurn(BattleSide.Enemy, 0);
        for (int slot = 0; slot < 97; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 1500000000 + slot);
        }

        Assert.Equal(99, queue.Count);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        Assert.Equal(BattleFlowPhase.ActionSequence, flow.Phase);
        var before = queue.CaptureStamp();
        Assert.Equal(99, before.Count);
        Assert.True(flow.PendingSequenceContext!.HitEvents.Single().TargetDefeated);
        var unreserved = new BattlePreparedFinalHit(state, state.FinalCopiedTechnique, rng);
        Assert.False(unreserved.Commit(state));
        Assert.Equal(1, state.ActivePlayerFighter!.Hp);
        Assert.True(queue.MatchesStamp(before));
        Assert.False(queue.HasPendingKnockout);
    }

    private sealed class Scripts : IActionScriptProvider
    {
        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) =>
            new(scriptSelector, [new(BattleActionOpcode.End, [])]);
    }

    private sealed class ZeroRng : IBattleRng
    {
        public int NextValue() => 0;
    }
}
