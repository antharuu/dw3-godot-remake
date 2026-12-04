using Dw3.Data.Battle;
using Dw3Production.Conversion;

namespace Dw3Production.Diagnostics.Battle;

/// <summary>Uses a synthetic player trigger while leaving the final enemy script pack-backed.</summary>
/// <param name="pack">Real decoded action-script provider.</param>
/// <param name="playerId">Fixture player's fighter identifier.</param>
/// <param name="selector">Synthetic trigger's selector.</param>
internal sealed class NativeFinalSyntheticTriggerProvider(IActionScriptProvider pack, int playerId, int selector) : IActionScriptProvider
{
    /// <summary>Supplies a minimal synthetic player script; all other scripts are loaded unchanged.</summary>
    /// <param name="fighterId">Requesting fighter.</param>
    /// <param name="scriptSelector">Requested script selector.</param>
    /// <returns>Synthetic trigger or actual pack script.</returns>
    public BattleActionScript? TryLoad(int fighterId, int scriptSelector) => fighterId == playerId && scriptSelector == selector
        ? new BattleActionScript(scriptSelector, [new(BattleActionOpcode.End, [])]) : pack.TryLoad(fighterId, scriptSelector);
}
