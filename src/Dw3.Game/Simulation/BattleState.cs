namespace Dw3Production.Simulation;

/// <summary>
/// The 1v1 battle state and its turn loop: three fighters per side stored but one active,
/// the element boost, run attempts, and a deterministic time-to-turn scheduler built on
/// <see cref="DamageCalculator.GetTurnDelay"/>. Engine-free, like <see cref="WarpController"/>.
/// </summary>
/// <remarks>
/// <para>Fidelity vs simplification: the original game runs a real-time event queue with
/// per-kind delays and a menu state machine; this core collapses that to a two-actor
/// conditional-turn scheduler whose per-side delay uses the formula of a plain action,
/// seeded as the original seeds it (player at 0, enemy at half the player's cycle).</para>
/// <para>Each of the six battle menu commands is exposed here: attack (first learned skill),
/// technique (a picked skill, MP spent), digivolve (a permanent change to another of the
/// partner's forms, no MP cost, gated only by <see cref="FighterFlags.NoDigivolve"/>), switch (a
/// manual change of the active partner), item (a battle-usable item) and flee. Knock-outs do NOT
/// auto-switch the player to the next fighter: the battle ends in defeat when no partner is
/// alive, and the switch is the manual Switch command (the Switch and SwitchIn menus). The enemy
/// side decides its turn from its fighter table (<see cref="BattleEnemyAi"/>, through
/// <see cref="EnemyTurnResolver"/>): attack, technique, switch or run away, plus the
/// counter-attack its counter field triggers when the player's hit lands. The blast (a
/// temporary gauge-triggered digivolution, not a command) uses the same scheduler. Persistent
/// poison plus the sleep, paralysis and confusion control statuses are coordinated by
/// <see cref="BattleStatusCoordinator"/>.</para>
/// </remarks>
public sealed class BattleState
{
    private readonly EnemyTurnResolver _enemyTurn;
    private readonly BattleTurnScheduler _turnScheduler = new();
    private readonly BattleTurnExecution _turnExecution;
    private readonly BattleStatusCoordinator _statusCoordinator;
    private readonly BattleModifierCoordinator _modifierCoordinator;
    private readonly BattleAutoRecoveryCoordinator _autoRecoveryCoordinator;
    private readonly BattleHitSequence _hitSequence = new();
    private readonly BattleUsedForms _usedForms = new();
    private IBattleRng _battleRng = new BattleDefaultOpeningRng();

    /// <summary>Initializes a new instance of the <see cref="BattleState"/> class with empty sides and no outcome.</summary>
    public BattleState()
    {
        _enemyTurn = new EnemyTurnResolver(this);
        _turnExecution = new BattleTurnExecution(_turnScheduler);
        _statusCoordinator = new BattleStatusCoordinator(this, _turnScheduler);
        _modifierCoordinator = new BattleModifierCoordinator(this, _turnScheduler);
        _autoRecoveryCoordinator = new BattleAutoRecoveryCoordinator(this, _turnScheduler);
    }

    /// <summary>Gets or sets the three party slots. A null slot is empty.</summary>
    public BattleFighter?[] Players { get; set; } = new BattleFighter?[3];

    /// <summary>Gets or sets the three enemy slots. A null slot is empty.</summary>
    public BattleFighter?[] Enemies { get; set; } = new BattleFighter?[3];

    /// <summary>Gets or sets the slot of the partner currently fighting, 0..2, or -1 before set up or when no partner is alive.</summary>
    public int ActivePlayer { get; set; } = -1;

    /// <summary>Gets or sets the slot of the enemy currently fighting, 0..2, or -1 when no enemy is alive.</summary>
    public int ActiveEnemy { get; set; } = -1;

    /// <summary>Gets or sets the number of run away attempts made by the player in this battle. Each failure raises the next chance by 8 out of 128.</summary>
    public int RunAttempts { get; set; }

    /// <summary>Gets or sets a battle kind value kept for callers. The current rules do not read it.</summary>
    public int Kind { get; set; }

    /// <summary>Gets or sets the battlefield's element boost (none by default).</summary>
    public ElementBoost Boost { get; set; }

    /// <summary>Gets or sets the encounter index of the battle, tested by enemy AI condition 12.</summary>
    public int BattleId { get; set; }

    /// <summary>Gets or sets the encounter kind of the battle, tested by enemy AI condition 13.</summary>
    public int EncounterKind { get; set; }

    /// <summary>Gets or sets the Digimon ids of the eight partners (the first eight entries of the Digimon table), tested by enemy AI condition 8.</summary>
    public IReadOnlyCollection<int> StarterDigimonIds { get; set; } = [];

    /// <summary>Gets or sets the callback invoked whenever the active partner's Digimon id changes outside a normal command (blast trigger or blast return). The <see cref="BattleFlowController"/> wires this to its catalog refresh.</summary>
    public Action? ActiveFormChangedCallback { get; set; }

    /// <summary>Gets the scheduled event kind that caused the most recent active-form change, consumed once by the
    /// presentation layer. <see langword="null"/> when the cause is unknown or the change was a blast trigger, a
    /// digivolution command or a slot switch — none of which own a return-entrance.</summary>
    public BattleScheduledEventKind? PendingFormChangeEventKind { get; private set; }

    /// <summary>Gets or sets the technique catalogue (id -> resolved technique), for resolving the enemy's
    /// fighter table techniques on its turn and its counter-attack.</summary>
    public IReadOnlyDictionary<int, TechData> Techs { get; set; } = new Dictionary<int, TechData>();

    /// <summary>Gets or sets the twelve block flags of the encounter that restrict player-originated effects and fleeing.</summary>
    public int[] Blocks { get; set; } = new int[12];

    /// <summary>Gets or sets how the battle ended. Once set to a value other than <see cref="BattleOutcome.None"/> it is never replaced by the outcome check.</summary>
    public BattleOutcome Outcome { get; set; }

    /// <summary>Gets or sets, per party slot, whether that partner took a turn this
    /// battle. The battle report shares the earned exp only among the partners who took a turn.</summary>
    public bool[] Fought { get; set; } = new bool[3];

    /// <summary>Gets the permanent form ids that performed an action for each party slot during this battle.</summary>
    public IReadOnlySet<int>[] UsedFormsBySlot => _usedForms.BySlot;

    /// <summary>Gets or sets a value indicating whether criticals roll; when false (default) damage is deterministic.</summary>
    public bool AllowCritical { get; set; }

    /// <summary>Gets the ordered damage and reaction events from the most recently resolved damaging action.</summary>
    public IReadOnlyList<BattleHitEvent> LastHitEvents => _hitSequence.Events;

    /// <summary>Gets the frozen result of the most recent healing technique, taken once by the action that shows it.</summary>
    public BattleRecoveryOutcome? LastRecovery { get; internal set; }

    /// <summary>Gets the item successfully taken by the most recent player steal, consumed once by the caller when it commits the transfer.</summary>
    public int? PendingStolenItem { get; private set; }

    /// <summary>Gets one queued item recovery, preferring the latest target when it remains queued; equipment-only ticks are excluded.</summary>
    public BattleAutoRecovery? PendingAutoRecovery { get; internal set; }

    /// <summary>Gets the player side's remaining event delay.</summary>
    public int NextPlayerTurn => _turnScheduler.RemainingTurnDelay(BattleSide.Player);

