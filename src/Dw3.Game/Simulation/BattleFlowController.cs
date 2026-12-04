using Dw3.Data.Battle;
using Dw3Production.Conversion;

namespace Dw3Production.Simulation;

/// <summary>
/// The battle's turn flow, the thin engine-free wrapper over the <see cref="BattleState"/> that
/// the presentation drives. It owns the menu phase (player command vs enemy turn), the six
/// commands of the battle menu (attack, technique, digivolve, switch, item, run), the digivolution and item
/// catalogues, and a one-line message. Every rule delegates to <see cref="BattleState"/>: damage,
/// fleeing, digivolving, switching, items and the conditional-turn scheduler all stay in the
/// simulation core, and victory or defeat come from its outcome check.
/// </summary>
public sealed class BattleFlowController
{
    private readonly BattleFinalScriptGate _finalScriptGate = new();
    private readonly BattleFinalNaturalFailureGuard _finalNaturalGuard = new();
    private BattleFinalFlow? _finalFlow;
    private BattleFinalWeaknessCoordinator? _finalWeakness;

    /// <summary>Gets the recoverable preflight failure for the final natural action.</summary>
    public string? FinalActionFailure => _finalScriptGate.Failure;

    /// <summary>Gets the retained exception after an interrupted final natural preparation.</summary>
    public Exception? FinalNaturalPreparationFailure => _finalNaturalGuard.Failure;

    /// <summary>Gets a value indicating whether the final enemy is in its weakness lifecycle.</summary>
    public bool FinalEnemyWeakened => _finalWeakness?.Weakened == true;

    /// <summary>Gets the final-encounter presentation awaiting host acknowledgement.</summary>
    public BattleFinalPresentation FinalPresentation => _finalFlow?.Presentation ?? BattleFinalPresentation.None;

    /// <summary>Gets the player technique recorded for the last final enemy.</summary>
    public int FinalRecordedTechniqueId => _finalFlow?.RecordedTechniqueId ?? 0;

    /// <summary>Gets the detached final copied technique, when prepared.</summary>
    public TechData? FinalCopiedTechnique => _finalFlow?.CopiedTechnique;

    /// <summary>Gets or sets the extracted visual mappings used when the final technique is assembled.</summary>
    public FinalVisualMappings? FinalVisuals { get; set; }

    /// <summary>Gets the damage captured before the final special action set HP to one.</summary>
    public int FinalOneHpDamage => _finalFlow?.OneHpDamage ?? 0;

    /// <summary>Gets the selected technique id for the one-HP final action.</summary>
    public int FinalOneHpTechniqueId => _finalFlow?.OneHpTechniqueId ?? 0;

    /// <summary>Gets the explicit waiting final fighter entrance, if any.</summary>
    public BattleFinalEntranceRequest? FinalEntrance => FinalPresentation switch
    {
        BattleFinalPresentation.SecondEntrance when State.Enemies[1] is { } fighter => new(FinalPresentation, 1, fighter),
        BattleFinalPresentation.LastEntrance when State.Enemies[2] is { } fighter => new(FinalPresentation, 2, fighter),
        _ => null,
    };

    /// <summary>Gets or sets the technique used by the Attack command: the active partner's first learned skill,
    /// which is how the original menu resolves its basic attack.</summary>
    public TechData PlayerBasicTech { get; set; } = new();

    /// <summary>Gets or sets the enemy's basic attack, the first technique of its fighter table entry.</summary>
    public TechData EnemyBasicTech { get; set; } = new();

    /// <summary>Gets or sets the active partner's techniques listed in the Technique submenu. The host refreshes it when the active partner changes.</summary>
    public IReadOnlyList<BattleTechnique> PlayerTechniques { get; set; } = [];

    /// <summary>Gets or sets the technique catalogue (id to resolved technique), used to resolve the enemy's
    /// fighter table techniques on its turn. It is copied into the battle state at <see cref="Start"/>.</summary>
    public IReadOnlyDictionary<int, TechData> Techs { get; set; } = new Dictionary<int, TechData>();

