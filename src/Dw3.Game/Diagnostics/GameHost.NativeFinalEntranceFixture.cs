using Dw3Production.Conversion;
using Dw3Production.Presentation;
using Dw3Production.Simulation;

namespace Dw3Production;

/// <summary>Installs prepared dependencies for a native final-entrance diagnostic.</summary>
public partial class GameHost
{
    /// <summary>Gets the sequence runner failure for headless proof diagnostics.</summary>
    internal string? SequenceFailureForProof => _sequenceRunner?.Failure;

    /// <summary>Gets the active final entrance for native assertions.</summary>
    internal BattleFinalEntranceRunner? FinalEntranceForProof => _battlePresentationCoordinator.FinalEntranceForProbe;

    /// <summary>Builds the production battle view for native assertions.</summary>
    /// <returns>Current production view.</returns>
    internal BattleView? FinalViewForProof() => BuildBattleView();

    /// <summary>Advances the native renderer presentation for a manually driven diagnostic tick.</summary>
    internal void PresentFinalForProof() => _battleRenderer?.Present(BuildBattleView(), 1d / 60d);

    /// <summary>Cancels through the production presentation coordinator.</summary>
    internal void CancelFinalEntranceForProof() => _battlePresentationCoordinator.CancelFinalForProbe();

    /// <summary>Runs the production victory settlement with pack-backed form data in a diagnostic.</summary>
    /// <param name="loader">Read-only prepared pack.</param>
    /// <param name="flow">Synthetically completed winning flow.</param>
    internal void ResolveVictoryForProof(BattleDataPackLoader loader, BattleFlowController flow)
    {
        _digivolutionData = loader.LoadDigivolutions();
        ResolveBattleOutcome(flow);
    }

    /// <summary>Cancels action playback through the host's production runner for a diagnostic retry.</summary>
    internal void CancelFinalActionForProof() => _sequenceRunner?.Cancel();

    /// <summary>Sets the synthetic confirmation source used by the native fixture.</summary>
    /// <param name="confirm">Confirmation source for each tick.</param>
    internal void SetFinalConfirmForProof(Func<bool?> confirm)
    {
        _testDriverActive = true;
        _battlePresentationCoordinator.ProbeConfirm = confirm;
    }

    /// <summary>Binds the real host coordinator to the prepared renderer and read-only pack.</summary>
    /// <param name="root">Prepared pack root.</param>
    /// <param name="loader">Read-only battle data loader.</param>
    /// <param name="renderer">Native battle renderer.</param>
    /// <param name="scripts">Optional synthetic action source; reaction assets still come from the pack.</param>
    internal void ConfigureFinalEntranceProof(string root, BattleDataPackLoader loader, BattleRenderer renderer, IActionScriptProvider? scripts = null)
    {
        _dataRoot = root;
        _battleLoader = loader;
        _battleRenderer = renderer;
        _fighterData = loader.LoadFighters();
        renderer.ConfigureActionAssets(loader);
        renderer.SequencePlayback.ConfigureReactions(new PackActionScriptProvider(loader));
        InitBattleSequenceRunner(scripts ?? new PackActionScriptProvider(loader));
    }
}