    /// <summary>Gets the enemy side's remaining event delay.</summary>
    public int NextEnemyTurn => _turnScheduler.RemainingTurnDelay(BattleSide.Enemy);

    /// <summary>Gets the partner in the active slot, null when no slot is active.</summary>
    public BattleFighter? ActivePlayerFighter => ActivePlayer >= 0 ? Players[ActivePlayer] : null;

    /// <summary>Gets the enemy in the active slot, null when no slot is active.</summary>
    public BattleFighter? ActiveEnemyFighter => ActiveEnemy >= 0 ? Enemies[ActiveEnemy] : null;

    /// <summary>Gets the side whose next queued turn wins the EU slot-sensitive selection.</summary>
    public BattleSide NextActor => _turnScheduler.Count == 0 ? BattleSide.Player : _turnScheduler.PeekNextTurnSide();

    /// <summary>Gets or sets the detached technique used by the final enemy's copy action.</summary>
    internal TechData? FinalCopiedTechnique { get; set; }

    /// <summary>Gets or sets a value indicating whether presentation owns the knockout dispatch boundary.</summary>
    internal bool DeferKnockoutDispatch { get; set; }

    /// <summary>Gets the opening stream retained for legacy operations without an explicit stream; later action streams do not replace it.</summary>
    internal IBattleRng BattleRng => _battleRng;

    /// <summary>Gets or sets the most recently scheduled control-status strength used by shared event-delay families.</summary>
    internal int LastControlStrength { get; set; }

    /// <summary>Gets a value indicating whether at least one non-counter hit in the most recently resolved sequence landed, regardless of integer damage.</summary>
    /// <remarks>The gate for a technique's status effect is a landed hit, not positive aggregate damage; a hit whose integer damage rounds to zero still landed and must still apply its effect.</remarks>
    internal bool AnyActionHitLanded => _hitSequence.AnyActionLanded;

    /// <summary>Gets the aggregate formula damage before HP clamping from the last resolved hit sequence, used to feed the drain formula after a lethal hit.</summary>
    internal int LastResolvedDamage => _hitSequence.ResolvedDamage;

    /// <summary>
    /// Fills the three partners (the first with the active Digimon)
    /// and the three enemies, loading HP/MP and resolving stats, then seeds the turn clock.
    /// </summary>
    /// <param name="setup">The battle set up by the encounter.</param>
    /// <param name="digimon">Digimon id slot 0 fights as, which may differ from its seed after a digivolution on the field.</param>
    /// <param name="openingRng">Injected opening stream retained for legacy operations without a stream. Explicit action streams do not replace it; production supplies the same shared instance throughout.</param>
    /// <returns>A state on the first living fighter of each side. Its outcome is already set when a side starts with no living fighter.</returns>
    public static BattleState InitFighters(BattleSetup setup, int digimon, IBattleRng? openingRng = null)
    {
        var state = new BattleState
        {
            BattleId = setup.Battle,
            Kind = BattleFinalFlow.InitialKind(setup.Battle),
            EncounterKind = setup.EncounterKind,
            StarterDigimonIds = setup.StarterDigimonIds,
        };
        Array.Copy(setup.Blocks, state.Blocks, Math.Min(setup.Blocks.Length, state.Blocks.Length));

        for (int i = 0; i < 3; i++)
        {
            var seed = setup.Partners[i];

            // The first partner fights as the chosen digimon; the other two as themselves.
            int fighterDigimon = i == 0 ? digimon : seed?.Id ?? 0;
            state.Players[i] = seed == null ? null : BattleFighter.FromPartner(seed, fighterDigimon);
            var enemy = setup.Enemies[i];
            state.Enemies[i] = enemy is null or { Fighter: 0 } ? null : BattleFighter.FromEnemy(enemy);
        }

        state.ActivePlayer = BattleRoster.FirstLivingIndex(state.Players);
        state.ActiveEnemy = BattleRoster.FirstLivingIndex(state.Enemies);
        state._battleRng = openingRng ?? state._battleRng;
        state.SeedTurnClock(setup.AmbushChance, state._battleRng);
        state.CheckOutcome();
        state._autoRecoveryCoordinator.ArmOpeningEquipment();
        return state;
    }

    /// <summary>The active partner attacks the active enemy with its basic technique.</summary>
    /// <param name="tech">The basic attack technique.</param>
    /// <param name="rng">The battle's random source, for the critical roll and the counter.</param>
    /// <returns><see langword="false"/> when the active partner is knocked out or no enemy is active, otherwise <see langword="true"/> with the turn spent.</returns>
    public bool PlayerAttack(TechData tech, IBattleRng rng)
    {
        var attacker = ActivePlayerFighter;
        var target = ActiveEnemyFighter;
        if (attacker is not { IsKnockedOut: false } || target == null || (attacker.Flags & FighterFlags.Asleep) != 0 || !_turnExecution.Begin(BattleSide.Player, ActivePlayer))
        {
            return false;
        }

        LandPlayerHits(target, tech, attacker, rng, technique: false);
        return true;
    }

    /// <summary>The active partner uses a technique (physical or magic by its icon), paying its MP.</summary>
    /// <param name="tech">The technique picked in the menu.</param>
    /// <param name="rng">The battle's random source, for the critical roll and the counter.</param>
    /// <returns><see langword="false"/> without spending the turn when the technique costs more MP than the partner has or nobody can fight, otherwise <see langword="true"/>.</returns>
    public bool PlayerTechnique(TechData tech, IBattleRng rng)
    {
        var attacker = ActivePlayerFighter;
        var target = ActiveEnemyFighter;
        if (attacker is not { IsKnockedOut: false } || target == null || !BattleTechniqueEffectResolver.CanExecute(BattleSide.Player, tech) || !DoubleMagicTechniqueSelector.HasRequiredDamageEntries(tech, Techs) || attacker.TechniqueMpCost(tech) > attacker.Mp || (attacker.Flags & (FighterFlags.Asleep | FighterFlags.Confused)) != 0 || !_turnExecution.Begin(BattleSide.Player, ActivePlayer))
        {
            return false; // an unaffordable or premature technique does not spend the turn
        }

        attacker.RefreshStats();
        target.RefreshStats();
        attacker.Mp -= attacker.TechniqueMpCost(tech);
        if (!BattleTechniqueEffectResolver.RequiresHitSequence(tech))
        {
            BattleNoHitTechnique.Resolve(this, BattleSide.Player, tech, rng);
            MarkFought();
            AdvancePlayerTurn(rng);
            CheckOutcome();
            return true;
        }

        LandPlayerHits(target, tech, attacker, rng, technique: true);
        _modifierCoordinator.ConsumeCharge(BattleSide.Player);
        return true;
    }

    /// <summary>
    /// The active partner changes into one of its other Digimon forms (the Digivolve
    /// command). It is a permanent change for the battle, costs no MP, and is gated only
    /// by the NoDigivolve flag; picking the current form is refused.
    /// </summary>
    /// <param name="form">Digimon id of the target form.</param>
    /// <returns><see langword="true"/> when the form changed and the turn was spent.</returns>
    public bool PlayerDigivolve(int form) => PlayerDigivolve(form, _battleRng);

