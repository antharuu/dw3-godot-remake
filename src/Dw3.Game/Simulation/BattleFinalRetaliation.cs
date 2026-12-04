using Dw3.Data.Battle;
using Dw3Production.Conversion;

namespace Dw3Production.Simulation;

/// <summary>Retains the initiating action and random stream until its result pages close.</summary>
internal sealed class BattleFinalRetaliation(BattleState state, BattleFighter player, BattleFighter enemy, TechData trigger, IBattleRng rng)
{
    private readonly int _triggerScript = trigger.Script;

    /// <summary>Gets the technique that triggered this reaction.</summary>
    internal TechData Trigger { get; } = trigger;

    /// <summary>Attaches reaction data when a player action has a retained stream.</summary>
    /// <param name="state">Current battle.</param>
    /// <param name="technique">Player technique.</param>
    /// <param name="context">Frozen action, if any.</param>
    /// <param name="rng">Action random stream, if supplied.</param>
    /// <returns>Action with its pending reaction when applicable.</returns>
    internal static ActionSequenceContext? Attach(BattleState state, TechData technique, ActionSequenceContext? context, IBattleRng? rng) =>
        context is not null && rng is not null
            ? context with
            {
                FinalRetaliation = Capture(state, technique, context, rng),
                FinalExpediteWeakness = state.BattleId == 0x144 && state.Kind == 6
                    && technique.Icon is not (BattleConst.TechPhysical or BattleConst.TechMagic),
            }
            : context;

    /// <summary>Captures a qualifying zero-damage action without consuming randomness.</summary>
    /// <param name="state">Current battle.</param>
    /// <param name="technique">Player technique.</param>
    /// <param name="context">Frozen player action.</param>
    /// <param name="rng">Action's random stream.</param>
    /// <returns>The pending reaction, or null when the action is not eligible.</returns>
    internal static BattleFinalRetaliation? Capture(BattleState state, TechData technique, ActionSequenceContext context, IBattleRng rng)
    {
        if (state.BattleId != 0x144 || state.Kind != 6 || technique.Icon is not (BattleConst.TechPhysical or BattleConst.TechMagic)
            || state.ActivePlayerFighter is not { IsKnockedOut: false } player
            || state.ActiveEnemyFighter is not { IsKnockedOut: false } enemy
            || context.HitEvents.Count == 0 || context.HitEvents.Any(hit => !hit.IsCounter && hit.TargetDefeated)
            || context.HitEvents.Where(hit => !hit.IsCounter).Sum(hit => hit.FormulaDamage) != 0)
        {
            return null;
        }

        return new BattleFinalRetaliation(state, player, enemy, technique, rng);
    }

    /// <summary>Prepares the second enemy technique after validating its detached script.</summary>
    /// <param name="current">Current battle.</param>
    /// <param name="scripts">Action-script source.</param>
    /// <returns>Prepared action or null if its inputs are unavailable or invalidated.</returns>
    internal ActionSequenceContext? Prepare(BattleState current, IActionScriptProvider scripts)
    {
        if (!ReferenceEquals(current, state) || !ReferenceEquals(current.ActivePlayerFighter, player)
            || !ReferenceEquals(current.ActiveEnemyFighter, enemy) || player.IsKnockedOut || enemy.IsKnockedOut
            || enemy.Techs.Length < 2 || !current.Techs.TryGetValue(enemy.Techs[1], out TechData? tech) || tech.Script <= 0)
        {
            return null;
        }

        var source = scripts.TryLoad(enemy.Id, tech.Script);
        if (source is null)
        {
            return null;
        }

        var script = new BattleActionScript(source.Entry, [.. source.Commands.Select(command =>
            new BattleActionCommand(command.Opcode, Array.AsReadOnly(command.Arguments.ToArray())))]);
        BattleActionValidation.Validate(script);
        var action = BattleFinalRestorationAction.Start(current, rng, 1, _triggerScript == 12);
        return action is null ? null : action with { FrozenScript = script, IsFinalRetaliation = true };
    }
}
