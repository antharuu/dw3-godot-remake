using Dw3Production.Conversion;
using Dw3Production.Logging;
using Dw3Production.Presentation;
using Dw3Production.Simulation;

namespace Dw3Production;

/// <summary>Contains GameHost's battle-presentation coordination implementation.</summary>
public partial class GameHost
{
    /// <summary>Refreshes battle fighter models when the active pair changes, through the source entrance and its
    /// caller's messages when another party slot or another enemy slot comes in.</summary>
    private sealed class BattlePresentationCoordinator
    {
        private readonly GameHost _host;
        private BattleEntranceCall? _call;
        private BattleFinalEntranceRunner? _finalEntrance;
        private BattleFinalMessageRunner? _finalMessage;
        private BattleFinalScriptRunner? _finalScript;
        private bool _finalFailureRestored;
        private int _outgoingSlot = -1;
        private int _renderedPlayerSlot = -1;
        private int _renderedEnemySlot = -1;
        private BattleFlowPhase _observedPhase = BattleFlowPhase.PlayerCommand;

        /// <summary>Initializes a new instance of the <see cref="BattlePresentationCoordinator"/> class.</summary>
        /// <param name="host">Runtime host that owns the battle renderer and flow.</param>
        public BattlePresentationCoordinator(GameHost host)
        {
            _host = host;
        }

        /// <summary>Gets the playing entrance, for private offscreen proofs.</summary>
        public BattleEntranceSequence? Entrance => _call?.Sequence;

        /// <summary>Gets the running entrance call with its messages, for private offscreen proofs.</summary>
        public BattleEntranceCall? Call => _call;

        /// <summary>Gets the final entrance owner for native diagnostics.</summary>
        public BattleFinalEntranceRunner? FinalEntranceForProbe => _finalEntrance;

        /// <summary>Gets the slots the battle scene shows, for private offscreen proofs.</summary>
        public (int Player, int Enemy) RenderedSlots => (_renderedPlayerSlot, _renderedEnemySlot);

        /// <summary>Gets or sets the Cross source a scripted driver uses for the caller's messages; when unset, a
        /// scripted driver closes each message as soon as its arrow shows.</summary>
        public Func<bool?>? ProbeConfirm { get; set; }

        /// <summary>Cancels a final entrance for native diagnostics.</summary>
        public void CancelFinalForProbe() => Cancel();

        /// <summary>Replaces visible models only after the active pair changes.</summary>
        public void RefreshModels() => Refresh(allowEntrance: true);

        /// <summary>Builds the first models of a battle at once, drops any interrupted entrance and records the
        /// opening slots, so only a later change plays an entrance.</summary>
        public void RefreshModelsForBattleStart()
        {
            Cancel();
            _renderedPlayerSlot = _host._battleFlow?.State.ActivePlayer ?? -1;
            _renderedEnemySlot = _host._battleFlow?.State.ActiveEnemy ?? -1;
            Refresh(allowEntrance: false);
        }

        /// <summary>Plays one source time unit of the running entrance call. The battle flow waits for the whole call,
        /// as the source caller waits for its message before the next turn.</summary>
        /// <returns>Whether an entrance call owned this unit.</returns>
        public bool TickTransition()
        {
            if (_call is null)
            {
                return TickFinalEntrance();
            }

            if (_host._battleRenderer is null || _host._battleFlow is not { } flow)
            {
                Cancel();
                return false;
            }

            _call.Step(Confirm());
            if (_call.Phase == BattleEntranceCallPhase.Done)
            {
                QuietLog.Info($"battle-entrance complete enemy={_call.Sequence.Enemy} frames={_call.Sequence.Frames} message={_call.AfterFrames}");
                Release(flow);
            }

            return true;
        }

        /// <summary>Keeps the outgoing fighter's status and shows the caller's message while an entrance call runs.</summary>
        /// <param name="view">Built battle view.</param>
        /// <returns>The view to present.</returns>
        public BattleView? Present(BattleView? view)
        {
            if (view is not { } value)
            {
                return view;
            }

            if (_finalMessage is { } message)
            {
                return message.Present(value);
            }

            if (_finalEntrance is { } final)
            {
                return final.Present(value);
            }

            return _call is { } call ? BattleEntranceView.Apply(value, call, _outgoingSlot) : view;
        }