    /// <summary>Digivolves with the current action stream.</summary>
    /// <param name="form">Target form.</param>
    /// <param name="rng">Current battle stream.</param>
    /// <returns>Whether the action spent the turn.</returns>
    public bool PlayerDigivolve(int form, IBattleRng rng)
    {
        ArgumentNullException.ThrowIfNull(rng);
        var attacker = ActivePlayerFighter;
        if (attacker is not { IsKnockedOut: false } || (attacker.Flags & (FighterFlags.NoDigivolve | FighterFlags.Asleep | FighterFlags.Confused)) != 0 || form == attacker.Id || !_turnExecution.Begin(BattleSide.Player, ActivePlayer))
        {
            return false;
        }

        BattleBlastResolver.Cancel(this, ActivePlayer, _turnScheduler);
        attacker.Id = form;
        attacker.RefreshStats();
        MarkFought();
        AdvancePlayerTurn(rng);
        CheckOutcome();
        return true;
    }

    /// <summary>
    /// The manual Switch command: the player
    /// swaps the active partner for another living one. Consumes the turn (the cadence is
    /// re-armed) but does not change any knock-out state, so a knocked-out active can be
    /// replaced without ending the battle.
    /// </summary>
    /// <param name="slot">Party slot to bring in, 0..2.</param>
    /// <returns><see langword="false"/> for an out-of-range, active, empty or knocked-out slot, otherwise <see langword="true"/>.</returns>
    public bool PlayerSwitch(int slot) => PlayerSwitch(slot, _battleRng);

    /// <summary>Switches with the current action random stream.</summary>
    /// <param name="slot">Party slot to bring in.</param>
    /// <param name="rng">Current action stream.</param>
    /// <returns>Whether the switch spent the turn.</returns>
    public bool PlayerSwitch(int slot, IBattleRng rng)
    {
        ArgumentNullException.ThrowIfNull(rng);
        if (BattleSwitchRules.ActiveBlocksVoluntarySwitch(ActivePlayerFighter) || slot < 0 || slot >= Players.Length || slot == ActivePlayer || Players[slot] is not { Id: not 0, IsKnockedOut: false } || !_turnExecution.Begin(BattleSide.Player, ActivePlayer))
        {
            return false;
        }

        BattleBlastResolver.Cancel(this, ActivePlayer, _turnScheduler);
        ActivePlayer = slot;
        AdvancePlayerTurn(rng);
        return true;
    }

    /// <summary>Runs a source-qualified pair technique with a living reserve, charging both partners and bringing the reserve in after the hit resolves.</summary>
    /// <param name="incomingSlot">Reserve slot whose selected form matches the pair relation.</param>
    /// <param name="definition">Source relation that identifies the required incoming partner name.</param>
    /// <param name="incomingNameId">Name-table id of the incoming form.</param>
    /// <param name="tech">Resolved pair technique whose MP cost is charged to both partners.</param>
    /// <param name="rng">Shared battle random source used by the technique hit sequence.</param>
    /// <returns>Whether the pair action was legal and completed.</returns>
    public bool PlayerPairTechnique(int incomingSlot, PairTechniqueDefinition definition, int incomingNameId, TechData tech, IBattleRng rng) =>
        BattlePairTechniqueResolver.TryExecute(this, incomingSlot, definition, incomingNameId, tech, rng);

    /// <summary>Applies one temporary attack, defense, or speed modifier to a living fighter.</summary>
    /// <param name="side">Side containing the fighter.</param>
    /// <param name="fighterSlot">Target fighter slot.</param>
    /// <param name="stat">Attack, defense, or speed stat to modify.</param>
    /// <param name="percent">Delta in 128ths of the unmodified stat.</param>
    /// <param name="rng">Shared battle random source for expiry timing.</param>
    /// <returns>Whether the modifier was applied.</returns>
    public bool ApplyStatModifier(BattleSide side, int fighterSlot, int stat, int percent, IBattleRng rng) =>
        _modifierCoordinator.ApplyStatModifier(side, fighterSlot, stat, percent, fromTechnique: false, rng);

    /// <summary>Applies an exact source-unit battle-stat delta and queues its ordinary item expiry.</summary>
    /// <param name="side">Side containing the recipient.</param>
    /// <param name="fighterSlot">Recipient slot.</param>
    /// <param name="stat">Modified stat.</param>
    /// <param name="delta">Exact resolved-stat delta.</param>
    /// <param name="rng">Shared expiry random stream.</param>
    /// <returns>Whether a living recipient's modifier changed.</returns>
    public bool ApplyStatDelta(BattleSide side, int fighterSlot, int stat, int delta, IBattleRng rng) =>
        _modifierCoordinator.ApplyStatDelta(side, fighterSlot, stat, delta, rng);

    /// <summary>Applies a temporary elemental field boost that restores the previous field when its scheduled expiry is due.</summary>
    /// <param name="boost">Element and amount active for the temporary field window.</param>
    /// <param name="rng">Shared battle random source for expiry timing.</param>
    /// <returns>Whether a supported elemental field was applied.</returns>
    public bool ApplyElementBoost(ElementBoost boost, IBattleRng rng) => _modifierCoordinator.ApplyElementBoost(boost, rng);

    /// <summary>Applies a temporary special state to one living fighter.</summary>
    /// <param name="side">Side containing the fighter.</param>
    /// <param name="fighterSlot">Slot of the fighter receiving the state.</param>
    /// <param name="rng">Shared battle random source for expiry timing.</param>
    /// <returns>Whether a living fighter received the state.</returns>
    public bool ApplySpecialStatus(BattleSide side, int fighterSlot, IBattleRng rng) =>
        _modifierCoordinator.ApplySpecialStatus(side, fighterSlot, rng);

    /// <summary>Attempts to apply one landed enemy restriction to the active player.</summary>
    /// <param name="effect">Restriction effect identifier.</param>
    /// <param name="chance">Extracted success chance.</param>
    /// <param name="power">Extracted duration multiplier.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether the restriction was applied or refreshed.</returns>
    public bool ApplyRestriction(int effect, int chance, int power, IBattleRng rng) =>
        _modifierCoordinator.ApplyRestriction(effect, chance, power, rng);

    /// <summary>Applies one landed attack or defense decrease to the opposing active fighter.</summary>
    /// <param name="attackerSide">Side that landed the technique.</param>
    /// <param name="effect">Extracted decrease effect identifier.</param>
    /// <param name="power">Extracted decrease in 128ths.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether the opponent accepted the decrease.</returns>
    public bool ApplyStatLowering(BattleSide attackerSide, int effect, int power, IBattleRng rng) =>
        _modifierCoordinator.ApplyStatLowering(attackerSide, effect, power, rng);

    /// <summary>Raises persistent statuses on the active player through one landed status-raise technique.</summary>
    /// <param name="effect">Extracted status-raise effect identifier.</param>
    /// <param name="chance">Extracted base chance.</param>
    /// <param name="power">Extracted additive status amount.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether at least one status increased.</returns>
    public bool ApplyStatusRaise(int effect, int chance, int power, IBattleRng rng) =>
        _modifierCoordinator.ApplyStatusRaise(effect, chance, power, rng);

    /// <summary>Sets the active fighter's charge for its next technique.</summary>
    /// <param name="side">Side containing the active fighter.</param>
    /// <param name="value">Charge in sixty-fourths of damage.</param>
    /// <returns>Whether a living fighter received the charge.</returns>
    public bool SetCharge(BattleSide side, int value) => _modifierCoordinator.SetCharge(side, value);

