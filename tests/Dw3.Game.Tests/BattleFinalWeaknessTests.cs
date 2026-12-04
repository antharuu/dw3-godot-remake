using Dw3.Data.Battle;
using Dw3Production;
using Dw3Production.Conversion;
using Dw3Production.Simulation;
using Xunit;
using BattleEnemy = Dw3Production.Simulation.BattleEnemy;
using TechData = Dw3Production.Simulation.TechData;

namespace Dw3.Game.Tests;

public sealed class BattleFinalWeaknessTests
{
    [Theory]
    [InlineData(6, true)]
    [InlineData(0, false)]
    public void ThirdPositiveActionWeakensOnlyLastFinalEnemy(int kind, bool expected)
    {
        var flow = Create(kind);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        Assert.Equal(expected, Weak(flow));
        Assert.Equal(expected ? -10 : 0, flow.State.ActiveEnemyFighter!.Boosts[1]);
        Assert.Equal(expected ? -15 : 0, flow.State.ActiveEnemyFighter.Boosts[3]);
    }

    [Fact]
    public void EnemyRetainsIndependentUnscaledReferenceStats()
    {
        var source = new BattleStats();
        source.Stats[BattleStat.Defense] = 51;
        source.Stats[BattleStat.Spirit] = 73;
        var fighter = BattleFighter.FromEnemy(new BattleEnemy { Fighter = 467, Hp = 100, Strength = 32, BaseStats = source });
        var property = typeof(BattleFighter).GetProperty("SourceEnemyStats");
        Assert.NotNull(property);
        var stats = Assert.IsAssignableFrom<IReadOnlyList<int>>(property.GetValue(fighter));
        source.Stats[BattleStat.Defense] = 1;
        Assert.Equal(51, stats[BattleStat.Defense]);
        Assert.Equal(73, stats[BattleStat.Spirit]);
        Assert.NotEqual(stats[BattleStat.Defense], fighter.Stats.Stats[BattleStat.Defense]);
    }

    [Fact]
    public void WeaknessUsesUnscaledFinalFighterTableStatsRatherThanActiveFighterStats()
    {
        var flow = Create(6);
        var original = new BattleStats();
        original.Stats[BattleStat.Defense] = 51;
        original.Stats[BattleStat.Spirit] = 73;
        flow.State.Enemies[2] = BattleFighter.FromEnemy(new BattleEnemy { Fighter = 467, Hp = 100, Strength = 32, BaseStats = original });
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        Assert.True(Weak(flow));
        Assert.Equal(-26, flow.State.ActiveEnemyFighter!.Boosts[1]);
        Assert.Equal(-37, flow.State.ActiveEnemyFighter.Boosts[3]);
    }

