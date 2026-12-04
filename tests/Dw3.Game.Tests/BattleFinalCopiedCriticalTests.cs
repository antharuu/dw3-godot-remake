using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalCopiedCriticalTests
{
    [Fact]
    public void CopiedCriticalUsesEffectPowerAndRetainsDrawsThroughCancellation()
    {
        var boosted = Run(64);
        var baseline = Run(0);
        Assert.True(boosted > baseline, $"boosted={boosted}, baseline={baseline}");
    }

    [Fact]
    public void CopiedNeutralMagicUsesPrecedingSpeedFieldForCriticalRoll()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, Techs = [440, 0, 0] };
        var rng = new ScriptRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechMagic, Accuracy = 128, Power = 40, Element = 1, ElementPower = 1, Effect = BattleConst.TechEffectCritical };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        rng.Set(0, 0, 63);
        flow.EnemyAct(rng);
        Assert.Null(flow.FinalNaturalPreparationFailure);
        Assert.True(flow.PendingSequenceContext is not null, $"phase={flow.Phase} final={flow.FinalActionFailure} preparation={flow.FinalNaturalPreparationFailure}");
        Assert.True(Assert.Single(flow.PendingSequenceContext.HitEvents).Landed);
        Assert.Equal(3, rng.Draws.Count);
        Assert.Equal(0, rng.Draws[0]);
        Assert.Equal(0, rng.Draws[1]);
        Assert.Equal(63, rng.Draws[2]);
    }

    [Fact]
    public void NeutralMagicCriticalUsesSpeedNotElementalResistance()
    {
        var target = new BattleFighter();
        var stats = new BattleStats();
        stats.Stats[BattleStat.Speed] = 100;
        stats.Resist[0] = 1000;
        var tech = new TechData { Element = 1, ElementPower = 40 };
        Assert.True(CriticalHitRules.RollMagicCritical(tech, stats, target, 43));
        Assert.False(CriticalHitRules.RollMagicCritical(tech, stats, target, 44));
    }

    [Fact]
    public void ElementZeroMagicCriticalUsesPrecedingWisdomField()
    {
        var target = new BattleFighter();
        var stats = new BattleStats();
        stats.Stats[BattleStat.Wisdom] = 100;
        stats.Stats[BattleStat.Speed] = 1000;
        var tech = new TechData { Element = 0, ElementPower = 40 };
        Assert.True(CriticalHitRules.RollMagicCritical(tech, stats, target, 43));
        Assert.False(CriticalHitRules.RollMagicCritical(tech, stats, target, 44));
    }

    [Fact]
    public void ZeroCriticalDivisorPausesWithoutDamageOrRepeatedDraws()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000, MaxHp = 1000, Stats = new BattleStats() };
        var enemyStats = new BattleStats();
        enemyStats.Stats[BattleStat.Speed] = 1000;
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = enemyStats, Techs = [440, 0, 0] };
        var rng = new ScriptRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechMagic, Accuracy = 128, Power = 40, Element = 2, ElementPower = 1, Effect = BattleConst.TechEffectCritical };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        rng.Set(0, 0, 63);
        flow.EnemyAct(rng);
        Assert.True(flow.FinalNaturalPreparationFailure?.Message.Contains("critical-magic-zero-divisor", StringComparison.Ordinal) == true, $"failure={flow.FinalNaturalPreparationFailure} phase={flow.Phase} pending={flow.PendingSequenceContext is not null} draws={string.Join(',', rng.Draws)} resist={state.ActivePlayerFighter?.Stats.Resist[0]}");
        Assert.Null(flow.PendingSequenceContext);
        Assert.Equal(1000, state.ActivePlayerFighter!.Hp);
        int count = rng.Draws.Count;
        var stamp = state.GetTechniqueScheduler().CaptureStamp();
        flow.EnemyAct(rng);
        Assert.Equal(count, rng.Draws.Count);
        Assert.True(state.GetTechniqueScheduler().MatchesStamp(stamp));
        Assert.Equal(1000, state.ActivePlayerFighter.Hp);
        flow.EndBattle(BattleOutcome.Lost);
        Assert.Equal(BattleFlowPhase.Ended, flow.Phase);
        var replacement = BattleState.InitFighters(setup, 1, new ScriptRng());
        flow.Start(replacement);
        Assert.Null(flow.FinalNaturalPreparationFailure);
        Assert.NotEqual(BattleFlowPhase.Ended, flow.Phase);
    }

    [Fact]
    public void MagicCriticalZeroDivisorFailsClosedWithDiagnostic()
    {
        var stats = new BattleStats();
        stats.Resist[0] = 0;
        var error = Assert.Throws<InvalidOperationException>(() => CriticalHitRules.RollMagicCritical(new TechData { Element = 2, ElementPower = 40 }, stats, new BattleFighter(), 0));
        Assert.Contains("critical-magic-zero-divisor", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NaturalMissChargesBlastAfterMissPageUsingCalculatedDamage()
    {
        var attack = new BattleStats();
        attack.Stats[BattleStat.Attack] = 400;
        var defense = new BattleStats();
        defense.Stats[BattleStat.Defense] = 500;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 500, MaxHp = 500, Stats = defense, Blast = new BattleBlastConfiguration(99, 0, []) };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = attack, Techs = [440, 0, 0] };
        var rng = new ScriptRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.ActivePlayerFighter!.BlastGauge = 999;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 0, Power = 40, Effect = 1 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts()) { Confirm = () => false };
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        rng.Set(127, 63, 23);
        flow.EnemyAct(rng);
        Assert.False(Assert.Single(flow.PendingSequenceContext!.HitEvents).Landed);
        runner.Tick();
        Assert.Equal("missed", flow.ActionResult!.Page.Key);
        Assert.Equal(500, state.ActivePlayerFighter.Hp);
        Assert.Equal(999, state.ActivePlayerFighter.BlastGauge);
        runner.Confirm = () => null;
        for (int i = 0; i < 200 && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            runner.Tick();
        }

        Assert.Equal(500, state.ActivePlayerFighter.Hp);
        Assert.Equal(1000, state.ActivePlayerFighter.BlastGauge);
        Assert.Contains(state.GetTechniqueScheduler().CaptureStamp().Events, item => item is { Kind: BattleScheduledEventKind.BlastStart, Side: BattleSide.Player });
    }

    private static int Run(int effectPower)
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Attack] = 100;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = stats, Techs = [440, 0, 0] };
        var rng = new ScriptRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.AllowCritical = false;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Effect = BattleConst.TechEffectCritical, EffectPower = effectPower };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        rng.Set(0, 30, 63);
        flow.EnemyAct(rng);
        Assert.Null(flow.FinalNaturalPreparationFailure);
        var hit = Assert.Single(flow.PendingSequenceContext!.HitEvents);
        Assert.True(hit.Landed);
        Assert.Equal(effectPower == 64 ? 3 : 2, rng.Draws.Count);
        Assert.Equal(0, rng.Draws[0]);
        Assert.Equal(30, rng.Draws[1]);
        if (effectPower == 64)
        {
            Assert.Equal(63, rng.Draws[2]);
        }

        runner.Cancel();
        runner.Tick();
        Assert.Equal(1000000 - hit.Damage, state.ActivePlayerFighter!.Hp);
        Assert.Equal(effectPower == 64 ? 3 : 2, rng.Draws.Count);
        return hit.FormulaDamage;
    }

    private sealed class ScriptRng : IBattleRng
    {
        private readonly Queue<int> _values = new();

        public List<int> Draws { get; } = [];

        public void Set(params int[] values)
        {
            _values.Clear();
            Draws.Clear();
            foreach (int value in values)
            {
                _values.Enqueue(value);
            }
        }

        public int NextValue()
        {
            int value = _values.Count == 0 ? 0 : _values.Dequeue();
            Draws.Add(value);
            return value;
        }
    }

    private sealed class Scripts : IActionScriptProvider
    {
        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) =>
            new(scriptSelector, [new(BattleActionOpcode.End, [])]);
    }
}