    /// <summary>Attempts to poison the opposing active fighter using the qualified poison resistance roll.</summary>
    /// <param name="attackerSide">Side inflicting poison.</param>
    /// <param name="chance">Base application chance.</param>
    /// <param name="power">Stored periodic poison strength.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether poison was applied or refreshed.</returns>
    public bool InflictPoison(BattleSide attackerSide, int chance, int power, IBattleRng rng)
        => _statusCoordinator.InflictPoison(attackerSide, chance, power, rng);

    /// <summary>Cures poison from one fighter and removes its scheduled periodic damage.</summary>
    /// <param name="side">Side containing the cured fighter.</param>
    /// <param name="fighterSlot">Slot of the cured fighter.</param>
    public void CurePoison(BattleSide side, int fighterSlot)
        => _statusCoordinator.CurePoison(side, fighterSlot);

    /// <summary>Attempts to paralyze the opposing active fighter with a source-strength counter.</summary>
    /// <param name="attackerSide">Side applying paralysis.</param>
    /// <param name="chance">Base application chance.</param>
    /// <param name="strength">Paralysis strength stored on success.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether paralysis was applied or refreshed.</returns>
    public bool InflictParalysis(BattleSide attackerSide, int chance, int strength, IBattleRng rng) =>
        _statusCoordinator.InflictControl(attackerSide, chance, strength, new(FighterFlags.Paralyzed, BattleScheduledEventKind.ParalysisEnd, Resist.Paralysis, 4), rng);

    /// <summary>Attempts to confuse the opposing active fighter with a source-strength counter.</summary>
    /// <param name="attackerSide">Side applying confusion.</param>
    /// <param name="chance">Base application chance.</param>
    /// <param name="strength">Confusion strength stored on success.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether confusion was applied or refreshed.</returns>
    public bool InflictConfusion(BattleSide attackerSide, int chance, int strength, IBattleRng rng) =>
        _statusCoordinator.InflictControl(attackerSide, chance, strength, new(FighterFlags.Confused, BattleScheduledEventKind.ConfusionEnd, Resist.Confusion, 3), rng);

    /// <summary>Applies direct item confusion to either active side without adding a technique resistance draw.</summary>
    /// <param name="targetSide">Active side receiving the direct item status.</param>
    /// <param name="strength">Source confusion strength stored on success.</param>
    /// <returns>Whether the status changed the living active target.</returns>
    public bool ApplyDirectItemConfusion(BattleSide targetSide, int strength) =>
        _statusCoordinator.ApplyDirectConfusion(BattleSide.Player, targetSide, strength);

    /// <summary>Applies or refreshes item confusion with the current battle random stream.</summary>
    /// <param name="targetSide">Active side receiving the status.</param>
    /// <param name="strength">Decoded item strength.</param>
    /// <param name="rng">Current battle stream for the status expiry.</param>
    /// <returns>Whether a living target received the status.</returns>
    public bool ApplyDirectItemConfusion(BattleSide targetSide, int strength, IBattleRng rng) =>
        _statusCoordinator.ApplyItemConfusion(targetSide, strength, rng);

    /// <summary>Attempts to put the opposing active fighter to sleep with a source-strength counter.</summary>
    /// <param name="attackerSide">Side applying sleep.</param>
    /// <param name="chance">Base application chance.</param>
    /// <param name="strength">Sleep strength stored on success.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether sleep was applied or refreshed.</returns>
    public bool InflictSleep(BattleSide attackerSide, int chance, int strength, IBattleRng rng) =>
        _statusCoordinator.InflictControl(attackerSide, chance, strength, new(FighterFlags.Asleep, BattleScheduledEventKind.SleepEnd, Resist.Sleep, 2), rng);

    /// <summary>Attempts the named immediate-knock-out contract against the opposing active fighter.</summary>
    /// <param name="attackerSide">Side that landed the effect-6 technique.</param>
    /// <param name="chance">Extracted base application chance.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns><see langword="true"/> when the effect roll sets the target HP to zero, otherwise <see langword="false"/> without target mutation.</returns>
    public bool TryImmediateKnockOut(BattleSide attackerSide, int chance, IBattleRng rng) =>
        BattleKnockOutResolver.TryApply(this, attackerSide, chance, rng);

    /// <summary>Clears all three control statuses and their scheduled expiries from one fighter.</summary>
    /// <param name="side">Side containing the cured fighter.</param>
    /// <param name="fighterSlot">Slot of the cured fighter.</param>
    public void CureControlStatuses(BattleSide side, int fighterSlot)
        => _statusCoordinator.CureControlStatuses(side, fighterSlot);

    /// <summary>Tests whether the active player loses its turn to paralysis and spends that turn when it does.</summary>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether paralysis consumed the turn.</returns>
    public bool TryLosePlayerTurnToParalysis(IBattleRng rng)
    {
        if (!_statusCoordinator.LosesPlayerTurnToParalysis(rng))
        {
            return false;
        }

        AdvancePlayerTurn(rng);
        return true;
    }

    /// <summary>Tests whether the active enemy loses its turn to paralysis and spends that turn when it does.</summary>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether paralysis consumed the turn.</returns>
    public bool TryLoseEnemyTurnToParalysis(IBattleRng rng)
    {
        if (!_statusCoordinator.LosesEnemyTurnToParalysis(rng))
        {
            return false;
        }

        AdvanceEnemyTurn(rng);
        return true;
    }

    /// <summary>Tests whether a hit wakes the active fighter of one side and removes its pending sleep expiry.</summary>
    /// <param name="side">Side whose active fighter received the hit.</param>
    /// <param name="damage">Resolved damage value.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns>Whether sleep ended.</returns>
    public bool TryWakeOnHit(BattleSide side, int damage, IBattleRng rng)
        => _statusCoordinator.TryWakeOnHit(side, damage, rng);

    /// <summary>
    /// The active partner uses a battle item. The effect is applied to
    /// the active fighter (or the party for revive); removing the item from the bag is the
    /// flow controller's concern.
    /// </summary>
    /// <param name="item">The item used.</param>
    /// <returns><see langword="false"/> when the active partner cannot act or the item has no supported beneficial effect, otherwise <see langword="true"/> with the turn spent.</returns>
    public bool PlayerItem(BattleItem item) => PlayerItemCore(item, new BattleDefaultOpeningRng(), _battleRng);

    /// <summary>The active partner uses a battle item with the battle random stream used by any temporary item expiry.</summary>
    /// <param name="item">The item used.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns><see langword="false"/> when the active partner cannot act or the item has no supported beneficial effect, otherwise <see langword="true"/> with the turn spent.</returns>
    public bool PlayerItem(BattleItem item, IBattleRng rng) => PlayerItemCore(item, rng, rng);

    /// <summary>The active partner tries to run away. A success ends the battle as fled, a failure spends the turn.</summary>
    /// <param name="rng">The battle's random source, one value drawn per attempt.</param>
    /// <returns><see langword="true"/> when the party fled. Also <see langword="false"/> without an attempt when nobody can fight.</returns>
    public bool PlayerFlee(IBattleRng rng)
    {
        var attacker = ActivePlayerFighter;
        var defender = ActiveEnemyFighter;
        if (attacker is not { IsKnockedOut: false } || defender == null || (attacker.Flags & (FighterFlags.Asleep | FighterFlags.Confused | FighterFlags.NoSwitch)) != 0 || !_turnExecution.Begin(BattleSide.Player, ActivePlayer))
        {
            return false;
        }

        RunAttempts++;
        bool fled = RunAwayRules.TestRunAway(
            RunAttempts,
            attacker.Stats,
            defender.Stats,
            Blocks[BattleConst.BlockRunAway] != 0,
            attacker.Flags,
            rng.NextValue());
        if (fled)
        {
            Outcome = BattleOutcome.PlayerFled;
            return true;
        }

        AdvancePlayerTurn(BattleActionDelayKind.RunAway, rng);
        return false;
    }

