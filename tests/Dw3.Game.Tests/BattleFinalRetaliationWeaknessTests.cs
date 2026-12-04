using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalRetaliationWeaknessTests
{
    [Fact]
    public void ExistingWeaknessExpiresOnlyAfterRetaliationResultCloses()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        var player = new BattleStats();
        player.Stats[BattleStat.Speed] = 100;
        var enemy = new BattleStats();
        enemy.Stats[BattleStat.Attack] = 100;
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 10000, MaxHp = 10000, Stats = player };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = enemy, Techs = [440, 77, 0] };
        var rng = new ZeroRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        var queue = state.GetTechniqueScheduler();
        queue.EnqueueTurn(BattleSide.Player, 0);
        queue.EnqueueTurn(BattleSide.Enemy, 100000);
        queue.EnqueueFinalWeaknessEnd();
        var flow = new BattleFlowController
        {
            PlayerBasicTech = new TechData { Id = 1, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 0, Power = 40 },
            Techs = new Dictionary<int, TechData> { [77] = new() { Id = 77, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40 } },
        };
        flow.Start(state);
        bool confirm = true;
        var runner = new BattleSequenceRunner(flow, new Scripts()) { Confirm = () => confirm };
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        Assert.True(flow.Choose(BattleCommand.Attack, 0, rng));
        var before = queue.CaptureStamp();
        for (int tick = 0; tick < 200 && !state.LastHitEvents.Any(hit => hit.AttackerSide == BattleSide.Enemy); tick++)
        {
            runner.Tick();
        }

        Assert.NotNull(flow.ActionResult);
        Assert.True(queue.HasFinalWeaknessEnd);
        Assert.True(queue.MatchesStamp(before));
        confirm = false;
        for (int tick = 0; tick < 40; tick++)
        {
            runner.Tick();
        }

        Assert.True(queue.MatchesStamp(before));
        confirm = true;
        for (int tick = 0; tick < 100 && flow.Phase == BattleFlowPhase.ActionSequence; tick++)
        {
            runner.Tick();
        }

        Assert.Null(runner.Failure);
        Assert.False(queue.HasFinalWeaknessEnd);
        Assert.Equal(BattleScheduledEventKind.EnemyTurn, queue.NextKind);
    }

    [Fact]
    public void NonOffensiveTechniqueAdvancesExistingWeaknessWithoutRetaliation()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 10, MaxHp = 100, Mp = 100, MaxMp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Techs = [440, 77, 0] };
        var rng = new ZeroRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        var queue = state.GetTechniqueScheduler();
        queue.EnqueueTurn(BattleSide.Player, 0);
        queue.EnqueueTurn(BattleSide.Enemy, 100000);
        queue.EnqueueFinalWeaknessEnd();
        var healing = new TechData { Id = 0xB8, Script = 6, Icon = BattleConst.TechItem, Effect = BattleTechniqueEffect.ItemHeal, Power = 1 };
        var flow = new BattleFlowController { PlayerTechniques = [new BattleTechnique(healing.Id, "fixture", healing)] };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        Assert.True(flow.Choose(BattleCommand.Technique, healing.Id, rng));
        Assert.True(state.ActivePlayerFighter!.Hp > 10);
        Assert.Empty(state.LastHitEvents);
        for (int tick = 0; tick < 200 && flow.Phase == BattleFlowPhase.ActionSequence; tick++)
        {
            runner.Tick();
        }

        Assert.Null(runner.Failure);
        Assert.False(queue.HasFinalWeaknessEnd);
        Assert.Equal(BattleScheduledEventKind.EnemyTurn, queue.NextKind);
    }

    [Fact]
    public void NonOffensiveTechniqueWithoutScriptAdvancesExistingWeakness()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 10, MaxHp = 100, Mp = 100, MaxMp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Techs = [440, 77, 0] };
        var rng = new ZeroRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        var queue = state.GetTechniqueScheduler();
        queue.EnqueueTurn(BattleSide.Player, 0);
        queue.EnqueueTurn(BattleSide.Enemy, 100000);
        queue.EnqueueFinalWeaknessEnd();
        var healing = new TechData { Id = 0xB8, Script = 0, Icon = BattleConst.TechItem, Effect = BattleTechniqueEffect.ItemHeal, Power = 1 };
        var flow = new BattleFlowController { PlayerTechniques = [new BattleTechnique(healing.Id, "fixture", healing)] };
        flow.Start(state);
        Assert.True(flow.Choose(BattleCommand.Technique, healing.Id, rng));
        Assert.True(state.ActivePlayerFighter!.Hp > 10);
        Assert.Empty(state.LastHitEvents);
        Assert.False(queue.HasFinalWeaknessEnd);
        Assert.Equal(BattleScheduledEventKind.EnemyTurn, queue.NextKind);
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
