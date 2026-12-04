using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalNaturalCapacityNewTests
{
    [Fact]
    public void FullQueueCommitsLethalNaturalActionWithoutLosingExistingEvents()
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

        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        var before = queue.CaptureStamp();
        Assert.Equal(99, before.Count);
        Assert.True(flow.PendingSequenceContext!.HitEvents.Single().TargetDefeated);
        runner.Tick();
        Assert.Null(runner.Failure);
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