    /// <summary>The active enemy attacks the active partner with the given technique (its basic
    /// attack on a turn).</summary>
    /// <param name="tech">The enemy's basic attack.</param>
    /// <param name="rng">The battle's random source.</param>
    public void EnemyAttack(TechData tech, IBattleRng rng) => _enemyTurn.Attack(tech, rng);

    /// <summary>The active enemy uses one of its fighter table techniques: pays the MP and deals the damage.</summary>
    /// <param name="tech">The technique picked by the enemy AI.</param>
    /// <param name="rng">The battle's random source.</param>
    /// <returns><see langword="false"/> when the enemy cannot afford the technique. The original game shows a "no MP" message and still spends the turn.</returns>
    public bool EnemyTechnique(TechData tech, IBattleRng rng) => _enemyTurn.Technique(tech, rng);

    /// <summary>The enemy switches to another living fighter.</summary>
    /// <param name="decision">The switch decision of the enemy AI.</param>
    /// <param name="rng">The battle's random source, used when the reserve is picked at random.</param>
    /// <returns>The new active slot, or -1 when there is no valid target (the turn is still spent).</returns>
    public int EnemySwitch(EnemyDecision decision, IBattleRng rng) => _enemyTurn.Switch(decision, rng);

    /// <summary>The enemy's run-away action: ends the battle as fled on success.</summary>
    /// <param name="rng">The battle's random source, one value drawn.</param>
    /// <returns>Whether the enemy fled.</returns>
    public bool EnemyRunAway(IBattleRng rng) => _enemyTurn.RunAway(rng);

    /// <summary>The enemy counter-attacks the damage it just received with the given technique.
    /// It is a reaction inside the player's turn, so it does not spend the enemy's turn.</summary>
    /// <param name="tech">The counter technique, whose effect power scales the received damage.</param>
    /// <param name="receivedDamage">Damage the enemy took from the hit it answers.</param>
    /// <param name="rng">The battle's random source.</param>
    public void EnemyCounter(TechData tech, int receivedDamage, IBattleRng rng) => _enemyTurn.Counter(tech, receivedDamage, rng);

    /// <summary>The enemy's turn: decides its action from its fighter table
    /// (<see cref="BattleEnemyAi.PickAction"/>) and executes it.</summary>
    /// <param name="rng">The battle's random source.</param>
    /// <returns>The decision taken, <see cref="EnemyDecision.None"/> when the table is empty and the enemy does nothing.</returns>
    public EnemyDecision RunEnemyTurn(IBattleRng rng) => BattleFinalEnemyTurn.Dispatch(this, _enemyTurn, rng);

    /// <summary>Decides the enemy's action from its fighter table without executing it.</summary>
    /// <param name="rng">The battle's random source, drawn by chance conditions.</param>
    /// <returns>The decision, <see cref="EnemyDecision.None"/> when no enemy is active or its table is empty.</returns>
    public EnemyDecision DecideEnemyAction(IBattleRng rng) => _enemyTurn.Decide(rng);

    /// <summary>Creates the hit resolver for one action, with this battle's boost and critical setting.</summary>
    /// <param name="rng">The battle's random source.</param>
    /// <returns>A resolver that consumes <paramref name="rng"/> for its critical rolls.</returns>
    internal BattleHitResolver Hits(IBattleRng rng) => new(Boost, AllowCritical, rng);

    /// <summary>Consumes the selected player turn before a qualified action.</summary>
    /// <returns>Whether the player's turn was selected.</returns>
    internal bool BeginPlayerTurn() => _turnExecution.Begin(BattleSide.Player, ActivePlayer);

    /// <summary>Consumes the selected player turn before a successful damaging item applies its hit.</summary>
    internal void BeginPlayerItemTurn() => _turnExecution.Begin(BattleSide.Player, ActivePlayer);

    /// <summary>Checks whether the next queued event is an ordinary turn for one side.</summary>
    /// <param name="side">Side expected to act.</param>
    /// <returns>Whether that turn is selected.</returns>
    internal bool HasSelectedTurn(BattleSide side) => _turnScheduler.IsNextTurn(side);

    /// <summary>Dispatches due non-turn events before accepting an action.</summary>
    /// <param name="rng">Battle stream used by due effects.</param>
    internal void DispatchDueEvents(IBattleRng rng) => ProcessDueEvents(rng);

    /// <summary>Consumes the selected enemy turn before enemy decision or action.</summary>
    /// <returns>Whether the selected event is the enemy's turn.</returns>
    internal bool BeginEnemyTurn() => _turnExecution.Begin(BattleSide.Enemy, ActiveEnemy);

    /// <summary>Re-arms the enemy cadence after it spent its turn.</summary>
    /// <param name="rng">Stream used by the completed action.</param>
    internal void AdvanceEnemyTurn(IBattleRng rng) => ScheduleTurn(BattleSide.Enemy, BattleActionDelayKind.NormalTurn, rng);

    /// <summary>Re-arms the enemy after an unsuccessful run-away attempt.</summary>
    /// <param name="rng">The battle random source used for the attempt.</param>
    internal void AdvanceEnemyRunAway(IBattleRng rng) => ScheduleTurn(BattleSide.Enemy, BattleActionDelayKind.RunAway, rng);

    /// <summary>Resolves an already scheduled final restoration without consuming another turn or MP.</summary>
    /// <param name="tech">Selected source technique.</param>
    /// <param name="rng">Shared battle random stream.</param>
    /// <returns>Whether the action was resolved.</returns>
    internal bool ResolveFinalRestoration(TechData tech, IBattleRng rng) => _enemyTurn.ResolveFinalRestoration(tech, rng);

    /// <summary>Gets the event queue for isolated technique effects.</summary>
    /// <returns>The shared queue.</returns>
    internal BattleTurnScheduler GetTechniqueScheduler() => _turnScheduler;

    /// <summary>Removes one matching player status event for the source revival helper.</summary>
    /// <param name="kind">Status event kind.</param>
    /// <param name="slot">Stable player slot.</param>
    internal void RemoveFirstPlayerStatus(BattleScheduledEventKind kind, int slot) => _turnScheduler.RemoveFirstStatus(kind, BattleSide.Player, slot);

    /// <summary>Rechecks a revived partner's equipment without drawing randomness.</summary>
    /// <param name="slot">Stable player party slot.</param>
    internal void RearmEquipmentRecovery(int slot) => _autoRecoveryCoordinator.RearmEquipment(slot);

    /// <summary>Consumes one pending knockout after the current action.</summary>
    /// <returns>Whether a knockout was consumed.</returns>
    internal bool ProcessPendingKnockout() => _autoRecoveryCoordinator.ProcessPendingKnockout();

    /// <summary>Queues one fallen fighter for subsequent announcement.</summary>
    /// <param name="side">Fallen fighter's side.</param>
    /// <param name="fighter">Fallen fighter.</param>
    internal void QueueKnockout(BattleSide side, BattleFighter fighter) => _autoRecoveryCoordinator.QueueKnockout(side, fighter);

