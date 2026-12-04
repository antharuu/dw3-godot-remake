using Dw3Production.Conversion;
using Dw3Production.Presentation;
using Dw3Production.Simulation;

namespace Dw3Production;

/// <summary>Owns one action playback lifecycle without re-running rules or silently completing missing scripts.</summary>
internal sealed class BattleSequenceRunner
{
    private readonly BattleFlowController _flow;
    private readonly IActionScriptProvider _scripts;
    private readonly BattleState _state;
    private BattleActionTimeline? _timeline;
    private IBattleSequencePlayback? _playback;
    private ActionSequenceContext? _context;
    private bool _resultShown;
    private bool _finishPending;
    private bool _resumeResult;
    private BattleActionResultPage? _drainPage;
    private BattleActionResultPage? _wakePage;
    private bool _wakeStarted;

    /// <summary>Initializes a new instance of the <see cref="BattleSequenceRunner"/> class.</summary>
    /// <param name="flow">Active battle.</param>
    /// <param name="scripts">Pack-backed script provider.</param>
    public BattleSequenceRunner(BattleFlowController flow, IActionScriptProvider scripts)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(scripts);
        _flow = flow;
        _state = flow.State;
        _scripts = scripts;
        flow.ConfigureFinalScripts(scripts);
    }

    /// <summary>Gets the recoverable failure, distinct from a normal physical wait.</summary>
    public string? Failure { get; private set; }

    /// <summary>
    /// Gets or sets the Cross source of the result message: the newly pressed state of this frame, or null when no
    /// player input owns the battle (an offscreen driver), which closes each page at the first frame the source
    /// reads Cross.
    /// </summary>
    public Func<bool?>? Confirm { get; set; }

    /// <summary>Gets the next command index for a private playback trace.</summary>
    public int DiagnosticCursor => _timeline?.Cursor ?? -1;

    /// <summary>Binds the physical consumer, including deterministic synchronization controls in tests.</summary>
    /// <param name="playback">Consumer which owns camera and physical callbacks.</param>
    public void SetPlayback(IBattleSequencePlayback playback) => _playback = playback;

    /// <summary>Binds the active renderer's sequence consumer.</summary>
    /// <param name="renderer">Renderer, or null during teardown.</param>
    public void SetRenderer(BattleRenderer? renderer)
    {
        _playback = renderer?.SequencePlayback;
        renderer?.SequencePlayback.ConfigureReactions(_scripts);
    }

    /// <summary>Advances the same playback seam called by the fixed-tick host.</summary>
    public void Tick()
    {
        if (_flow.State != _state || _flow.Phase != BattleFlowPhase.ActionSequence)
        {
            Cancel();
            return;
        }

        if (Failure is "final-restoration-state-changed" or "final-action-commit-failed")
        {
            return;
        }

        if (_finishPending)
        {
            FinishAction();
            return;
        }

        if (_resumeResult)
        {
            _resumeResult = false;
            BattleDrainResult.Resume(_wakePage ?? _drainPage, ShowDrainPage, BeginResult);

            return;
        }

        if (_resultShown)
        {
            StepResult();
            return;
        }

        if (_timeline is null && !TryStartTimeline())
        {
            return;
        }

        if (_timeline is not { } current)
        {
            return;
        }

        current.Advance();
        CompleteTimeline(current);
    }

    /// <summary>Attempts to resume a capacity-blocked final action after its caller has safely removed one event.
    /// This does not select or remove events, and is not an automatic recovery policy.</summary>
    /// <returns>Whether a retry can safely proceed.</returns>
    public bool TryResumeAfterCapacityReleased()
    {
        if (Failure != "final-restoration-state-changed" || _flow.State != _state
            || _flow.Phase != BattleFlowPhase.ActionSequence || _timeline?.Succeeded != true
            || _context?.PreparedFinalHit?.TryResumeAfterCapacityReleased(_state) != true)
        {
            return false;
        }

        Failure = null;
        return true;
    }

    /// <summary>Cancels children and presentation ownership. Does not fabricate successful sequence completion.</summary>
    public void Cancel()
    {
        if (Failure == "final-action-commit-failed")
        {
            _timeline?.Cancel();
            _playback?.Finish(cancelled: true);
            return;
        }

        _timeline?.Cancel();
        if (_flow.State == _state && _flow.Phase == BattleFlowPhase.ActionSequence
            && (_context?.PreparedFinalHit is { IsCommitted: false } || _context?.FinalRetaliation is not null
                || _context?.FinalExpediteWeakness == true))
        {
            _flow.RestoreFinalSequence(_context);
        }

        _resumeResult = _flow.State == _state && _flow.Phase == BattleFlowPhase.ActionSequence
            && _resultShown && BattleDrainResult.CanResume(_context);
        _timeline = null;
        _finishPending = false;
        Failure = null;
        _playback?.Finish(cancelled: true);
        if (_resultShown)
        {
            _flow.CloseActionResult();
            _resultShown = false;
        }
    }

    /// <summary>Commits a completed timeline once or reports an unsafe partial application.</summary>
    /// <param name="current">Timeline just advanced.</param>
    private void CompleteTimeline(BattleActionTimeline current)
    {
        if (!current.Succeeded)
        {
            return;
        }

        if (_context?.PreparedFinalHit is { } prepared && !prepared.Commit(_flow.State))
        {
            Fail(prepared.IsFaulted ? "final-action-commit-failed" : "final-restoration-state-changed");
            return;
        }

        _playback?.Finish(cancelled: false);
        _timeline = null;
        BeginResult();
    }

    /// <summary>Shows the finished action's result message, or completes the action when it has none.</summary>
    private void BeginResult()
    {
        if (_context is { } context && _flow.BeginActionResult(context))
        {
            _resultShown = true;
            _ = Confirm?.Invoke();
            return;
        }

        _finishPending = true;
        FinishAction();
    }

    /// <summary>Advances the result message and completes the action once its last page closed.</summary>
    private void StepResult()
    {
        bool confirm = Confirm?.Invoke() ?? _flow.ActionResult?.Reveal.Arrow == true;
        if (_flow.StepActionResult(confirm))
        {
            _resultShown = false;
            _flow.CloseActionResult();
            if (BattleDrainResult.Next(_context, ref _drainPage, ref _wakeStarted, ref _wakePage) is { } page)
            {
                ShowDrainPage(page);
                return;
            }

            _finishPending = true;
            FinishAction();
        }
    }

    /// <summary>Shows the already committed drain event without applying it again on resume.</summary>
    /// <param name="page">Frozen healing result.</param>
    private void ShowDrainPage(BattleActionResultPage page)
    {
        _flow.BeginActionEventPage(page);
        _resultShown = true;
        _ = Confirm?.Invoke();
    }

    /// <summary>Completes the current action or transfers its prepared final reaction.</summary>
    private void FinishAction()
    {
        try
        {
            if (_context?.PreparedFinalHit?.FinishDrainTail() == false)
            {
                Fail("final-action-commit-failed");
                return;
            }

            if (_context?.FinalRetaliation is { } reaction)
            {
                var action = reaction.Prepare(_state, _scripts);
                if (action is null)
                {
                    Fail("final-retaliation-unavailable");
                    return;
                }

                _flow.StartFinalRetaliation(action);
            }
            else
            {
                if (_context is { IsFinalRetaliation: true } or { FinalExpediteWeakness: true })
                {
                    _flow.FinishFinalRetaliation();
                }

                _flow.CompleteActionSequence();
            }

            _context = null;
            _drainPage = null;
            _wakePage = null;
            _wakeStarted = false;
            _finishPending = false;
            Failure = null;
        }
        catch (Exception error) when (error is IOException or FormatException or CacheResourceException)
        {
            Fail($"final-retaliation-invalid: {error.Message}");
        }
    }

    /// <summary>Loads and validates before consuming the context. Missing resources keep an explicit recoverable failure.</summary>
    /// <returns>Whether playback started.</returns>
    private bool TryStartTimeline()
    {
        var context = _flow.PendingSequenceContext;
        if (context is null)
        {
            Fail("action-sequence-context-missing");
            return false;
        }

        try
        {
            var script = context.FrozenScript ?? _scripts.TryLoad(context.AttackerId, context.ScriptSelector);
            if (script is null)
            {
                Fail($"action-script-required-unavailable fighter={context.AttackerId} selector={context.ScriptSelector}");
                return false;
            }

            _timeline = new BattleActionTimeline(script, context)
            {
                MotionReady = actor => _playback?.MotionReady(actor) == true,
                JumpReady = actor => _playback?.JumpReady(actor) == true,
                ChildrenReady = () => _playback?.ChildrenReady != false,
                Acknowledge = Acknowledge,
            };
            if (_playback is { } playback)
            {
                playback.Begin(context);
                _flow.RecordFinalTechniqueStarted(context);
            }

            _context = context;
            _flow.ConsumeSequenceContext();
            Failure = null;
            return true;
        }
        catch (Exception error) when (error is IOException or FormatException or CacheResourceException)
        {
            Fail($"action-script-invalid: {error.Message}");
            return false;
        }
    }

    /// <summary>Routes every event family and only publishes consumer-confirmed application.</summary>
    /// <param name="request">Typed request.</param>
    /// <returns>Whether the command was consumed.</returns>
    private bool Acknowledge(BattleSequenceEvent request)
    {
        try
        {
            return AcknowledgeAvailable(request);
        }
        catch (Exception error) when (error is FormatException or IOException or CacheResourceException)
        {
            Fail($"action-resource-unavailable: {error.Message}");
            return false;
        }
    }

    /// <summary>Consumes one physical request without skipping unavailable backends.</summary>
    /// <param name="request">Stable request identity retained across pending retries.</param>
    /// <returns>Whether the consumer applied it.</returns>
    private bool AcknowledgeAvailable(BattleSequenceEvent request)
    {
        var result = _playback?.Consume(request) ??
            (request is SequenceEndedEvent ? SequenceAcknowledgement.Applied : SequenceAcknowledgement.Unavailable);
        if (result == SequenceAcknowledgement.Unavailable)
        {
            Fail($"action-consumer-unavailable request={request.GetType().Name}");
        }
        else
        {
            Failure = null;
        }

        return result == SequenceAcknowledgement.Applied;
    }

    /// <summary>Reports a changed diagnostic once rather than spamming each pending tick.</summary>
    /// <param name="diagnostic">Recoverable failure.</param>
    private void Fail(string diagnostic)
    {
        if (Failure != diagnostic)
        {
            Console.Error.WriteLine(diagnostic);
        }

        Failure = diagnostic;
    }
}
