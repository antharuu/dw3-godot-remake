namespace Dw3.Formats.Battle;

/// <summary>Visual script selectors associated with one technique effect.</summary>
/// <param name="Effect">Effect key.</param>
/// <param name="ScriptEffect">Effect selector.</param>
/// <param name="ScriptSound">Sound selector.</param>
public sealed record BattleFinalEffectVisual(int Effect, int ScriptEffect, int ScriptSound);
