using System.Reflection;
using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Conversion;
using Dw3Production.Simulation;
using Xunit;
using TechData = Dw3Production.Simulation.TechData;

namespace Dw3.Game.Tests;

public sealed class BattleFinalTechniqueRecordingTests
{
    [Theory]
    [InlineData(4, 6, 2, 1, 123)]
    [InlineData(4, 5, 2, 1, 0)]
    [InlineData(4, 12, 2, 1, 0)]
    [InlineData(0, 6, 2, 1, 0)]
    [InlineData(4, 6, 1, 1, 0)]
    [InlineData(4, 6, 1, 2, 123)]
    [InlineData(4, 6, 1, 9, 0)]
    [InlineData(4, 6, 1, 10, 0)]
    [InlineData(4, 6, 1, 12, 0)]
    public void FinalTechniqueIsRecordedOnlyAtStartedEligibleAction(int mode, int script, int element, int effect, int expected)
    {
        var flow = BuildFlow();
        flow.State.Kind = mode;
        flow.State.ActiveEnemyFighter!.Stats.Resist[0] = 100;
        flow.PlayerBasicTech = new TechData { Id = 123, Script = script, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 1, Element = element, Effect = effect };
        var provider = new Provider();
        var runner = new BattleSequenceRunner(flow, provider);
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        Assert.True(flow.Choose(BattleCommand.Attack, 0, new ZeroRng()));
        Assert.Equal(0, Recorded(flow));
        runner.Tick();
        Assert.Equal(expected, Recorded(flow));
    }

    [Fact]
    public void MissingActionScriptDoesNotRecordTechnique()
    {
        var flow = BuildFlow();
        flow.State.Kind = 4;
        flow.State.ActiveEnemyFighter!.Stats.Resist[0] = 100;
        flow.PlayerBasicTech = new TechData { Id = 123, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 1, Element = 2 };
        var runner = new BattleSequenceRunner(flow, new Provider { Missing = true });
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        Assert.True(flow.Choose(BattleCommand.Attack, 0, new ZeroRng()));
        runner.Tick();
        Assert.NotNull(runner.Failure);
        Assert.Equal(0, Recorded(flow));
    }

    private static BattleFlowController BuildFlow()
    {
        var stats = new BattleStats { Level = 10 };
        stats.Stats[BattleStat.Attack] = 20;
        stats.Stats[BattleStat.Defense] = 20;
        stats.Stats[BattleStat.Speed] = 100;
        stats.Resist[0] = 100;
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100, Mp = 100, MaxMp = 100, Stats = stats };
        setup.Enemies[0] = new Dw3Production.Simulation.BattleEnemy { Fighter = 2, Hp = 100, Mp = 100, Strength = 16, BaseStats = stats };
        var flow = new BattleFlowController();
        flow.Start(BattleState.InitFighters(setup, 1, new OpeningRng()));
        return flow;
    }

    private static int Recorded(BattleFlowController flow)
    {
        var property = typeof(BattleFlowController).GetProperty("FinalRecordedTechniqueId", BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(property);
        return Assert.IsType<int>(property.GetValue(flow));
    }

    private sealed class OpeningRng : IBattleRng
    {
        public int NextValue() => 127;
    }

    private sealed class ZeroRng : IBattleRng
    {
        public int NextValue() => 0;
    }

    private sealed class Provider : IActionScriptProvider
    {
        public bool Missing { get; set; }

        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) => Missing
            ? null : new BattleActionScript(scriptSelector, [new(BattleActionOpcode.Wait, [10]), new(BattleActionOpcode.End, [])]);
    }
}
