using Dw3Production;
using Dw3Production.Conversion;
using Dw3Production.Session;
using Dw3Production.Simulation;
using Xunit;

namespace Dw3.Game.Tests.Session;

/// <summary>Verifies that the production setup and resolution seams carry one session across battles.</summary>
public sealed class BattleSessionFlowTests
{
    /// <summary>Uses the production session path to reject unavailable forms and persist a real form change.</summary>
    [Fact]
    public void ProductionDigivolution_UsesKnownFormsRefreshesStatsAndPersistsTheSelectedForm()
    {
        PlayerSession session = CreateDigivolutionSession();
        DigivolutionData digivolutions = Digivolutions();
        BattleFlowController first = Build(session, digivolutions);

        Assert.Equal([1, 2], first.PlayerDigivolutions);
        Assert.Equal([2], first.PlayerTechniques.Select(technique => technique.Id));
        Assert.False(first.Choose(BattleCommand.Digivolve, 3, new FixedRng()));
        Assert.False(first.Choose(BattleCommand.Digivolve, 1, new FixedRng()));
        Assert.True(first.Choose(BattleCommand.Digivolve, 2, new FixedRng()));
        Assert.Equal(2, first.State.ActivePlayerFighter!.Id);
        Assert.Equal(10, first.State.ActivePlayerFighter.Mp);
        Assert.Equal(2, first.NameIds[2]);
        Assert.Equal(25, first.State.ActivePlayerFighter.Stats.Stats[BattleStat.Attack]);
        Assert.Equal([1], first.PlayerTechniques.Select(technique => technique.Id));
        AdvanceEnemyTurn(first);
        Assert.True(first.Choose(BattleCommand.Digivolve, 1, new FixedRng()));
        Assert.Equal(1, first.State.ActivePlayerFighter.Id);
        Assert.Equal(10, first.State.ActivePlayerFighter.Stats.Stats[BattleStat.Attack]);
        Assert.Equal([2], first.PlayerTechniques.Select(technique => technique.Id));

        GameHost.BattleSetupCoordinator.CommitResolvedBattle(session, first);
        BattleFlowController second = Build(session, digivolutions);

        Assert.Equal(1, second.State.ActivePlayerFighter!.Id);
        Assert.Equal(10, second.State.ActivePlayerFighter.Stats.Stats[BattleStat.Attack]);
        Assert.Equal([1, 2], second.PlayerDigivolutions);
        Assert.False(second.Choose(BattleCommand.Digivolve, 1, new FixedRng()));
    }

    /// <summary>Refreshes the real session catalogue after selecting a partner sharing the same base form id.</summary>
    [Fact]
    public void ProductionSwitch_RebuildsTheSelectedPartnersCatalogueWhenBaseFormsMatch()
    {
        PlayerSession session = CreateSharedBaseFormSession();
        BattleFlowController flow = Build(session, Digivolutions());

        Assert.True(flow.Choose(BattleCommand.Switch, 1, new FixedRng()));
        Assert.Equal(1, flow.State.ActivePlayerFighter!.Id);
        Assert.Equal(30, flow.State.ActivePlayerFighter.Stats.Stats[BattleStat.Attack]);
        Assert.Equal([1, 3], flow.PlayerDigivolutions);
        Assert.Equal([3], flow.PlayerTechniques.Select(technique => technique.Id));
        Assert.Equal(3, flow.NameIds[3]);

        AdvanceEnemyTurn(flow);
        Assert.True(flow.Choose(BattleCommand.Digivolve, 3, new FixedRng()));
        Assert.Equal(3, flow.State.ActivePlayerFighter.Id);
        Assert.Equal([3], flow.PlayerTechniques.Select(technique => technique.Id));
    }

    /// <summary>Refuses an unknown target without changing the active partner.</summary>
    [Fact]
    public void ProductionDigivolution_RejectsUnknownFormBeforeMutation()
    {
        PlayerSession session = new(
            [new PlayerSessionPartner(new PartnerSeed { Id = 1, Hp = 50, MaxHp = 100, Mp = 10, MaxMp = 10, Stats = Stats() }, [1], [], [1, 2], []), Partner(2, 100, 10), Partner(3, 100, 10)],
            new Dictionary<int, int> { [42] = 1 });

        BattleFlowController flow = Build(session, Digivolutions());

        Assert.Equal([1], flow.PlayerDigivolutions);
        Assert.False(flow.Choose(BattleCommand.Digivolve, 2, new FixedRng()));
        Assert.Equal(1, flow.State.ActivePlayerFighter!.Id);
    }

