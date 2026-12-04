using Dw3Production.Simulation;
using Xunit;
using FinalVisualMapping = Dw3Production.Conversion.FinalVisualMapping;
using FinalVisualMappings = Dw3Production.Conversion.FinalVisualMappings;

namespace Dw3.Game.Tests;

public sealed class BattleFinalEncounterTests
{
    [Theory]
    [InlineData(0x144, 0, 4)]
    [InlineData(0x144, 7, 4)]
    [InlineData(0x145, 4, 0)]
    public void InitFighters_FinalBattleModeIsSelectedByBattleIdNotEncounterKind(int battle, int encounterKind, int expectedMode)
    {
        var setup = new BattleSetup { Battle = battle, EncounterKind = encounterKind };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100, Mp = 20, MaxMp = 20 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 100, Mp = 20 };

        BattleState state = BattleState.InitFighters(setup, 1, new ConstantRng());

        Assert.Equal(encounterKind, state.EncounterKind);
        Assert.Equal(expectedMode, state.Kind);
    }

    [Fact]
    public void FinalEntrance_ExposesIncomingSlotToHostBeforeRosterMutation()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 20 };
        setup.Enemies[1] = new BattleEnemy { Fighter = 2, Hp = 80 };
        BattleState state = BattleState.InitFighters(setup, 1, new ConstantRng());
        state.Kind = 4;
        var flow = new BattleFlowController();
        flow.Start(state);
        Assert.True(state.TryImmediateKnockOut(BattleSide.Player, 127, new ConstantRng()));
        flow.CompleteActionSequence();
        Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.KnockoutMessage, new ConstantRng()));

        var property = typeof(BattleFlowController).GetProperty("FinalEntrance");
        Assert.NotNull(property);
        object? request = property.GetValue(flow);
        Assert.NotNull(request);
        Assert.Equal(1, request.GetType().GetProperty("IncomingSlot")!.GetValue(request));
        Assert.Equal(0, state.Enemies[0]!.Hp);
        Assert.Equal(80, state.Enemies[1]!.Hp);
    }

    [Fact]
    public void FinalFirst_EnemyKnockoutTransitionsToSecondWithoutPrematureVictory()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100, Mp = 20, MaxMp = 20 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 100, Mp = 20 };
        setup.Enemies[1] = new BattleEnemy { Fighter = 3, Hp = 100, Mp = 20 };
        setup.Enemies[2] = new BattleEnemy { Fighter = 4, Hp = 100, Mp = 20 };
        BattleState state = BattleState.InitFighters(setup, 1, new ConstantRng());
        state.Kind = 4;
        Assert.True(state.TryImmediateKnockOut(BattleSide.Player, 127, new ConstantRng()));
        var transition = new BattleFinalTransition(state);
        Assert.True(transition.BeginSecond());
        Assert.Equal(5, state.Kind);
        Assert.Equal(2, state.ActiveEnemyFighter?.Id);
        Assert.Equal(3, state.Enemies[1]?.Id);
        Assert.Equal(BattleOutcome.None, state.Outcome);
        Assert.True(transition.CompleteSecond());
        Assert.Equal(5, state.Kind);
        Assert.Equal(BattleOutcome.None, state.Outcome);
        Assert.Equal(3, state.ActiveEnemyFighter?.Id);
        Assert.Equal(0, state.ActiveEnemy);
        Assert.Null(state.Enemies[1]);
        Assert.Equal(4, state.Enemies[2]?.Id);
        Assert.Equal(BattleSide.Enemy, state.NextActor);
    }

    [Fact]
    public void FinalFirst_EnemyTurnBoundaryDispatchesSelectedSpecialKnockout()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 20 };
        setup.Enemies[1] = new BattleEnemy { Fighter = 3, Hp = 80 };
        BattleState state = BattleState.InitFighters(setup, 1, new ConstantRng());
        state.Kind = 4;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController();
        flow.Start(state);
        Assert.Equal(BattleFlowPhase.EnemyTurn, flow.Phase);
        Assert.True(state.TryImmediateKnockOut(BattleSide.Player, 127, new ConstantRng()));

        flow.EnemyAct(new ConstantRng());

        Assert.Equal(BattleFlowPhase.FinalTransition, flow.Phase);
        Assert.Equal(BattleFinalPresentation.KnockoutMessage, flow.FinalPresentation);
        Assert.Equal(BattleOutcome.None, flow.Outcome);
    }

    [Fact]
    public void FinalFirst_FlowWaitsForSpecialMessageAndEntranceBeforeEnemyTurn()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 20 };
        setup.Enemies[1] = new BattleEnemy { Fighter = 2, Hp = 80 };
        setup.Enemies[2] = new BattleEnemy { Fighter = 4, Hp = 90 };
        BattleState state = BattleState.InitFighters(setup, 1, new ConstantRng());
        state.Kind = 4;
        var flow = new BattleFlowController();
        flow.Start(state);
        Assert.True(state.TryImmediateKnockOut(BattleSide.Player, 127, new ConstantRng()));

        flow.CompleteActionSequence();
        Assert.Equal(BattleFinalPresentation.KnockoutMessage, flow.FinalPresentation);
        Assert.Equal(4, state.Kind);
        Assert.Equal(0, state.Enemies[0]?.Hp);
        Assert.True(flow.AcknowledgeFinalPresentation(flow.FinalPresentation, new ConstantRng()));
        Assert.Equal(BattleFinalPresentation.SecondEntrance, flow.FinalPresentation);
        flow.CompleteActionSequence();
        Assert.Equal(BattleFinalPresentation.SecondEntrance, flow.FinalPresentation);
        Assert.Equal(BattleFlowPhase.FinalTransition, flow.Phase);
        Assert.Equal(5, state.Kind);
        Assert.Equal(0, state.Enemies[0]?.Hp);
        Assert.Equal(80, state.Enemies[1]?.Hp);
        Assert.True(flow.AcknowledgeFinalPresentation(flow.FinalPresentation, new ConstantRng()));
        Assert.Equal(BattleFinalPresentation.None, flow.FinalPresentation);
        Assert.Equal(80, state.ActiveEnemyFighter?.Hp);
        Assert.Equal(BattleSide.Enemy, state.NextActor);
        Assert.Equal(BattleOutcome.None, flow.Outcome);
    }

    [Fact]
    public void FinalSecond_FlowOrdersMessageScriptDamageAndLastEntrance()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 80, Techs = [10, 11, 12] };
        setup.Enemies[2] = new BattleEnemy { Fighter = 2, Hp = 70 };
        BattleState state = BattleState.InitFighters(setup, 1, new ConstantRng());
        state.Kind = 5;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController { Techs = new Dictionary<int, TechData> { [443] = new() { Id = 443 } } };
        flow.Start(state);
        var rng = new ConstantRng();

        flow.EnemyAct(rng);
        Assert.Equal(BattleFinalPresentation.OneHpAnnouncement, flow.FinalPresentation);
        Assert.Equal(100, state.ActivePlayerFighter?.Hp);
        Assert.True(flow.AcknowledgeFinalPresentation(flow.FinalPresentation, rng));
        Assert.Equal(BattleFinalPresentation.OneHpScript, flow.FinalPresentation);
        Assert.Equal(100, state.ActivePlayerFighter?.Hp);
        Assert.False(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.OneHpDamage, rng));
        Assert.Equal(100, state.ActivePlayerFighter?.Hp);
        Assert.True(flow.AcknowledgeFinalPresentation(flow.FinalPresentation, rng));
        Assert.Equal(BattleFinalPresentation.OneHpDamage, flow.FinalPresentation);
        Assert.Equal(1, state.ActivePlayerFighter?.Hp);
        Assert.True(flow.AcknowledgeFinalPresentation(flow.FinalPresentation, rng));
        Assert.Equal(BattleFinalPresentation.LastEntrance, flow.FinalPresentation);
        Assert.Equal(6, state.Kind);
        Assert.Equal(80, state.ActiveEnemyFighter?.Hp);
        Assert.True(flow.AcknowledgeFinalPresentation(flow.FinalPresentation, rng));
        Assert.Equal(70, state.ActiveEnemyFighter?.Hp);
        Assert.Equal(BattleOutcome.None, flow.Outcome);
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(5, false)]
    [InlineData(12, false)]
    public void RecordedTechniqueRequiresAnnouncementAfterLastEntrance(int script, bool announced)
    {
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 80, Techs = [10, 11, 12] };
        setup.Enemies[2] = new BattleEnemy { Fighter = 3, Hp = 70 };
        var state = BattleState.InitFighters(setup, 1, new ConstantRng());
        state.Kind = 4;
        var recorded = new TechData { Id = 123, Script = script, Icon = BattleConst.TechPhysical, Effect = 2 };
        var flow = new BattleFlowController
        {
            Techs = new Dictionary<int, TechData> { [443] = new() { Id = 443 }, [123] = recorded },
            FinalVisuals = new FinalVisualMappings(new Dictionary<int, FinalVisualMapping>(), new Dictionary<int, FinalVisualMapping>()),
        };
        flow.Start(state);
        var context = ActionSequenceContext.TryCapture(BattleSide.Player, recorded, 1, 2, []);
        Assert.NotNull(context);
        flow.RecordFinalTechniqueStarted(context);
        Assert.Equal(announced ? 123 : 0, flow.FinalRecordedTechniqueId);
        state.Kind = 5;
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var rng = new ConstantRng();
        flow.EnemyAct(rng);
        Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.OneHpAnnouncement, rng));
        Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.OneHpScript, rng));
        Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.OneHpDamage, rng));
        Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.LastEntrance, rng));
        if (!announced)
        {
            Assert.Equal(BattleFinalPresentation.None, flow.FinalPresentation);
            Assert.Equal(0, Assert.IsType<TechData>(flow.FinalCopiedTechnique).Effect);
            return;
        }

        Assert.Equal("CopyAnnouncement", flow.FinalPresentation.ToString());
        Assert.Equal(BattleFlowPhase.FinalTransition, flow.Phase);
        Assert.False(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.LastEntrance, rng));
        Assert.Equal(BattleFinalPresentation.CopyAnnouncement, flow.FinalPresentation);
        Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.CopyAnnouncement, rng));
        Assert.Equal(BattleFinalPresentation.None, flow.FinalPresentation);
        Assert.False(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.CopyAnnouncement, rng));
    }

    [Theory]
    [InlineData("base")]
    [InlineData("recorded")]
    [InlineData("mapping")]
    public void MissingCopyResourceDoesNotAcknowledgeEntrance(string missing)
    {
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 80, Techs = [10, 11, 12] };
        setup.Enemies[2] = new BattleEnemy { Fighter = 3, Hp = 70 };
        var state = BattleState.InitFighters(setup, 1, new ConstantRng());
        state.Kind = 4;
        var recorded = new TechData { Id = 123, Script = 6, Icon = BattleConst.TechPhysical, Effect = 2 };
        var catalog = new Dictionary<int, TechData> { [443] = new() { Id = 443 }, [123] = recorded };
        if (missing == "base")
        {
            catalog.Remove(443);
        }

        if (missing == "recorded")
        {
            catalog.Remove(123);
        }

        var flow = new BattleFlowController
        {
            Techs = catalog,
            FinalVisuals = missing == "mapping" ? null : new FinalVisualMappings(new Dictionary<int, FinalVisualMapping>(), new Dictionary<int, FinalVisualMapping>()),
        };
        flow.Start(state);
        flow.RecordFinalTechniqueStarted(ActionSequenceContext.TryCapture(BattleSide.Player, recorded, 1, 2, [])!);
        state.Kind = 5;
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var rng = new ConstantRng();
        flow.EnemyAct(rng);
        Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.OneHpAnnouncement, rng));
        Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.OneHpScript, rng));
        Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.OneHpDamage, rng));
        BattleFighter outgoing = state.Enemies[0]!;
        BattleFighter incoming = state.Enemies[2]!;
        Assert.False(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.LastEntrance, rng));
        Assert.Equal(BattleFinalPresentation.LastEntrance, flow.FinalPresentation);
        Assert.Same(outgoing, state.Enemies[0]);
        Assert.Same(incoming, state.Enemies[2]);
        Assert.Null(flow.FinalCopiedTechnique);
    }

    [Fact]
    public void FinalLastFlowExposesCopiedTechniqueAfterEntrance()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 80, Techs = [10, 11, 12] };
        setup.Enemies[2] = new BattleEnemy { Fighter = 3, Hp = 70 };
        BattleState state = BattleState.InitFighters(setup, 1, new ConstantRng());
        state.Kind = 5;
        state.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        var flow = new BattleFlowController
        {
            Techs = new Dictionary<int, TechData>
            {
                [443] = new TechData { Id = 443, Power = 17, Script = 6 },
                [440] = new TechData { Id = 440, Power = 99 },
            },
        };
        flow.Start(state);
        var rng = new ConstantRng();
        flow.EnemyAct(rng);
        Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.OneHpAnnouncement, rng));
        Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.OneHpScript, rng));
        Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.OneHpDamage, rng));
        Assert.Equal(BattleFinalPresentation.LastEntrance, flow.FinalPresentation);
        Assert.True(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.LastEntrance, rng));
        var property = typeof(BattleFlowController).GetProperty("FinalCopiedTechnique");
        Assert.NotNull(property);
        var copied = Assert.IsType<TechData>(property.GetValue(flow));
        Assert.Equal(440, copied.Id);
        Assert.Equal(17, copied.Power);
        Assert.NotSame(flow.Techs[443], copied);
        Assert.Equal(99, flow.Techs[440].Power);
        var resolver = typeof(BattleFlowController).GetMethod("ResolveEnemyTech", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(resolver);
        var resolved = resolver.Invoke(flow, [new EnemyDecision(EnemyActionKind.Technique1, 440, -1)]);
        Assert.Same(copied, resolved);
    }

    [Fact]
    public void FinalLast_EntranceAcknowledgementMovesThirdFighterOnlyAfterPriorityEvent()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 80 };
        setup.Enemies[2] = new BattleEnemy { Fighter = 2, Hp = 70 };
        BattleState state = BattleState.InitFighters(setup, 1, new ConstantRng());
        state.Kind = 5;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueuePriority(BattleScheduledEventKind.FinalLastEntrance, BattleSide.Enemy, 1);
        var transition = new BattleFinalTransition(state);

        Assert.False(transition.CompleteLast());
        Assert.True(transition.BeginLast());
        Assert.Equal(6, state.Kind);
        Assert.Equal(80, state.ActiveEnemyFighter?.Hp);
        Assert.Equal(70, state.Enemies[2]?.Hp);
        Assert.True(transition.CompleteLast());
        Assert.Equal(70, state.ActiveEnemyFighter?.Hp);
        Assert.Null(state.Enemies[2]);
        Assert.False(transition.CompleteLast());
        Assert.Equal(BattleOutcome.None, state.Outcome);
    }

    [Fact]
    public void FinalSecond_PriorityEventPreventsSpecialTurnFromStarting()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 80 };
        BattleState state = BattleState.InitFighters(setup, 1, new ConstantRng());
        state.Kind = 5;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Enemy, 0);
        scheduler.EnqueuePriority(BattleScheduledEventKind.Interrupt, BattleSide.Player, 1);
        var transition = new BattleFinalTransition(state);

        Assert.False(transition.BeginOneHpTurn());
        Assert.Equal(100, state.ActivePlayerFighter?.Hp);
        Assert.Equal(BattleScheduledEventKind.Interrupt, scheduler.NextKind);
    }

    [Fact]
    public void FinalSecond_OneHpWaitsForScriptAndMessageAcknowledgements()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 80, Techs = [10, 11, 12] };
        BattleState state = BattleState.InitFighters(setup, 1, new ConstantRng());
        state.Kind = 5;
        var scheduler = (BattleTurnScheduler)typeof(BattleState).GetField("_turnScheduler", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(state)!;
        scheduler.EnqueueTurn(BattleSide.Enemy, 0);
        var transition = new BattleFinalTransition(state);

        Assert.True(transition.BeginOneHpTurn());
        Assert.Equal(11, transition.OneHpTechniqueId);
        Assert.Equal(100, state.ActivePlayerFighter?.Hp);
        Assert.False(transition.CompleteOneHpMessage(new ConstantRng()));
        Assert.Equal(100, state.ActivePlayerFighter?.Hp);
        Assert.True(transition.CompleteOneHpScript());
        Assert.Equal(1, state.ActivePlayerFighter?.Hp);
        Assert.True(transition.CompleteOneHpMessage(new ConstantRng()));
        Assert.Equal(BattleScheduledEventKind.FinalLastEntrance, scheduler.NextKind);
        Assert.Equal(BattleOutcome.None, state.Outcome);
    }

    [Fact]
    public void FinalFirst_EntranceRequiresExplicitCompletionEvenWhenIdsMatch()
    {
        var setup = new BattleSetup();
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100 };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 20 };
        setup.Enemies[1] = new BattleEnemy { Fighter = 2, Hp = 80 };
        BattleState state = BattleState.InitFighters(setup, 1, new ConstantRng());
        state.Kind = 4;
        Assert.True(state.TryImmediateKnockOut(BattleSide.Player, 127, new ConstantRng()));
        var transition = new BattleFinalTransition(state);
        Assert.False(transition.CompleteSecond());
        Assert.True(transition.BeginSecond());
        Assert.Equal(0, state.Enemies[0]?.Hp);
        Assert.Equal(80, state.Enemies[1]?.Hp);
        Assert.False(transition.BeginSecond());
        Assert.Equal(0, state.Enemies[0]?.Hp);
        Assert.True(transition.CompleteSecond());
        Assert.Equal(80, state.ActiveEnemyFighter?.Hp);
        Assert.False(transition.CompleteSecond());
    }

    [Theory]
    [InlineData(BattleSide.Player, BattleSide.Enemy, true)]
    [InlineData(BattleSide.Enemy, BattleSide.Player, false)]
    public void FinalFirst_KnockoutDispatchUsesVictimSideNotNextTurn(BattleSide victimSide, BattleSide nextTurn, bool expectedConsumed)
    {
        var state = new BattleState { Kind = 4 };
        state.Players[0] = new BattleFighter { Id = 1, Hp = victimSide == BattleSide.Player ? 0 : 100 };
        state.Enemies[0] = new BattleFighter { Id = 2, Hp = victimSide == BattleSide.Enemy ? 0 : 100 };
        var scheduler = new BattleTurnScheduler();
        scheduler.EnqueueTurn(nextTurn, 5);
        scheduler.EnqueuePriority(BattleScheduledEventKind.KnockOut, victimSide, 1, 0);
        var coordinator = new BattleAutoRecoveryCoordinator(state, scheduler);
        var method = typeof(BattleAutoRecoveryCoordinator).GetMethod("ProcessPendingKnockout", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(method);

        Assert.Equal(expectedConsumed, Assert.IsType<bool>(method.Invoke(coordinator, null)));
    }

    private sealed class ConstantRng : IBattleRng
    {
        public int NextValue() => 0;
    }
}
