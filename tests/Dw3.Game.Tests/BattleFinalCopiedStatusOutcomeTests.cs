using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalCopiedStatusOutcomeTests
{
    [Theory]
    [InlineData(BattleTechniqueEffect.Poison, FighterFlags.Poisoned, 0)]
    [InlineData(BattleTechniqueEffect.Confusion, FighterFlags.Confused, 0)]
    [InlineData(BattleTechniqueEffect.Sleep, FighterFlags.Asleep, 0)]
    [InlineData(BattleTechniqueEffect.Poison, FighterFlags.Poisoned, 1)]
    [InlineData(BattleTechniqueEffect.Confusion, FighterFlags.Confused, 1)]
    [InlineData(BattleTechniqueEffect.Sleep, FighterFlags.Asleep, 1)]
    [InlineData(BattleTechniqueEffect.Poison, FighterFlags.Poisoned, 2)]
    [InlineData(BattleTechniqueEffect.Confusion, FighterFlags.Confused, 2)]
    [InlineData(BattleTechniqueEffect.Sleep, FighterFlags.Asleep, 2)]
    public void CopiedStatusDoesNotApplyOnMissKoOrFailedRoll(int effect, int flag, int mode)
    {
        var attack = new BattleStats();
        attack.Stats[BattleStat.Attack] = 100;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = mode == 1 ? 1 : 1000000, MaxHp = 1000000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = attack, Techs = [440, 0, 0] };
        var rng = new TestRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = mode == 0 ? 0 : 128, Power = mode == 1 ? 40 : 0, Effect = effect, EffectChance = mode == 2 ? 0 : 127, EffectPower = 40 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        rng.Value = mode == 1 ? 0 : 127;
        flow.EnemyAct(rng);
        Assert.Null(flow.FinalNaturalPreparationFailure);
        var hit = Assert.Single(flow.PendingSequenceContext!.HitEvents);
        Assert.Equal(mode != 0, hit.Landed);
        Assert.Equal(mode == 1, hit.TargetDefeated);
        if (mode == 2)
        {
            Assert.Equal(0, hit.StatusStrength);
        }

        int draws = rng.Count;
        runner.Tick();
        Assert.Null(runner.Failure);
        Assert.Equal(0, state.ActivePlayerFighter!.Flags & flag);
        Assert.Equal(draws, rng.Count);
    }

    private sealed class TestRng : IBattleRng
    {
        public int Value { get; set; }

        public int Count { get; private set; }

        public int NextValue()
        {
            Count++;
            return Value;
        }
    }

    private sealed class Scripts : IActionScriptProvider
    {
        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) =>
            new(scriptSelector, [new(BattleActionOpcode.End, [])]);
    }
}
