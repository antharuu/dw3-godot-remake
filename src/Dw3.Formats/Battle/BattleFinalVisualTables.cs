namespace Dw3.Formats.Battle;

/// <summary>Decoded visual selectors for the final enemy's copied technique.</summary>
/// <param name="EffectVisuals">Selectors keyed by effect.</param>
/// <param name="ElementVisuals">Selectors keyed by element.</param>
public sealed record BattleFinalVisualTables(
    IReadOnlyList<BattleFinalEffectVisual> EffectVisuals,
    IReadOnlyList<BattleFinalElementVisual> ElementVisuals);