        /// <summary>Plays only an explicit final entrance; unsupported final boundaries remain paused.</summary>
        /// <returns>Whether a final transition owns this tick.</returns>
        private bool TickFinalEntrance()
        {
            if (_host._battleFlow is not { Phase: BattleFlowPhase.FinalTransition } flow)
            {
                _finalEntrance?.Cancel();
                _finalEntrance = null;
                _finalMessage?.Cancel();
                _finalMessage = null;
                _finalScript?.Cancel();
                _finalScript = null;
                return false;
            }

            if (_host._battleRenderer is not { } renderer)
            {
                _finalScript?.Cancel();
                _finalScript = null;
                _finalEntrance?.Cancel();
                _finalEntrance = null;
                return true;
            }

            if (flow.FinalPresentation is BattleFinalPresentation.KnockoutMessage or BattleFinalPresentation.OneHpAnnouncement
                or BattleFinalPresentation.OneHpDamage or BattleFinalPresentation.RestorationAnnouncement
                or BattleFinalPresentation.CopyAnnouncement)
            {
                TickFinalMessage(flow);
                return true;
            }

            if (flow.FinalPresentation == BattleFinalPresentation.OneHpScript)
            {
                TickFinalScript(flow, renderer);
                return true;
            }

            if (_finalEntrance is null && flow.FinalEntrance is { } request)
            {
                StartFinalEntrance(flow, renderer, request);
            }

            _finalEntrance?.Tick();
            if (_finalEntrance?.Failure is { } failure && !_finalFailureRestored)
            {
                _finalFailureRestored = true;
                _host._log.Warn("battle-final-entrance-unavailable", failure);
                Rebuild(renderer, flow, flow.State.ActivePlayerFighter?.Id ?? 0, flow.State.ActiveEnemyFighter?.Id ?? 0);
                renderer.ActorScene.Active = false;
            }

            if (_finalEntrance is { Completed: true })
            {
                _renderedEnemySlot = flow.State.ActiveEnemy;
                _finalEntrance = null;
                renderer.ActorScene.Active = false;
            }

            return true;
        }

        /// <summary>Plays the selected final technique through the renderer's physical sequence consumer.</summary>
        /// <param name="flow">Pending final flow.</param>
        /// <param name="renderer">Native battle renderer.</param>
        private void TickFinalScript(BattleFlowController flow, BattleRenderer renderer)
        {
            _finalScript ??= new BattleFinalScriptRunner(flow, _host._battleRng, new PackActionScriptProvider(_host.BattleLoader), renderer.SequencePlayback);
            _finalScript.Tick();
            if (_finalScript.Failure is { } failure)
            {
                _host._log.Warn("battle-final-script-unavailable", failure);
            }

            if (_finalScript.Completed)
            {
                _finalScript = null;
            }
        }

        /// <summary>Shows the decoded special knockout message until the player closes it.</summary>
        /// <param name="flow">Pending battle flow.</param>
        private void TickFinalMessage(BattleFlowController flow)
        {
            if (_finalMessage is null)
            {
                BattleTextLine line = ResolveFinalMessage(flow);
                if (ReferenceEquals(line, BattleTextLine.Missing))
                {
                    _host._log.Warn("battle-final-message-unavailable", $"phase={flow.FinalPresentation}");
                    return;
                }

                _finalMessage = new BattleFinalMessageRunner(flow, _host._battleRng, line, flow.FinalPresentation, new PackActionScriptProvider(_host.BattleLoader));
            }

            _finalMessage.Tick(Confirm());
            if (_finalMessage.Completed)
            {
                _finalMessage = null;
            }
        }

        /// <summary>Resolves the message requested by the current final boundary.</summary>
        /// <param name="flow">Pending final flow.</param>
        /// <returns>Decoded message or missing sentinel.</returns>
        private BattleTextLine ResolveFinalMessage(BattleFlowController flow)
        {
            if (flow.Text is not { } text)
            {
                return BattleTextLine.Missing;
            }

            if (flow.FinalPresentation == BattleFinalPresentation.CopyAnnouncement)
            {
                return text.FinalCopyAnnouncement(flow.FinalRecordedTechniqueId);
            }

            if (flow.FinalPresentation == BattleFinalPresentation.KnockoutMessage)
            {
                return text.MenuEntry(0x8B);
            }

            if (flow.FinalPresentation == BattleFinalPresentation.OneHpDamage)
            {
                int target = flow.State.ActivePlayerFighter?.Id ?? 0;
                BattleTextLine targetName = _host.NameLine(target);
                return ReferenceEquals(targetName, BattleTextLine.Missing)
                    ? BattleTextLine.Missing : text.Message("damage", targetName.Tokens, BattleTextCatalog.Number(flow.FinalOneHpDamage));
            }

            int fighter = flow.State.ActiveEnemyFighter?.Id ?? 0;
            BattleTextLine name = _host.NameLine(fighter);
            if (flow.FinalPresentation == BattleFinalPresentation.RestorationAnnouncement)
            {
                return ReferenceEquals(name, BattleTextLine.Missing)
                    ? BattleTextLine.Missing : text.Message("basicAttack", name.Tokens);
            }

            BattleTextLine technique = text.Technique(flow.FinalOneHpTechniqueId);
            return ReferenceEquals(name, BattleTextLine.Missing) || ReferenceEquals(technique, BattleTextLine.Missing)
                ? BattleTextLine.Missing : text.Message("technique", name.Tokens, technique.Tokens);
        }