    /// <summary>Gets or sets the Digimon forms the active partner can digivolve into,
    /// for the Digivolve submenu. The host refreshes it when the active partner changes.</summary>
    public IReadOnlyList<int> PlayerDigivolutions { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether Digivolve commands must be present in the session-backed form catalogue.</summary>
    public bool EnforceDigivolutionCatalog { get; set; }

    /// <summary>Gets or sets source-backed technique menus keyed by the active partner form.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<BattleTechnique>> PlayerTechniquesByForm { get; set; } = new Dictionary<int, IReadOnlyList<BattleTechnique>>();

    /// <summary>Gets or sets source-backed basic attacks keyed by the active partner form.</summary>
    public IReadOnlyDictionary<int, TechData> PlayerBasicTechByForm { get; set; } = new Dictionary<int, TechData>();

    /// <summary>Gets or sets source-qualified pair relations keyed by the outgoing active form.</summary>
    public IReadOnlyDictionary<int, PairTechniqueDefinition> PairTechniquesByForm { get; set; } = new Dictionary<int, PairTechniqueDefinition>();

    /// <summary>Gets or sets the session-backed callback that rebuilds active-partner catalogues before form actions refresh.</summary>
    public Action? ActivePartnerCatalogRefresher { get; set; }

    /// <summary>Gets or sets the battle item catalogue keyed by item id. An item missing from it cannot be used.</summary>
    public IReadOnlyDictionary<int, BattleItem> Items { get; set; } = new Dictionary<int, BattleItem>();

    /// <summary>Gets or sets the bag: item id to how many the party holds. Using an item
    /// decrements it, and the item menu lists only the ids with a positive count.</summary>
    public Dictionary<int, int> ItemStock { get; set; } = [];

    /// <summary>Gets or sets the item names as text token streams, keyed by item id, decoded with the battle item catalogue. They fill the item message.</summary>
    public IReadOnlyDictionary<int, BattleTextLine> ItemText { get; set; } = new Dictionary<int, BattleTextLine>();

    /// <summary>Gets or sets the map from fighter id to the name id of the Digimon name table. Enemies take it from their fighter table entry, partners from their Digimon entry.</summary>
    public IReadOnlyDictionary<int, int> NameIds { get; set; } = new Dictionary<int, int>();

    /// <summary>Gets or sets the battle text catalogue. When null, menu lines and messages are <see cref="BattleTextLine.Missing"/> and the battle still runs.</summary>
    public BattleTextCatalog? Text { get; set; }

    /// <summary>Gets the text of the last message, with the actor, technique or item names substituted. <see cref="BattleTextLine.Missing"/> when no message is pending.</summary>
    public BattleTextLine MessageText { get; private set; } = BattleTextLine.Missing;

    /// <summary>Gets the battle state the flow drives, replaced at each <see cref="Start"/>.</summary>
    public BattleState State { get; private set; } = new();

    /// <summary>Gets whose turn it is, or <see cref="BattleFlowPhase.Ended"/> once an outcome is known.</summary>
    public BattleFlowPhase Phase { get; private set; } = BattleFlowPhase.PlayerCommand;

    /// <summary>Gets the pending action-sequence context captured after a damaging command commits.
    /// Null when no sequence is pending. The host must call <see cref="ConsumeSequenceContext"/> before ticking.</summary>
    public ActionSequenceContext? PendingSequenceContext { get; private set; }

    /// <summary>Gets the roster displayed until script completion.</summary>
    public BattleSequencePresentation SequencePresentation { get; } = new();

    /// <summary>Gets the result message shown once the action's script ended, until Cross closes its last page.
    /// Null outside that part of the action.</summary>
    public BattleActionResult? ActionResult { get; private set; }

    /// <summary>Gets the number of message lines currently revealed: the result message reveals its lines one by
    /// one, every other message shows both lines at once.</summary>
    public int MessageLines => ActionResult?.Reveal.VisibleLines ?? 2;

    /// <summary>Gets a value indicating whether the message's continuation arrow is shown.</summary>
    public bool MessageArrow => ActionResult?.Reveal.Arrow ?? true;

    /// <summary>Gets the debug label of the last message, written to the action log. Empty when no message is shown.</summary>
    public string Message { get; private set; } = string.Empty;

    /// <summary>Gets a value indicating whether the battle message is shown below the action area. Menus never retain it.</summary>
    public bool MessageVisible { get; private set; }

    /// <summary>Gets the outcome of the battle state, <see cref="BattleOutcome.None"/> while the battle goes on.</summary>
    public BattleOutcome Outcome => State.Outcome;

    /// <summary>Acknowledges the currently pending final presentation boundary.</summary>
    /// <param name="expected">Boundary whose successful completion is acknowledged.</param>
    /// <param name="rng">Shared battle random stream.</param>
    /// <returns>Whether a pending boundary advanced.</returns>
    public bool AcknowledgeFinalPresentation(BattleFinalPresentation expected, IBattleRng rng) =>
        _finalFlow?.Acknowledge(expected, rng, AdvancePhase, () => false) == true;

    /// <summary>Begins a battle from an already-initialised state, on the player's turn.</summary>
    /// <param name="state">The initialised state, whose technique catalogue is replaced by <see cref="Techs"/>.</param>
    public void Start(BattleState state)
    {
        _finalWeakness?.Close();
        _finalNaturalGuard.ResetFor(state);
        PendingSequenceContext = null;
        State = state;
        _finalFlow = new BattleFinalFlow(state) { VisualMappings = FinalVisuals };
        _finalWeakness = new BattleFinalWeaknessCoordinator(state);
        State.DeferKnockoutDispatch = true;
        State.Techs = Techs;
        State.ActiveFormChangedCallback = RefreshActivePartnerCatalog;
        RefreshActivePartnerCatalog();
        Phase = State.NextActor == BattleSide.Player ? BattleFlowPhase.PlayerCommand : BattleFlowPhase.EnemyTurn;
        ClearMessage();
    }

    /// <summary>Hides the flow's message once a caller box replaced it, as the source closes each message box with
    /// its caller (an entrance's caller names the incoming fighter in its own box).</summary>
    public void DismissMessage() => ClearMessage();

    /// <summary>Refreshes session-backed forms and form-selected actions after a transformation or switch.</summary>
    public void RefreshActivePartnerCatalog()
    {
        ActivePartnerCatalogRefresher?.Invoke();
        BattleFighter? active = State.ActivePlayerFighter;
        if (active is null)
        {
            return;
        }

        if (PlayerBasicTechByForm.TryGetValue(active.Id, out TechData? basic))
        {
            PlayerBasicTech = basic;
        }

        if (PlayerTechniquesByForm.TryGetValue(active.Id, out IReadOnlyList<BattleTechnique>? techniques))
        {
            PlayerTechniques = techniques;
        }
    }

    /// <summary>Resolves the player's command and advances the phase. <paramref name="arg"/> is
    /// the technique id (Technique), the Digimon form id (Digivolve), the partner slot (Switch)
    /// or the item id (Item), ignored for Attack and Flee. Returns false when the command was
    /// not spendable (an unaffordable technique, a barred digivolution, an invalid switch or a
    /// missing item), leaving the menu open.</summary>
    /// <param name="command">The command picked in the root menu or a submenu.</param>
    /// <param name="arg">Technique id, form id, party slot (0..2) or item id, depending on <paramref name="command"/>.</param>
    /// <param name="rng">The battle's random source, drawn by hits and run away.</param>
    /// <returns><see langword="true"/> when the turn was spent and the phase advanced, <see langword="false"/> outside the player's turn or for a refused command.</returns>
    public bool Choose(BattleCommand command, int arg, IBattleRng rng)
    {
        if (Phase != BattleFlowPhase.PlayerCommand)
        {
            return false;
        }

        if (!PrepareTurn(BattleSide.Player, rng) || !IsCommandEnabled(command))
        {
            return false;
        }

        if (State.TryLosePlayerTurnToParalysis(rng))
        {
            AdvancePhase();
            return true;
        }

        SequencePresentation.Capture(State);
        var actor = State.ActivePlayerFighter;
        bool spent = command switch
        {
            BattleCommand.Attack => ChooseAttack(actor, rng),
            BattleCommand.Technique => ChooseTechnique(actor, arg, rng),
            BattleCommand.Digivolve => ChooseDigivolve(actor, arg, rng),
            BattleCommand.Switch => ChooseSwitch(arg, rng),
            BattleCommand.Item => ChooseItem(actor, arg, rng),
            BattleCommand.Flee => ChooseFlee(actor, rng),
            _ => true,
        };
        if (!spent)
        {
            return false;
        }

        AdvancePhase();
        return true;
    }

    /// <summary>Resolves the active form's configured pair technique with one selected reserve partner.</summary>
    /// <param name="incomingSlot">Party slot of the selected incoming partner.</param>
    /// <param name="rng">The shared battle random source.</param>
    /// <returns>Whether the source-qualified pair action spent the turn.</returns>
    public bool ChoosePairTechnique(int incomingSlot, IBattleRng rng) => BattlePairTechniqueConsumer.TryChoose(this, incomingSlot, rng);

    /// <summary>Returns whether a selected reserve currently satisfies the active form's source pair relation.</summary>
    /// <param name="incomingSlot">Party slot proposed by the switch menu.</param>
    /// <returns>Whether the pair command can be confirmed without mutating battle state.</returns>
    public bool CanChoosePairTechnique(int incomingSlot) => BattlePairTechniqueSelection.TryResolve(this, incomingSlot, out _, out _, out _);

    /// <summary>Resolves the enemy's turn: it decides its action from its battle table
    /// (attack/technique/switch/run-away; its counter-attack fires inside the player's hit) and
    /// executes it, then advances the phase. Does nothing outside the enemy's turn.</summary>
    /// <param name="rng">The battle's random source, drawn by the action conditions and the hit.</param>
    public void EnemyAct(IBattleRng rng)
    {
        BattleFlowPhase? interrupted = _finalScriptGate.PrepareEnemy(this, () => BattleFinalFlow.PrepareEnemy(
            () => Phase,
            () => PrepareTurn(BattleSide.Enemy, rng),
            _finalFlow,
            () => _finalWeakness?.TrySkipEnemyTurn(rng) == true,
            AdvancePhase,
            () => _finalWeakness?.TryBeginRestoration(rng) == true,
            () => _finalWeakness?.RestorationBlocked == true));
        if (interrupted is { } phase)
        {
            Phase = phase;
            return;
        }

        SequencePresentation.Capture(State);
        if (_finalNaturalGuard.TryStart(State, rng, out var natural, out bool blocked))
        {
            if (blocked)
            {
                return;
            }

            PendingSequenceContext = _finalScriptGate.Attach(natural);
            SetMessage("technique", NameTokens(State.ActiveEnemyFighter));
            AdvancePhase();
            return;
        }

        // Capture identities before the action mutates state (KO may swap the active fighters).
        int attackerId = State.ActiveEnemyFighter?.Id ?? 0;
        int targetId = State.ActivePlayerFighter?.Id ?? 0;
        var decision = State.RunEnemyTurn(rng);
        TryCaptureEnemySequenceContext(decision, attackerId, targetId);
        PendingSequenceContext = _finalScriptGate.Attach(PendingSequenceContext);
        var enemy = State.ActiveEnemyFighter;
        SetMessage(decision.Kind is EnemyActionKind.Technique1 or EnemyActionKind.Technique2 ? "technique" : "actor", NameTokens(enemy));
        AdvancePhase();
    }

    /// <summary>
    /// The six-command root menu lines, greyed by the active fighter's state:
    /// attack/technique/digivolve are greyed while
    /// asleep, digivolve while <see cref="FighterFlags.NoDigivolve"/> is set, and everything but Switch once the
    /// active partner is knocked out (the manual Switch is the only command left then).
    /// </summary>
    /// <returns>Six lines in <see cref="BattleCommand"/> order, each with its enabled state.</returns>
    public IReadOnlyList<BattleMenuLine> RootMenuLines()
    {
        var fighter = State.ActivePlayerFighter;
        bool asleep = fighter is { } f && (f.Flags & FighterFlags.Asleep) != 0;
        bool confused = fighter is { } h && (h.Flags & FighterFlags.Confused) != 0;
        bool noDigivolve = fighter is { } g && (g.Flags & FighterFlags.NoDigivolve) != 0;
        bool noSwitch = fighter is { } i && (i.Flags & FighterFlags.NoSwitch) != 0;
        bool knockedOut = fighter is not { IsKnockedOut: false };
        bool hasLivingReserve = State.Players.Where((_, index) => index != State.ActivePlayer).Any(BattleRoster.IsLiving);
        bool switchEnabled = knockedOut ? hasLivingReserve : !confused && !noSwitch;
        return
        [
            Line(0, !knockedOut && !asleep), Line(1, !knockedOut && !asleep && !confused),
            Line(2, !knockedOut && !asleep && !confused && !noDigivolve), Line(3, switchEnabled),
            Line(4, !knockedOut && !confused), Line(5, !knockedOut && !asleep && !confused && !noSwitch),
        ];
    }

    /// <summary>Force-ends the battle with the given outcome: the test driver sets the battle's result directly,
    /// so a defeat can be exercised without a contrived fight. Production reaches Ended through
    /// <see cref="AdvancePhase"/> after the outcome check fires.</summary>
    /// <param name="outcome">Outcome written to the battle state.</param>
    public void EndBattle(BattleOutcome outcome)
    {
        PendingSequenceContext = null;
        State.Outcome = outcome;
        Phase = BattleFlowPhase.Ended;
    }

    /// <summary>Consumes and returns the pending sequence context captured after a damaging command committed.
    /// Clears <see cref="PendingSequenceContext"/>. When null is returned the phase must not be ActionSequence.</summary>
    /// <returns>The pending context, or null when no sequence was queued.</returns>
    public ActionSequenceContext? ConsumeSequenceContext()
    {
        var ctx = BattleSequenceBoundary.Take(PendingSequenceContext, out var remaining);
        PendingSequenceContext = remaining;
        return ctx;
    }

    /// <summary>
    /// Starts the result message of an action whose script ended, built from its frozen hit events. The battle
    /// stays in its action until <see cref="StepActionResult"/> reports the last page closed.
    /// </summary>
    /// <param name="context">Frozen context of the finished action.</param>
    /// <returns>Whether the action has a result message to show.</returns>
    public bool BeginActionResult(ActionSequenceContext context)
    {
        ActionResult = BattleActionResult.Create(context, ShowResultPage);
        return ActionResult is not null;
    }

    /// <summary>Starts a deferred action-event result page.</summary>
    /// <param name="page">The event result.</param>
    public void BeginActionEventPage(BattleActionResultPage page) => ActionResult = new BattleActionResult([page], ShowResultPage);

    /// <summary>Advances the result message one source frame. <see cref="CompleteActionSequence"/> drops it.</summary>
    /// <param name="confirmPressed">Whether Cross was newly pressed this frame.</param>
    /// <returns>Whether the result message is over (or there is none).</returns>
    public bool StepActionResult(bool confirmPressed)
    {
        ActionResult?.Step(confirmPressed);
        return ActionResult?.IsComplete != false;
    }

    /// <summary>Closes the result message and its box, as the source's message task ends with its action:
    /// after the last page on completion, or at once when the action is cancelled.</summary>
    public void CloseActionResult()
    {
        ActionResult = null;
        ClearMessage();
    }

    /// <summary>Completes a running action sequence and advances to the next turn phase.
    /// Must be called by the host when the timeline's End opcode fires or when it is cancelled.</summary>
    public void CompleteActionSequence() => BattleSequenceBoundary.Complete(PendingSequenceContext, CompleteActionSequenceCore);

    /// <summary>Acknowledges restoration only with its validated detached action script.</summary>
    /// <param name="script">Detached action script.</param>
    /// <param name="rng">Shared battle random stream.</param>
    /// <returns>Whether restoration started.</returns>
    internal bool AcknowledgeFinalRestoration(BattleActionScript script, IBattleRng rng) =>
        BattleFinalAcknowledgement.TryStart(this, script, () => _finalFlow?.Acknowledge(
            BattleFinalPresentation.RestorationAnnouncement, rng, AdvancePhase, () => StartFinalRestoration(rng)) == true);

    /// <summary>Restores an uncommitted final action after playback cancellation.</summary>
    /// <param name="context">Prepared action retained by its runner.</param>
    internal void RestoreFinalSequence(ActionSequenceContext context) => PendingSequenceContext = context;

    /// <summary>Transfers a prepared retaliation to the same sequence runner.</summary>
    /// <param name="context">Prepared enemy action.</param>
    internal void StartFinalRetaliation(ActionSequenceContext context)
    {
        SequencePresentation.Capture(State);
        PendingSequenceContext = context;
    }

    /// <summary>Expedites an existing weakness expiry after the retaliation result pages.</summary>
    internal void FinishFinalRetaliation() => State.GetTechniqueScheduler().ExpediteFinalWeaknessEnd();

    /// <summary>Attaches the detached script validated for the pending restoration action.</summary>
    /// <param name="script">Previously validated script.</param>
    internal void AttachFinalRestorationScript(BattleActionScript script) =>
        PendingSequenceContext = PendingSequenceContext! with { FrozenScript = script };

    /// <summary>Provides the script source used to preflight final natural actions.</summary>
    /// <param name="scripts">Action-script source used by the sequence runner.</param>
    internal void ConfigureFinalScripts(IActionScriptProvider scripts) => _finalScriptGate.Configure(scripts);

    /// <summary>Records a qualifying final-battle technique after playback starts.</summary>
    /// <param name="context">Frozen action presentation context.</param>
    internal void RecordFinalTechniqueStarted(ActionSequenceContext context)
    {
        _finalFlow?.RecordTechnique(context.FinalRecordableTechniqueId);
        _finalWeakness?.Started(context);
    }

    /// <summary>Freezes a pair action using the same presentation boundary as an ordinary technique.</summary>
    /// <param name="technique">Selected pair technique.</param>
    /// <param name="attackerId">Outgoing fighter before resolution.</param>
    /// <param name="targetId">Original enemy before resolution.</param>
    /// <param name="rng">Action random stream retained for a final reaction.</param>
    internal void CapturePairSequence(TechData technique, int attackerId, int targetId, IBattleRng rng) =>
        TryCapturePlayerSequenceContext(technique, attackerId, targetId, rng);

    /// <summary>Advances the shared phase machine after a pair action has spent the player's turn.</summary>
    internal void AdvanceAfterPairTechnique() => AdvancePhase();

    /// <summary>Retains a failed final enemy boundary without redispatching it.</summary>
    /// <param name="error">Observed preparation exception.</param>
    internal void RecordFinalNaturalFailure(Exception error) => _finalNaturalGuard.Record(error);

    /// <summary>Prepares the player action boundary for a pair command.</summary>
    /// <param name="rng">Shared battle stream for due events.</param>
    /// <returns>Whether the player's turn remains selected.</returns>
    internal bool PreparePairTurn(IBattleRng rng) => PrepareTurn(BattleSide.Player, rng);

    /// <summary>Completes a sequence after its guarded boundary.</summary>
    private void CompleteActionSequenceCore()
    {
        PendingSequenceContext = null;
        ActionResult = null;

        // AdvancePhase checks PendingSequenceContext (now null) so it will not re-enter ActionSequence.
        AdvancePhase();
    }

    /// <summary>Gets whether a root command is enabled for the active fighter, matching the displayed line.</summary>
    /// <param name="command">Root command being submitted by an input or API caller.</param>
    /// <returns>Whether the command is enabled and may reach the simulation.</returns>
    private bool IsCommandEnabled(BattleCommand command)
    {
        IReadOnlyList<BattleMenuLine> lines = RootMenuLines();
        int index = (int)command;
        return lines.ElementAtOrDefault(index)?.Enabled == true;
    }

    /// <summary>Consumes one of <paramref name="itemId"/> from the bag and applies its effect
    /// only when the item is in the catalogue, the stock is positive and the battle state accepts the effect.</summary>
    /// <param name="itemId">Item id picked in the Item submenu.</param>
    /// <param name="rng">Shared battle random source for temporary item expiry timing.</param>
    /// <returns><see langword="true"/> when the item was used and the stock decremented.</returns>
    private bool UseItem(int itemId, IBattleRng rng)
    {
        if (!Items.TryGetValue(itemId, out var item) || !ItemStock.TryGetValue(itemId, out var count) || count <= 0)
        {
            return false;
        }

        if (!State.PlayerItem(item, rng))
        {
            return false;
        }

        ItemStock[itemId] = count - 1;
        return true;
    }

    /// <summary>Captures an enemy action sequence context when the decision was a damaging hit with a valid script.
    /// Identities are frozen before the state mutates.</summary>
    /// <param name="decision">The resolved enemy decision.</param>
    /// <param name="attackerId">Enemy fighter id captured before the action.</param>
    /// <param name="targetId">Player fighter id captured before the action.</param>
    private void TryCaptureEnemySequenceContext(EnemyDecision decision, int attackerId, int targetId)
    {
        if (decision.IsAttack || decision.IsTechnique)
        {
            PendingSequenceContext = ActionSequenceContext.TryCapture(
                BattleSide.Enemy, ResolveEnemyTech(decision), attackerId, targetId, State.LastHitEvents, State.TakeLastRecovery());
        }
    }

    /// <summary>Resolves the technique used by the enemy decision: the basic attack or a table technique.</summary>
    /// <param name="decision">The resolved enemy decision.</param>
    /// <returns>The resolved technique, or null when the technique id is unknown.</returns>
    private TechData? ResolveEnemyTech(EnemyDecision decision)
    {
        if (decision.IsAttack)
        {
            return EnemyBasicTech;
        }

        return BattleEnemyTechniqueLookup.Find(State, decision);
    }

    /// <summary>Captures a player sequence context when the technique has a valid script selector.</summary>
    /// <param name="tech">The technique used for the action.</param>
    /// <param name="attackerId">Player fighter id captured before the action.</param>
    /// <param name="targetId">Enemy fighter id captured before the action.</param>
    /// <param name="rng">Action random stream, when available for final retaliation.</param>
    private void TryCapturePlayerSequenceContext(TechData tech, int attackerId, int targetId, IBattleRng? rng = null)
    {
        var context = ActionSequenceContext.TryCapture(
            BattleSide.Player, tech, attackerId, targetId, State.LastHitEvents, State.TakeLastRecovery());
        BattleFinalUnscriptedWeakness.Complete(State, tech, context);
        PendingSequenceContext = BattleFinalRetaliation.Attach(State, tech, context, rng);
    }

    /// <summary>Starts the restoration action after its announcement.</summary>
    /// <param name="rng">Shared battle random stream.</param>
    /// <returns>Whether the action context was created.</returns>
    private bool StartFinalRestoration(IBattleRng rng)
    {
        PendingSequenceContext = _finalWeakness?.StartRestoration(rng);
        return PendingSequenceContext is not null;
    }

    /// <summary>Moves to the next phase after a spent turn: <see cref="BattleFlowPhase.Ended"/> with a won or lost message once an outcome exists, <see cref="BattleFlowPhase.ActionSequence"/> when a sequence context was captured, otherwise the turn of whichever side the state schedules next. The message is cleared when the player gets the menu back.</summary>
    private void AdvancePhase()
    {
        BattleFlowPhase? waiting = BattleFinalFlow.WaitingPhase(PendingSequenceContext, _finalFlow);
        if (waiting is { } phase)
        {
            Phase = phase;
            return;
        }

        _ = State.ProcessPendingKnockout();
        if (State.Outcome != BattleOutcome.None)
        {
            SetOutcomeMessage();
            Phase = BattleFlowPhase.Ended;
            return;
        }

        _finalWeakness?.DispatchExpiry();
        TransitionToNextTurn();
    }

    /// <summary>Dispatches pending events and realigns the phase before accepting an action.</summary>
    /// <param name="side">Side requested by the caller.</param>
    /// <param name="rng">Shared battle random stream.</param>
    /// <returns>Whether the requested side still owns the next turn.</returns>
    private bool PrepareTurn(BattleSide side, IBattleRng rng)
    {
        _finalWeakness?.DispatchExpiry();
        return BattleTurnBoundary.Prepare(State, side, rng, FinishDueOutcome, TransitionToNextTurn);
    }

    /// <summary>Moves to the terminal phase after a due event ends the battle.</summary>
    private void FinishDueOutcome()
    {
        SetOutcomeMessage();
        Phase = BattleFlowPhase.Ended;
    }

    /// <summary>Sets the outcome message text when the battle ended with a win or loss.</summary>
    private void SetOutcomeMessage() => BattleOutcomeMessage.Apply(State.Outcome, key => SetMessage(key));

    /// <summary>Transitions to the next player or enemy turn without checking for pending sequences or outcomes.</summary>
    private void TransitionToNextTurn()
    {
        Phase = State.NextActor == BattleSide.Player ? BattleFlowPhase.PlayerCommand : BattleFlowPhase.EnemyTurn;
        if (Phase == BattleFlowPhase.PlayerCommand)
        {
            ClearMessage();
        }
    }

    /// <summary>The basic attack; refused without a message when no hit can land.</summary>
    /// <param name="actor">The active partner before the command, named in the message.</param>
    /// <param name="rng">The battle's random source.</param>
    /// <returns>Whether the command spent the turn.</returns>
    private bool ChooseAttack(BattleFighter? actor, IBattleRng rng)
    {
        int attackerId = State.ActivePlayerFighter?.Id ?? 0;
        int targetId = State.ActiveEnemyFighter?.Id ?? 0;
        if (!State.PlayerAttack(PlayerBasicTech, rng))
        {
            return false;
        }

        TryCapturePlayerSequenceContext(PlayerBasicTech, attackerId, targetId, rng);
        SetMessage("basicAttack", NameTokens(actor));
        return true;
    }

    /// <summary>
    /// A technique from the submenu, by technique id. An unknown id or an unaffordable technique
    /// shows the "no MP" message and leaves the menu open.
    /// </summary>
    /// <param name="actor">The active partner before the command, named in the message.</param>
    /// <param name="techniqueId">The picked technique id.</param>
    /// <param name="rng">The battle's random source.</param>
    /// <returns>Whether the command spent the turn.</returns>
    private bool ChooseTechnique(BattleFighter? actor, int techniqueId, IBattleRng rng)
    {
        var technique = PlayerTechniques.FirstOrDefault(candidate => candidate.Id == techniqueId);
        int attackerId = State.ActivePlayerFighter?.Id ?? 0;
        int targetId = State.ActiveEnemyFighter?.Id ?? 0;
        if (technique is null || !State.PlayerTechnique(technique.Tech, rng))
        {
            SetMessage("noMp");
            return false;
        }

        int? stolenItem = State.TakePendingStolenItem();
        if (stolenItem.HasValue)
        {
            ItemStock.TryGetValue(stolenItem.Value, out int existing);
            ItemStock[stolenItem.Value] = Math.Min(existing + 1, BattleConst.MaxItemCount);
        }

        TryCapturePlayerSequenceContext(technique.Tech, attackerId, targetId, rng);
        SetMessage("technique", NameTokens(actor), technique.Text?.Tokens ?? []);
        return true;
    }

    /// <summary>A digivolution into the Digimon form id; the message names the form before and after.</summary>
    /// <param name="actor">The active partner before the command, named in the message.</param>
    /// <param name="form">The Digimon form id to change into.</param>
    /// <param name="rng">Current battle stream.</param>
    /// <returns>Whether the command spent the turn.</returns>
    private bool ChooseDigivolve(BattleFighter? actor, int form, IBattleRng rng)
    {
        if ((EnforceDigivolutionCatalog && !PlayerDigivolutions.Contains(form)) || !State.PlayerDigivolve(form, rng))
        {
            return RejectCommand();
        }

        RefreshActivePartnerCatalog();
        SetMessage("digivolve", NameTokens(actor), NameTokens(State.ActivePlayerFighter));
        return true;
    }

    /// <summary>A manual switch to the party slot; the message names the incoming partner.</summary>
    /// <param name="slot">The party slot (0..2) to bring in.</param>
    /// <param name="rng">Current battle stream.</param>
    /// <returns>Whether the command spent the turn.</returns>
    private bool ChooseSwitch(int slot, IBattleRng rng)
    {
        if (!State.PlayerSwitch(slot, rng))
        {
            return RejectCommand();
        }

        RefreshActivePartnerCatalog();
        SetMessage("switch", NameTokens(State.ActivePlayerFighter));
        return true;
    }

    /// <summary>An item from the bag, by item id.</summary>
    /// <param name="actor">The active partner, named in the message.</param>
    /// <param name="itemId">The item id picked from the bag.</param>
    /// <param name="rng">Shared battle random source for temporary item expiry timing.</param>
    /// <returns>Whether the command spent the turn.</returns>
    private bool ChooseItem(BattleFighter? actor, int itemId, IBattleRng rng)
    {
        if (!UseItem(itemId, rng))
        {
            return RejectCommand();
        }

        SetMessage("item", NameTokens(actor), ItemTokens(itemId));
        return true;
    }

    /// <summary>A run-away attempt. It always spends the turn; only a success shows a message.</summary>
    /// <param name="actor">The active partner, named in the message.</param>
    /// <param name="rng">The battle's random source.</param>
    /// <returns>Always <see langword="true"/>.</returns>
    private bool ChooseFlee(BattleFighter? actor, IBattleRng rng)
    {
        if (State.PlayerFlee(rng))
        {
            SetMessage("fledPlayer", NameTokens(actor));
        }

        return true;
    }

    /// <summary>
    /// Refuses a digivolve, switch or item command: the pending message text is dropped while the
    /// visible message line is left as it was.
    /// </summary>
    /// <returns>Always <see langword="false"/>, so a handler can return it directly.</returns>
    private bool RejectCommand()
    {
        MessageText = BattleTextLine.Missing;
        return false;
    }

    /// <summary>Builds one root menu line from the command text of the catalogue.</summary>
    /// <param name="command">Command index, 0..5 in <see cref="BattleCommand"/> order.</param>
    /// <param name="enabled">Whether the command can be picked, greyed otherwise.</param>
    /// <returns>The line, with missing text when no catalogue is set.</returns>
    private BattleMenuLine Line(int command, bool enabled)
    {
        var line = Text?.Command(command) ?? BattleTextLine.Missing;
        return new BattleMenuLine(line.Debug, enabled, line);
    }

    /// <summary>Replaces the message with a catalogue message and shows it when the catalogue has the key.</summary>
    /// <param name="key">Message key of the battle text catalogue, for example <c>technique</c>.</param>
    /// <param name="substitutions">Token streams inserted into the message, in template order (actor first).</param>
    private void SetMessage(string key, params IReadOnlyList<TextToken>[] substitutions)
    {
        MessageText = Text?.Message(key, substitutions) ?? BattleTextLine.Missing;
        Message = MessageText.Debug;
        MessageVisible = MessageText != BattleTextLine.Missing;
    }

    /// <summary>Shows one result page: the target's name, then its damage numbers or the miss line.</summary>
    /// <param name="page">Result page.</param>
    private void ShowResultPage(BattleActionResultPage page)
    {
        MessageText = Text?.ResultPage(page, NameTokensById) ?? BattleTextLine.Missing;
        Message = MessageText.Debug;
        MessageVisible = MessageText != BattleTextLine.Missing;
    }

    /// <summary>Hides the message and forgets its text and label.</summary>
    private void ClearMessage()
    {
        MessageText = BattleTextLine.Missing;
        Message = string.Empty;
        MessageVisible = false;
    }

    /// <summary>Looks up the displayed name of a fighter through <see cref="NameIds"/> and the Digimon name table.</summary>
    /// <param name="fighter">Fighter to name, may be null when the slot is empty.</param>
    /// <returns>The name tokens, or an empty list when the fighter, its name id or the catalogue is missing.</returns>
    private IReadOnlyList<TextToken> NameTokens(BattleFighter? fighter) => NameTokensById(fighter?.Id ?? 0);

    /// <summary>Looks up the displayed name of a fighter id through <see cref="NameIds"/> and the Digimon name table.</summary>
    /// <param name="fighterId">Fighter id, zero for an empty slot.</param>
    /// <returns>The name tokens, or an empty list when the id, its name id or the catalogue is missing.</returns>
    private IReadOnlyList<TextToken> NameTokensById(int fighterId) => NameIds.TryGetValue(fighterId, out var nameId) ? Text?.DigimonByNameId(nameId).Tokens ?? [] : [];

    /// <summary>Looks up the displayed name of an item in <see cref="ItemText"/>.</summary>
    /// <param name="itemId">Item id.</param>
    /// <returns>The name tokens, or an empty list when the item has no text.</returns>
    private IReadOnlyList<TextToken> ItemTokens(int itemId) => ItemText.TryGetValue(itemId, out var text) ? text.Tokens : [];
}