    [Fact]
    public void EnemyTurnIsSkippedWhileWeaknessExpiryRemainsQueued()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.ActiveEnemyFighter!.Actions = [new BattleTableAction(4, 0, 0)];
        flow.State.GetTechniqueScheduler().EnqueueTurn(BattleSide.Enemy, 0);
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        Assert.Equal(BattleFlowPhase.EnemyTurn, flow.Phase);
        int hp = flow.State.ActivePlayerFighter!.Hp;
        flow.EnemyAct(new ConstantRng(0));
        Assert.Equal(hp, flow.State.ActivePlayerFighter.Hp);
        Assert.True(Weak(flow));
        Assert.Equal(BattleFlowPhase.PlayerCommand, flow.Phase);
    }

    [Fact]
    public void RestorationWaitsForAnnouncementBeforeAttackResolution()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Mp = 40, Accuracy = 128, Power = 100, Icon = BattleConst.TechPhysical, Script = 6 },
        };
        int hp = flow.State.ActivePlayerFighter!.Hp;
        flow.State.ActiveEnemyFighter.Mp = 0;
        int mp = flow.State.ActiveEnemyFighter.Mp;
        flow.EnemyAct(new ConstantRng(0));
        Assert.Equal(BattleFlowPhase.FinalTransition, flow.Phase);
        Assert.Equal("RestorationAnnouncement", flow.FinalPresentation.ToString());
        Assert.Equal(hp, flow.State.ActivePlayerFighter.Hp);
        Assert.False(Weak(flow));
        int enemyDelay = flow.State.NextEnemyTurn;
        int eventCount = flow.State.GetTechniqueScheduler().Count;
        int enemyTurns = flow.State.ActiveEnemyFighter.Turns;
        var actionRng = new CountingRng();
        Assert.True(AcknowledgeRestoration(flow, actionRng));
        Assert.Equal(hp, flow.State.ActivePlayerFighter.Hp);
        Assert.True(actionRng.Draws > 0);
        Assert.Equal(enemyTurns, flow.State.ActiveEnemyFighter.Turns);
        Assert.Equal(mp, flow.State.ActiveEnemyFighter.Mp);
        Assert.Equal(enemyDelay, flow.State.NextEnemyTurn);
        Assert.Equal(eventCount, flow.State.GetTechniqueScheduler().Count);
        Assert.Equal(BattleFlowPhase.ActionSequence, flow.Phase);
        int draws = actionRng.Draws;
        Assert.False(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.RestorationAnnouncement, actionRng));
        Assert.Equal(draws, actionRng.Draws);
        Assert.Contains(flow.PendingSequenceContext!.HitEvents, hit => hit.AttackerSide == BattleSide.Enemy && hit.Landed);
        var runner = new BattleSequenceRunner(flow, new Provider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        for (int i = 0; i < 30 && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            runner.Tick();
        }

        Assert.Equal(BattleFlowPhase.PlayerCommand, flow.Phase);
    }

    [Fact]
    public void RestorationUsesTheSameScriptLoadedBeforeMessageAcknowledgement()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 1, Icon = BattleConst.TechPhysical, Script = 6 },
        };
        flow.EnemyAct(new ConstantRng(0));
        var provider = new SingleUseProvider();
        var message = new BattleFinalMessageRunner(flow, new CountingRng(), new BattleTextLine([], [], "fixture"), flow.FinalPresentation, provider);
        for (int i = 0; i < 30 && !message.Completed; i++)
        {
            message.Tick(null);
        }

        Assert.True(message.Completed);
        var runner = new BattleSequenceRunner(flow, provider);
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        for (int i = 0; i < 30 && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            runner.Tick();
        }

        Assert.Null(runner.Failure);
        Assert.Equal(1, provider.Calls);
        Assert.Equal(BattleFlowPhase.PlayerCommand, flow.Phase);
    }

    [Fact]
    public void MalformedRestorationScriptBlocksAcknowledgementWithoutMutation()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechPhysical, Script = 6 },
        };
        flow.EnemyAct(new ConstantRng(0));
        int hp = flow.State.ActivePlayerFighter!.Hp;
        var rng = new CountingRng();
        var message = new BattleFinalMessageRunner(flow, rng, new BattleTextLine([], [], "fixture"), flow.FinalPresentation, new MalformedProvider());
        for (int i = 0; i < 30; i++)
        {
            message.Tick(null);
        }

        Assert.False(message.Completed);
        Assert.Equal(hp, flow.State.ActivePlayerFighter.Hp);
        Assert.Equal(0, rng.Draws);
    }

    [Fact]
    public void MissingRestorationScriptBlocksMessageAcknowledgementAndRng()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechPhysical, Script = 6 },
        };
        flow.EnemyAct(new ConstantRng(0));
        int hp = flow.State.ActivePlayerFighter!.Hp;
        var rng = new CountingRng();
        var message = new BattleFinalMessageRunner(flow, rng, new BattleTextLine([], [], "fixture"), flow.FinalPresentation, new MissingProvider());
        for (int i = 0; i < 30; i++)
        {
            message.Tick(null);
        }

        Assert.False(message.Completed);
        Assert.Equal(BattleFinalPresentation.RestorationAnnouncement, flow.FinalPresentation);
        Assert.Equal(hp, flow.State.ActivePlayerFighter.Hp);
        Assert.Equal(0, rng.Draws);
    }

    [Fact]
    public void MissingRestorationScriptCanBeRetriedWhenProviderRecovers()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechPhysical, Script = 6 },
        };
        flow.EnemyAct(new ConstantRng(0));
        var provider = new RecoveringProvider();
        var message = new BattleFinalMessageRunner(flow, new CountingRng(), new BattleTextLine([], [], "fixture"), flow.FinalPresentation, provider);
        for (int i = 0; i < 30; i++)
        {
            message.Tick(null);
        }

        Assert.False(message.Completed);
        provider.Available = true;
        message.Tick(null);
        Assert.True(message.Completed);
        Assert.Equal(BattleFlowPhase.ActionSequence, flow.Phase);
    }

    [Fact]
    public void MissingRestorationScriptDoesNotMutatePlayerBeforePlayback()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechPhysical, Script = 6 },
        };
        flow.EnemyAct(new ConstantRng(0));
        int hp = flow.State.ActivePlayerFighter!.Hp;
        var message = new BattleFinalMessageRunner(flow, new CountingRng(), new BattleTextLine([], [], "fixture"), flow.FinalPresentation, new Provider());
        for (int i = 0; i < 30 && !message.Completed; i++)
        {
            message.Tick(null);
        }

        Assert.True(message.Completed);
        Assert.Equal(hp, flow.State.ActivePlayerFighter.Hp);
        var runner = new BattleSequenceRunner(flow, new MissingProvider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        runner.Tick();
        Assert.Null(runner.Failure);
        Assert.True(flow.State.ActivePlayerFighter.Hp < hp);
    }

    [Fact]
    public void RestorationSleepAndBlastCommitOnlyAfterEndAndCancellationReusesRng()
    {
        var flow = Create(6, new BattleBlastConfiguration(99, 0, []));
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechMagic, Script = 5, Effect = BattleTechniqueEffect.NoSpecialEffect },
        };
        flow.EnemyAct(new ConstantRng(0));
        var target = flow.State.ActivePlayerFighter!;
        target.Flags |= FighterFlags.Asleep;
        target.Sleep = 0;
        target.Hp = 1000;
        target.MaxHp = 1000;
        target.BlastGauge = 999;
        var scheduler = flow.State.GetTechniqueScheduler();
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, flow.State.ActivePlayer, 5000);
        int hp = target.Hp;
        int queued = scheduler.Count;
        var rng = new CountingRng();
        Assert.True(AcknowledgeRestoration(flow, rng, waiting: true));
        var hit = Assert.Single(flow.PendingSequenceContext!.HitEvents);
        Assert.True(hit.Landed);
        Assert.True(hit.Damage > 0);
        Assert.False(hit.TargetDefeated);
        int draws = rng.Draws;
        Assert.True(draws > 0);
        Assert.Equal(hp, target.Hp);
        Assert.Equal(999, target.BlastGauge);
        Assert.NotEqual(0, target.Flags & FighterFlags.Asleep);
        Assert.Equal(queued, scheduler.Count);
        var runner = new BattleSequenceRunner(flow, new WaitingProvider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        runner.Tick();
        runner.Cancel();
        Assert.Equal(hp, target.Hp);
        Assert.Equal(999, target.BlastGauge);
        Assert.NotEqual(0, target.Flags & FighterFlags.Asleep);
        Assert.Equal(queued, scheduler.Count);
        Assert.Equal(draws, rng.Draws);
        for (int i = 0; i < 20 && target.Hp == hp; i++)
        {
            runner.Tick();
        }

        Assert.Equal(hp - hit.Damage, target.Hp);
        Assert.True(BattleBlastGaugeRules.ComputeGain(hit.Damage, target.MaxHp) > 0);
        Assert.Equal(1000, target.BlastGauge);
        Assert.Equal(0, target.Flags & FighterFlags.Asleep);
        Assert.Equal(queued, scheduler.Count);
        Assert.Equal(BattleScheduledEventKind.BlastStart, scheduler.NextKind);
        var blast = Assert.Single(scheduler.CaptureStamp().Events, item => item?.Kind == BattleScheduledEventKind.BlastStart);
        Assert.Equal(BattleSide.Player, blast!.Value.Side);
        Assert.Equal(flow.State.ActivePlayer, blast.Value.FighterSlot);
        Assert.Equal(draws + 1, rng.Draws);
    }

    [Theory]
    [InlineData(0, 100, false, false)]
    [InlineData(128, 1, true, true)]
    public void RestorationMissAndKnockoutAreCommittedOnlyAfterEnd(int accuracy, int hp, bool landed, bool defeated)
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = accuracy, Power = 100, Icon = BattleConst.TechMagic, Script = 5, Effect = BattleTechniqueEffect.NoSpecialEffect },
        };
        flow.EnemyAct(new ConstantRng(0));
        var target = flow.State.ActivePlayerFighter!;
        target.Hp = hp;
        var rng = new CountingRng();
        Assert.True(AcknowledgeRestoration(flow, rng, waiting: true));
        var hit = Assert.Single(flow.PendingSequenceContext!.HitEvents);
        Assert.Equal(landed, hit.Landed);
        Assert.Equal(defeated, hit.TargetDefeated);
        Assert.Equal(hp, target.Hp);
        int draws = rng.Draws;
        var runner = new BattleSequenceRunner(flow, new WaitingProvider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        runner.Tick();
        Assert.Equal(hp, target.Hp);
        for (int i = 0; i < 20 && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            runner.Tick();
        }

        Assert.Equal(defeated ? 0 : hp, target.Hp);
        Assert.Equal(draws, rng.Draws);
        Assert.Contains(flow.State.LastHitEvents, entry => entry.Landed == landed && entry.TargetDefeated == defeated);
    }

    [Fact]
    public void RestorationRefusesCommitIfQueueChangedWithoutDrawingAgain()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechMagic, Script = 5, Effect = BattleTechniqueEffect.NoSpecialEffect },
        };
        flow.EnemyAct(new ConstantRng(0));
        int hp = flow.State.ActivePlayerFighter!.Hp;
        var rng = new CountingRng();
        Assert.True(AcknowledgeRestoration(flow, rng));
        int draws = rng.Draws;
        flow.State.GetTechniqueScheduler().EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, flow.State.ActivePlayer, 5000);
        var runner = new BattleSequenceRunner(flow, new Provider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        runner.Tick();
        Assert.Equal("final-restoration-state-changed", runner.Failure);
        Assert.Equal(hp, flow.State.ActivePlayerFighter.Hp);
        Assert.Equal(draws, rng.Draws);
        Assert.Equal(BattleFlowPhase.ActionSequence, flow.Phase);
        Assert.Equal(BattleOutcome.None, flow.Outcome);
    }

    [Fact]
    public void FullQueueRejectsRestorationWhenBlastCannotBeEnqueued()
    {
        var flow = Create(6, new BattleBlastConfiguration(99, 0, []));
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechMagic, Script = 5, Effect = BattleTechniqueEffect.NoSpecialEffect },
        };
        flow.EnemyAct(new ConstantRng(0));
        var target = flow.State.ActivePlayerFighter!;
        target.Hp = target.MaxHp = 1000;
        target.BlastGauge = 999;
        var queue = flow.State.GetTechniqueScheduler();
        for (int slot = 10; slot < 200 && queue.Count < 99; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, slot, 5000 + slot);
        }

        Assert.Equal(99, queue.Count);
        var full = queue.CaptureStamp();
        queue.EnqueueControlExpiry(BattleScheduledEventKind.BlastStart, BattleSide.Player, flow.State.ActivePlayer, 0);
        Assert.True(queue.MatchesStamp(full));
        var rng = new CountingRng();
        Assert.True(AcknowledgeRestoration(flow, rng, waiting: true));
        var hit = Assert.Single(flow.PendingSequenceContext!.HitEvents);
        Assert.True(hit.Landed && hit.Damage > 0 && !hit.TargetDefeated);
        Assert.True(BattleBlastGaugeRules.ComputeGain(hit.Damage, target.MaxHp) > 0);
        int draws = rng.Draws;
        int hp = target.Hp;
        var runner = new BattleSequenceRunner(flow, new WaitingProvider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        runner.Tick();
        Assert.Equal(hp, target.Hp);
        Assert.True(queue.MatchesStamp(full));
        for (int i = 0; i < 30 && runner.Failure is null; i++)
        {
            runner.Tick();
        }

        Assert.Equal("final-restoration-state-changed", runner.Failure);
        Assert.Equal(hp, target.Hp);
        Assert.Equal(999, target.BlastGauge);
        Assert.Equal(draws, rng.Draws);
        Assert.True(queue.MatchesStamp(full));
        queue.PopNext();
        queue.EnqueueControlExpiry(BattleScheduledEventKind.BlastStart, BattleSide.Player, flow.State.ActivePlayer, 0);
        Assert.Equal(99, queue.Count);
        Assert.Equal(BattleScheduledEventKind.BlastStart, queue.NextKind);
        Assert.False(queue.MatchesStamp(full));
    }

    [Fact]
    public void FullQueueCanWakeAndReuseSleepExpirySlotForBlast()
    {
        var flow = Create(6, new BattleBlastConfiguration(99, 0, []));
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechMagic, Script = 5, Effect = BattleTechniqueEffect.NoSpecialEffect },
        };
        flow.EnemyAct(new ConstantRng(0));
        var target = flow.State.ActivePlayerFighter!;
        target.Hp = target.MaxHp = 1000;
        target.BlastGauge = 999;
        target.Flags |= FighterFlags.Asleep;
        target.Sleep = 0;
        var queue = flow.State.GetTechniqueScheduler();
        queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, flow.State.ActivePlayer, 5000);
        for (int slot = 10; slot < 200 && queue.Count < 99; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, slot, 5000 + slot);
        }

        Assert.Equal(99, queue.Count);
        int hp = target.Hp;
        var rng = new CountingRng();
        Assert.True(AcknowledgeRestoration(flow, rng));
        var hit = Assert.Single(flow.PendingSequenceContext!.HitEvents);
        Assert.True(hit.Landed && hit.Damage > 0 && !hit.TargetDefeated);
        int draws = rng.Draws;
        var runner = new BattleSequenceRunner(flow, new Provider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        runner.Tick();
        Assert.Null(runner.Failure);
        Assert.Equal(hp - hit.Damage, target.Hp);
        Assert.Equal(0, target.Flags & FighterFlags.Asleep);
        Assert.Equal(1000, target.BlastGauge);
        Assert.Equal(99, queue.Count);
        var blast = Assert.Single(queue.CaptureStamp().Events, item => item?.Kind == BattleScheduledEventKind.BlastStart);
        Assert.Equal(flow.State.ActivePlayer, blast!.Value.FighterSlot);
        Assert.Equal(BattleSide.Player, blast.Value.Side);
        Assert.Equal(draws + 1, rng.Draws);
    }

    [Fact]
    public void FullQueueRefusesLethalRestorationBeforeKnockoutMutation()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechMagic, Script = 5, Effect = BattleTechniqueEffect.NoSpecialEffect },
        };
        flow.EnemyAct(new ConstantRng(0));
        var target = flow.State.ActivePlayerFighter!;
        target.Hp = 1;
        var queue = flow.State.GetTechniqueScheduler();
        for (int slot = 10; slot < 200 && queue.Count < 99; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, slot, 5000 + slot);
        }

        Assert.Equal(99, queue.Count);
        var full = queue.CaptureStamp();
        var rng = new CountingRng();
        Assert.True(AcknowledgeRestoration(flow, rng));
        Assert.True(Assert.Single(flow.PendingSequenceContext!.HitEvents).TargetDefeated);
        int draws = rng.Draws;
        var runner = new BattleSequenceRunner(flow, new Provider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        runner.Tick();
        Assert.Equal("final-restoration-state-changed", runner.Failure);
        Assert.Equal(1, target.Hp);
        Assert.Equal(BattleOutcome.None, flow.State.Outcome);
        Assert.True(queue.MatchesStamp(full));
        Assert.Equal(draws, rng.Draws);
        queue.PopNext();
        var afterRemoval = queue.CaptureStamp();
        runner.Tick();
        Assert.Equal("final-restoration-state-changed", runner.Failure);
        Assert.Equal(1, target.Hp);
        Assert.True(queue.MatchesStamp(afterRemoval));
        Assert.Equal(draws, rng.Draws);
        Assert.Equal(BattleFlowPhase.ActionSequence, flow.Phase);
    }

    [Fact]
    public void FullQueueCanRetryLethalCommitAfterOneSlotIsReleased()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechMagic, Script = 5, Effect = BattleTechniqueEffect.NoSpecialEffect },
        };
        flow.EnemyAct(new ConstantRng(0));
        var target = flow.State.ActivePlayerFighter!;
        target.Hp = 1;
        var queue = flow.State.GetTechniqueScheduler();
        for (int slot = 10; slot < 200 && queue.Count < 99; slot++)
        {
            queue.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, slot, 5000 + slot);
        }

        Assert.Equal(99, queue.Count);
        var original = queue.CaptureStamp();
        var rng = new CountingRng();
        Assert.True(AcknowledgeRestoration(flow, rng));
        Assert.True(Assert.Single(flow.PendingSequenceContext!.HitEvents).TargetDefeated);
        int draws = rng.Draws;
        var runner = new BattleSequenceRunner(flow, new Provider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        runner.Tick();
        Assert.Equal("final-restoration-state-changed", runner.Failure);
        Assert.Equal(1, target.Hp);
        Assert.True(queue.MatchesStamp(original));
        runner.Cancel();
        Assert.Equal(1, target.Hp);
        Assert.Equal(draws, rng.Draws);
        Assert.True(queue.MatchesStamp(original));
        Assert.False(runner.TryResumeAfterCapacityReleased());
        runner.Tick();
        Assert.Equal("final-restoration-state-changed", runner.Failure);
        queue.RemoveControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, 10);
        Assert.Equal(98, queue.Count);
        target.Hp = 2;
        Assert.False(runner.TryResumeAfterCapacityReleased());
        Assert.Equal(2, target.Hp);
        Assert.Equal(draws, rng.Draws);
        target.Hp = 1;
        var released = queue.CaptureStamp();
        Assert.True(runner.TryResumeAfterCapacityReleased());
        runner.Tick();
        Assert.Null(runner.Failure);
        Assert.Equal(0, target.Hp);
        Assert.Equal(99, queue.Count);
        var knockout = Assert.Single(queue.CaptureStamp().Events, item => item?.Kind == BattleScheduledEventKind.KnockOut);
        Assert.Equal(BattleSide.Player, knockout!.Value.Side);
        Assert.Equal(flow.State.ActivePlayer, knockout.Value.FighterSlot);
        Assert.Equal(draws, rng.Draws);
        var committed = queue.CaptureStamp();
        for (int i = 0; i < released.Events.Length; i++)
        {
            if (released.Events[i] is { } before)
            {
                Assert.Equal(before with { Delay = before.Delay + 2 }, committed.Events[i]);
            }
        }

        runner.Tick();
        Assert.True(queue.MatchesStamp(committed));
        Assert.Equal(draws, rng.Draws);
    }

    [Fact]
    public void RestorationRefusesCommitWhenAttackerIsKnockedOutDuringPlayback()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechMagic, Script = 5, Effect = BattleTechniqueEffect.NoSpecialEffect },
        };
        flow.EnemyAct(new ConstantRng(0));
        int hp = flow.State.ActivePlayerFighter!.Hp;
        var rng = new CountingRng();
        Assert.True(AcknowledgeRestoration(flow, rng));
        int draws = rng.Draws;
        flow.State.ActiveEnemyFighter.Hp = 0;
        var queue = flow.State.GetTechniqueScheduler();
        var stamp = queue.CaptureStamp();
        var runner = new BattleSequenceRunner(flow, new Provider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        runner.Tick();
        Assert.Equal("final-restoration-state-changed", runner.Failure);
        Assert.Equal(hp, flow.State.ActivePlayerFighter.Hp);
        Assert.Equal(BattleOutcome.None, flow.State.Outcome);
        Assert.True(queue.MatchesStamp(stamp));
        Assert.Equal(draws, rng.Draws);
    }

    [Fact]
    public void RestorationRefusesPreexistingKnockedOutTemporaryReserve()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechMagic, Script = 5, Effect = BattleTechniqueEffect.NoSpecialEffect },
        };
        flow.EnemyAct(new ConstantRng(0));
        var reserve = BattleFighter.FromPartner(new PartnerSeed { Id = 3, Hp = 1, MaxHp = 100, Stats = new BattleStats() }, 3);
        reserve.Hp = 0;
        reserve.Temporary = true;
        flow.State.Players[1] = reserve;
        int hp = flow.State.ActivePlayerFighter!.Hp;
        var rng = new CountingRng();
        Assert.True(AcknowledgeRestoration(flow, rng));
        int draws = rng.Draws;
        var queue = flow.State.GetTechniqueScheduler();
        var stamp = queue.CaptureStamp();
        var runner = new BattleSequenceRunner(flow, new Provider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        runner.Tick();
        Assert.Equal("final-restoration-state-changed", runner.Failure);
        Assert.Equal(hp, flow.State.ActivePlayerFighter.Hp);
        Assert.True(reserve.Temporary);
        Assert.True(queue.MatchesStamp(stamp));
        Assert.Equal(draws, rng.Draws);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RestorationRefusesCommitWhenReserveChangesDuringPlayback(bool replace)
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechMagic, Script = 5, Effect = BattleTechniqueEffect.NoSpecialEffect },
        };
        flow.EnemyAct(new ConstantRng(0));
        int hp = flow.State.ActivePlayerFighter!.Hp;
        var rng = new CountingRng();
        Assert.True(AcknowledgeRestoration(flow, rng));
        int draws = rng.Draws;
        if (replace)
        {
            flow.State.Enemies[2] = null;
        }
        else
        {
            flow.State.Enemies[2]!.Hp = 0;
        }

        var queue = flow.State.GetTechniqueScheduler();
        var stamp = queue.CaptureStamp();
        var runner = new BattleSequenceRunner(flow, new Provider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        runner.Tick();
        Assert.Equal("final-restoration-state-changed", runner.Failure);
        Assert.Equal(hp, flow.State.ActivePlayerFighter.Hp);
        Assert.Equal(BattleOutcome.None, flow.State.Outcome);
        Assert.True(queue.MatchesStamp(stamp));
        Assert.Equal(draws, rng.Draws);
    }

    [Fact]
    public void RestorationRefusesAccessoryMutationDuringPlayback()
    {
        int[] accessories = [0, 0];
        var flow = Create(6, new BattleBlastConfiguration(99, 0, accessories));
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechMagic, Script = 5, Effect = BattleTechniqueEffect.NoSpecialEffect },
        };
        flow.EnemyAct(new ConstantRng(0));
        var target = flow.State.ActivePlayerFighter!;
        target.Hp = target.MaxHp = 1000;
        int hp = target.Hp;
        int gauge = target.BlastGauge;
        var rng = new CountingRng();
        Assert.True(AcknowledgeRestoration(flow, rng));
        int draws = rng.Draws;
        accessories[0] = 0x149;
        var queue = flow.State.GetTechniqueScheduler();
        var stamp = queue.CaptureStamp();
        var runner = new BattleSequenceRunner(flow, new Provider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        runner.Tick();
        Assert.Equal("final-restoration-state-changed", runner.Failure);
        Assert.Equal(hp, target.Hp);
        Assert.Equal(gauge, target.BlastGauge);
        Assert.True(queue.MatchesStamp(stamp));
        Assert.Equal(draws, rng.Draws);
    }

    [Fact]
    public void PublicSequenceApisCannotAbandonUncommittedRestoration()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechMagic, Script = 5, Effect = BattleTechniqueEffect.NoSpecialEffect },
        };
        flow.EnemyAct(new ConstantRng(0));
        var rng = new CountingRng();
        Assert.True(AcknowledgeRestoration(flow, rng));
        var context = flow.PendingSequenceContext;
        int hp = flow.State.ActivePlayerFighter!.Hp;
        int draws = rng.Draws;
        Assert.Null(flow.ConsumeSequenceContext());
        flow.CompleteActionSequence();
        Assert.Same(context, flow.PendingSequenceContext);
        Assert.Equal(BattleFlowPhase.ActionSequence, flow.Phase);
        Assert.Equal(hp, flow.State.ActivePlayerFighter.Hp);
        Assert.Equal(draws, rng.Draws);
    }

    [Fact]
    public void DirectRestorationAcknowledgementCannotBypassScriptValidation()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechMagic, Script = 5, Effect = BattleTechniqueEffect.NoSpecialEffect },
        };
        flow.EnemyAct(new ConstantRng(0));
        int hp = flow.State.ActivePlayerFighter!.Hp;
        var rng = new CountingRng();
        Assert.False(flow.AcknowledgeFinalPresentation(BattleFinalPresentation.RestorationAnnouncement, rng));
        Assert.Equal(0, rng.Draws);
        Assert.Equal(hp, flow.State.ActivePlayerFighter.Hp);
        Assert.Equal(BattleFinalPresentation.RestorationAnnouncement, flow.FinalPresentation);
    }

    [Fact]
    public void UnsupportedRestorationEffectIsRefusedWithoutMutationOrRng()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 100, Icon = BattleConst.TechPhysical, Script = 6, Effect = BattleTechniqueEffect.Poison },
        };
        flow.EnemyAct(new ConstantRng(0));
        int hp = flow.State.ActivePlayerFighter!.Hp;
        var rng = new CountingRng();
        Assert.False(AcknowledgeRestoration(flow, rng));
        Assert.Equal(hp, flow.State.ActivePlayerFighter.Hp);
        Assert.Equal(0, rng.Draws);
        Assert.Equal(BattleFinalPresentation.RestorationAnnouncement, flow.FinalPresentation);
    }

    [Fact]
    public void MissingRestorationTechniqueDoesNotAcknowledgeAnnouncement()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.State.ActiveEnemyFighter!.Techs[2] = 99;
        flow.EnemyAct(new ConstantRng(0));
        int hp = flow.State.ActivePlayerFighter!.Hp;
        int delay = flow.State.NextEnemyTurn;
        var rng = new CountingRng();
        Assert.False(AcknowledgeRestoration(flow, rng));
        Assert.Equal(0, rng.Draws);
        Assert.Equal(hp, flow.State.ActivePlayerFighter.Hp);
        Assert.Equal(delay, flow.State.NextEnemyTurn);
        Assert.Equal(BattleFinalPresentation.RestorationAnnouncement, flow.FinalPresentation);
    }

    [Fact]
    public void ExpiryRestorationAttackRearmsWeaknessCounter()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        Assert.Equal(BattleFlowPhase.EnemyTurn, flow.Phase);
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 1, Icon = BattleConst.TechPhysical },
        };
        flow.EnemyAct(new ConstantRng(0));
        Assert.False(Weak(flow));
    }

    [Fact]
    public void ExpiryRestoresBoostsBeforePrioritizingEnemyTurn()
    {
        var flow = Create(6);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        Assert.Equal(0, flow.State.ActiveEnemyFighter!.Boosts[1]);
        Assert.Equal(0, flow.State.ActiveEnemyFighter.Boosts[3]);
        Assert.True(Weak(flow));
        Assert.Equal(BattleFlowPhase.EnemyTurn, flow.Phase);
    }

    [Fact]
    public void MissAndZeroDamageDoNotCountTowardWeakness()
    {
        var flow = Create(6);
        RunAttack(flow, accuracy: 0, power: 1);
        RunAttack(flow, accuracy: 128, power: 0);
        RunAttack(flow, accuracy: 128, power: 1);
        RunAttack(flow, accuracy: 128, power: 1);
        Assert.False(Weak(flow));
        RunAttack(flow, accuracy: 128, power: 1);
        Assert.True(Weak(flow));
    }

    [Fact]
    public void RestorationWaitsForReservationBeforeConsumingTurn()
    {
        var flow = Create(6, battle: 0x144);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        var queue = flow.State.GetTechniqueScheduler();
        object token = queue.ReserveFinalReactionSlot()!;
        var before = queue.CaptureStamp();
        var rng = new CountingRng();
        flow.EnemyAct(rng);
        Assert.Equal(BattleFlowPhase.EnemyTurn, flow.Phase);
        Assert.Equal(0, rng.Draws);
        Assert.True(queue.MatchesStamp(before));
        Assert.True(Weak(flow));
        flow.State.ActiveEnemyFighter!.Techs[2] = 77;
        flow.State.Techs = new Dictionary<int, TechData>
        {
            [77] = new TechData { Id = 77, Accuracy = 128, Power = 1, Icon = BattleConst.TechPhysical, Script = 6 },
        };
        queue.EndFinalCommit(token);
        flow.EnemyAct(rng);
        Assert.Equal(BattleFlowPhase.FinalTransition, flow.Phase);
        Assert.Equal(BattleFinalPresentation.RestorationAnnouncement, flow.FinalPresentation);
        Assert.False(Weak(flow));
        Assert.True(AcknowledgeRestoration(flow, rng));
        Assert.Equal(BattleFlowPhase.ActionSequence, flow.Phase);
        Assert.Null(queue.ReserveFinalReactionSlot());
        var runner = new BattleSequenceRunner(flow, new Provider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        for (int i = 0; i < 30 && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            runner.Tick();
        }

        Assert.Null(runner.Failure);
        object? released = queue.ReserveFinalReactionSlot();
        Assert.NotNull(released);
        queue.EndFinalCommit(released);
    }

    [Fact]
    public void RestartingFlowReleasesReservationHeldByRestorationAnnouncement()
    {
        var flow = Create(6, battle: 0x144);
        for (int i = 0; i < 3; i++)
        {
            RunAttack(flow, accuracy: 128, power: 1);
        }

        flow.State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();
        Assert.False(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        flow.EnemyAct(new ConstantRng(0));
        Assert.Equal(BattleFinalPresentation.RestorationAnnouncement, flow.FinalPresentation);
        var queue = flow.State.GetTechniqueScheduler();
        Assert.Null(queue.ReserveFinalReactionSlot());
        flow.Start(flow.State);
        object? token = queue.ReserveFinalReactionSlot();
        Assert.NotNull(token);
        queue.EndFinalCommit(token);
    }

    private static bool AcknowledgeRestoration(BattleFlowController flow, IBattleRng rng, bool waiting = false)
    {
        IActionScriptProvider provider = waiting ? new WaitingProvider() : new Provider();
        return flow.AcknowledgeFinalRestoration(provider.TryLoad(2, 5)!, rng);
    }

    private static bool Weak(BattleFlowController flow)
    {
        var property = typeof(BattleFlowController).GetProperty("FinalEnemyWeakened");
        Assert.NotNull(property);
        return Assert.IsType<bool>(property.GetValue(flow));
    }

    private static BattleFlowController Create(int kind, BattleBlastConfiguration? blast = null, int battle = 0)
    {
        var player = new BattleStats { Level = 10 };
        player.Stats[BattleStat.Attack] = 20;
        player.Stats[BattleStat.Defense] = 20;
        player.Stats[BattleStat.Speed] = 100;
        var enemy = new BattleStats { Level = 10 };
        enemy.Stats[BattleStat.Defense] = 20;
        enemy.Stats[BattleStat.Spirit] = 30;
        enemy.Stats[BattleStat.Speed] = 1;
        var setup = new BattleSetup { Battle = battle };
        setup.Partners[0] = new PartnerSeed { Id = 1, Hp = 100, MaxHp = 100, Stats = player, Blast = blast };
        setup.Enemies[0] = new BattleEnemy { Fighter = 2, Hp = 1000, Strength = 16, BaseStats = enemy };
        var state = BattleState.InitFighters(setup, 1, new ConstantRng(127));
        state.Enemies[2] = BattleFighter.FromEnemy(new BattleEnemy { Fighter = 467, Hp = 1000, Strength = 16, BaseStats = enemy });
        state.Kind = kind;
        var scheduler = state.GetTechniqueScheduler();
        scheduler.EnqueueTurn(BattleSide.Player, 0);
        scheduler.EnqueueTurn(BattleSide.Enemy, 100000);
        var flow = new BattleFlowController();
        flow.Start(state);
        return flow;
    }

    private static void RunAttack(BattleFlowController flow, int accuracy, int power)
    {
        flow.PlayerBasicTech = new TechData { Id = 1, Script = 6, Icon = BattleConst.TechPhysical, Accuracy = accuracy, Power = power };
        Assert.True(flow.Choose(BattleCommand.Attack, 0, new ConstantRng(0)));
        var hit = Assert.Single(flow.State.LastHitEvents, item => !item.IsCounter);
        Assert.Equal(accuracy > 0, hit.Landed);
        Assert.Equal(power > 0 && accuracy > 0, hit.FormulaDamage > 0);
        var runner = new BattleSequenceRunner(flow, new Provider());
        runner.SetPlayback(new AudioTestPlayback { Ready = true });
        for (int i = 0; i < 30 && flow.Phase == BattleFlowPhase.ActionSequence; i++)
        {
            runner.Tick();
        }

        Assert.Equal(BattleFlowPhase.PlayerCommand, flow.Phase);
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

    private sealed class ConstantRng(int value) : IBattleRng
    {
        public int NextValue() => value;
    }

    private sealed class RecoveringProvider : IActionScriptProvider
    {
        public bool Available { get; set; }

        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) =>
            Available ? new(scriptSelector, [new(BattleActionOpcode.End, [])]) : null;
    }

    private sealed class SingleUseProvider : IActionScriptProvider
    {
        public int Calls { get; private set; }

        public BattleActionScript? TryLoad(int fighterId, int scriptSelector)
        {
            Calls++;
            return Calls == 1 ? new(scriptSelector, [new(BattleActionOpcode.End, [])]) : null;
        }
    }

    private sealed class WaitingProvider : IActionScriptProvider
    {
        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) =>
            new(scriptSelector, [new(BattleActionOpcode.Wait, [4]), new(BattleActionOpcode.End, [])]);
    }

    private sealed class MalformedProvider : IActionScriptProvider
    {
        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) => new(scriptSelector, []);
    }

    private sealed class MissingProvider : IActionScriptProvider
    {
        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) => null;
    }

    private sealed class Provider : IActionScriptProvider
    {
        public BattleActionScript? TryLoad(int fighterId, int scriptSelector) =>
            new(scriptSelector, [new(BattleActionOpcode.End, [])]);
    }
}
