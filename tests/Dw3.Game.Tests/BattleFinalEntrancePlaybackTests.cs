using System.Reflection;
using Dw3Production;
using Dw3Production.Presentation;
using Dw3Production.Simulation;
using Xunit;
using BattleTextLine = Dw3Production.Conversion.BattleTextLine;

namespace Dw3.Game.Tests;

public sealed class BattleFinalEntrancePlaybackTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void PlaybackShowsSlotByIdentityThenCommitsOnlyOnCompletion(int slot)
    {
        var (flow, rng) = Pending(slot);
        BattleFighter outgoing = flow.State.Enemies[0]!;
        BattleFighter incoming = flow.State.Enemies[slot]!;
        var request = Assert.IsType<BattleFinalEntranceRequest>(flow.FinalEntrance);
        var stage = new Stage();
        var runner = new BattleFinalEntranceRunner(flow, rng, request, stage);
        Assert.Same(incoming, request.IncomingFighter);
        Assert.Equal(outgoing.Id, incoming.Id);
        Assert.NotEqual(outgoing.Hp, incoming.Hp);
        Assert.Equal(outgoing.Hp, Active(runner.Present(View(flow))).Hp);
        for (int i = 0; i < 1000 && !runner.Swapped; i++)
        {
            runner.Tick();
            Assert.False(runner.Completed);
            Assert.Same(outgoing, flow.State.Enemies[0]);
        }

        Assert.True(runner.Swapped);
        Assert.Equal(1, stage.Swaps);
        Assert.Equal(incoming.Hp, Active(runner.Present(View(flow))).Hp);
        Assert.Same(incoming, flow.State.Enemies[slot]);
        for (int i = 0; i < 1000 && !runner.Completed; i++)
        {
            runner.Tick();
        }

        Assert.True(runner.Completed);
        Assert.Same(incoming, flow.State.Enemies[0]);
        Assert.Null(flow.State.Enemies[slot]);
        Assert.Null(flow.FinalEntrance);
        runner.Tick();
        Assert.Equal(1, stage.Swaps);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CancelAfterSwapDoesNotAcknowledge(int slot)
    {
        var (flow, rng) = Pending(slot);
        var outgoing = flow.State.Enemies[0];
        var incoming = flow.State.Enemies[slot];
        var runner = new BattleFinalEntranceRunner(flow, rng, flow.FinalEntrance!, new Stage());
        for (int i = 0; i < 1000 && !runner.Swapped; i++)
        {
            runner.Tick();
        }

        Assert.True(runner.Swapped);
        runner.Cancel();
        for (int i = 0; i < 500; i++)
        {
            runner.Tick();
        }

        Assert.False(runner.Completed);
        Assert.Equal(outgoing!.Hp, Active(runner.Present(View(flow))).Hp);
        Assert.Same(outgoing, flow.State.Enemies[0]);
        Assert.Same(incoming, flow.State.Enemies[slot]);
        Assert.NotNull(flow.FinalEntrance);
    }

    [Fact]
    public void MissingPhysicalModelDoesNotAcknowledge()
    {
        var (flow, rng) = Pending(1);
        var runner = new BattleFinalEntranceRunner(flow, rng, flow.FinalEntrance!, new Stage { FailSwap = true });
        for (int i = 0; i < 500; i++)
        {
            runner.Tick();
        }

        Assert.Equal("missing model", runner.Failure);
        Assert.False(runner.Completed);
        Assert.Equal(0, flow.State.Enemies[0]!.Hp);
        Assert.Equal(80, flow.State.Enemies[1]!.Hp);
        Assert.NotNull(flow.FinalEntrance);
    }

    private static (BattleFlowController Flow, IBattleRng Rng) Pending(int slot)
    {
        var rng = new ConstantRng();
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = slot == 1 ? 20 : 80, Techs = [10, 11, 12] };
        setup.Enemies[slot] = new BattleEnemy { Fighter = 2, Hp = slot == 1 ? 80 : 70 };
        BattleState state = BattleState.InitFighters(setup, 1, rng);
        state.Kind = slot == 1 ? 4 : 5;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(state)!;
        if (slot == 2)
        {
            scheduler.EnqueueTurn(BattleSide.Enemy, 0);
        }

        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [443] = new() { Id = 443 } } };
        flow.Start(state);
        if (slot == 1)
        {
            Assert.True(state.TryImmediateKnockOut(BattleSide.Player, 127, rng));
            flow.CompleteActionSequence();
            Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.KnockoutMessage, rng));
        }
        else
        {
            flow.EnemyAct(rng);
            Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.OneHpAnnouncement, rng));
            Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.OneHpScript, rng));
            Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.OneHpDamage, rng));
        }

        return (flow, rng);
    }

    private static BattleView View(BattleFlowController flow) => new(
        flow.Phase,
        flow.Outcome,
        BattleViewBuilder.BuildFighters(flow.State.Players, flow.State.ActivePlayer, _ => BattleTextLine.Missing),
        BattleViewBuilder.BuildFighters(flow.State.Enemies, flow.State.ActiveEnemy, _ => BattleTextLine.Missing),
        string.Empty,
        null);

    private static BattleFighterView Active(BattleView view) => Assert.Single(view.Enemies, fighter => fighter.Active);

    private sealed class ConstantRng : IBattleRng
    {
        public int NextValue() => 0;
    }

    private sealed class Stage : IBattleEntranceStage
    {
        public int Swaps { get; private set; }

        public bool FailSwap { get; init; }

        public void MoveCameraToFighter(bool enemy, int viewIndex, int frames)
        {
        }

        public void MoveCameraToEnemyView(int frames)
        {
        }

        public void BeginEntranceCue()
        {
        }

        public void SetOpponentVisible(bool visible)
        {
        }

        public void SwapInModel(int motion)
        {
            if (FailSwap)
            {
                throw new InvalidOperationException("missing model");
            }

            Swaps++;
        }

        public void SetEnteringIdle(int idleMotion)
        {
        }

        public void PrepareEntranceExtras(BattleEntranceExtras extras)
        {
        }

        public void ApplyEntranceExtras(BattleEntranceExtras extras)
        {
        }

        public void PresentFlash(int level)
        {
        }
    }
}
