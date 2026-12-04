using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalRetaliationTests
{
    [Fact]
    public void FinalMissStartsSecondEnemyTechniqueAfterPlayerPlayback()
    {
        var player = new BattleStats();
        player.Stats[BattleStat.Speed] = 100;
        player.Stats[BattleStat.Defense] = 10;
        var enemy = new BattleStats();
        enemy.Stats[BattleStat.Attack] = 100;
        enemy.Stats[BattleStat.Speed] = 1;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000, MaxHp = 1000, Stats = player };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = enemy, Techs = [440, 77, 0] };
        var openingRng = new ConstantRng();
        var rng = new ConstantRng();
        var state = BattleState.InitFighters(setup, 1, openingRng);
        state.Kind = 6;
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 100000);
        var counter = new TechData { Id = 77, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Mp = 40 };
        var flow = new BattleFlowController
        {
            PlayerBasicTech = new TechData { Id = 1, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 0, Power = 40 },
            Techs = new Dictionary<int, TechData> { [77] = counter },
        };
        flow.Start(state);
        var scripts = new Scripts();
        bool confirm = false;
        var runner = new BattleSequenceRunner(flow, scripts) { Confirm = () => confirm };
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        Assert.True(flow.Choose(BattleCommand.Attack, 0, rng));
        Assert.NotEmpty(state.LastHitEvents);
        Assert.All(state.LastHitEvents, hit => Assert.Equal(0, hit.FormulaDamage));
        int before = state.ActivePlayerFighter!.Hp;
        int draws = rng.Draws;
        int openingDraws = openingRng.Draws;
        int enemyDelay = state.NextEnemyTurn;
        int playerDelay = state.NextPlayerTurn;
        int enemyTurns = state.ActiveEnemyFighter!.Turns;
        Assert.Equal(0, state.ActiveEnemyFighter.Mp);
        for (int tick = 0; tick < 100; tick++)
        {
            runner.Tick();
        }

        Assert.Null(runner.Failure);
        Assert.NotNull(flow.ActionResult);
        Assert.Equal(before, state.ActivePlayerFighter.Hp);
        Assert.Equal(draws, rng.Draws);
        Assert.Contains((1, 6), scripts.Loaded);
        Assert.DoesNotContain((2, 6), scripts.Loaded);

        confirm = true;
        for (int tick = 0; tick < 100; tick++)
        {
            runner.Tick();
        }

        Assert.Null(runner.Failure);
        Assert.NotEqual(BattleFlowPhase.ActionSequence, flow.Phase);
        Assert.Equal(1, scripts.Loaded.Count(item => item == (2, 6)));
        Assert.True(state.ActivePlayerFighter.Hp < before, "Final enemy did not retaliate after the completed miss.");
        Assert.True(rng.Draws > draws);
        Assert.Equal(openingDraws, openingRng.Draws);
        Assert.Equal(enemyDelay, state.NextEnemyTurn);
        Assert.Equal(playerDelay, state.NextPlayerTurn);
        Assert.Equal(enemyTurns, state.ActiveEnemyFighter.Turns);
        Assert.Equal(0, state.ActiveEnemyFighter.Mp);
    }

    private sealed class Scripts : IActionScriptProvider
    {
        public List<(int Fighter, int Selector)> Loaded { get; } = [];

        public BattleActionScript? TryLoad(int fighterId, int scriptSelector)
        {
            Loaded.Add((fighterId, scriptSelector));
            return new(scriptSelector, [new(BattleActionOpcode.End, [])]);
        }
    }

    private sealed class ConstantRng : IBattleRng
    {
        public int Draws { get; private set; }

        public int NextValue()
        {
            Draws++;
            return 0;
        }
    }
}
