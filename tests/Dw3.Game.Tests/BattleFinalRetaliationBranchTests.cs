using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalRetaliationBranchTests
{
    [Theory]
    [InlineData(true, false, false, true, false)]
    [InlineData(false, true, false, false, false)]
    [InlineData(false, true, true, false, false)]
    [InlineData(false, false, false, false, false)]
    [InlineData(false, true, false, true, true)]
    [InlineData(true, true, false, true, true)]
    public void PlayerHitOutcomeAndEncounterDetermineReaction(bool magic, bool hit, bool knockout, bool retaliates, bool zeroPower)
    {
        var setup = new BattleSetup { Battle = magic || hit ? 0x144 : 0x145 };
        var player = new BattleStats();
        player.Stats[BattleStat.Speed] = 100;
        player.Stats[BattleStat.Attack] = 100;
        var enemy = new BattleStats();
        enemy.Stats[BattleStat.Attack] = 100;
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000, MaxHp = 1000, Mp = 100, MaxMp = 100, Stats = player };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = knockout ? 1 : 1000000, Strength = 16, BaseStats = enemy, Techs = [440, 77, 0] };
        var rng = new ZeroRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 100000);
        var action = new TechData { Id = 5, Script = 6, Icon = magic ? BattleConst.TechMagic : BattleConst.TechPhysical, Accuracy = hit ? 128 : 0, Power = zeroPower ? 0 : 40 };
        var flow = new BattleFlowController
        {
            PlayerBasicTech = action,
            PlayerTechniques = [new BattleTechnique(action.Id, "fixture", action)],
            Techs = new Dictionary<int, TechData> { [77] = new() { Id = 77, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40 } },
        };
        flow.Start(state);
        var scripts = new Scripts();
        var runner = new BattleSequenceRunner(flow, scripts);
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        Assert.True(flow.Choose(magic ? BattleCommand.Technique : BattleCommand.Attack, action.Id, rng));
        Assert.NotEmpty(state.LastHitEvents);
        Assert.Equal(hit, state.LastHitEvents.Any(item => item.Landed));
        Assert.Equal(hit && !zeroPower, state.LastHitEvents.Any(item => item.FormulaDamage > 0));
        Assert.Equal(knockout, state.LastHitEvents.Any(item => item.TargetDefeated));
        for (int tick = 0; tick < 300 && flow.Phase == BattleFlowPhase.ActionSequence; tick++)
        {
            runner.Tick();
        }

        Assert.Null(runner.Failure);
        Assert.Equal(retaliates, scripts.EnemyLoads > 0);
    }

    private sealed class Scripts : IActionScriptProvider
    {
        public int EnemyLoads { get; private set; }

        public BattleActionScript? TryLoad(int fighterId, int scriptSelector)
        {
            if (fighterId == 2)
            {
                EnemyLoads++;
            }

            return new(scriptSelector, [new(BattleActionOpcode.End, [])]);
        }
    }

    private sealed class ZeroRng : IBattleRng
    {
        public int NextValue() => 0;
    }
}
