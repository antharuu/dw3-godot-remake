using Dw3Production.Conversion;
using Dw3Production.Diagnostics.Field;
using Dw3Production.Simulation;
using Godot;
using BattleEnemy = Dw3Production.Simulation.BattleEnemy;
using TechData = Dw3Production.Simulation.TechData;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Proves voluntary switching, forced replacement and pair actions through GameHost input and callbacks.</summary>
internal static class NativePairSwitchProof
{
    /// <summary>Executes an ordinary voluntary change through all three production menu pages.</summary>
    public static void VoluntarySwitch()
    {
        using var session = new NativeMenuSession(BuildFlow(), EmptyText(), EmptyItems());

        OpenPairChoice(session);
        ProbeRequirement.Require(session.Menu.Cursor == 0 && session.Menu.CanConfirm, "ordinary switch row is unavailable");
        session.Tap(Key.Enter);

        ProbeRequirement.Require(
            session.Flow.State.ActivePlayer == 1 && session.Flow.State.ActivePlayerFighter?.Id == 20,
            "voluntary switch did not activate the selected reserve");
        ProbeRequirement.Require(session.Flow.Phase == BattleFlowPhase.EnemyTurn, "voluntary switch did not spend one turn");
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.Root, "accepted ordinary switch did not restore root");
        GD.Print("NATIVE_ROOT_MENU_PROOF PASS switch=voluntary active=20 input=host-three-pages");
    }

    /// <summary>Executes a source-qualified pair action through the selectable pair row and verifies both costs and the incoming active partner.</summary>
    public static void PairAction()
    {
        using var session = new NativeMenuSession(BuildFlow(pairNameId: 99), EmptyText(), EmptyItems());
        BattleFighter outgoing = session.Player;
        BattleFighter incoming = session.Flow.State.Players[1] ?? throw new InvalidOperationException("pair reserve missing");
        int targetHp = session.Enemy.Hp;
        int outgoingMp = outgoing.Mp;
        int incomingMp = incoming.Mp;

        OpenPairChoice(session);
        session.Tap(Key.Down);
        ProbeRequirement.Require(session.Menu.Cursor == 1 && session.Menu.CanConfirm, "qualified pair row is unavailable");
        session.Tap(Key.Enter);

        ProbeRequirement.Require(
            outgoing.Mp == outgoingMp - 7 && incoming.Mp == incomingMp - 7 && session.Enemy.Hp < targetHp,
            "pair did not debit both partners exactly once and damage the target");
        ProbeRequirement.Require(
            session.Flow.State.ActivePlayer == 1 && session.Flow.State.ActivePlayerFighter?.Id == 20 && session.Flow.State.Fought[1],
            "pair did not activate and credit the incoming partner");
        ProbeRequirement.Require(session.Flow.Phase == BattleFlowPhase.EnemyTurn, "pair did not spend one turn");
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.Root, $"accepted pair retained submenu={session.Menu.Menu}");
        session.EnemyAct();
        ProbeRequirement.Require(session.Flow.Phase == BattleFlowPhase.PlayerCommand && session.Menu.Menu == BattleMenuKind.Root, "next player turn did not return to root");
        GD.Print("NATIVE_ROOT_MENU_PROOF PASS pair=qualified active=20 mp=both-once target=damaged input=host-three-pages");
    }

    /// <summary>Checks pair acceptance, paralysis and stale refusal through production input with an immediate next player turn.</summary>
    public static void PairImmediateTurns()
    {
        PairImmediateTurn(paralyzed: false);
        PairImmediateTurn(paralyzed: true);
        PairStaleRefusal();
        GD.Print("NATIVE_ROOT_MENU_PROOF PASS pair-reentry=immediate-paralysis-stale-refusal input=host-three-pages");
    }

    /// <summary>Checks refreshed root commands after enemy infliction or scheduled restriction expiry.</summary>
    public static void RootStatusRefresh()
    {
        RootStatusCase(pair: false, expire: false);
        RootStatusCase(pair: true, expire: false);
        RootStatusCase(pair: false, expire: true);
        RootStatusCase(pair: true, expire: true);
        GD.Print("NATIVE_ROOT_MENU_PROOF PASS root-status=switch-pair-inflict-expire navigation=preserved");
    }

    /// <summary>Checks that invalid relations and insufficient MP remain disabled without consuming state or RNG.</summary>
    public static void PairRefusals()
    {
        RefusePairBeforeMutation(BuildFlow(pairNameId: 98), "partner-name");
        BattleFlowController insufficientMp = BuildFlow(pairNameId: 99);
        BattleFighter reserve = insufficientMp.State.Players[1] ?? throw new InvalidOperationException("pair reserve missing");
        reserve.Mp = 6;
        RefusePairBeforeMutation(insufficientMp, "mp");
        GD.Print("NATIVE_ROOT_MENU_PROOF PASS pair-refusal=partner-name-and-mp state-rng=unchanged");
    }

    /// <summary>Forces a real enemy knockout, then proves cancellation cannot escape the mandatory replacement path.</summary>
    public static void ForcedReplacement()
    {
        BattleFlowController flow = BuildFlow(enemyFirst: true);
        BattleFighter outgoing = flow.State.ActivePlayerFighter ?? throw new InvalidOperationException("forced outgoing missing");
        outgoing.Hp = 1;
        flow.EnemyBasicTech = new TechData { Accuracy = 128, Power = 10000 };
        using var session = new NativeMenuSession(flow, EmptyText(), EmptyItems());

        session.Flow.EnemyAct(session.Rng);
        ProbeRequirement.Require(session.Player.IsKnockedOut && session.Flow.Phase == BattleFlowPhase.PlayerCommand, $"enemy did not produce an active-player knockout with a reserve hp={outgoing.Hp} phase={session.Flow.Phase} rng={session.Rng.DrawsSince(0)}");
        session.Tick();
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.Switch, "knockout did not open the forced switch page");

        session.Tap(Key.X);
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.Switch, "forced switch cancellation escaped to an unplayable root");
        session.Tap(Key.Enter);
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.SwitchIn, "forced switch did not open the reserve form page");
        session.Tap(Key.Enter);
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.PairSwitch, "forced switch did not open pair choice page");
        session.Tap(Key.X);
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.SwitchIn, "pair cancellation did not retain forced-menu depth");
        session.Tap(Key.X);
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.Switch, "form cancellation did not retain forced-menu depth");
        session.Tap(Key.Enter);
        session.Tap(Key.Enter);
        session.Tap(Key.Enter);
        ProbeRequirement.Require(
            session.Flow.State.ActivePlayer == 1 && session.Flow.State.ActivePlayerFighter?.Id == 20 && session.Flow.Phase == BattleFlowPhase.EnemyTurn,
            "forced replacement did not activate the living reserve through host input");
        GD.Print("NATIVE_ROOT_MENU_PROOF PASS switch=forced ko=enemy-action cancel=depth-preserved active=20");
    }

    /// <summary>Checks one host path with an enemy status technique or expiry before the next player command.</summary>
    /// <param name="pair">Whether to use the pair command rather than ordinary switching.</param>
    /// <param name="expire">Whether the incoming fighter starts restricted and the restriction expires.</param>
    private static void RootStatusCase(bool pair, bool expire)
    {
        using var session = new NativeMenuSession(BuildFlow(pairNameId: 99), EmptyText(), EmptyItems());
        BattleFighter reserve = session.Flow.State.Players[1] ?? throw new InvalidOperationException("pair reserve missing");
        session.Flow.EnforceDigivolutionCatalog = true;
        reserve.MaxHp = 100000;
        reserve.Hp = reserve.MaxHp;
        if (expire)
        {
            reserve.Flags |= FighterFlags.NoSwitch;
        }

        OpenPairChoice(session);
        if (pair)
        {
            session.Tap(Key.Down);
        }

        session.Tap(Key.Enter);
        ProbeRequirement.Require(session.Flow.Phase == BattleFlowPhase.EnemyTurn, "status fixture did not reach enemy turn");
        if (expire)
        {
            session.Flow.State.GetTechniqueScheduler().EnqueueControlExpiry(BattleScheduledEventKind.NoSwitchEnd, BattleSide.Player, 1, 1);
        }
        else
        {
            session.Enemy.Techs[1] = 43;
            session.Enemy.Actions = [new BattleTableAction(2, 0, 0)];
            session.Flow.State.Techs = new Dictionary<int, TechData>(session.Flow.Techs) { [43] = new TechData { Accuracy = 128, Power = 1, Effect = BattleTechniqueEffect.Sleep, EffectChance = 127, EffectPower = 64 } };
        }

        session.EnemyAct();
        ProbeRequirement.Require(session.Flow.Phase == BattleFlowPhase.PlayerCommand, $"status fixture did not return to player pair={pair} expire={expire}");
        ProbeRequirement.Require(expire ? (reserve.Flags & FighterFlags.NoSwitch) == 0 : (reserve.Flags & FighterFlags.Asleep) != 0, $"enemy status or expiry missing pair={pair} expire={expire} hp={reserve.Hp} flags={reserve.Flags} draws={session.Rng.DrawsSince(0)}");
        session.Tick();
        bool[] expected = expire ? [true, true, true, true, true, true] : [false, false, false, true, true, false];
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.Root && session.Menu.Lines.Select(line => line.Enabled).SequenceEqual(expected), $"root status stale pair={pair} expire={expire}");
        session.Tap(Key.Down);
        ProbeRequirement.Require(session.Menu.Cursor == 1 && session.Menu.CanConfirm == session.Flow.RootMenuLines()[1].Enabled, $"root navigation stale pair={pair} expire={expire}");
    }

    /// <summary>Executes an accepted pair or loses its turn to paralysis before an immediate player turn.</summary>
    /// <param name="paralyzed">Whether paralysis consumes the action.</param>
    private static void PairImmediateTurn(bool paralyzed)
    {
        using var session = new NativeMenuSession(BuildFlow(pairNameId: 99), EmptyText(), EmptyItems());
        session.Flow.EnforceDigivolutionCatalog = true;
        OpenPairChoice(session);
        session.Tap(Key.Down);
        BattleTurnScheduler scheduler = session.Flow.State.GetTechniqueScheduler();
        scheduler.EnqueueTurn(BattleSide.Enemy, 100000);
        BattleFighter outgoing = session.Player;
        BattleFighter incoming = session.Flow.State.Players[1] ?? throw new InvalidOperationException("pair reserve missing");
        if (paralyzed)
        {
            outgoing.Flags |= FighterFlags.Paralyzed;
            outgoing.Paralysis = 127;
        }

        session.Tap(Key.Enter);
        ProbeRequirement.Require(session.Flow.Phase == BattleFlowPhase.PlayerCommand, $"immediate player turn missing paralysis={paralyzed}");
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.Root, $"immediate player turn retained submenu={session.Menu.Menu} paralysis={paralyzed}");
        ProbeRequirement.Require(outgoing.Mp == (paralyzed ? 50 : 43) && incoming.Mp == (paralyzed ? 50 : 43), $"pair costs differ paralysis={paralyzed}");
        ProbeRequirement.Require(session.Flow.State.ActivePlayer == (paralyzed ? 0 : 1), $"wrong active player paralysis={paralyzed}");
    }

    /// <summary>Rejects a once-enabled pair after its selected reserve becomes unaffordable.</summary>
    private static void PairStaleRefusal()
    {
        using var session = new NativeMenuSession(BuildFlow(pairNameId: 99), EmptyText(), EmptyItems());
        OpenPairChoice(session);
        session.Tap(Key.Down);
        ProbeRequirement.Require(session.Menu.CanConfirm, "stale refusal row did not begin enabled");
        BattleFighter reserve = session.Flow.State.Players[1] ?? throw new InvalidOperationException("pair reserve missing");
        reserve.Mp = 0;
        int before = session.Rng.Count;
        session.Tap(Key.Enter);
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.PairSwitch && session.Flow.Phase == BattleFlowPhase.PlayerCommand, "stale refusal closed or spent turn");
        ProbeRequirement.Require(session.Player.Mp == 50 && reserve.Mp == 0 && session.Rng.Count == before, "stale refusal consumed MP or RNG");
    }

    /// <summary>Opens the source menu path root Change to reserve form to ordinary-or-pair choice.</summary>
    /// <param name="session">Native production-host fixture.</param>
    private static void OpenPairChoice(NativeMenuSession session)
    {
        NativeMenuCommandsProof.Select(session, 3);
        session.Tap(Key.Enter);
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.Switch, "root Change did not open partner selection");
        session.Tap(Key.Enter);
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.SwitchIn, "partner selection did not open form selection");
        session.Tap(Key.Enter);
        ProbeRequirement.Require(session.Menu.Menu == BattleMenuKind.PairSwitch, "form selection did not open pair choice");
    }

    /// <summary>Opens a pair choice and verifies its pair row is rejected before any simulation mutation.</summary>
    /// <param name="flow">Configured fabricated flow consumed by the unchanged production host.</param>
    /// <param name="reason">Stable label for the deliberate rejection condition.</param>
    private static void RefusePairBeforeMutation(BattleFlowController flow, string reason)
    {
        using var session = new NativeMenuSession(flow, EmptyText(), EmptyItems());
        OpenPairChoice(session);
        session.Tap(Key.Down);
        ProbeRequirement.Require(session.Menu.Cursor == 1 && !session.Menu.CanConfirm, $"pair refusal row must be disabled reason={reason}");
        string before = NativeMenuCommandsProof.Snapshot(session);
        session.Tap(Key.Enter);
        ProbeRequirement.Require(
            session.Menu.Menu == BattleMenuKind.PairSwitch && NativeMenuCommandsProof.Snapshot(session) == before,
            $"pair refusal mutated state or RNG reason={reason}");
    }

    /// <summary>Builds a deterministic two-partner flow with an optional source-qualified pair relation.</summary>
    /// <param name="pairNameId">Incoming name id required by the relation, or zero for no relation.</param>
    /// <param name="enemyFirst">Whether the enemy starts, for the controlled knockout path.</param>
    /// <returns>Initialized production flow with fabricated data only.</returns>
    private static BattleFlowController BuildFlow(int pairNameId = 0, bool enemyFirst = false)
    {
        var setup = new BattleSetup { AmbushChance = enemyFirst ? 128 : 0 };
        setup.Partners[0] = Seed(10, enemyFirst ? 1 : 100, 50, enemyFirst ? 100 : 999);
        setup.Partners[1] = Seed(20, 100, 50, enemyFirst ? 100 : 999);
        setup.Enemies[0] = new BattleEnemy
        {
            Fighter = 30,
            Hp = 100000,
            Mp = 0,
            Strength = 16,
            BaseStats = Stats(enemyFirst ? 100 : 1),
            Techs = [42, 0, 0],
            Actions = [new BattleTableAction(1, 0, 0)],
        };
        var pairTechnique = new TechData { Accuracy = 128, Power = 50, Mp = 7 };
        var flow = new BattleFlowController
        {
            EnemyBasicTech = new TechData { Accuracy = 128, Power = 1 },
            Techs = new Dictionary<int, TechData> { [42] = pairTechnique },
            NameIds = new Dictionary<int, int> { [10] = 10, [20] = 99, [30] = 30 },
            PairTechniquesByForm = pairNameId > 0
                ? new Dictionary<int, PairTechniqueDefinition> { [10] = new(42, pairNameId) }
                : [],
        };
        flow.Start(BattleState.InitFighters(setup, 10, new BattleAttackProofRng(0)));
        return flow;
    }

    /// <summary>Creates one fabricated living partner with controlled resources and speed.</summary>
    /// <param name="id">Fighter id assigned to the partner.</param>
    /// <param name="hp">Current and maximum hit points.</param>
    /// <param name="mp">Current and maximum magic points.</param>
    /// <param name="speed">Turn-order statistic.</param>
    /// <returns>Fabricated partner seed.</returns>
    private static PartnerSeed Seed(int id, int hp, int mp, int speed) => new()
    {
        Id = id,
        Hp = hp,
        MaxHp = hp,
        Mp = mp,
        MaxMp = mp,
        Stats = Stats(speed),
    };

    /// <summary>Builds deterministic battle statistics for the fabricated fixture.</summary>
    /// <param name="speed">Turn-order statistic.</param>
    /// <returns>Statistics with the requested speed.</returns>
    private static BattleStats Stats(int speed)
    {
        var stats = new BattleStats();
        stats.Stats[BattleStat.Attack] = 100;
        stats.Stats[BattleStat.Defense] = 1;
        stats.Stats[BattleStat.Speed] = speed;
        return stats;
    }

    /// <summary>Builds the minimum text table accepted by the native host constructor.</summary>
    /// <returns>Empty fabricated text data.</returns>
    private static BattleTextData EmptyText() => new([], [], [], [], [], [], [], new Dictionary<string, BattleTextTemplate>(), new Dictionary<string, int>());

    /// <summary>Builds the minimum item table accepted by the native host constructor.</summary>
    /// <returns>Empty fabricated item data.</returns>
    private static BattleItemsData EmptyItems() => new([]);
}
