namespace Dw3.Formats.Battle;

/// <summary>Visual script selectors associated with one technique element.</summary>
/// <param name="Element">Element key.</param>
/// <param name="ScriptEffect">Effect selector.</param>
/// <param name="ScriptSound">Sound selector.</param>
/// <param name="ScriptStage">Stage selector.</param>
public sealed record BattleFinalElementVisual(int Element, int ScriptEffect, int ScriptSound, int ScriptStage);
