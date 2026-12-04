using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalRetaliationResumeTests
{
    [Fact]
    public void CancellingPlayerResultPreservesReactionAndResumesWithoutReroll()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        var player = new BattleStats();
        player.Stats[BattleStat.Speed] = 100;
        var enemy = new BattleStats();
        enemy.Stats[BattleStat.Attack] = 100;
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000, MaxHp = 1000, Stats = player };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = enemy, Techs = [440, 77, 0] };
        var rng = new CountingRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 100000);
        var flow = new BattleFlowController
        {
            PlayerBasicTech = new TechData { Id = 1, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 0, Power = 40 },
            Techs = new Dictionary<int, TechData> { [77] = new() { Id = 77, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40 } },
        };
        flow.Start(state);
        bool confirm = false;
        var runner = new BattleSequenceRunner(flow, new Scripts()) { Confirm = () => confirm };
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        Assert.True(flow.Choose(BattleCommand.Attack, 0, rng));
        int before = state.ActivePlayerFighter!.Hp;
        int draws = rng.Draws;
        for (int tick = 0; tick < 100; tick++)
        {
            runner.Tick();
        }

        Assert.NotNull(flow.ActionResult);
        Assert.Equal(before, state.ActivePlayerFighter.Hp);
        runner.Cancel();
        Assert.NotNull(flow.PendingSequenceContext);
        Assert.Equal(draws, rng.Draws);
        confirm = true;
        for (int tick = 0; tick < 200; tick++)
        {
            runner.Tick();
        }

        Assert.Null(runner.Failure);
        Assert.True(state.ActivePlayerFighter.Hp < before);
        Assert.NotEqual(BattleFlowPhase.ActionSequence, flow.Phase);
    }

    [Fact]
    public void CancellingRetaliationResultResumesPagesWithoutReplayingCommittedHit()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        var player = new BattleStats();
        player.Stats[BattleStat.Speed] = 100;
        var enemy = new BattleStats();
        enemy.Stats[BattleStat.Attack] = 100;
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000, MaxHp = 1000, Stats = player };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = enemy, Techs = [440, 77, 0] };
        var rng = new CountingRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 100000);
        var flow = new BattleFlowController
        {
            PlayerBasicTech = new TechData { Id = 1, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 0, Power = 40 },
            Techs = new Dictionary<int, TechData> { [77] = new() { Id = 77, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40 } },
        };
        flow.Start(state);
        var playback = new AudioTestPlayback { Ready = true };
        var runner = new BattleSequenceRunner(flow, new Scripts()) { Confirm = () => true };
        runner.SetPlayback(playback);
        Assert.True(flow.Choose(BattleCommand.Attack, 0, rng));
        for (int tick = 0; tick < 200 && !state.LastHitEvents.Any(hit => hit.AttackerSide == BattleSide.Enemy); tick++)
        {
            runner.Tick();
        }

        Assert.NotNull(flow.ActionResult);
        Assert.True(state.ActivePlayerFighter!.Hp < 1000);
        int hp = state.ActivePlayerFighter.Hp;
        int draws = rng.Draws;
        int finished = playback.Finishes;
        runner.Cancel();
        for (int tick = 0; tick < 200 && flow.Phase == BattleFlowPhase.ActionSequence; tick++)
        {
            runner.Tick();
        }

        Assert.Null(runner.Failure);
        Assert.NotEqual(BattleFlowPhase.ActionSequence, flow.Phase);
        Assert.Equal(hp, state.ActivePlayerFighter.Hp);
        Assert.Equal(draws, rng.Draws);
        Assert.Equal(finished, playback.Finishes);
    }

    private sealed class Scripts : IActionScriptProvider
    {
        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) =>
            new(scriptSelector, [new(BattleActionOpcode.End, [])]);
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
}
