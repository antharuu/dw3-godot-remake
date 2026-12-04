using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;
using IActionScriptProvider = Dw3Production.Conversion.IActionScriptProvider;

namespace Dw3.Game.Tests;

public sealed class BattleFinalCopiedKnockOutTests
{
    [Fact]
    public void SuccessfulCopiedKnockOutIsFrozenAndReplacesDamageAfterPlayback()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, Techs = [440, 0, 0] };
        var rng = new TestRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 127 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        Assert.Null(flow.FinalNaturalPreparationFailure);
        var hit = Assert.Single(flow.PendingSequenceContext!.HitEvents);
        Assert.True(hit.Landed && hit.KnockOutApplied && hit.TargetDefeated);
        Assert.Empty(BattleActionResultPages.Build(flow.PendingSequenceContext));
        Assert.Equal(0, hit.Damage);
        Assert.Equal(1000000, state.ActivePlayerFighter!.Hp);
        int before = rng.Count;
        runner.Tick();
        Assert.Null(runner.Failure);
        Assert.Equal(0, state.Players[0]!.Hp);
        Assert.Equal(before, rng.Count);
        Assert.True(Assert.Single(state.LastHitEvents).KnockOutApplied);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedKnockOutOrMissKeepsOrdinaryResultPage(bool landed)
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, Techs = [440, 0, 0] };
        var rng = new TestRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = landed ? 128 : 0, Power = 40, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 0 };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        rng.Value = 127;
        flow.EnemyAct(rng);
        var context = flow.PendingSequenceContext!;
        var hit = Assert.Single(context.HitEvents);
        Assert.Equal(landed, hit.Landed);
        Assert.False(hit.KnockOutApplied);
        Assert.Equal(landed ? "damage" : "missed", Assert.Single(BattleActionResultPages.Build(context)).Key);
        runner.Tick();
        Assert.Equal(1000000 - hit.Damage, state.Players[0]!.Hp);
    }

    [Fact]
    public void CopiedKnockOutResistanceCanRejectMarkerWithoutSuppressingDamage()
    {
        var defense = new BattleStats();
        defense.Resist[Resist.KnockOut] = 1000;
        defense.Resist[6] = 1000;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000, Stats = defense };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, Techs = [440, 0, 0] };
        var rng = new TestRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        var tech = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 127 };
        state.FinalCopiedTechnique = tech;
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } } };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        rng.Value = 127;
        flow.EnemyAct(rng);
        var hit = Assert.Single(flow.PendingSequenceContext!.HitEvents);
        Assert.True(hit.Landed);
        Assert.False(hit.KnockOutApplied);
        runner.Tick();
        Assert.Equal(1000000 - hit.Damage, state.Players[0]!.Hp);
    }

    [Fact]
    public void CopiedKnockOutRetainsNinetyNineEventsAndCannotCommitTwice()
    {
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000000, MaxHp = 1000000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, Techs = [440, 0, 0] };
        var rng = new TestRng();
        var state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = 6;
        var queue = state.GetTechniqueScheduler();
        for (int slot = 0; slot < 99; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, slot, 100000 + slot);
        }

        var token = queue.ReserveFinalReactionSlot();
        Assert.NotNull(token);
        var tech = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40, Effect = BattleTechniqueEffect.KnockOut, EffectChance = 127 };
        var prepared = new BattlePreparedFinalHit(state, tech, rng, reservation: token);
        Assert.True(prepared.Hit.KnockOutApplied);
        var before = queue.CaptureStamp();
        int draws = rng.Count;
        Assert.True(prepared.Commit(state));
        Assert.True(prepared.Commit(state));
        Assert.Equal(draws, rng.Count);
        Assert.Equal(0, state.Players[0]!.Hp);
        var after = queue.CaptureStamp();
        Assert.Equal(100, after.Count);
        Assert.Equal(BattleScheduledEventKind.KnockOut, after.Events[99]!.Value.Kind);
        for (int slot = 0; slot < 99; slot++)
        {
            Assert.Equal(before.Events[slot]!.Value with { Delay = before.Events[slot]!.Value.Delay + 2 }, after.Events[slot]);
            Assert.Equal(before.Generations[slot], after.Generations[slot]);
        }
    }

    private sealed class TestRng : IBattleRng
    {
        public int Count { get; private set; }

        public int Value { get; set; }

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