    /// <summary>Applies ordinary knockout cleanup for the exact fighter whose damage resolved.</summary>
    /// <param name="side">Fighter's side.</param>
    /// <param name="fighter">Fighter that may have just fallen.</param>
    internal void AnnounceKnockout(BattleSide side, BattleFighter fighter) => _autoRecoveryCoordinator.AnnounceKnockout(side, fighter);

    /// <summary>
    /// Ends the battle once a side has no living fighter: won when every enemy slot is down
    /// (checked first, so a mutual knock-out is a win), lost when every party slot is down.
    /// An outcome already set, such as a flight, is never replaced.
    /// </summary>
    internal void CheckOutcome()
    {
        if (!_autoRecoveryCoordinator.CanCheckOutcome(Outcome))
        {
            return;
        }

        BattleBlastResolver.CancelInactive(this, _turnScheduler, false);
        if (!BattleRoster.AnyLiving(Enemies))
        {
            Outcome = BattleOutcome.Won;
        }
        else if (!BattleRoster.AnyLiving(Players))
        {
            Outcome = BattleOutcome.Lost;
        }
    }

    /// <summary>Takes the result of the most recent healing technique, leaving none for a later action.</summary>
    /// <returns>The frozen heal result, or null when the last action healed nothing.</returns>
    internal BattleRecoveryOutcome? TakeLastRecovery()
    {
        BattleRecoveryOutcome? recovery = LastRecovery;
        LastRecovery = null;
        return recovery;
    }

    /// <summary>Forgets the previous action's hits and heal result before a technique that rolls no hit.</summary>
    internal void BeginNoHitAction()
    {
        _hitSequence.Clear();
        LastRecovery = null;
    }

    /// <summary>Consumes the active fighter's pending charge after a technique.</summary>
    /// <param name="side">Side whose active fighter's charge is cleared.</param>
    internal void ConsumeCharge(BattleSide side) => _modifierCoordinator.ConsumeCharge(side);

    /// <summary>Queues the accepted enemy-only effect-7 transition for the active partner.</summary>
    /// <param name="attackerSide">Side attempting the forced return.</param>
    /// <param name="chance">Extracted effect chance in 128ths.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <returns><see langword="true"/> when an eligible active partner accepted the source roll.</returns>
    internal bool TryQueueDedigivolve(BattleSide attackerSide, int chance, IBattleRng rng) =>
        BattleDedigivolveResolver.TryQueue(attackerSide, ActivePlayer, ActivePlayerFighter, StarterDigimonIds, chance, rng, _turnScheduler);

    /// <summary>Records an item stolen from the enemy fighter so the host can commit the transfer to the player's stock.</summary>
    /// <param name="itemId">Item id taken from the enemy.</param>
    internal void SetPendingStolenItem(int itemId) => PendingStolenItem = itemId;

    /// <summary>Removes and returns the pending stolen item, clearing it for the next turn.</summary>
    /// <returns>The item id, or <see langword="null"/> when nothing was stolen this turn.</returns>
    internal int? TakePendingStolenItem()
    {
        int? item = PendingStolenItem;
        PendingStolenItem = null;
        return item;
    }

    /// <summary>Arms source item recovery in the normal scheduler without touching inventory stock.</summary>
    /// <param name="recovery">The stable fighter and source technique whose recovery is being armed or refreshed.</param>
    /// <param name="rng">Random stream for the expiry roll.</param>
    internal void QueueAutoRecovery(BattleAutoRecovery recovery, IBattleRng rng) =>
        _autoRecoveryCoordinator.Arm(recovery, rng);

    /// <summary>Applies one supported technique effect after its damage has landed.</summary>
    /// <param name="attackerSide">Side that landed the technique.</param>
    /// <param name="technique">Technique supplying the extracted effect fields.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <param name="resolvedDamage">Aggregate formula damage before HP clamping from the action's sequence, used by the drain formula.</param>
    /// <param name="landedTarget">Original target retained by a valid hit sequence for post-hit effects.</param>
    internal void ApplyTechniqueEffect(BattleSide attackerSide, TechData technique, IBattleRng rng, int resolvedDamage, BattleFighter? landedTarget = null) =>
        _ = BattleTechniqueEffectResolver.ApplyLanded(this, attackerSide, technique, rng, resolvedDamage, landedTarget);

    /// <summary>Gets the active fighter on one side.</summary>
    /// <param name="side">Requested side.</param>
    /// <returns>The active fighter, if one exists.</returns>
    internal BattleFighter? FighterFor(BattleSide side) =>
        side == BattleSide.Player ? ActivePlayerFighter : ActiveEnemyFighter;

    /// <summary>Gets a fighter by side and slot without throwing on invalid input.</summary>
    /// <param name="side">Requested side.</param>
    /// <param name="slot">Requested slot.</param>
    /// <returns>Fighter at the slot, if valid.</returns>
    internal BattleFighter? FighterAt(BattleSide side, int slot)
    {
        BattleFighter?[] fighters = side == BattleSide.Player ? Players : Enemies;
        return slot >= 0 && slot < fighters.Length ? fighters[slot] : null;
    }

    /// <summary>Resolves one already-authorized pair technique hit sequence without marking the outgoing partner as fought.</summary>
    /// <param name="active">Validated active partner.</param>
    /// <param name="target">Validated active enemy.</param>
    /// <param name="tech">Technique charged to both partners.</param>
    /// <param name="rng">Shared action random source.</param>
    internal void ResolvePairTechniqueHits(BattleFighter active, BattleFighter target, TechData tech, IBattleRng rng) =>
        LandPairTechniqueHits(target, tech, active, rng);

    /// <summary>Records the incoming partner as having fought, including when the pair technique ends the battle.</summary>
    /// <param name="incomingSlot">Validated selected reserve slot.</param>
    internal void MarkPairIncomingFought(int incomingSlot)
    {
        Fought[incomingSlot] = true;
        MarkUsedForm(incomingSlot);
    }

    /// <summary>Brings the incoming partner in after a pair technique when an enemy remains.</summary>
    /// <param name="incomingSlot">Validated selected reserve slot.</param>
    internal void ActivatePairIncoming(int incomingSlot)
    {
        ActivePlayer = incomingSlot;
        NotifyActiveFormChanged();
    }

    /// <summary>Applies the precomputed status of an ordinary technique.</summary>
    /// <param name="side">Attacking side.</param>
    /// <param name="tech">Technique used.</param>
    /// <param name="damage">Actual damage.</param>
    /// <param name="rng">Battle stream.</param>
    /// <returns>Whether the status path handled the effect.</returns>
    internal bool ApplyMarkedStatus(BattleSide side, TechData tech, int damage, IBattleRng rng) =>
        _statusCoordinator.ApplyMarkedFromSequence(side, tech, damage, _hitSequence.Events, rng);

    /// <summary>Applies a final-action paralysis marker even when a landed hit deals zero damage.</summary>
    /// <param name="hit">Frozen final hit.</param>
    /// <param name="rng">Action stream used for the status expiry.</param>
    internal void ApplyPreparedFinalStatus(BattleHitEvent hit, IBattleRng rng) =>
        _statusCoordinator.ApplyMarkedTechniqueStatus(BattleSide.Enemy, hit.Effect, hit.StatusStrength, rng);

