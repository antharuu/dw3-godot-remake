using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Simulation;
using Xunit;

namespace Dw3.Game.Tests;

public sealed class BattleFinalNaturalOwnershipTests
{
    [Fact]
    public void CompetingOwnerLeavesTurnAndRngUntouchedUntilReleased()
    {
        var state = NewState();
        var queue = state.GetTechniqueScheduler();
        var owner = queue.ReserveFinalReactionSlot()!;
        var before = queue.CaptureStamp();
        var rng = new CountingRng();
        var flow = new BattleFlowController { Techs = state.Techs };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        flow.EnemyAct(rng);
        Assert.Equal(BattleFlowPhase.EnemyTurn, flow.Phase);
        Assert.Null(flow.PendingSequenceContext);
        Assert.Equal(0, rng.Draws);
        Assert.True(queue.MatchesStamp(before));
        queue.EndFinalCommit(owner);
        flow.EnemyAct(rng);
        Assert.Equal(BattleFlowPhase.ActionSequence, flow.Phase);
        Assert.NotNull(flow.PendingSequenceContext);
        Assert.True(rng.Draws > 0);
    }

    [Fact]
    public void ThrowingNaturalRngReleasesOwnerButRetainsCommittedTurnBoundary()
    {
        var state = NewState();
        var queue = state.GetTechniqueScheduler();
        object initial = queue.ReserveFinalReactionSlot()!;
        queue.EndFinalCommit(initial);
        var before = queue.CaptureStamp();
        Assert.Throws<InvalidOperationException>(() => BattleFinalNaturalAction.TryStart(state, new ThrowRng(), out _, out _));
        object? owner = queue.ReserveFinalReactionSlot();
        Assert.NotNull(owner);
        queue.EndFinalCommit(owner);

        // The turn was consumed and rearmed before the hit roll; this is not rollback.
        Assert.False(queue.MatchesStamp(before));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void NaturalPreparationFailurePausesWithoutRepeatingRngOrTurn(int failureAt)
    {
        var state = NewState();
        state.AllowCritical = true;
        var flow = new BattleFlowController { Techs = state.Techs };
        flow.Start(state);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        var rng = new CountingThrowRng(failureAt);
        Assert.Null(Record.Exception(() => flow.EnemyAct(rng)));
        var failureProperty = typeof(BattleFlowController).GetProperty("FinalNaturalPreparationFailure");
        Assert.NotNull(failureProperty);
        Assert.NotNull(failureProperty.GetValue(flow));
        var after = state.GetTechniqueScheduler().CaptureStamp();
        int draws = rng.Draws;
        Assert.True(draws > 0);
        Assert.Null(Record.Exception(() => flow.EnemyAct(rng)));
        Assert.Equal(draws, rng.Draws);
        Assert.True(state.GetTechniqueScheduler().MatchesStamp(after));
        Assert.Equal(BattleOutcome.None, state.Outcome);
        flow.Start(state);
        Assert.NotNull(failureProperty.GetValue(flow));
        flow.EnemyAct(rng);
        Assert.Equal(draws, rng.Draws);
        Assert.True(state.GetTechniqueScheduler().MatchesStamp(after));
    }

    [Fact]
    public void DueRecoveryRngFailurePausesWithoutRepeatingEvent()
    {
        var state = NewState();
        var queue = state.GetTechniqueScheduler();
        var flow = new BattleFlowController { Techs = state.Techs };
        flow.Start(state);
        queue.EnqueueTurn(BattleSide.Enemy, 1001);
        queue.EnqueueAutoRecovery(BattleSide.Player, 0);
        var runner = new BattleSequenceRunner(flow, new Scripts());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        var rng = new CountingThrowRng(1);
        Assert.Null(Record.Exception(() => flow.EnemyAct(rng)));
        Assert.NotNull(flow.FinalNaturalPreparationFailure);
        var after = queue.CaptureStamp();
        int hp = state.ActivePlayerFighter!.Hp;
        Assert.Null(Record.Exception(() => flow.EnemyAct(rng)));
        Assert.Equal(1, rng.Draws);
        Assert.Equal(hp, state.ActivePlayerFighter.Hp);
        Assert.True(queue.MatchesStamp(after));
        Assert.Equal(BattleOutcome.None, state.Outcome);
    }

    private static BattleState NewState()
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Speed] = 100;
        stats.Stats[BattleStat.Attack] = 100;
        var setup = new BattleSetup { Battle = 0x144 };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 1000, MaxHp = 1000 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = stats, Techs = [440, 0, 0] };
        var state = BattleState.InitFighters(setup, 1, new CountingRng());
        state.Kind = 6;
        state.FinalCopiedTechnique = new TechData { Id = 440, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = 128, Power = 40 };
        state.Techs = new Dictionary<int, TechData> { [440] = new() { Id = 440 } };
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Player, 100000);
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        return state;
    }

    private sealed class Scripts : Dw3Production.Conversion.IActionScriptProvider
    {
        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) => new(scriptSelector, [new(BattleActionOpcode.End, [])]);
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

    private sealed class CountingThrowRng(int failureAt) : IBattleRng
    {
        public int Draws { get; private set; }

        public int NextValue()
        {
            Draws++;
            if (Draws == failureAt)
            {
                throw new InvalidOperationException("synthetic RNG failure");
            }

            return 0;
        }
    }

    private sealed class ThrowRng : IBattleRng
    {
        public int NextValue() => throw new InvalidOperationException("synthetic RNG failure");
    }
}
