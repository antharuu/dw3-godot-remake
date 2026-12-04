using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalNaturalTurnTests
{
    [Fact]
    public void FinalTurnIgnoresRunAwayTableUsesFirstTechniqueAndDoesNotChargeMpOrIncrementTurns()
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Speed] = 100;
        stats.Stats[BattleStat.Attack] = 50;
        stats.Stats[BattleStat.Defense] = 20;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000, MaxHp = 1000, Stats = stats };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Mp = 0, Strength = 16, BaseStats = stats, Techs = [440, 0, 0], Actions = [new BattleTableAction(4, 0, 0)] };
        var rng = new ZeroRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Mp = 100, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40 };
        state.Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440, Power = 0 } };
        state.GetTechniqueScheduler().EnqueuePriority(BattleScheduledEventKind.EnemyTurn, BattleSide.Enemy, 1);
        int before = state.ActivePlayerFighter!.Hp;
        EnemyDecision decision = state.RunEnemyTurn(rng);
        Assert.Equal(440, decision.TechId);
        Assert.True(state.ActivePlayerFighter.Hp < before);
        Assert.Equal(0, state.ActiveEnemyFighter!.Mp);
        Assert.Equal(0, state.ActiveEnemyFighter.Turns);
        Assert.NotEqual(BattleOutcome.EnemyFled, state.Outcome);
    }

    [Fact]
    public void UnsupportedFinalActionDoesNotConsumeOrRearmItsTurn()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 100, Techs = [440, 0, 0] };
        var rng = new ZeroRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Effect = BattleTechniqueEffect.DrainMp };
        var queue = state.GetTechniqueScheduler();
        queue.EnqueuePriority(BattleScheduledEventKind.EnemyTurn, BattleSide.Enemy, 1);
        var before = queue.CaptureStamp();
        int hp = state.ActivePlayerFighter!.Hp;
        Assert.Throws<InvalidOperationException>(() => state.RunEnemyTurn(rng));
        Assert.True(queue.MatchesStamp(before));
        Assert.Equal(hp, state.ActivePlayerFighter.Hp);
    }

    [Fact]
    public void MissingNaturalPlaybackMustNotMutateHpOrTurnQueue()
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
        var queue = state.GetTechniqueScheduler();
        queue.EnqueuePriority(BattleScheduledEventKind.EnemyTurn, BattleSide.Enemy, 1);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var before = queue.CaptureStamp();
        int hp = state.ActivePlayerFighter!.Hp;
        var provider = new RecoveringScript();
        var runner = new BattleSequenceRunner(flow, provider);
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        runner.Tick();
        Assert.Equal("final-natural-script-unavailable", flow.FinalActionFailure);
        Assert.Equal(hp, state.ActivePlayerFighter.Hp);
        Assert.True(queue.MatchesStamp(before));
        Assert.Equal(1, provider.Calls);
        provider.Available = true;
        flow.EnemyAct(rng);
        Assert.Null(flow.FinalActionFailure);
        Assert.NotNull(flow.PendingSequenceContext?.FrozenScript);
        Assert.Equal(hp, state.ActivePlayerFighter.Hp);
        Assert.Equal(2, provider.Calls);
        runner.Tick();
        Assert.True(state.ActivePlayerFighter.Hp < hp);
        Assert.Equal(2, provider.Calls);
    }

    [Fact]
    public void SleepingFinalEnemyConsumesTurnWithoutRequiringAnActionScript()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 100, Techs = [440, 0, 0] };
        var rng = new ZeroRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical };
        state.ActiveEnemyFighter!.Flags |= FighterFlags.Asleep;
        state.GetTechniqueScheduler().EnqueuePriority(BattleScheduledEventKind.EnemyTurn, BattleSide.Enemy, 1);
        var flow = new BattleFlowController();
        flow.Start(state);
        var scripts = new RecoveringScript();
        _ = new BattleSequenceRunner(flow, scripts);
        var before = state.GetTechniqueScheduler().CaptureStamp();
        flow.EnemyAct(rng);
        Assert.Null(flow.FinalActionFailure);
        Assert.Equal(0, scripts.Calls);
        Assert.False(state.GetTechniqueScheduler().MatchesStamp(before));
        Assert.Equal(0, state.ActiveEnemyFighter.Turns);
    }

    private sealed class RecoveringScript : IActionScriptProvider
    {
        public bool Available { get; set; }

        public int Calls { get; private set; }

        public Dw3.Data.Battle.BattleActionScript? TryLoad(int fighterId, int scriptSelector)
        {
            Calls++;
            return Available ? new Dw3.Data.Battle.BattleActionScript(scriptSelector, [new(Dw3.Data.Battle.BattleActionOpcode.End, [])]) : null;
        }
    }

    private sealed class ZeroRng : IBattleRng
    {
        public int NextValue() => 0;
    }
}
