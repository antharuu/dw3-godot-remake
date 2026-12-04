using Dw3Production.Conversion;

namespace Dw3Production.Simulation;

/// <summary>Exposes explicit final-encounter presentation boundaries to the battle host.</summary>
/// <param name="state">Battle owning the final sequence.</param>
internal sealed class BattleFinalFlow(BattleState state)
{
    private readonly BattleFinalTransition _transition = new(state);

    /// <summary>Gets the presentation currently awaiting acknowledgement.</summary>
    internal BattleFinalPresentation Presentation { get; private set; }

    /// <summary>Gets the completed special action's displayed damage.</summary>
    internal int OneHpDamage => _transition.OneHpDamage;

    /// <summary>Gets the technique selected for the pending one-HP action.</summary>
    internal int OneHpTechniqueId => _transition.OneHpTechniqueId;

    /// <summary>Gets the technique recorded for the final enemy to copy.</summary>
    internal int RecordedTechniqueId { get; private set; }

    /// <summary>Gets the detached copied technique when the last entrance has committed.</summary>
    internal TechData? CopiedTechnique { get; private set; }

    /// <summary>Gets or sets the extracted visual mappings required for a recorded technique.</summary>
    internal FinalVisualMappings? VisualMappings { get; set; }

    /// <summary>Returns the initial special mode for the final encounter only.</summary>
    /// <param name="battle">Encounter identifier.</param>
    /// <returns>Final first mode or normal battle mode.</returns>
    internal static int InitialKind(int battle) => battle == 0x144 ? 4 : 0;

    /// <summary>Prepares an enemy action and diverts final-phase special turns to presentation.</summary>
    /// <param name="phase">Reads the current flow phase after any due-event dispatch.</param>
    /// <param name="prepare">Dispatches due events before an ordinary enemy action.</param>
    /// <param name="final">The final-encounter coordinator.</param>
    /// <param name="skip">Attempts the weakened enemy's skipped turn.</param>
    /// <param name="resume">Resumes after a skipped turn.</param>
    /// <param name="restore">Starts a restoration announcement when appropriate.</param>
    /// <param name="blocked">Whether restoration capacity is held by another action.</param>
    /// <returns>The phase to retain when interrupted; null if an ordinary action may proceed.</returns>
    internal static BattleFlowPhase? PrepareEnemy(Func<BattleFlowPhase> phase, Func<bool> prepare, BattleFinalFlow? final, Func<bool> skip, Action resume, Func<bool> restore, Func<bool> blocked)
    {
        if (phase() != BattleFlowPhase.EnemyTurn)
        {
            return phase();
        }

        if (!prepare())
        {
            return final?.TryOpenPending() == true ? BattleFlowPhase.FinalTransition : phase();
        }

        if (skip())
        {
            resume();
            return phase();
        }

        if (final is not null && restore() && final.OpenRestoration())
        {
            return BattleFlowPhase.FinalTransition;
        }

        if (blocked())
        {
            return phase();
        }

        return final?.TryBeginOneHp() == true ? BattleFlowPhase.FinalTransition : null;
    }

    /// <summary>Determines which presentation must run before ordinary turn dispatch.</summary>
    /// <param name="sequence">Pending ordinary action sequence, if any.</param>
    /// <param name="final">Final encounter coordinator, if initialized.</param>
    /// <returns>The presentation phase, or null when dispatch may continue.</returns>
    internal static BattleFlowPhase? WaitingPhase(ActionSequenceContext? sequence, BattleFinalFlow? final)
    {
        if (sequence is not null)
        {
            return BattleFlowPhase.ActionSequence;
        }

        return final?.TryOpenPending() == true ? BattleFlowPhase.FinalTransition : null;
    }

    /// <summary>Records an eligible technique when its physical playback starts.</summary>
    /// <param name="techniqueId">Eligible source technique id, or zero.</param>
    internal void RecordTechnique(int techniqueId)
    {
        if (state.Kind == 4 && techniqueId > 0)
        {
            RecordedTechniqueId = techniqueId;
        }
    }

    /// <summary>Opens the restoration attack's announcement boundary.</summary>
    /// <returns>Whether the boundary opened.</returns>
    internal bool OpenRestoration()
    {
        if (Presentation != BattleFinalPresentation.None)
        {
            return false;
        }

        Presentation = BattleFinalPresentation.RestorationAnnouncement;
        return true;
    }

    /// <summary>Starts a selected special enemy turn without resolving its presentation.</summary>
    /// <returns>Whether the special turn has begun.</returns>
    internal bool TryBeginOneHp()
    {
        if (Presentation != BattleFinalPresentation.None || !_transition.BeginOneHpTurn())
        {
            return false;
        }

        Presentation = BattleFinalPresentation.OneHpAnnouncement;
        return true;
    }

    /// <summary>Opens the next queued final presentation, if one is selected.</summary>
    /// <returns>Whether a presentation is open.</returns>
    internal bool TryOpenPending()
    {
        if (Presentation != BattleFinalPresentation.None || TryOpenKnockout())
        {
            return true;
        }

        if (!_transition.BeginLast())
        {
            return false;
        }

        Presentation = BattleFinalPresentation.LastEntrance;
        return true;
    }

