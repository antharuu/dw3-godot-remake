using Dw3Production.Conversion;
using Dw3Production.Presentation;
using Dw3Production.Simulation;

namespace Dw3Production;

/// <summary>Owns a final entrance until the physical timeline succeeds or is cancelled.</summary>
internal sealed class BattleFinalEntranceRunner
{
    private readonly BattleFlowController _flow;
    private readonly IBattleRng _rng;
    private readonly BattleFinalEntranceRequest _request;
    private readonly BattleEntranceSequence _sequence;
    private bool _cancelled;

    /// <summary>Initializes a new instance of the <see cref="BattleFinalEntranceRunner"/> class.</summary>
    /// <param name="flow">Battle flow to resume on success.</param>
    /// <param name="rng">Shared battle random source.</param>
    /// <param name="request">Identifies the presentation and incoming fighter.</param>
    /// <param name="stage">Physical consumer of the entrance timeline.</param>
    public BattleFinalEntranceRunner(BattleFlowController flow, IBattleRng rng, BattleFinalEntranceRequest request, IBattleEntranceStage stage)
    {
        _flow = flow;
        _rng = rng;
        _request = request;
        int idle = BattleWeakIdleRule.Select(request.IncomingFighter.Hp, 0, request.IncomingFighter.MaxHp);
        _sequence = new BattleEntranceSequence(true, idle, stage, BattleEntranceExtras.For(request.IncomingFighter.Id));
    }

    /// <summary>Gets the request for the active physical entrance.</summary>
    public BattleFinalEntranceRequest Request => _request;

    /// <summary>Gets a value indicating whether the model has been physically swapped under the flash.</summary>
    public bool Swapped => _sequence.Swapped;

    /// <summary>Gets a value indicating whether the timeline successfully completed and was acknowledged.</summary>
    public bool Completed { get; private set; }

    /// <summary>Gets a physical playback failure, which never acknowledges completion.</summary>
    public string? Failure { get; private set; }

    /// <summary>Advances the physical sequence only while its exact request still owns the flow.</summary>
    public void Tick()
    {
        if (_cancelled || Completed || Failure is not null || !Matches())
        {
            return;
        }

        try
        {
            _sequence.Step();
            if (_sequence.IsComplete && Matches())
            {
                Completed = _flow.AcknowledgeFinalPresentation(_request.Presentation, _rng);
            }
        }
        catch (Exception error) when (error is IOException or FormatException or InvalidOperationException or CacheResourceException)
        {
            Failure = error.Message;
        }
    }

    /// <summary>Cancels without acknowledging the flow boundary.</summary>
    public void Cancel() => _cancelled = true;

    /// <summary>Projects the fighter whose physical model is shown without mutating the battle roster.</summary>
    /// <param name="view">The live battle view.</param>
    /// <returns>View with the entering fighter active only after the physical swap.</returns>
    public BattleView Present(BattleView view)
    {
        int slot = Swapped && !_cancelled && Failure is null ? _request.IncomingSlot : 0;
        return view with
        {
            Menu = null,
            MessageVisible = false,
            Enemies = [.. view.Enemies.Select((fighter, index) => fighter with { Active = index == slot })],
        };
    }

    /// <summary>Checks request identity as well as boundary and physical slot.</summary>
    /// <returns>Whether the original fighter still owns the pending entrance.</returns>
    private bool Matches() => _flow.FinalEntrance is { } current
        && current.Presentation == _request.Presentation
        && current.IncomingSlot == _request.IncomingSlot
        && ReferenceEquals(current.IncomingFighter, _request.IncomingFighter);
}