    /// <summary>Gets the active slot of one side.</summary>
    /// <param name="side">Requested side.</param>
    /// <returns>The active slot, or -1 when no fighter is active.</returns>
    internal int ActiveSlot(BattleSide side) => side == BattleSide.Player ? ActivePlayer : ActiveEnemy;

    /// <summary>Resolves and traces a fixed target's hit sequence, preserving the source stop on a knock-out.</summary>
    /// <param name="side">Side rolling the hits.</param>
    /// <param name="tech">Technique that determines the sequence count.</param>
    /// <param name="attackerStats">The attacker's resolved stats for the triple-hit equipment check. Pass null for a counter-attack.</param>
    /// <param name="target">Fighter receiving the sequence.</param>
    /// <param name="isCounter">Whether events append as a counter-reaction.</param>
    /// <param name="resolve">Function resolving one indexed hit's accuracy and raw damage.</param>
    /// <returns>Total HP actually removed by the sequence.</returns>
    internal int ResolveHitSequence(BattleSide side, TechData tech, BattleStats? attackerStats, BattleFighter target, bool isCounter, Func<int, BattleHitResult> resolve) =>
        _hitSequence.Resolve(side, tech, attackerStats, target, isCounter, resolve, () => CheckHitOutcome(side, target));

    /// <summary>Resolves one prepared final hit, optionally omitting only its knockout queue insertion.</summary>
    /// <param name="tech">Selected technique.</param>
    /// <param name="target">Original target.</param>
    /// <param name="hit">Frozen decision.</param>
    /// <param name="suppressKnockout">Whether the triggering script suppresses the event.</param>
    /// <returns>HP removed.</returns>
    internal int ResolvePreparedFinalHit(TechData tech, BattleFighter target, BattleHitResult hit, bool suppressKnockout) =>
        _hitSequence.Resolve(BattleSide.Enemy, tech, null, target, false, _ => hit, () => BattlePreparedFinalOutcome.Check(this, target, suppressKnockout));

    /// <summary>The enemy side brings in its first living slot, scanned from slot 0 as the source knockout event
    /// does, when the active one falls to a hit or periodic damage; a fighter it switched out earlier comes back first.</summary>
    internal void ResolveEnemyReserve()
    {
        if (_autoRecoveryCoordinator.CanResolveEnemyReserve(ActiveEnemyFighter))
        {
            ActiveEnemy = BattleRoster.FirstLivingIndex(Enemies);
        }
    }

    /// <summary>Charges the blast gauge from the last qualifying enemy action and triggers the blast if the threshold is reached.</summary>
    /// <param name="totalDamage">Qualified damage reported by the enemy action.</param>
    /// <param name="rng">Shared random stream for partner-specific return delays.</param>
    internal void TickBlastGauge(int totalDamage, IBattleRng rng) =>
        BattleBlastResolver.TryTickAndTrigger(this, ActivePlayer, ActivePlayerFighter, totalDamage, _turnScheduler, rng);

    /// <summary>Invokes the active-form-changed callback so that the presentation layer can refresh its catalog.</summary>
    internal void NotifyActiveFormChanged() => NotifyActiveFormChanged(null);

    /// <summary>Invokes the active-form-changed callback and records the scheduled-event cause so the presentation
    /// layer can play the matching return entrance instead of an instant rebuild.</summary>
    /// <param name="cause">The scheduled event that caused the form change, or <see langword="null"/> for causes that
    /// do not own a return entrance (blast trigger, digivolution command).</param>
    internal void NotifyActiveFormChanged(BattleScheduledEventKind? cause)
    {
        PendingFormChangeEventKind = cause;
        ActiveFormChangedCallback?.Invoke();
    }

    /// <summary>Returns and clears the pending form-change event kind so the trigger is consumed exactly once.</summary>
    /// <returns>The kind, or <see langword="null"/> when no return entrance is pending.</returns>
    internal BattleScheduledEventKind? ConsumePendingFormChangeEventKind()
    {
        var kind = PendingFormChangeEventKind;
        PendingFormChangeEventKind = null;
        return kind;
    }

    /// <summary>Restores temporary partners and cancels their return events before committing a finished battle.</summary>
    internal void EndTemporaryForms() => BattleBlastResolver.CancelInactive(this, _turnScheduler, true);

    /// <summary>Seeds the EU relative queue with the encounter opening rule.</summary>
    /// <param name="ambushChance">Encounter ambush probability, or zero when disabled.</param>
    /// <param name="rng">Shared injected battle random source.</param>
    private void SeedTurnClock(int ambushChance, IBattleRng rng) =>
        _turnScheduler.InitializeOpening(
            BattleFighterTiming.SpeedOf(ActivePlayerFighter),
            BattleFighterTiming.SpeedOf(ActiveEnemyFighter),
            ambushChance,
            ActivePlayerFighter?.Stats.Level ?? 0,
            ActiveEnemyFighter?.Stats.Level ?? 0,
            rng);

    /// <summary>Applies an item and advances timed events with separately selected streams.</summary>
    /// <param name="item">Item selected by the player.</param>
    /// <param name="itemRng">Random source used by the item itself.</param>
    /// <param name="eventRng">Battle stream used for due events.</param>
    /// <returns>Whether the item spent the turn.</returns>
    private bool PlayerItemCore(BattleItem item, IBattleRng itemRng, IBattleRng eventRng)
    {
        var attacker = ActivePlayerFighter;
        if (attacker is not { IsKnockedOut: false } || (attacker.Flags & FighterFlags.Confused) != 0 || !_turnScheduler.IsNextTurn(BattleSide.Player) || !BattleItemEffects.TryApplyAction(item, this, itemRng, BeginPlayerTurn))
        {
            return false;
        }

        MarkFought();
        AdvancePlayerTurn(eventRng);
        return true;
    }

    /// <summary>Checks the hit target's knockout before updating the battle outcome.</summary>
    /// <param name="side">Attacking side.</param>
    /// <param name="target">Original hit target.</param>
    /// <returns>Whether the battle ended.</returns>
    private bool CheckHitOutcome(BattleSide side, BattleFighter target)
    {
        QueueKnockout(BattlePoisonRules.Opposite(side), target);
        CheckOutcome();
        return Outcome != BattleOutcome.None;
    }

    /// <summary>Resolves all of the player's ordered hits, then permits at most one enemy counter-reaction.</summary>
    /// <param name="target">Enemy targeted for the whole action.</param>
    /// <param name="tech">Technique that determines count, hit rule and effect.</param>
    /// <param name="attacker">Player that started the action.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <param name="technique">Whether to use the magic-aware technique resolver.</param>
    private void LandPlayerHits(BattleFighter target, TechData tech, BattleFighter attacker, IBattleRng rng, bool technique)
    {
        int damage = ResolveHitSequence(BattleSide.Player, tech, attacker.Stats, target, false, hitIndex => BattleTechniqueStatusDecision.MarkPlayer(this, tech, target, rng, technique, BattleKnockOutResolver.MarkPlayer(this, tech, target, rng, technique, ResolvePlayerHit(tech, DoubleMagicTechniqueSelector.DamageTechniqueForHit(tech, Techs, hitIndex), attacker, target, rng, technique))));
        bool sleepingAtReaction = ApplyPlayerEffectAfterHits(tech, target, damage, _hitSequence.ResolvedDamage, rng, technique);
        CheckOutcome();
        ReactToPlayerHits(target, damage, rng, BattleTechniqueStatusDecision.SuppressCounter(sleepingAtReaction, technique, tech.Icon));
        MarkFought();
        AdvancePlayerTurn(rng);
        CheckOutcome();
    }

