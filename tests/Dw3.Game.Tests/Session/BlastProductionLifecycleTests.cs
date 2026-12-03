using Dw3Production;
using Dw3Production.Simulation;
using Xunit;

namespace Dw3.Game.Tests.Session;

public sealed class BlastProductionLifecycleTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InterruptedBlast_CancelsTemporaryStateAndOrphanedReturn(bool switchPartner)
    {
        using var fixture = new BlastProductionFixture(995);
        BattleFlowController flow = fixture.Build();
        Trigger(flow);
        BattleFighter original = flow.State.ActivePlayerFighter!;
        Assert.Single(BlastQueueInspector.Events(flow), entry => entry.Kind == BattleScheduledEventKind.BlastReturn);
        if (switchPartner)
        {
            Assert.True(flow.Choose(BattleCommand.Switch, 1, new BlastProductionFixture.Rng()));
        }
        else
        {
            GameHost.BattleSetupCoordinator.CommitResolvedBattle(fixture.Session, flow);
        }

        Assert.False(original.Temporary);
        Assert.Equal(101, original.Id);
        Assert.Equal(0, original.BlastGauge);
        Assert.DoesNotContain(BlastQueueInspector.Events(flow), entry => entry.Kind == BattleScheduledEventKind.BlastReturn);
        Assert.Equal(300, original.Hp);
        BattleFlowController next = fixture.Build();
        Assert.Equal(101, next.State.Players[0]!.Id);
        Assert.Equal(10, next.State.Players[0]!.Stats.Stats[BattleStat.Attack]);
    }

    [Fact]
    public void KnockedOutBlast_WithReserveDoesNotHealOnExpiryOrKeepAnOrphanEvent()
    {
        using var fixture = new BlastProductionFixture(995);
        BattleFlowController flow = fixture.Build();
        Trigger(flow);
        BattleFighter original = flow.State.ActivePlayerFighter!;
        original.Hp = 1;
        for (int step = 0; step < 5 && original.Hp > 0; step++)
        {
            if (flow.Phase == BattleFlowPhase.EnemyTurn)
            {
                flow.EnemyAct(new BlastProductionFixture.Rng());
            }
            else
            {
                Assert.True(flow.Choose(BattleCommand.Attack, 0, new BlastProductionFixture.Rng()));
            }
        }

        Assert.Equal(0, original.Hp);
        Assert.Equal(BattleOutcome.None, flow.Outcome);
        Assert.False(original.Temporary);
        Assert.DoesNotContain(BlastQueueInspector.Events(flow), entry => entry.Kind == BattleScheduledEventKind.BlastReturn);
        Assert.True(flow.Choose(BattleCommand.Switch, 1, new BlastProductionFixture.Rng()));
        Assert.Equal(1, flow.State.ActivePlayer);
    }

    [Fact]
    public void BlastClock_DispatchesIntermediateEventBeforeEnemyHitAndRecordsActualExpiry()
    {
        using var fixture = new BlastProductionFixture(995);
        BattleFlowController flow = fixture.Build();
        var rng = new BlastProductionFixture.Rng();
        Assert.True(flow.Choose(BattleCommand.Attack, 0, rng));
        BattleTurnScheduler scheduler = BlastQueueInspector.Scheduler(flow);
        Assert.Equal(0, scheduler.Elapsed);
        Assert.Equal(BattleScheduledEventKind.EnemyTurn, scheduler.NextKind);
        Assert.Equal(500, scheduler.NextDueDelay);
        BattleFighter reserve = Assert.IsType<BattleFighter>(flow.State.Players[1]);
        reserve.Flags |= FighterFlags.Asleep | FighterFlags.NoSwitch;
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Player, 1, 250);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.NoSwitchEnd, BattleSide.Player, 1, 500);
        Assert.Equal(BattleScheduledEventKind.SleepEnd, scheduler.NextKind);
        Assert.Equal(FighterFlags.Asleep | FighterFlags.NoSwitch, reserve.Flags & (FighterFlags.Asleep | FighterFlags.NoSwitch));
        int? hitClock = null;
        int? flagsAtHit = null;
        int? hpAtHit = null;
        var hitRng = new HitBoundaryRng(() =>
        {
            hitClock ??= scheduler.Elapsed;
            flagsAtHit ??= reserve.Flags;
            hpAtHit ??= flow.State.ActivePlayerFighter!.Hp;
        });
        int? actualStart = null;
        int? actualExpiry = null;
        int? reserveFlagsAtStart = null;
        Action? prior = flow.State.ActiveFormChangedCallback;
        flow.State.ActiveFormChangedCallback = () =>
        {
            actualStart = scheduler.Elapsed;
            reserveFlagsAtStart = reserve.Flags;
            BattleScheduledEvent entry = Assert.Single(BlastQueueInspector.Events(flow), e => e.Kind == BattleScheduledEventKind.BlastReturn);
            actualExpiry = scheduler.Elapsed + entry.Delay;
            prior?.Invoke();
        };

        flow.EnemyAct(hitRng);

        Assert.True(hitRng.HitDraws > 0);
        Assert.Equal(500, hitClock);
        Assert.Equal(300, hpAtHit);
        Assert.Equal(0, flagsAtHit & (FighterFlags.Asleep | FighterFlags.NoSwitch));
        Assert.True(Assert.Single(flow.State.LastHitEvents).Damage > 0);
        Assert.Equal(500, actualStart);
        Assert.Equal(2500, actualExpiry);
        Assert.Equal(0, reserveFlagsAtStart & (FighterFlags.Asleep | FighterFlags.NoSwitch));
        Assert.DoesNotContain(BlastQueueInspector.Events(flow), e => e.Kind == BattleScheduledEventKind.SleepEnd && e.FighterSlot == 1);
        Assert.DoesNotContain(BlastQueueInspector.Events(flow), e => e.Kind == BattleScheduledEventKind.NoSwitchEnd && e.FighterSlot == 1);
    }

    [Theory]
    [InlineData(0, 1, 110, 2000)]
    [InlineData(0, 25, 112, 2000)]
    [InlineData(1, 25, 112, 2500)]
    [InlineData(4, 70, 114, 4000)]
    public void DurationUsesPermanentPartnerOrdinalAndFormUsesPermanentLevel(int partner, int level, int form, int duration)
    {
        using var fixture = new BlastProductionFixture(995, partner, level);
        BattleFlowController flow = fixture.Build();
        int actualStart = Trigger(flow);
        BattleScheduledEvent expiry = Assert.Single(BlastQueueInspector.Events(flow), entry => entry.Kind == BattleScheduledEventKind.BlastReturn);
        Assert.Equal(500, actualStart);
        Assert.Equal(form, flow.State.ActivePlayerFighter!.Id);
        Assert.Equal(101 + partner, flow.State.ActivePlayerFighter.PrevId);
        Assert.Equal(duration, expiry.Delay + BlastQueueInspector.Scheduler(flow).Elapsed - actualStart);
    }

    [Theory]
    [InlineData(5, 2000)]
    [InlineData(6, 3160)]
    [InlineData(7, 3160)]
    public void LaterPartnerDefinitionsUseTheirRandomEventFamilies(int partner, int duration)
    {
        using var fixture = new BlastProductionFixture(995, partner);
        BattleFlowController flow = fixture.Build();
        int actualStart = Trigger(flow);
        BattleScheduledEvent expiry = Assert.Single(BlastQueueInspector.Events(flow), entry => entry.Kind == BattleScheduledEventKind.BlastReturn);
        Assert.Equal(500, actualStart);
        Assert.Equal(duration, expiry.Delay + BlastQueueInspector.Scheduler(flow).Elapsed - actualStart);
    }

    [Fact]
    public void PartnerDelayRetainsTheSourceEventStrengthRegister()
    {
        using var fixture = new BlastProductionFixture(995, 6);
        BattleFlowController flow = fixture.Build();
        Assert.True(flow.State.InflictConfusion(BattleSide.Player, 128, 17, new BlastProductionFixture.Rng()));
        int actualStart = Trigger(flow);
        BattleScheduledEvent expiry = Assert.Single(BlastQueueInspector.Events(flow), entry => entry.Kind == BattleScheduledEventKind.BlastReturn);
        Assert.Equal(500, actualStart);
        Assert.Equal(3296, expiry.Delay + BlastQueueInspector.Scheduler(flow).Elapsed - actualStart);
    }

    [Fact]
    public void SharedBaseSlotsKeepTheirOwnGaugeResourcesAndNormalEquipmentAcrossCommit()
    {
        using var fixture = new BlastProductionFixture(995, duplicateBases: true);
        fixture.Session.Partners[1]!.BattleSeed.BlastGauge = 345;
        BattleFlowController flow = fixture.Build();
        Trigger(flow);
        Assert.True(flow.Choose(BattleCommand.Switch, 1, new BlastProductionFixture.Rng()));
        Assert.Equal(345, flow.State.ActivePlayerFighter!.BlastGauge);
        GameHost.BattleSetupCoordinator.CommitResolvedBattle(fixture.Session, flow);
        BattleFlowController second = fixture.Build();
        Assert.Equal(0, second.State.Players[0]!.BlastGauge);
        Assert.Equal(345, second.State.Players[1]!.BlastGauge);
        Assert.Equal(300, second.State.Players[0]!.Hp);
        Assert.Equal(200, second.State.Players[1]!.Hp);
        Assert.Equal([101, 109], second.PlayerDigivolutions);
        Assert.Equal([109], fixture.Session.Partners[1]!.EquippedForms);
        Assert.Equal([101, 109], fixture.Session.Partners[1]!.KnownForms);
    }

    [Fact]
    public void ForcedFormInterruptionCancelsThePendingBlastReturn()
    {
        using var fixture = new BlastProductionFixture(995);
        BattleFlowController flow = fixture.Build();
        Trigger(flow);
        Assert.True(flow.State.TryQueueDedigivolve(BattleSide.Enemy, 128, new BlastProductionFixture.Rng()));
        Assert.True(flow.Choose(BattleCommand.Attack, 0, new BlastProductionFixture.Rng()));
        Assert.False(flow.State.Players[0]!.Temporary);
        Assert.Equal(0, flow.State.Players[0]!.BlastGauge);
        Assert.DoesNotContain(BlastQueueInspector.Events(flow), entry => entry.Kind == BattleScheduledEventKind.BlastReturn);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void HitBoundaryObserver_CalibratesPositiveAndSuppressedDetection(bool suppressed, int expected)
    {
        int observations = 0;
        var rng = new HitBoundaryRng(() => observations++, suppressed);
        _ = rng.NextValue();
        Assert.Equal(0, observations);
        var fighter = new BattleFighter { Hp = 100, MaxHp = 100, Stats = new BattleStats() };
        var resolver = new BattleHitResolver(ElementBoost.None, allowCritical: false, rng);

        _ = resolver.Basic(new TechData { Accuracy = 128, Power = 1 }, fighter, fighter, enemyAttacker: true);

        Assert.Equal(expected, rng.HitDraws);
        Assert.Equal(expected, observations);
    }

    private static int Trigger(BattleFlowController flow)
    {
        var rng = new BlastProductionFixture.Rng();
        Assert.True(flow.Choose(BattleCommand.Attack, 0, rng));
        BattleTurnScheduler scheduler = BlastQueueInspector.Scheduler(flow);
        Assert.Equal(BattleScheduledEventKind.EnemyTurn, scheduler.NextKind);
        int? actualStart = null;
        Action? previous = flow.State.ActiveFormChangedCallback;
        flow.State.ActiveFormChangedCallback = () =>
        {
            actualStart = scheduler.Elapsed;
            previous?.Invoke();
        };
        try
        {
            flow.EnemyAct(rng);
        }
        finally
        {
            flow.State.ActiveFormChangedCallback = previous;
        }

        Assert.True(flow.State.ActivePlayerFighter!.Temporary);
        return Assert.IsType<int>(actualStart);
    }

    private sealed class HitBoundaryRng(Action onHit, bool suppressed = false) : IBattleRng
    {
        public int HitDraws { get; private set; }

        public int NextValue()
        {
            bool resolvingHit = new System.Diagnostics.StackTrace().GetFrames().Any(frame =>
            {
                var method = frame.GetMethod();
                return method?.DeclaringType == typeof(BattleHitResolver) && method.Name is nameof(BattleHitResolver.Basic) or nameof(BattleHitResolver.Technique);
            });
            if (!suppressed && resolvingHit)
            {
                HitDraws++;
                onHit();
            }

            return 0;
        }
    }
}