    /// <summary>Uses the host setup seam to reject an acquired but non-equipped form before mutation.</summary>
    [Fact]
    public void ProductionDigivolution_UsesExplicitSlotsAndRejectsAcquiredUnequippedForm()
    {
        PlayerSession session = CreateExplicitSlotSession();
        BattleFlowController flow = Build(session);

        Assert.Equal([10, 50, 20, 40], flow.PlayerDigivolutions);
        Assert.False(flow.Choose(BattleCommand.Digivolve, 30, new FixedRng()));
        Assert.Equal(10, flow.State.ActivePlayerFighter!.Id);
        Assert.True(flow.Choose(BattleCommand.Digivolve, 50, new FixedRng()));
        Assert.Equal(50, flow.State.ActivePlayerFighter.Id);
    }

    /// <summary>Uses production setup, catalog wiring, item use and resolution before creating the next battle.</summary>
    [Fact]
    public void ConsecutiveProductionBattles_PreserveResolvedResourcesStatusesAndItemStock()
    {
        PlayerSession session = CreateSession();
        BattleFlowController first = Build(session);

        Assert.True(first.Choose(BattleCommand.Item, 42, new FixedRng()));
        AdvanceEnemyTurn(first);
        Assert.True(first.Choose(BattleCommand.Technique, 2, new FixedRng()));
        first.State.Players[0]!.PersistentStatuses[1] = 6;
        Assert.Equal(BattleOutcome.Won, first.Outcome);
        GameHost.BattleSetupCoordinator.CommitResolvedBattle(session, first);

        BattleFlowController second = Build(session);
        BattleFighter secondPartner = Assert.IsType<BattleFighter>(second.State.Players[0]);

        Assert.Equal(70, secondPartner.Hp);
        Assert.Equal(7, secondPartner.Mp);
        Assert.Equal([0, 6, 0], secondPartner.PersistentStatuses);
        Assert.Equal(0, session.Inventory[42]);
    }

    /// <summary>Tests exact equipment slots and the queued recovery for active and reserve partners.</summary>
    [Fact]
    public void ProductionRecoveryEquipment_ArmsOnlyLastTwoSlotsForEachPartner()
    {
        var first = new PlayerSessionPartner(new PartnerSeed { Id = 1, Hp = 50, MaxHp = 100, Mp = 10, MaxMp = 10, Stats = Stats() }, [1], [], [], [0, 0, 0, 0, 0x140]);
        var second = new PlayerSessionPartner(new PartnerSeed { Id = 2, Hp = 0, MaxHp = 100, Mp = 10, MaxMp = 10, Stats = Stats() }, [2], [], [], [0, 0, 0, 0, 0x140, 0x140]);
        var third = new PlayerSessionPartner(new PartnerSeed { Id = 3, Hp = 100, MaxHp = 100, Mp = 10, MaxMp = 10, Stats = Stats() }, [3], [], [], [0, 0, 0, 0x140]);
        var session = new PlayerSession([first, second, third], new Dictionary<int, int>());

        BattleFlowController flow = Build(session);
        var recovery = BlastQueueInspector.Events(flow).Where(e => e.Kind == BattleScheduledEventKind.AutoRecovery).ToArray();
        Assert.Equal([0, 1], recovery.Select(e => e.FighterSlot));
        Assert.All(recovery, e =>
        {
            Assert.Equal(1000, e.Delay);
            Assert.Equal(0, e.Value);
        });
        Assert.True(flow.State.Players[0]!.HasRecoveryEquipment);
        Assert.True(flow.State.Players[1]!.HasRecoveryEquipment);
        Assert.False(flow.State.Players[2]!.HasRecoveryEquipment);
    }