    /// <summary>Resolves a pair technique's damage and post-hit effects without crediting the outgoing partner.</summary>
    /// <param name="target">Enemy targeted by the pair technique.</param>
    /// <param name="tech">Pair technique resolved through the normal technique pipeline.</param>
    /// <param name="attacker">Outgoing partner participating in the technique.</param>
    /// <param name="rng">Shared battle random source.</param>
    private void LandPairTechniqueHits(BattleFighter target, TechData tech, BattleFighter attacker, IBattleRng rng)
    {
        int damage = ResolveHitSequence(BattleSide.Player, tech, attacker.Stats, target, false, hitIndex => BattleTechniqueStatusDecision.MarkPlayer(this, tech, target, rng, true, BattleKnockOutResolver.MarkPlayer(this, tech, target, rng, true, ResolvePlayerHit(tech, DoubleMagicTechniqueSelector.DamageTechniqueForHit(tech, Techs, hitIndex), attacker, target, rng, technique: true))));
        bool sleepingAtReaction = ApplyPlayerEffectAfterHits(tech, target, damage, _hitSequence.ResolvedDamage, rng, ordinaryTechnique: true);
        CheckOutcome();
        ReactToPlayerHits(target, damage, rng, BattleTechniqueStatusDecision.SuppressCounter(sleepingAtReaction, true, tech.Icon));
        AdvancePlayerTurn(rng);
        CheckOutcome();
    }

    /// <summary>Resolves one player hit with the selected basic or technique accuracy rule.</summary>
    /// <param name="accuracyTechnique">Technique supplying the accuracy rule.</param>
    /// <param name="damageTechnique">Technique supplying the damage fields.</param>
    /// <param name="attacker">Player using it.</param>
    /// <param name="target">Enemy receiving it.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <param name="technique">Whether the technique resolver is required.</param>
    /// <returns>The resolved hit result.</returns>
    private BattleHitResult ResolvePlayerHit(TechData accuracyTechnique, TechData damageTechnique, BattleFighter attacker, BattleFighter target, IBattleRng rng, bool technique) =>
        technique ? Hits(rng).Technique(accuracyTechnique, damageTechnique, attacker, target, enemyAttacker: false) : Hits(rng).Basic(damageTechnique, attacker, target, enemyAttacker: false);

    /// <summary>Applies an ordinary landed technique effect once, while multi-hit itself is represented by its ordered events.</summary>
    /// <param name="tech">Technique that may carry a supported non-multi effect.</param>
    /// <param name="target">Original enemy target of the valid hit sequence.</param>
    /// <param name="damage">Total HP actually removed by the action, used for the wake-on-hit roll only.</param>
    /// <param name="resolvedDamage">Total formula damage before HP clamping, fed to the drain formula.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <param name="ordinaryTechnique">Whether effect 6 was already resolved as an ordinary technique.</param>
    /// <returns>Whether the target was sleeping when the reaction branch was selected.</returns>
    private bool ApplyPlayerEffectAfterHits(TechData tech, BattleFighter target, int damage, int resolvedDamage, IBattleRng rng, bool ordinaryTechnique = false)
    {
        bool wasAsleep = (target.Flags & FighterFlags.Asleep) != 0;
        bool statusHandled = ordinaryTechnique && ApplyMarkedStatus(BattleSide.Player, tech, damage, rng);
        bool sleepingAtReaction = (target.Flags & FighterFlags.Asleep) != 0;
        if (BattleTechniqueStatusDecision.ShouldWake(wasAsleep, damage))
        {
            _ = TryWakeOnHit(BattleSide.Enemy, damage, rng);
        }

        if (BattleTechniqueStatusDecision.ShouldApplyOther(AnyActionHitLanded, tech, statusHandled, ordinaryTechnique))
        {
            ApplyTechniqueEffect(BattleSide.Player, tech, rng, resolvedDamage, target);
        }

        return sleepingAtReaction;
    }

    /// <summary>Runs the one permissible enemy reaction after a living enemy received positive action damage.</summary>
    /// <param name="target">Enemy targeted by the action.</param>
    /// <param name="damage">Total damage actually landed. The counter requires positive damage because it replies to received damage, not merely a landed hit.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <param name="suppressCounter">Whether sleep or technique type precludes a counter.</param>
    private void ReactToPlayerHits(BattleFighter target, int damage, IBattleRng rng, bool suppressCounter)
    {
        if (damage > 0 && !target.IsKnockedOut && Outcome == BattleOutcome.None && !suppressCounter)
        {
            _enemyTurn.TryCounter(damage, rng);
        }

        ResolveEnemyReserve();
    }

    /// <summary>Re-arms the player cadence with the current action stream.</summary>
    /// <param name="rng">Stream used by the completed action.</param>
    private void AdvancePlayerTurn(IBattleRng rng) => ScheduleTurn(BattleSide.Player, BattleActionDelayKind.NormalTurn, rng);

    /// <summary>Re-arms the player cadence after an action family that consumes the shared random stream.</summary>
    /// <param name="kind">Qualified delay family for the completed player action.</param>
    /// <param name="rng">The battle random source used by that action.</param>
    private void AdvancePlayerTurn(BattleActionDelayKind kind, IBattleRng rng) => ScheduleTurn(BattleSide.Player, kind, rng);

    /// <summary>Consumes the due side event once and schedules its replacement from current fighter values.</summary>
    /// <param name="side">Side that completed an action.</param>
    /// <param name="kind">Qualified replacement delay family.</param>
    /// <param name="rng">Battle random stream at this scheduling boundary.</param>
    private void ScheduleTurn(BattleSide side, BattleActionDelayKind kind, IBattleRng rng)
    {
        ProcessDueEvents(rng);
        _turnExecution.Complete(side);
        var own = FighterFor(side);
        var other = FighterFor(BattlePoisonRules.Opposite(side));
        _turnScheduler.EnqueueActionTurn(side, kind, BattleFighterTiming.SpeedOf(own), BattleFighterTiming.SpeedOf(other), BattleFighterTiming.SpiritOf(own), rng);
        ProcessDueEvents(rng);
        _autoRecoveryCoordinator.ProcessIfImmediate(DeferKnockoutDispatch);
    }

    /// <summary>Consumes every due modifier and status event before the next ordinary action.</summary>
    /// <param name="rng">Battle stream at the scheduling boundary.</param>
    private void ProcessDueEvents(IBattleRng rng)
    {
        bool any;
        do
        {
            any = false;
            while (_modifierCoordinator.ProcessNextExpiry())
            {
                any = true;
            }

            if (_statusCoordinator.ProcessDueEvents())
            {
                any = true;
            }

            any = _autoRecoveryCoordinator.ProcessDueEvents(rng) || any;
        }
        while (any);
    }

    /// <summary>Records that the active partner took a turn, so it gets a share of the experience.</summary>
    private void MarkFought()
    {
        if (ActivePlayer >= 0 && ActivePlayer < Fought.Length)
        {
            Fought[ActivePlayer] = true;
            MarkUsedForm(ActivePlayer);
        }
    }

    /// <summary>Records the current permanent form of one party slot after a legal action.</summary>
    /// <param name="slot">Party slot that acted.</param>
    private void MarkUsedForm(int slot) => _usedForms.Mark(slot, FighterAt(BattleSide.Player, slot));
}
