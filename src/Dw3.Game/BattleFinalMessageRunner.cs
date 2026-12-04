using Dw3.Data.Battle;
using Dw3Production.Conversion;
using Dw3Production.Presentation;
using Dw3Production.Simulation;

namespace Dw3Production;

/// <summary>Owns the special final knockout message until the player closes it.</summary>
internal sealed class BattleFinalMessageRunner
{
    private readonly BattleFlowController _flow;
    private readonly IBattleRng _rng;
    private readonly BattleTextLine _line;
    private readonly BattleFinalPresentation _boundary;
    private readonly BattleMessageReveal _reveal;
    private readonly IActionScriptProvider? _scripts;
    private bool _cancelled;
    private BattleActionScript? _frozenScript;

    /// <summary>Initializes a new instance of the <see cref="BattleFinalMessageRunner"/> class.</summary>
    /// <param name="flow">Pending battle flow.</param>
    /// <param name="rng">Shared battle random stream.</param>
    /// <param name="line">Decoded message.</param>
    /// <param name="boundary">Exact presentation being shown.</param>
    /// <param name="scripts">Script source used to validate restoration before acknowledgement.</param>
    public BattleFinalMessageRunner(BattleFlowController flow, IBattleRng rng, BattleTextLine line, BattleFinalPresentation boundary, IActionScriptProvider? scripts = null)
    {
        _boundary = boundary;
        _reveal = new BattleMessageReveal(line.Second is null ? 1 : 2);
        _flow = flow;
        _rng = rng;
        _line = line;
        _scripts = scripts;
    }

    /// <summary>Gets a value indicating whether the closed message was acknowledged.</summary>
    public bool Completed { get; private set; }

    /// <summary>Advances the message without acknowledging cancellation or missing content.</summary>
    /// <param name="confirm">New Cross press, or null to confirm on the arrow in a scripted driver.</param>
    public void Tick(bool? confirm)
    {
        if (_cancelled || Completed || _flow.FinalPresentation != _boundary)
        {
            return;
        }

        _reveal.Step(confirm ?? _reveal.Arrow);
        if (_reveal.IsClosed && RestorationScriptReady())
        {
            Completed = _frozenScript is { } script
                ? _flow.AcknowledgeFinalRestoration(script, _rng)
                : _flow.AcknowledgeFinalPresentation(_boundary, _rng);
        }
    }

    /// <summary>Cancels without acknowledging the flow boundary.</summary>
    public void Cancel() => _cancelled = true;

    /// <summary>Overlays the current source message onto a battle view.</summary>
    /// <param name="view">Live battle view.</param>
    /// <returns>Message view.</returns>
    public BattleView Present(BattleView view) => view with
    {
        Menu = null,
        Message = _line.Debug,
        MessageText = _line,
        MessageVisible = true,
        MessageLines = _reveal.VisibleLines,
        MessageArrow = _reveal.Arrow,
    };

    /// <summary>Validates restoration's physical script before allowing simulation mutation.</summary>
    /// <returns>Whether the restoration script is available, or this is another message.</returns>
    private bool RestorationScriptReady()
    {
        if (_boundary != BattleFinalPresentation.RestorationAnnouncement)
        {
            return true;
        }

        var actor = _flow.State.ActiveEnemyFighter;
        if (_scripts is null || actor is null || actor.Techs.Length < 3
            || !_flow.State.Techs.TryGetValue(actor.Techs[2], out var tech) || tech.Script <= 0)
        {
            return false;
        }

        try
        {
            var source = _scripts.TryLoad(actor.Id, tech.Script);
            if (source is null)
            {
                return false;
            }

            _frozenScript = new BattleActionScript(source.Entry, [.. source.Commands.Select(command =>
                new BattleActionCommand(command.Opcode, Array.AsReadOnly(command.Arguments.ToArray())))]);
            BattleActionValidation.Validate(_frozenScript);
            return true;
        }
        catch (Exception error) when (error is IOException or FormatException or CacheResourceException)
        {
            return false;
        }
    }
}