    /// <summary>A reserve already KO is not the fighter whose knockout is announced.</summary>
    [Fact]
    public void KnockoutAnnouncement_LeavesAlreadyKnockedOutReserveRecoveryQueued()
    {
        var reserve = new PlayerSessionPartner(new PartnerSeed { Id = 2, Hp = 0, MaxHp = 100, Mp = 10, MaxMp = 10, Stats = Stats() }, [2], [], [], [0, 0, 0, 0, 0, 0x140]);
        var session = new PlayerSession([Partner(1, 50, 10), reserve, Partner(3, 100, 10)], new Dictionary<int, int>());
        BattleFlowController flow = Build(session);
        BattleTurnScheduler scheduler = BlastQueueInspector.Scheduler(flow);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, 0, 5000);
        scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, 1, 5000);
        BattleFighter enemy = flow.State.ActiveEnemyFighter!;
        enemy.Flags = FighterFlags.Asleep;
        enemy.Sleep = 10;
        Assert.Contains(BlastQueueInspector.Events(flow), e => e.Kind == BattleScheduledEventKind.AutoRecovery && e.Side == BattleSide.Player && e.FighterSlot == 1);

        flow.State.CheckOutcome();
        Assert.Contains(BlastQueueInspector.Events(flow), e => e.Kind == BattleScheduledEventKind.AutoRecovery && e.Side == BattleSide.Player && e.FighterSlot == 1);
        Assert.True(flow.State.PlayerAttack(new Dw3Production.Simulation.TechData { Accuracy = 128, Power = 1000 }, new FixedRng()));
        Assert.True(enemy.IsKnockedOut);
        Assert.Equal(FighterFlags.Asleep, enemy.Flags);
        Assert.Equal(BattleScheduledEventKind.KnockOut, scheduler.NextKind);
        Assert.Contains(BlastQueueInspector.Events(flow), e => e.Kind == BattleScheduledEventKind.AutoRecovery && e.Side == BattleSide.Player && e.FighterSlot == 1);
        var consume = typeof(BattleState).GetMethod("ProcessPendingKnockout", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(consume);
        Assert.True(Assert.IsType<bool>(consume.Invoke(flow.State, null)));
        Assert.Equal(0, enemy.Flags);
        Assert.Equal(0, enemy.Sleep);
        Assert.DoesNotContain(BlastQueueInspector.Events(flow), e => e.Kind == BattleScheduledEventKind.SleepEnd && e.Side == BattleSide.Enemy && e.FighterSlot == 0);
        Assert.Contains(BlastQueueInspector.Events(flow), e => e.Kind == BattleScheduledEventKind.SleepEnd && e.Side == BattleSide.Enemy && e.FighterSlot == 1);
        Assert.Contains(BlastQueueInspector.Events(flow), e => e.Kind == BattleScheduledEventKind.AutoRecovery && e.Side == BattleSide.Player && e.FighterSlot == 1);
    }

    /// <summary>Revival refreshes an existing equipment event even with no free queue slot.</summary>
    [Fact]
    public void ProductionRevive_RefreshesExistingReserveRecoveryWhenQueueFull()
    {
        var reserve = new PlayerSessionPartner(new PartnerSeed { Id = 2, Hp = 0, MaxHp = 100, Mp = 10, MaxMp = 10, Stats = Stats() }, [2], [], [], [0, 0, 0, 0, 0, 0x140]);
        var session = new PlayerSession([Partner(1, 50, 10), reserve, Partner(3, 100, 10)], new Dictionary<int, int>());
        BattleFlowController flow = Build(session);
        BattleTurnScheduler scheduler = BlastQueueInspector.Scheduler(flow);
        Assert.False(flow.State.Players[2]!.HasRecoveryEquipment);
        BattleScheduledEvent before = Assert.Single(BlastQueueInspector.Events(flow), e => e.Kind == BattleScheduledEventKind.AutoRecovery);
        while (scheduler.Count < 99)
        {
            scheduler.EnqueueControlExpiry(BattleScheduledEventKind.SleepEnd, BattleSide.Enemy, scheduler.Count + 10, 5000);
        }

        Assert.Equal(BattleItemTechniqueUseResult.Applied, BattleItemTechniqueConsumer.Apply(flow.State, new(BattleSide.Player, 0x64, 21, 0)));
        BattleScheduledEvent after = Assert.Single(BlastQueueInspector.Events(flow), e => e.Kind == BattleScheduledEventKind.AutoRecovery);
        Assert.Equal(before.Delay, after.Delay);
        Assert.Equal(0xBD, after.Value);
        Assert.Equal(99, scheduler.Count);
        Assert.Equal(100, flow.State.Players[1]!.Hp);
    }

    /// <summary>Builds a new flow through the host coordinator's engine-free production seam.</summary>
    /// <param name="session">Session reused by both battles.</param>
    /// <param name="digivolutions">Optional extracted evolution requirements.</param>
    /// <returns>Production-configured and started battle flow.</returns>
    private static BattleFlowController Build(PlayerSession session, DigivolutionData? digivolutions = null)
    {
        return GameHost.BattleSetupCoordinator.BuildForSession(
            new GameHost.BattleSetupCoordinator.BattleSessionBuildInput(
                Fighters(),
                Techniques(),
                Encounters(),
                1,
                session,
                Items(),
                Text(),
                new FixedRng(),
                digivolutions));
    }

    /// <summary>Builds the persistent three-partner session used by the production coordinator.</summary>
    /// <returns>Session with an item whose quantity must cross the battle boundary.</returns>
    private static PlayerSession CreateSession()
    {
        return new PlayerSession([Partner(1, 50, 10), Partner(2, 100, 10), Partner(3, 100, 10)], new Dictionary<int, int> { [42] = 1 });
    }

    /// <summary>Builds a session where only form two is owned besides the current base form.</summary>
    /// <returns>Session with a source-backed alternate stat snapshot.</returns>
    private static PlayerSession CreateDigivolutionSession()
    {
        BattleStats baseStats = Stats();
        baseStats.Level = 1;
        var alternate = Stats();
        alternate.Stats[BattleStat.Attack] = 25;
        var first = new PartnerSeed { Id = 1, Hp = 50, MaxHp = 100, Mp = 10, MaxMp = 10, Stats = baseStats, FormStats = new Dictionary<int, BattleStats> { [2] = alternate } };
        return new PlayerSession(
            [new PlayerSessionPartner(first, [1, 2], [2], [1, 2], []), Partner(2, 100, 10), Partner(3, 100, 10)],
            new Dictionary<int, int> { [42] = 1 });
    }

    /// <summary>Builds two partners with one base id but distinct owned forms and learned techniques.</summary>
    /// <returns>Session proving catalogues belong to party slots rather than base form ids.</returns>
    private static PlayerSession CreateSharedBaseFormSession()
    {
        BattleStats firstStats = Stats();
        BattleStats secondStats = Stats();
        secondStats.Stats[BattleStat.Attack] = 30;
        var first = new PartnerSeed { Id = 1, Hp = 50, MaxHp = 100, Mp = 10, MaxMp = 10, Stats = firstStats, FormStats = new Dictionary<int, BattleStats> { [2] = firstStats } };
        var second = new PartnerSeed { Id = 1, Hp = 60, MaxHp = 100, Mp = 10, MaxMp = 10, Stats = secondStats, FormStats = new Dictionary<int, BattleStats> { [3] = secondStats } };
        return new PlayerSession(
            [new PlayerSessionPartner(first, [1, 2], [2], [1, 2], []), new PlayerSessionPartner(second, [1, 3], [3], [3], []), Partner(3, 100, 10)],
            new Dictionary<int, int> { [42] = 1 });
    }

    /// <summary>Builds source-shaped acquired and equipped lists with a known but unselected form.</summary>
    /// <returns>A session whose normal menu must expose base plus its three explicit slots.</returns>
    private static PlayerSession CreateExplicitSlotSession()
    {
        var seed = new PartnerSeed
        {
            Id = 10,
            Hp = 50,
            MaxHp = 100,
            Mp = 10,
            MaxMp = 10,
            Stats = Stats(),
            FormStats = new Dictionary<int, BattleStats> { [20] = Stats(), [30] = Stats(), [40] = Stats(), [50] = Stats() },
        };
        return new PlayerSession(
            [new PlayerSessionPartner(seed, [10, 20, 30, 40, 50], [50, 20, 40], [1, 2], []), Partner(2, 100, 10), Partner(3, 100, 10)],
            new Dictionary<int, int> { [42] = 1 });
    }

    /// <summary>Creates one session slot with supplied current battle resources.</summary>
    /// <param name="id">Partner Digimon id.</param>
    /// <param name="hp">Current HP.</param>
    /// <param name="mp">Current MP.</param>
    /// <returns>One persistent partner slot.</returns>
    private static PlayerSessionPartner Partner(int id, int hp, int mp) => new(new PartnerSeed { Id = id, Hp = hp, MaxHp = 100, Mp = mp, MaxMp = 10, Stats = Stats() }, [id], [], [1, 2], []);

    /// <summary>Builds the smallest complete fighter catalog accepted by the production setup path.</summary>
    /// <returns>Partner and enemy records for the consecutive battle.</returns>
    private static FighterData Fighters()
    {
        DigimonData[] partners =
        [
            Digimon(1, [1, 2, 3]), Digimon(2, [2, 1]), Digimon(3, [1, 3]),
            Digimon(10), Digimon(20), Digimon(30), Digimon(40), Digimon(50),
        ];
        return new FighterData(
            partners.ToDictionary(partner => partner.Id),
            partners,
            [new BattleTableEntry(100, 0, 0, 100, [1, 0, 0], [1, 1, 1, 1, 1], new int[12], 0, [new BattleAction(1, 0, 0)], new BattleAction(0, 0, 0))]);
    }

    /// <summary>Builds the one-enemy encounter used to resolve the first fight normally.</summary>
    /// <returns>Encounter catalog with one low-HP enemy.</returns>
    private static EncounterData Encounters() => new([], [new Dw3Production.Conversion.BattleEnemy(1, 100, 1, 1, 0, 16)], [new EncounterEntry(1, [1], [100], 0, 0, new int[12])], new Dictionary<string, EncounterStage>());

    /// <summary>Builds decoded techniques for the basic attack and MP-consuming technique command.</summary>
    /// <returns>Technique catalog.</returns>
    private static TechniqueData Techniques() => new(new Dictionary<int, Dw3Production.Conversion.TechData> { [1] = Tech(0, 1), [2] = Tech(3, 1000), [3] = Tech(4, 1000) });

    /// <summary>Builds the extracted ownership and level gates for the first partner's normal form menu.</summary>
    /// <returns>Digivolution data with one eligible and one unknown target.</returns>
    private static DigivolutionData Digivolutions() => new(
        [new PartnerDigivolution(
            Partner: 0,
            BaseId: 1,
            Evolutions:
            [
                new DigivolutionEntry(0, 2, [new EvolutionNeed(0, 1, 1)], Stat: 7, Value: 1),
                new DigivolutionEntry(1, 3, [], Stat: 7, Value: 1),
            ])],
        new DigivolutionBlast([]));

    /// <summary>Builds the consumable healing item used through the flow's real item path.</summary>
    /// <returns>Battle item catalog.</returns>
    private static BattleItemsData Items() => new([new BattleItemData(42, 0, [], 0, 0, 20, 0, 0, 0, 0, "heal", "partner")]);

    /// <summary>Finishes a pending harmless enemy turn before the next player command.</summary>
    /// <param name="flow">Battle flow with a possible enemy turn.</param>
    private static void AdvanceEnemyTurn(BattleFlowController flow)
    {
        while (flow.Phase == BattleFlowPhase.EnemyTurn)
        {
            flow.EnemyAct(new FixedRng());
        }
    }

    /// <summary>Builds a valid stat source required by battle fighter creation.</summary>
    /// <returns>Player stats that permit a basic attack.</returns>
    private static BattleStats Stats()
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Attack] = 10;
        stats.Stats[BattleStat.Defense] = 10;
        stats.Stats[BattleStat.Speed] = 100;
        return stats;
    }

    /// <summary>Builds a valid decoded partner record for the production fighter catalog.</summary>
    /// <param name="id">Partner form id.</param>
    /// <param name="skills">Optional source skill slots for the form.</param>
    /// <returns>Partner data with the basic and technique-menu skills.</returns>
    private static DigimonData Digimon(int id, IReadOnlyList<int>? skills = null) => new(id, [10, 10, 10, 10, 100], new int[7], skills ?? [1, 2], 0, new int[5], [], [], 0, 0, 0, 100, 10, 0, 0, new int[5], new int[7], [], id, 0, false);

    /// <summary>Builds a decoded technique used by the normal production flow.</summary>
    /// <param name="mp">MP cost.</param>
    /// <param name="power">Attack power.</param>
    /// <returns>Technique record with deterministic hit accuracy.</returns>
    private static Dw3Production.Conversion.TechData Tech(int mp, int power) => new(0, mp, power, 0, 0, 128, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);

    /// <summary>Builds an empty decoded text catalog sufficient for the state-only test.</summary>
    /// <returns>Empty source text catalog.</returns>
    private static BattleTextData Text() => new([], [], [], [], [], [], [], new Dictionary<string, BattleTextTemplate>(), new Dictionary<string, int>());

    /// <summary>Provides deterministic favorable draws for the normal battle actions.</summary>
    private sealed class FixedRng : IBattleRng
    {
        /// <inheritdoc/>
        public int NextValue() => 0;
    }
}