        /// <summary>Builds a physical entrance for the fighter identified by the pending slot.</summary>
        /// <param name="flow">Active battle flow.</param>
        /// <param name="renderer">Battle scene renderer.</param>
        /// <param name="request">Exact incoming fighter and completion boundary.</param>
        private void StartFinalEntrance(BattleFlowController flow, BattleRenderer renderer, BattleFinalEntranceRequest request)
        {
            int playerId = flow.State.ActivePlayerFighter?.Id ?? 0;
            int incomingId = request.IncomingFighter.Id;
            _finalFailureRestored = false;
            var stage = new BattleRendererEntranceStage(renderer, true, () => Rebuild(renderer, flow, playerId, incomingId), _host.ResolveBattleStagePath, _host._log.Warn, strict: true);
            _finalEntrance = new BattleFinalEntranceRunner(flow, _host._battleRng, request, stage);
            renderer.StopShotCamera();
            renderer.ActorScene.Active = true;
        }

        /// <summary>Replaces visible models after the active pair changed.</summary>
        /// <param name="allowEntrance">Whether the change may play the source entrance.</param>
        private void Refresh(bool allowEntrance)
        {
            BattleFlowController? flow = _host._battleFlow;
            BattleFlowPhase previous = _observedPhase;
            _observedPhase = flow?.Phase ?? BattleFlowPhase.PlayerCommand;
            if (_call is not null || _finalEntrance is not null || flow is null || _host._battleRenderer is not { } renderer || flow.Phase is BattleFlowPhase.ActionSequence or BattleFlowPhase.FinalTransition)
            {
                return;
            }

            int playerId = flow.State.ActivePlayerFighter?.Id ?? 0;
            int enemyId = flow.State.ActiveEnemyFighter?.Id ?? 0;
            if (playerId == 0 || enemyId == 0 || !Changed(flow.State, playerId, enemyId))
            {
                return;
            }

            if (!allowEntrance || !TryBeginEntrance(flow, renderer, previous == BattleFlowPhase.ActionSequence))
            {
                Rebuild(renderer, flow, playerId, enemyId);
            }
        }

        /// <summary>Returns whether the active pair differs from the rendered one, by slot or by fighter id.</summary>
        /// <param name="state">Battle state.</param>
        /// <param name="playerId">Active player fighter id.</param>
        /// <param name="enemyId">Active enemy fighter id.</param>
        /// <returns>Whether the scene must change.</returns>
        private bool Changed(BattleState state, int playerId, int enemyId) =>
            playerId != _host._battleRenderedPlayerId || enemyId != _host._battleRenderedEnemyId
            || state.ActivePlayer != _renderedPlayerSlot || state.ActiveEnemy != _renderedEnemySlot;

        /// <summary>Reads Cross for the caller's message: the player's press, or the scripted driver's.</summary>
        /// <returns>Whether Cross was pressed, or <see langword="null"/> to close on the arrow.</returns>
        private bool? Confirm() => _host._testDriverActive ? ProbeConfirm?.Invoke() : _host._input.State.ConsumeActionPressed();

        /// <summary>Ends a finished call: the camera goes back to the battle, the flow message the caller replaced is
        /// dismissed, and the next command turn starts a fresh command camera as the source command menu creates
        /// its own shot camera.</summary>
        /// <param name="flow">Active battle flow.</param>
        private void Release(BattleFlowController flow)
        {
            Cancel();
            flow.DismissMessage();
            _host._battlePlayerCameraActive = false;
        }

