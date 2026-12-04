using Dw3Production.Simulation;

namespace Dw3Production;

/// <summary>Recognizes native diagnostic battle teardown without claiming a loaded field.</summary>
internal static class NativeFinalReportState
{
    /// <summary>Checks the host-owned battle and title flags.</summary>
    /// <param name="flow">Current battle flow.</param>
    /// <param name="active">Whether battle mode is active.</param>
    /// <param name="title">Whether the title screen is selected.</param>
    /// <returns>Whether a winning teardown returned to field mode.</returns>
    internal static bool IsReturned(BattleFlowController? flow, bool active, bool title) => flow is null && !active && !title;
}
