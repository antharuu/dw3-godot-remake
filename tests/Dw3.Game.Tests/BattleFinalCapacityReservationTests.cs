using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalCapacityReservationTests
{
    [Fact]
    public void FullSourceQueueRetainsAllEventsWhenRetaliationRequiresKnockout()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        var player = new BattleStats();
        player.Stats[BattleStat.Speed] = 100;
        var enemy = new BattleStats();
        enemy.Stats[BattleStat.Attack] = 1000;
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1, MaxHp = 100, Stats = player };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = enemy, Techs = [440, 77, 0] };
        var rng = new ZeroRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        var queue = state.GetTechniqueScheduler();
        var flow = new BattleFlowController
        {
            PlayerBasicTech = new TechData { Id = 1, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 0, Power = 40 },
            Techs = new Dictionary<int, TechData> { [77] = new() { Id = 77, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 100 } },
        };
        flow.Start(state);
        queue.EnqueueTurn(BattleSide.Player, 0);
        queue.EnqueueTurn(BattleSide.Enemy, 1000000000);
        var runner = new BattleSequenceRunner(flow, new Scripts()) { Confirm = () => true };
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        Assert.True(flow.Choose(BattleCommand.Attack, 0, rng));
        for (int slot = 0; slot < 97; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 500000000 + slot);
        }

        var before = queue.CaptureStamp();
        Assert.Equal(99, before.Count);
        for (int tick = 0; tick < 200 && !state.LastHitEvents.Any(hit => hit.AttackerSide == BattleSide.Enemy); tick++)
        {
            runner.Tick();
        }

        Assert.Null(runner.Failure);
        Assert.Equal(0, state.ActivePlayerFighter!.Hp);
        Assert.True(queue.HasPendingKnockout);
        var after = queue.CaptureStamp();
        Assert.Equal(100, after.Count);
        for (int slot = 0; slot < before.Events.Length; slot++)
        {
            Assert.Equal(before.Generations[slot], after.Generations[slot]);
            if (before.Events[slot] is { } original)
            {
                Assert.Equal(original with { Delay = original.Delay + 2 }, after.Events[slot]);
            }
        }

        queue.EnqueueTurn(BattleSide.Player, 123);
        var rearmed = queue.CaptureStamp();
        Assert.Equal(100, rearmed.Count);
        Assert.Single(rearmed.Events, item => item is { Kind: BattleScheduledEventKind.PlayerTurn, Delay: 123 });
        Assert.True(queue.HasPendingKnockout);
    }

    [Fact]
    public void FullQueueBlastSurvivesCancellationAndResumesWithoutLosingEvents()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        var player = new BattleStats();
        player.Stats[BattleStat.Speed] = 100;
        var enemy = new BattleStats();
        enemy.Stats[BattleStat.Attack] = 1000;
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 10000, MaxHp = 10000, Stats = player, Blast = new BattleBlastConfiguration(99, 0, []) };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = enemy, Techs = [440, 77, 0] };
        var rng = new CountingRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.ActivePlayerFighter!.BlastGauge = 999;
        var queue = state.GetTechniqueScheduler();
        var flow = new BattleFlowController
        {
            PlayerBasicTech = new TechData { Id = 1, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 0, Power = 40 },
            Techs = new Dictionary<int, TechData> { [77] = new() { Id = 77, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 100 } },
        };
        flow.Start(state);
        queue.EnqueueTurn(BattleSide.Player, 0);
        queue.EnqueueTurn(BattleSide.Enemy, 1000000000);
        var runner = new BattleSequenceRunner(flow, new WaitingScripts()) { Confirm = () => true };
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        Assert.True(flow.Choose(BattleCommand.Attack, 0, rng));
        for (int slot = 0; slot < 97; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 500000000 + slot);
        }

        var before = queue.CaptureStamp();
        Assert.Equal(99, before.Count);
        for (int tick = 0; tick < 200 && flow.PendingSequenceContext?.IsFinalRetaliation != true; tick++)
        {
            runner.Tick();
        }

        Assert.True(flow.PendingSequenceContext?.IsFinalRetaliation);
        int draws = rng.Draws;
        runner.Tick();
        runner.Cancel();
        Assert.Equal(draws, rng.Draws);
        Assert.Equal(10000, state.ActivePlayerFighter.Hp);
        Assert.True(queue.MatchesStamp(before));
        for (int tick = 0; tick < 200 && !state.LastHitEvents.Any(hit => hit.AttackerSide == BattleSide.Enemy); tick++)
        {
            runner.Tick();
        }

        Assert.Null(runner.Failure);
        Assert.InRange(state.ActivePlayerFighter.Hp, 1, 9999);
        Assert.Equal(draws, rng.Draws);
        Assert.Equal(1000, state.ActivePlayerFighter.BlastGauge);
        var after = queue.CaptureStamp();
        Assert.Equal(100, after.Count);
        Assert.Equal(BattleScheduledEventKind.BlastStart, queue.NextKind);
        for (int slot = 0; slot < before.Events.Length; slot++)
        {
            Assert.Equal(before.Events[slot], after.Events[slot]);
            Assert.Equal(before.Generations[slot], after.Generations[slot]);
        }
    }

    private sealed class WaitingScripts : IActionScriptProvider
    {
        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) =>
            new(scriptSelector, [new(BattleActionOpcode.Wait, [4]), new(BattleActionOpcode.End, [])]);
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
