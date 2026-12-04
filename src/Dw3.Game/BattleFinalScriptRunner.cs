using Dw3Production.Conversion;
using Dw3Production.Simulation;

namespace Dw3Production;

/// <summary>Plays the final one-HP action through the ordinary physical sequence consumer.</summary>
internal sealed class BattleFinalScriptRunner
{
    private readonly BattleFlowController _flow;
    private readonly IBattleRng _rng;
    private readonly IActionScriptProvider _scripts;
    private readonly IBattleSequencePlayback _playback;
    private BattleActionTimeline? _timeline;
    private bool _cancelled;
    private bool _started;

    /// <summary>Initializes a new instance of the <see cref="BattleFinalScriptRunner"/> class.</summary>
    /// <param name="flow">Pending final flow.</param>
    /// <param name="rng">Shared random stream.</param>
    /// <param name="scripts">Prepared action scripts.</param>
    /// <param name="playback">Physical action consumer.</param>
    public BattleFinalScriptRunner(BattleFlowController flow, IBattleRng rng, IActionScriptProvider scripts, IBattleSequencePlayback playback)
    {
        _flow = flow;
        _rng = rng;
        _scripts = scripts;
        _playback = playback;
    }

    /// <summary>Gets a value indicating whether successful playback was acknowledged.</summary>
    public bool Completed { get; private set; }

    /// <summary>Gets a resource or consumer failure, never an acknowledgement.</summary>
    public string? Failure { get; private set; }

    /// <summary>Advances the script only when the final action still owns the flow.</summary>
    public void Tick()
    {
        if (_cancelled || Completed || Failure is not null || _flow.FinalPresentation != BattleFinalPresentation.OneHpScript)
        {
            return;
        }

        try
        {
            if (_timeline is null && !Start())
            {
                return;
            }

            (_timeline ?? throw new InvalidOperationException("final-script-timeline-unavailable")).Advance();
            if (Failure is not null)
            {
                CancelPlayback();
                return;
            }

            if (_timeline.IsComplete)
            {
                _playback.Finish(cancelled: false);
                _started = false;
                Completed = _flow.AcknowledgeFinalPresentation(BattleFinalPresentation.OneHpScript, _rng);
            }
        }
        catch (Exception error) when (error is IOException or FormatException or InvalidOperationException or CacheResourceException)
        {
            Failure = error.Message;
            CancelPlayback();
        }
    }

    /// <summary>Stops physical children without acknowledging completion.</summary>
    public void Cancel()
    {
        _cancelled = true;
        CancelPlayback();
    }

    /// <summary>Loads the selected technique's script and acquires physical playback ownership.</summary>
    /// <returns>Whether the script was loaded and started.</returns>
    private bool Start()
    {
        var attacker = _flow.State.ActiveEnemyFighter;
        var target = _flow.State.ActivePlayerFighter;
        if (attacker is null || target is null || !_flow.Techs.TryGetValue(_flow.FinalOneHpTechniqueId, out var tech))
        {
            Failure = "final-one-hp-technique-unavailable";
            return false;
        }

        var context = ActionSequenceContext.TryCapture(BattleSide.Enemy, tech, attacker.Id, target.Id, []);
        if (context is not null && _flow.FinalOneHpTechniqueId == 0x1B5)
        {
            context = context with { TerminalReaction = BattleReactionMarker.Hit };
        }

        if (context is null || _scripts.TryLoad(attacker.Id, context.ScriptSelector) is not { } script)
        {
            Failure = "final-one-hp-script-unavailable";
            return false;
        }

        _timeline = new BattleActionTimeline(script, context)
        {
            MotionReady = _playback.MotionReady,
            JumpReady = _playback.JumpReady,
            ChildrenReady = () => _playback.ChildrenReady,
            Acknowledge = Consume,
        };
        _playback.Begin(context);
        _started = true;
        return true;
    }

    /// <summary>Consumes physical requests without treating an unavailable consumer as success.</summary>
    /// <param name="request">Typed sequence request.</param>
    /// <returns>Whether the consumer applied the request.</returns>
    private bool Consume(BattleSequenceEvent request)
    {
        SequenceAcknowledgement result = _playback.Consume(request);
        if (result == SequenceAcknowledgement.Unavailable)
        {
            Failure = $"final-one-hp-consumer-unavailable request={request.GetType().Name}";
        }

        return result == SequenceAcknowledgement.Applied;
    }

    /// <summary>Releases only a playback actually started by this runner.</summary>
    private void CancelPlayback()
    {
        _timeline?.Cancel();
        if (_started)
        {
            _playback.Finish(cancelled: true);
            _started = false;
        }
    }
}
