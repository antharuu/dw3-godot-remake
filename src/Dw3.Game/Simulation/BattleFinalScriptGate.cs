using Dw3.Data.Battle;
using Dw3Production.Conversion;

namespace Dw3Production.Simulation;

/// <summary>Validates and freezes the final enemy's script before its natural turn mutates state.</summary>
internal sealed class BattleFinalScriptGate
{
    private IActionScriptProvider? _scripts;
    private BattleActionScript? _frozen;

    /// <summary>Gets the most recent script preflight failure.</summary>
    internal string? Failure { get; private set; }

    /// <summary>Sets the provider shared with the sequence runner.</summary>
    /// <param name="scripts">Action-script source.</param>
    internal void Configure(IActionScriptProvider scripts) => _scripts = scripts;

    /// <summary>Returns the current phase on failed preflight, otherwise delegates due-event handling.</summary>
    /// <param name="flow">Current flow.</param>
    /// <param name="prepare">Existing due-event preparation.</param>
    /// <returns>Interrupted phase, or null when the action may proceed.</returns>
    internal BattleFlowPhase? PrepareEnemy(BattleFlowController flow, Func<BattleFlowPhase?> prepare)
    {
        if (flow.FinalNaturalPreparationFailure is not null)
        {
            return flow.Phase;
        }

        try
        {
            BattleFlowPhase? interrupted = prepare();
            return interrupted ?? (Prepare(flow) ? null : flow.Phase);
        }
        catch (Exception error) when (flow.State.BattleId == 0x144 && flow.State.Kind == 6
            && error is InvalidOperationException or FormatException or IOException or ArgumentException or OverflowException)
        {
            flow.RecordFinalNaturalFailure(error);
            return flow.Phase;
        }
    }

    /// <summary>Preflights only a normal, non-weakened final enemy turn.</summary>
    /// <param name="flow">Current flow.</param>
    /// <returns>Whether dispatch may continue.</returns>
    internal bool Prepare(BattleFlowController flow)
    {
        _frozen = null;
        Failure = null;
        var state = flow.State;
        var queue = state.GetTechniqueScheduler();
        if (flow.Phase != BattleFlowPhase.EnemyTurn || state.BattleId != 0x144 || state.Kind != 6
            || flow.FinalEnemyWeakened || queue.Count == 0 || queue.NextKind != BattleScheduledEventKind.EnemyTurn)
        {
            return true;
        }

        var actor = state.ActiveEnemyFighter;
        if (actor is { Flags: var flags } && (flags & FighterFlags.Asleep) != 0)
        {
            return true;
        }

        if (actor is null || actor.Techs.Length == 0)
        {
            return Fail();
        }

        var decision = new EnemyDecision(EnemyActionKind.Technique1, actor.Techs[0], -1);
        var tech = BattleEnemyTechniqueLookup.Find(state, decision);
        if (_scripts is null || tech is null || tech.Script <= 0)
        {
            return Fail();
        }

        return TryFreeze(actor.Id, tech.Script);
    }

    /// <summary>Attaches the validated detached script to the generated playback context.</summary>
    /// <param name="context">Action context, if one was produced.</param>
    /// <returns>Context holding the script, or the original context.</returns>
    internal ActionSequenceContext? Attach(ActionSequenceContext? context) =>
        context is not null && _frozen is not null ? context with { FrozenScript = _frozen } : context;

    /// <summary>Loads, detaches and validates a script without changing battle state.</summary>
    /// <param name="actor">Acting fighter.</param>
    /// <param name="selector">Technique script selector.</param>
    /// <returns>Whether a valid frozen script was prepared.</returns>
    private bool TryFreeze(int actor, int selector)
    {
        try
        {
            var source = _scripts?.TryLoad(actor, selector);
            if (source is null)
            {
                return Fail();
            }

            var copy = new BattleActionScript(source.Entry, [.. source.Commands.Select(command =>
                new BattleActionCommand(command.Opcode, Array.AsReadOnly(command.Arguments.ToArray())))]);
            BattleActionValidation.Validate(copy);
            _frozen = copy;
            return true;
        }
        catch (Exception error) when (error is IOException or FormatException or CacheResourceException)
        {
            return Fail();
        }
    }

    /// <summary>Records a missing or invalid script without consuming the selected turn.</summary>
    /// <returns>Always false.</returns>
    private bool Fail()
    {
        Failure = "final-natural-script-unavailable";
        return false;
    }
}