        /// <summary>Drops the entrance call and returns camera and visibility ownership to the battle.</summary>
        private void Cancel()
        {
            _call = null;
            _finalMessage?.Cancel();
            _finalMessage = null;
            _finalScript?.Cancel();
            _finalScript = null;
            if (_finalEntrance is { Swapped: true } && _host._battleRenderer is { } renderer && _host._battleFlow is { } flow)
            {
                Rebuild(renderer, flow, flow.State.ActivePlayerFighter?.Id ?? 0, flow.State.ActiveEnemyFighter?.Id ?? 0);
            }

            _finalEntrance?.Cancel();
            _finalEntrance = null;
            _host._battleRenderer?.ActorScene.Active = false;
        }

        /// <summary>Starts the source entrance call when another party slot or another enemy slot came in, keeping the
        /// outgoing model until the flash covers the screen. A same-slot form change with no matching scheduled cause
        /// (digivolution, blast trigger) keeps the immediate rebuild; <see cref="BattleScheduledEventKind.BlastReturn"/>
        /// and <see cref="BattleScheduledEventKind.Dedigivolve"/> play the return entrance per the source callers.</summary>
        /// <param name="flow">Active battle flow, already mutated.</param>
        /// <param name="renderer">Battle renderer.</param>
        /// <param name="changedByAction">Whether the change ended an action sequence.</param>
        /// <returns>Whether an entrance call started.</returns>
        private bool TryBeginEntrance(BattleFlowController flow, BattleRenderer renderer, bool changedByAction)
        {
            var rendered = new BattleRenderedPair(_renderedPlayerSlot, _host._battleRenderedPlayerId, _renderedEnemySlot, _host._battleRenderedEnemyId);
            BattleScheduledEventKind? formChangeCause = flow.State.ConsumePendingFormChangeEventKind();
            BattleEntranceKind kind = BattleEntranceTrigger.Resolve(flow.State, rendered, changedByAction, formChangeCause);
            bool enemy = kind is BattleEntranceKind.EnemySwitch or BattleEntranceKind.EnemyReplacement;
            if (kind == BattleEntranceKind.None || (enemy ? flow.State.ActiveEnemyFighter : flow.State.ActivePlayerFighter) is not { } entering)
            {
                return false;
            }

            int playerId = flow.State.ActivePlayerFighter?.Id ?? 0;
            int enemyId = flow.State.ActiveEnemyFighter?.Id ?? 0;
            int outgoingId = enemy ? rendered.EnemyId : rendered.PlayerId;
            int idle = BattleEntranceTrigger.Idle(kind, entering);
            var extras = BattleEntranceExtras.For(entering.Id);
            var stage = new BattleRendererEntranceStage(renderer, enemy, () => Rebuild(renderer, flow, playerId, enemyId), _host.ResolveBattleStagePath, _host._log.Warn);
            var (before, after) = BattleEntranceMessages.For(kind, flow.Text, _host.NameLine(outgoingId).Tokens, _host.NameLine(entering.Id).Tokens);
            renderer.StopShotCamera();
            _outgoingSlot = enemy ? rendered.EnemySlot : rendered.PlayerSlot;
            _call = new BattleEntranceCall(new BattleEntranceSequence(enemy, idle, stage, extras), before, after, () => renderer.ActorScene.Active = true, afterAtSwap: kind == BattleEntranceKind.EnemySwitch);
            QuietLog.Info($"battle-entrance begin kind={kind} enemy={enemy} outgoing={outgoingId} incoming={entering.Id} idle={idle} hold={extras.HoldFrames}");
            return true;
        }

        /// <summary>Builds the active pair's models and records them as rendered.</summary>
        /// <param name="renderer">Battle renderer.</param>
        /// <param name="flow">Active battle flow, whose slots are recorded with the rendered pair.</param>
        /// <param name="playerId">Active player fighter id.</param>
        /// <param name="enemyId">Active enemy fighter id.</param>
        private void Rebuild(BattleRenderer renderer, BattleFlowController flow, int playerId, int enemyId)
        {
            renderer.BuildModels(
                _host.ResolveBattleModelPath(playerId),
                _host.ResolveBattleModelPath(enemyId),
                $"fighter-{playerId}",
                $"fighter-{enemyId}",
                enemyId);
            _host._battleRenderedPlayerId = playerId;
            _host._battleRenderedEnemyId = enemyId;
            _renderedPlayerSlot = flow.State.ActivePlayer;
            _renderedEnemySlot = flow.State.ActiveEnemy;
            QuietLog.Info($"battle-model-replaced player={playerId} enemy={enemyId}");
        }
    }
}