    /// <summary>Opens the special knockout message when the selected event belongs to the first final enemy.</summary>
    /// <returns>Whether that message is pending.</returns>
    internal bool TryOpenKnockout()
    {
        BattleTurnScheduler scheduler = state.GetTechniqueScheduler();
        if (Presentation != BattleFinalPresentation.None || state.Kind != 4 || scheduler.Count == 0
            || scheduler.NextKind != BattleScheduledEventKind.KnockOut || scheduler.PeekNextTurnSide() != BattleSide.Enemy)
        {
            return false;
        }

        Presentation = BattleFinalPresentation.KnockoutMessage;
        return true;
    }

    /// <summary>Advances a final presentation only after its owning host confirms completion.</summary>
    /// <param name="expected">Boundary whose completion was reported.</param>
    /// <param name="rng">Shared random stream for later final phases.</param>
    /// <param name="resume">Resumes ordinary battle dispatch when no presentation remains.</param>
    /// <param name="restore">Starts the restoration action after its announcement.</param>
    /// <returns>Whether a pending presentation was acknowledged.</returns>
    internal bool Acknowledge(BattleFinalPresentation expected, IBattleRng rng, Action resume, Func<bool> restore)
    {
        ArgumentNullException.ThrowIfNull(rng);
        if (Presentation != expected || expected == BattleFinalPresentation.None)
        {
            return false;
        }

        return expected switch
        {
            BattleFinalPresentation.RestorationAnnouncement => CompleteRestoration(restore, resume),
            BattleFinalPresentation.CopyAnnouncement => FinishCopyAnnouncement(resume),
            _ => AcknowledgeOther(rng, resume),
        };
    }

    /// <summary>Advances the other final encounter boundaries.</summary>
    /// <param name="rng">Shared battle random stream.</param>
    /// <param name="resume">Normal flow continuation.</param>
    /// <returns>Whether the boundary advanced.</returns>
    private bool AcknowledgeOther(IBattleRng rng, Action resume)
    {
        if (Presentation == BattleFinalPresentation.KnockoutMessage && _transition.BeginSecond())
        {
            Presentation = BattleFinalPresentation.SecondEntrance;
            return true;
        }

        if (Presentation == BattleFinalPresentation.SecondEntrance && _transition.CompleteSecond())
        {
            Presentation = BattleFinalPresentation.None;
            resume();
            return true;
        }

        if (Presentation == BattleFinalPresentation.OneHpAnnouncement)
        {
            Presentation = BattleFinalPresentation.OneHpScript;
            return true;
        }

        if (Presentation == BattleFinalPresentation.OneHpScript && _transition.CompleteOneHpScript())
        {
            Presentation = BattleFinalPresentation.OneHpDamage;
            return true;
        }

        if (Presentation == BattleFinalPresentation.OneHpDamage && _transition.CompleteOneHpMessage(rng))
        {
            Presentation = BattleFinalPresentation.None;
            resume();
            return true;
        }

        if (Presentation == BattleFinalPresentation.LastEntrance && CompleteLast())
        {
            return FinishLastEntrance(resume);
        }

        return false;
    }

    /// <summary>Requests a name announcement only when a technique was recorded.</summary>
    /// <param name="resume">Normal flow continuation.</param>
    /// <returns>True after processing the entrance.</returns>
    private bool FinishLastEntrance(Action resume)
    {
        if (RecordedTechniqueId != 0)
        {
            Presentation = BattleFinalPresentation.CopyAnnouncement;
            return true;
        }

        return FinishCopyAnnouncement(resume);
    }

    /// <summary>Continues dispatch after the optional announcement has actually closed.</summary>
    /// <param name="resume">Normal flow continuation.</param>
    /// <returns>True after clearing the boundary.</returns>
    private bool FinishCopyAnnouncement(Action resume)
    {
        Presentation = BattleFinalPresentation.None;
        resume();
        return true;
    }

    /// <summary>Builds the detached final action before committing the roster transition.</summary>
    /// <returns>Whether resources were available and the entrance committed.</returns>
    private bool CompleteLast()
    {
        if (!state.Techs.TryGetValue(443, out TechData? basis))
        {
            return false;
        }

        TechData? recorded = null;
        if (RecordedTechniqueId != 0 && (!state.Techs.TryGetValue(RecordedTechniqueId, out recorded) || VisualMappings is null))
        {
            return false;
        }

        var visuals = VisualMappings ?? new FinalVisualMappings(new Dictionary<int, FinalVisualMapping>(), new Dictionary<int, FinalVisualMapping>());
        TechData copy = BattleFinalTechniqueComposer.Compose(basis, recorded, 440, visuals);
        if (!_transition.CompleteLast())
        {
            return false;
        }

        CopiedTechnique = copy;
        state.FinalCopiedTechnique = copy;
        return true;
    }

    /// <summary>Starts restoration only when its decoded action is available.</summary>
    /// <param name="restore">Action starter.</param>
    /// <param name="resume">Normal flow continuation.</param>
    /// <returns>Whether restoration started.</returns>
    private bool CompleteRestoration(Func<bool> restore, Action resume)
    {
        if (!restore())
        {
            return false;
        }

        Presentation = BattleFinalPresentation.None;
        resume();
        return true;
    }
}
