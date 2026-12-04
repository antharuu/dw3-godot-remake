using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalPairRetaliationTests
{
    [Fact]
    public void MissedPairRetaliatesAgainstIncomingPartnerUsingActionStream()
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Speed] = 100;
        stats.Stats[BattleStat.Attack] = 50;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 10, Hp = 1000, MaxHp = 1000, Mp = 500, MaxMp = 500, Stats = stats };
        setup.Partners[1] = new PartnerSeed { Id = 20, Hp = 1000, MaxHp = 1000, Mp = 500, MaxMp = 500, Stats = stats };
        setup.Enemies[0] = new BattleEnemy { Fighter = 99, Hp = 99999, Strength = 16, BaseStats = stats, Techs = [440, 77, 0] };
        var opening = new CountingRng();
        var rng = new CountingRng();
        var state = BattleState.InitFighters(setup, 10, opening);
        state.Kind = 6;
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 100000);
        var flow = new BattleFlowController
        {
            PairTechniquesByForm = new Dictionary<int, PairTechniqueDefinition> { [10] = new(42, 99) },
            NameIds = new Dictionary<int, int> { [20] = 99 },
            Techs = new Dictionary<int, TechData>
            {
                [42] = new() { Id = 42, Accuracy = 0, Power = 50, Mp = 80, Script = 11, Icon = BattleConst.TechPhysical },
                [77] = new() { Id = 77, Accuracy = 128, Power = 40, Script = 6, Icon = BattleConst.TechPhysical },
            },
        };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        Assert.True(flow.CanChoosePairTechnique(1));
        Assert.True(flow.ChoosePairTechnique(1, rng));
        Assert.Equal(1, state.ActivePlayer);
        Assert.All(state.LastHitEvents, hit => Assert.Equal(0, hit.FormulaDamage));
        int before = state.ActivePlayerFighter!.Hp;
        int draws = rng.Draws;
        int openingDraws = opening.Draws;
        for (int tick = 0; tick < 200 && flow.Phase == BattleFlowPhase.ActionSequence; tick++)
        {
            runner.Tick();
        }

        Assert.Null(runner.Failure);
        Assert.True(state.ActivePlayerFighter.Hp < before);
        Assert.Equal(1000, state.Players[0]!.Hp);
        Assert.True(rng.Draws > draws);
        Assert.Equal(openingDraws, opening.Draws);
    }

    [Fact]
    public void MissedPairRetaliationDoesNotWakeIncomingPartnerAndStillChargesBlast()
    {
        var playerStats = new BattleStats();
        playerStats.Stats[BattleStat.Speed] = 100;
        playerStats.Stats[BattleStat.Defense] = 500;
        var enemyStats = new BattleStats();
        enemyStats.Stats[BattleStat.Attack] = 400;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 10, Hp = 500, MaxHp = 500, Mp = 500, MaxMp = 500, Stats = playerStats };
        setup.Partners[1] = new PartnerSeed { Id = 20, Hp = 500, MaxHp = 500, Mp = 500, MaxMp = 500, Stats = playerStats, Blast = new BattleBlastConfiguration(99, 0, []) };
        setup.Enemies[0] = new BattleEnemy { Fighter = 99, Hp = 99999, Strength = 16, BaseStats = enemyStats, Techs = [440, 77, 0] };
        var rng = new CountingRng();
        var state = BattleState.InitFighters(setup, 10, new CountingRng());
        state.Kind = 6;
        var incoming = state.Players[1]!;
        incoming.Flags |= FighterFlags.Asleep;
        incoming.Sleep = 0;
        incoming.BlastGauge = 999;
        state.GetTechniqueScheduler().EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, 1, 1000000000);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 0);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 100000);
        var flow = new BattleFlowController
        {
            PairTechniquesByForm = new Dictionary<int, PairTechniqueDefinition> { [10] = new(42, 99) },
            NameIds = new Dictionary<int, int> { [20] = 99 },
            Techs = new Dictionary<int, TechData>
            {
                [42] = new() { Id = 42, Accuracy = 0, Power = 50, Mp = 80, Script = 11, Icon = BattleConst.TechPhysical },
                [77] = new() { Id = 77, Accuracy = 128, Power = 40, Script = 6, Icon = BattleConst.TechPhysical },
            },
        };
        flow.Start(state);
        Assert.NotEqual(0, incoming.Flags & FighterFlags.Asleep);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        Assert.True(flow.CanChoosePairTechnique(1));
        Assert.True(flow.ChoosePairTechnique(1, rng));
        Assert.NotEqual(0, incoming.Flags & FighterFlags.Asleep);
        for (int tick = 0; tick < 200 && flow.Phase == BattleFlowPhase.ActionSequence; tick++)
        {
            runner.Tick();
        }

        Assert.Null(runner.Failure);
        Assert.True(incoming.Hp < 500 && incoming.Hp > 0);
        Assert.NotEqual(0, incoming.Flags & FighterFlags.Asleep);
        Assert.Equal(1000, incoming.BlastGauge);
        var events = state.GetTechniqueScheduler().CaptureStamp().Events;
        Assert.Contains(events, item => item is { Kind: BattleScheduledEventKind.SleepEnd, Side: BattleSide.Player, FighterSlot: 1 });
        Assert.Contains(events, item => item is { Kind: BattleScheduledEventKind.BlastStart, Side: BattleSide.Player, FighterSlot: 1 });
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
