using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalRetaliationKnockoutTests
{
    [Theory]
    [InlineData(6, true)]
    [InlineData(12, false)]
    public void TriggerScriptControlsOnlyRetaliationKnockoutEvent(int playerScript, bool expectKnockoutEvent)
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
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 100000);
        var flow = new BattleFlowController
        {
            PlayerBasicTech = new TechData { Id = 1, Script = playerScript, Icon = BattleConst.TechPhysical, Accuracy = 0, Power = 40 },
            Techs = new Dictionary<int, TechData> { [77] = new() { Id = 77, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 100 } },
        };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts()) { Confirm = () => true };
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        Assert.True(flow.Choose(BattleCommand.Attack, 0, rng));
        Assert.All(state.LastHitEvents, hit => Assert.Equal(0, hit.FormulaDamage));
        for (int tick = 0; tick < 200 && !state.LastHitEvents.Any(hit => hit.AttackerSide == BattleSide.Enemy); tick++)
        {
            runner.Tick();
        }

        Assert.Null(runner.Failure);
        Assert.Contains(state.LastHitEvents, hit => hit.AttackerSide == BattleSide.Enemy && hit.TargetDefeated);
        Assert.Equal(0, state.ActivePlayerFighter!.Hp);
        Assert.NotNull(flow.ActionResult);
        Assert.Equal(expectKnockoutEvent, state.GetTechniqueScheduler().HasPendingKnockout);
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
